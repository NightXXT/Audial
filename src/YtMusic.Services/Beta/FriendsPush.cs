using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace YtMusic.Services.Beta;

/// <summary>This PC's push channels, from the friends state: the inbox the server pings, and where this person's song goes.</summary>
public sealed record FriendsPushInfo(string Inbox, string NowTopic, string Key);

/// <summary>Where a friend's song is published and the key to read it (only handed out while they share it with you).</summary>
public sealed record FriendLive(string Topic, string Key);

/// <summary>
/// The friends without polling (site/api/friends.js, "Push"). One long-lived connection to ntfy.sh listens to this
/// person's inbox (an empty message = "something changed, ask the server once") and to each friend's presence topic
/// (their song, AES-256-GCM encrypted with their key). This person's own song is published the same way, straight
/// from this PC: the Audial server never sees it.
///
/// ntfy.sh limits per IP: 250 messages a day, 30 open connections, 150 topics per connection. Here: one connection, at
/// most 149 friends listened to, and at most <see cref="DailyPublishCap"/> songs published a day (a new song at most
/// every <see cref="MinGap"/>; in between only the latest one goes out).
/// </summary>
public sealed class FriendsPush : IDisposable
{
	private const string Relay = "https://ntfy.sh/";
	private const int MaxTopics = 150;
	private const int DailyPublishCap = 150;
	private static readonly TimeSpan MinGap = TimeSpan.FromSeconds(20);
	private const int NonceSize = 12;
	private const int TagSize = 16;

	private readonly HttpClient _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
	private readonly object _gate = new object();

	private CancellationTokenSource? _listen;
	private string _topicsKey = "";
	private string _inbox = "";
	private Dictionary<string, (string Pid, byte[] Key)> _friends = new Dictionary<string, (string Pid, byte[] Key)>();
	private readonly Dictionary<string, long> _latestAt = new Dictionary<string, long>();

	private FriendsPushInfo? _mine;
	private object? _pendingSong; // FriendNow, or Stopped
	private static readonly object Stopped = new object();
	private bool _publishScheduled;
	private DateTime _lastPublish = DateTime.MinValue;
	private DateOnly _capDay;
	private int _publishedToday;

	public FriendsPush()
	{
		_http.DefaultRequestHeaders.UserAgent.ParseAdd("Audial");
	}

	/// <summary>The server has something new for this person: ask for the state once.</summary>
	public event EventHandler? Pinged;

	/// <summary>A friend started a song (Now set) or stopped (Now null).</summary>
	public event EventHandler<(string Pid, FriendNow? Now)>? PresenceChanged;

	/// <summary>New topics from a fresh state: reconnects only when the set of topics changed.</summary>
	public void Update(FriendsPushInfo? mine, IEnumerable<(string Pid, FriendLive Live)> friends)
	{
		lock (_gate)
		{
			_mine = mine;
			if (mine == null)
			{
				Stop();
				return;
			}
			Dictionary<string, (string, byte[])> map = new Dictionary<string, (string, byte[])>();
			foreach ((string pid, FriendLive live) in friends)
			{
				if (map.Count >= MaxTopics - 1)
				{
					break;
				}
				if (!ValidTopic(live.Topic) || map.ContainsKey(live.Topic))
				{
					continue;
				}
				try
				{
					byte[] key = Convert.FromBase64String(live.Key);
					if (key.Length == 32)
					{
						map[live.Topic] = (pid, key);
					}
				}
				catch (FormatException)
				{
				}
			}
			string topicsKey = mine.Inbox + "," + string.Join(",", map.Keys.OrderBy(k => k, StringComparer.Ordinal));
			_friends = map;
			_inbox = mine.Inbox;
			if (topicsKey == _topicsKey && _listen != null)
			{
				return;
			}
			_topicsKey = topicsKey;
			Stop();
			if (!ValidTopic(mine.Inbox))
			{
				return;
			}
			CancellationTokenSource cts = new CancellationTokenSource();
			_listen = cts;
			string topics = mine.Inbox + (map.Count > 0 ? "," + string.Join(",", map.Keys) : "");
			_ = Task.Run(() => ListenAsync(topics, cts.Token));
		}
	}

