using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform;

/// <summary>
/// Song requests from the live chat ("!musica name"): anyone may ask and the song goes straight to the end of the queue,
/// but an anti-mess filter decides first. The top search result is the request: if it hits the blocked words (title,
/// artist, album or what was typed), it is refused instead of falling back to another result. Plus limits per person,
/// on the queue and on the song length, and no repeats.
/// </summary>
public sealed class SongRequests
{
	private static readonly Regex Command = new Regex(@"^\s*!(m[uú]sica|pedir|pedido|sr|play)\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	private static readonly TimeSpan UserCooldown = TimeSpan.FromMinutes(5.0);

	private static readonly TimeSpan MaxLength = TimeSpan.FromMinutes(8.0);

	private static readonly TimeSpan MinLength = TimeSpan.FromSeconds(60.0);

	private const int MaxWaiting = 10;

	private const int MaxWaitingPerUser = 2;

	private readonly AppSettings _settings;

	private readonly ILibraryProvider _library;

	private readonly PlaybackCoordinator _playback;

	private readonly DispatcherQueue? _ui;

	private readonly Action<LiveAlert> _announce;

	private readonly Dictionary<string, DateTime> _lastByUser = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

	/// <summary>Accepted requests: the track and who asked, to count what is still waiting and show it on the requests
	/// overlay. Locked: the overlay reads it from a timer thread.</summary>
	private readonly List<(string TrackId, string User, DateTime At, Track Track)> _accepted = new List<(string, string, DateTime, Track)>();

	private readonly SemaphoreSlim _one = new SemaphoreSlim(1, 1);

	public SongRequests(AppSettings settings, ILibraryProvider library, PlaybackCoordinator playback, Action<LiveAlert> announce)
	{
		_settings = settings;
		_library = library;
		_playback = playback;
		_announce = announce;
		_ui = DispatcherQueue.GetForCurrentThread();
	}

	/// <summary>A chat line; anything that is not a request command is ignored.</summary>
	/// <summary>The last requests and what happened to each, newest first, for the settings screen.</summary>
	public static IReadOnlyList<string> Recent
	{
		get
		{
			lock (RecentLog)
			{
				return RecentLog.ToArray();
			}
		}
	}

	private static readonly List<string> RecentLog = new List<string>();

	private static void Note(string user, string query, string outcome)
	{
		string line = $"{DateTime.Now:HH:mm} {user}: \"{(query.Length <= 40 ? query : query.Substring(0, 40) + "…")}\" → {outcome}";
		App.Diagnose("Pedido: " + line);
		lock (RecentLog)
		{
			RecentLog.Insert(0, line);
			if (RecentLog.Count > 8)
			{
				RecentLog.RemoveAt(RecentLog.Count - 1);
			}
		}
	}

	public void OnChat(string user, string text)
	{
		Match m = Command.Match(text);
		if (m.Success)
		{
			_ = HandleAsync(user, m.Groups[2].Value);
		}
	}

	/// <summary>A request that is already a query (Streamer.bot's /pedido).</summary>
	public void OnRequest(string user, string query)
	{
		_ = HandleAsync(user, query);
	}

	// "Só com presente": one gift buys one request. The gift may come before the request (a credit, kept 15 minutes, up
	// to 3) or after it (the request waits 3 minutes for the gift). Gift-paid requests skip the 5-minute cooldown, the
	// other limits stay. Locked: chat and gifts arrive on the source's thread, requests are handled on others.
	private static readonly TimeSpan CreditFor = TimeSpan.FromMinutes(15.0);

	private static readonly TimeSpan HoldFor = TimeSpan.FromMinutes(3.0);

	private const int MaxCredits = 3;

	private readonly object _gate = new object();

	private readonly Dictionary<string, (int Count, DateTime At)> _credits = new Dictionary<string, (int, DateTime)>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, (string Query, DateTime At)> _held = new Dictionary<string, (string, DateTime)>(StringComparer.OrdinalIgnoreCase);

	/// <summary>A gift, Super Chat, sticker or bits from the live: with "só com presente" on, it pays for a request.</summary>
	public void OnSupport(LiveAlert alert)
	{
		if (!_settings.SongRequestsEnabled || !(LivesBuild.On && _settings.SongRequestsNeedGift) || alert.User.Length == 0 || !Pays(alert, _settings.SongRequestGift))
		{
			return;
		}
		DateTime now = DateTime.UtcNow;
		string? held = null;
		lock (_gate)
		{
			if (_held.Remove(alert.User, out var h) && now - h.At < HoldFor)
			{
				held = h.Query;
			}
			else
			{
				int have = _credits.TryGetValue(alert.User, out var c) && now - c.At < CreditFor ? c.Count : 0;
				_credits[alert.User] = (Math.Min(MaxCredits, have + Math.Max(1, alert.Count)), now);
			}
		}
		if (held != null)
		{
			Note(alert.User, held, L.T("presente recebido, pedido liberado"));
			_ = HandleAsync(alert.User, held, paid: true);
		}
	}

	/// <summary>Whether this support counts: any gift, or the chosen one ("Rose"; "rosa" also matches it).</summary>
	public static bool Pays(LiveAlert alert, string gift)
	{
		if (alert.Kind is "superchat" or "sticker" or "bits")
		{
			return true;
		}
		if (alert.Kind != "gift")
		{
			return false;
		}
		string want = GiftKey(gift);
		return want.Length == 0 || GiftKey(alert.Gift) == want;
	}

	private static string GiftKey(string name)
	{
		string key = Regex.Replace(Plain(name), "[^a-z0-9]+", "");
		return key switch
		{
			"rosa" or "rosas" or "roses" => "rose",
			_ => key
		};
	}

	/// <summary>Takes one paid request from the user's credits (false when there is none).</summary>
	private bool UseCredit(string user, bool take)
	{
		lock (_gate)
		{
			if (!_credits.TryGetValue(user, out var c) || DateTime.UtcNow - c.At >= CreditFor || c.Count <= 0)
			{
				return false;
			}
			if (take)
			{
				if (c.Count == 1)
				{
					_credits.Remove(user);
				}
				else
				{
					_credits[user] = (c.Count - 1, c.At);
				}
			}
			return true;
		}
	}

	private async Task HandleAsync(string user, string query, bool paid = false)
	{
		query = Regex.Replace(query, @"https?://\S+|@\S+", " ").Trim();
		if (query.Length < 2 || query.Length > 80 || user.Length == 0)
		{
			return;
		}
		// with "só com presente", a request without a gift waits a few minutes for one instead of playing
		bool byCredit = false;
		if (LivesBuild.On && _settings.SongRequestsNeedGift && !paid)
		{
			if (!UseCredit(user, take: false))
			{
				lock (_gate)
				{
					_held[user] = (query, DateTime.UtcNow);
				}
				Note(user, query, L.T("esperando presente para liberar"));
				return;
			}
			byCredit = true;
		}
		bool gifted = paid || byCredit;
		await _one.WaitAsync();
		try
		{
			DateTime now = DateTime.UtcNow;
			if (!gifted && _lastByUser.TryGetValue(user, out DateTime last) && now - last < UserCooldown)
			{
				Note(user, query, L.T("recusado: espere 5 minutos entre pedidos"));
				return;
			}
			List<string> waiting = Waiting().ConvertAll(t => t.Id);
			int mine;
			lock (_accepted)
			{
				mine = _accepted.Count(a => waiting.Contains(a.TrackId) && string.Equals(a.User, user, StringComparison.OrdinalIgnoreCase));
			}
			if (waiting.Count >= MaxWaiting || mine >= MaxWaitingPerUser)
			{
				Note(user, query, L.T("recusado: fila de pedidos cheia"));
				return;
			}
			string[] blocked = Words(_settings.SongRequestBlockedWords);
			if (Hits(query, blocked))
			{
				Note(user, query, L.T("recusado: palavra bloqueada no pedido"));
				return;
			}
			SearchResults results;
			try
			{
				using CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(15.0));
				results = await _library.SearchAsync(query, SearchKind.Tracks, cts.Token);
			}
			catch (Exception)
			{
				Note(user, query, L.T("erro na busca"));
				return;
			}
			Track? track = results.Tracks.FirstOrDefault(t => !t.IsDemo);
			if (track == null)
			{
				Note(user, query, L.T("não achei essa música"));
				return;
			}
			if (Hits(track.Title + " " + track.Artist + " " + track.Album, blocked))
			{
				Note(user, query, L.F("recusado: \"{0}\" tem palavra bloqueada", track.Title));
				return;
			}
			if (track.Duration is TimeSpan length && (length > MaxLength || length < MinLength))
			{
				Note(user, query, L.T("recusado: música com menos de 1 ou mais de 8 minutos"));
				return;
			}
			// no repeats: not if it is playing, waiting, or was asked in the last half hour
			bool recent;
			lock (_accepted)
			{
				_accepted.RemoveAll(a => now - a.At > TimeSpan.FromHours(3.0));
				recent = _accepted.Any(a => a.TrackId == track.Id && now - a.At < TimeSpan.FromMinutes(30.0));
			}
			if (waiting.Contains(track.Id) || _playback.CurrentTrack?.Id == track.Id || recent)
			{
				Note(user, query, L.T("recusado: já está na fila ou foi pedida há pouco"));
				return;
			}
			if (byCredit && !UseCredit(user, take: true))
			{
				// the credit went to another request of the same person in the meantime
				Note(user, query, L.T("esperando presente para liberar"));
				lock (_gate)
				{
					_held[user] = (query, DateTime.UtcNow);
				}
				return;
			}
			Note(user, query, L.F("aceito: {0} – {1}", track.Title, track.Artist) + (gifted ? L.T(" (com presente)") : ""));
			_lastByUser[user] = now;
			lock (_accepted)
			{
				_accepted.Add((track.Id, user, now, track));
			}
			OnUi(() =>
			{
				if (_playback.CurrentTrack == null && _playback.Queue.Items.Count == 0)
				{
					_ = _playback.PlayQueueAsync(new[] { track }, 0);
				}
				else
				{
					// requests go before the songs the app suggested by itself, after the requests already waiting
					_playback.EnqueueRequest(track);
				}
			});
			_announce(new LiveAlert("request", user, track.Title.Length <= 60 ? track.Title : track.Title.Substring(0, 60), 0));
		}
		finally
		{
			_one.Release();
		}
	}