	private void Stop()
	{
		_listen?.Cancel();
		_listen?.Dispose();
		_listen = null;
	}

	private static bool ValidTopic(string? topic) => topic != null && topic.Length is > 8 and < 64 && topic.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_');

	private async Task ListenAsync(string topics, CancellationToken ct)
	{
		TimeSpan wait = TimeSpan.FromSeconds(5);
		while (!ct.IsCancellationRequested)
		{
			try
			{
				// the last few minutes come back on every (re)connect: songs that started while this PC was away
				using HttpResponseMessage response = await _http.GetAsync(Relay + topics + "/json?since=15m", HttpCompletionOption.ResponseHeadersRead, ct);
				if ((int)response.StatusCode == 429)
				{
					wait = TimeSpan.FromMinutes(5);
					throw new HttpRequestException("limit");
				}
				response.EnsureSuccessStatusCode();
				using Stream stream = await response.Content.ReadAsStreamAsync(ct);
				using StreamReader reader = new StreamReader(stream);
				wait = TimeSpan.FromSeconds(5);
				while (!ct.IsCancellationRequested)
				{
					string? line = await reader.ReadLineAsync(ct);
					if (line == null)
					{
						break;
					}
					Handle(line);
				}
			}
			catch (OperationCanceledException) when (ct.IsCancellationRequested)
			{
				return;
			}
			catch (Exception ex) when (ex is HttpRequestException || ex is IOException || ex is OperationCanceledException)
			{
			}
			try
			{
				await Task.Delay(wait, ct);
			}
			catch (OperationCanceledException)
			{
				return;
			}
			wait = TimeSpan.FromSeconds(Math.Min(300, wait.TotalSeconds * 2));
		}
	}

	private void Handle(string line)
	{
		string topic;
		string message;
		try
		{
			using JsonDocument doc = JsonDocument.Parse(line);
			JsonElement e = doc.RootElement;
			if (!e.TryGetProperty("event", out JsonElement ev) || ev.GetString() != "message")
			{
				return;
			}
			topic = e.GetProperty("topic").GetString() ?? "";
			message = e.TryGetProperty("message", out JsonElement m) ? m.GetString() ?? "" : "";
		}
		catch (Exception ex) when (ex is JsonException || ex is KeyNotFoundException || ex is InvalidOperationException)
		{
			return;
		}
		(string Pid, byte[] Key) friend;
		lock (_gate)
		{
			if (topic == _inbox)
			{
				friend = default;
			}
			else if (!_friends.TryGetValue(topic, out friend))
			{
				return;
			}
		}
		if (friend.Pid == null)
		{
			Pinged?.Invoke(this, EventArgs.Empty);
			return;
		}
		JsonElement? song = Open(message, friend.Key);
		if (song is not JsonElement s)
		{
			return;
		}
		long at = s.TryGetProperty("at", out JsonElement a) && a.ValueKind == JsonValueKind.Number ? a.GetInt64() : 0;
		lock (_gate)
		{
			// replays and out-of-order messages: only the newest counts
			if (_latestAt.TryGetValue(friend.Pid, out long seen) && at < seen)
			{
				return;
			}
			_latestAt[friend.Pid] = at;
		}
		FriendNow? now = null;
		if (!(s.TryGetProperty("stop", out JsonElement stop) && stop.ValueKind == JsonValueKind.True))
		{
			string title = Text(s, "t", 150);
			if (title.Length == 0)
			{
				return;
			}
			string? art = s.TryGetProperty("art", out JsonElement ar) && ar.ValueKind == JsonValueKind.String ? CleanArt(ar.GetString()) : null;
			long dur = s.TryGetProperty("d", out JsonElement d) && d.ValueKind == JsonValueKind.Number ? Math.Clamp(d.GetInt64(), 0, 4 * 3600) : 0;
			now = new FriendNow(title, Text(s, "a", 150), art, at, dur);
		}
		PresenceChanged?.Invoke(this, (friend.Pid, now));
	}

	private static string Text(JsonElement e, string name, int max)
	{
		string v = e.TryGetProperty(name, out JsonElement x) && x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "";
		v = new string(v.Where(c => !char.IsControl(c)).ToArray()).Trim();
		return v.Length > max ? v.Substring(0, max) : v;
	}