	/// <summary>Who asked for this track in the chat (in the last 3 hours), or null when it didn't come from a request.</summary>
	public string? RequesterOf(string trackId)
	{
		lock (_accepted)
		{
			for (int i = _accepted.Count - 1; i >= 0; i--)
			{
				if (_accepted[i].TrackId == trackId && DateTime.UtcNow - _accepted[i].At < TimeSpan.FromHours(3.0))
				{
					return _accepted[i].User;
				}
			}
		}
		return null;
	}

	/// <summary>The requests still waiting in the queue, in the order they will play, with who asked (for the overlay).</summary>
	public List<(Track Track, string User)> Pending(int max)
	{
		List<(Track, string)> list = new List<(Track, string)>();
		foreach (Track t in Waiting())
		{
			if (list.Count >= max)
			{
				break;
			}
			string? user = RequesterOf(t.Id);
			if (user != null)
			{
				list.Add((t, user));
			}
		}
		return list;
	}

	/// <summary>The next songs in the queue, in the order they will play (for the overlays' plan).</summary>
	public List<Track> Upcoming(int max)
	{
		List<Track> all = Waiting();
		return all.Count <= max ? all : all.GetRange(0, max);
	}

	/// <summary>The songs after the current one (read on the UI thread, which owns the queue).</summary>
	private List<Track> Waiting()
	{
		List<Track> ids = new List<Track>();
		using ManualResetEventSlim done = new ManualResetEventSlim();
		OnUi(() =>
		{
			IReadOnlyList<Track> items = _playback.Queue.Items;
			for (int i = Math.Max(0, _playback.Queue.CurrentIndex + 1); i < items.Count; i++)
			{
				ids.Add(items[i]);
			}
			done.Set();
		});
		done.Wait(TimeSpan.FromSeconds(3.0));
		return ids;
	}

	private void OnUi(Action action)
	{
		if (_ui == null || _ui.HasThreadAccess || !_ui.TryEnqueue(() => action()))
		{
			action();
		}
	}

	public static string[] Words(string list)
	{
		return list.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Select(Plain).Where(w => w.Length > 0).ToArray();
	}

	/// <summary>Whole words (or phrases) only, without accents: "mc" blocks "MC Fulano" but not "McCartney".</summary>
	public static bool Hits(string text, string[] blocked)
	{
		string plain = " " + Regex.Replace(Plain(text), "[^a-z0-9]+", " ") + " ";
		return blocked.Any(w => plain.Contains(" " + Regex.Replace(w, "[^a-z0-9]+", " ").Trim() + " ", StringComparison.Ordinal));
	}

	private static string Plain(string text)
	{
		StringBuilder sb = new StringBuilder(text.Length);
		foreach (char c in text.Normalize(NormalizationForm.FormD))
		{
			if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
			{
				sb.Append(char.ToLowerInvariant(c));
			}
		}
		return sb.ToString().Trim();
	}
}