	/// <summary>Covers only from the music service's image hosts (as the server allowed before).</summary>
	private static string? CleanArt(string? url)
	{
		if (url == null || url.Length > 600 || !Uri.TryCreate(url, UriKind.Absolute, out Uri? u) || u.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(u.UserInfo) || !u.IsDefaultPort)
		{
			return null;
		}
		string h = u.Host;
		return h.EndsWith(".ytimg.com", StringComparison.OrdinalIgnoreCase) || h.EndsWith(".googleusercontent.com", StringComparison.OrdinalIgnoreCase) || h.EndsWith(".ggpht.com", StringComparison.OrdinalIgnoreCase) ? u.ToString() : null;
	}

	/// <summary>This PC's song (or null when the music stops), sent within <see cref="MinGap"/>; only the latest one goes.</summary>
	public void Publish(FriendNow? now)
	{
		lock (_gate)
		{
			if (_mine == null)
			{
				return;
			}
			_pendingSong = (object?)now ?? Stopped;
			if (_publishScheduled)
			{
				return;
			}
			_publishScheduled = true;
			TimeSpan delay = _lastPublish + MinGap - DateTime.UtcNow;
			_ = Task.Run(async () =>
			{
				if (delay > TimeSpan.Zero)
				{
					await Task.Delay(delay);
				}
				await SendPendingAsync();
			});
		}
	}

	private async Task SendPendingAsync()
	{
		FriendsPushInfo? mine;
		object? song;
		lock (_gate)
		{
			_publishScheduled = false;
			mine = _mine;
			song = _pendingSong;
			_pendingSong = null;
			DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
			if (_capDay != today)
			{
				_capDay = today;
				_publishedToday = 0;
			}
			if (mine == null || song == null || _publishedToday >= DailyPublishCap)
			{
				return;
			}
			_publishedToday++;
			_lastPublish = DateTime.UtcNow;
		}
		long at = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		Dictionary<string, object?> payload = song is FriendNow n
			? new Dictionary<string, object?> { ["t"] = n.Title, ["a"] = n.Artist, ["art"] = n.Art, ["d"] = n.Duration, ["at"] = at }
			: new Dictionary<string, object?> { ["stop"] = true, ["at"] = at };
		try
		{
			byte[] key = Convert.FromBase64String(mine.Key);
			string body = Seal(JsonSerializer.SerializeToUtf8Bytes(payload), key);
			using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, Relay + mine.NowTopic) { Content = new StringContent(body) };
			using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
			using HttpResponseMessage _ = await _http.SendAsync(request, timeout.Token);
		}
		catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException || ex is FormatException || ex is CryptographicException)
		{
		}
	}

	private static string Seal(byte[] plain, byte[] key)
	{
		byte[] sealedBytes = new byte[NonceSize + TagSize + plain.Length];
		RandomNumberGenerator.Fill(sealedBytes.AsSpan(0, NonceSize));
		using AesGcm aes = new AesGcm(key, TagSize);
		aes.Encrypt(sealedBytes.AsSpan(0, NonceSize), plain, sealedBytes.AsSpan(NonceSize + TagSize), sealedBytes.AsSpan(NonceSize, TagSize));
		return Convert.ToBase64String(sealedBytes);
	}

	private static JsonElement? Open(string message, byte[] key)
	{
		try
		{
			byte[] sealedBytes = Convert.FromBase64String(message.Trim());
			if (sealedBytes.Length <= NonceSize + TagSize || sealedBytes.Length > 4096)
			{
				return null;
			}
			byte[] plain = new byte[sealedBytes.Length - NonceSize - TagSize];
			using AesGcm aes = new AesGcm(key, TagSize);
			aes.Decrypt(sealedBytes.AsSpan(0, NonceSize), sealedBytes.AsSpan(NonceSize + TagSize), sealedBytes.AsSpan(NonceSize, TagSize), plain);
			using JsonDocument doc = JsonDocument.Parse(plain);
			return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
		}
		catch (Exception ex) when (ex is FormatException || ex is CryptographicException || ex is JsonException)
		{
			return null;
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			Stop();
		}
		_http.Dispose();
	}
}
