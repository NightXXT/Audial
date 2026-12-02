using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace YtMusic.Services.Beta;

/// <summary>What a friend is hearing now (only while they share it and are not invisible). <c>At</c> is Unix seconds,
/// <c>Duration</c> the song's length in seconds (0 when unknown).</summary>
public sealed record FriendNow(string Title, string Artist, string? Art, long At, long Duration = 0)
{
	/// <summary>Still playing, as far as we know: until the song's end plus a margin (8 minutes when the length is unknown),
	/// so a PC that was switched off mid-song doesn't show it forever.</summary>
	public bool IsLive(long now) => now < At + (Duration > 0 ? Duration + 120 : 480);
}

/// <summary>
/// A person in the friends list. <see cref="Profile"/> is only set when the server's signature checks out on this PC:
/// people without a valid card are left out of the panel.
/// </summary>
/// <remarks>Follow: the Creator, followed one way (he does not see what you hear).</remarks>
public sealed record FriendEntry(string Pid, ProfileCard Profile, FriendNow? Now, bool Follow = false, FriendLive? Live = null);

public sealed record ListenInvite(string Pid, ProfileCard Profile, long At);

public sealed record FriendsState(string MyPid, bool Share, bool Invisible, IReadOnlyList<FriendEntry> Friends, IReadOnlyList<FriendEntry> Incoming, IReadOnlyList<FriendEntry> Outgoing, IReadOnlyList<ListenInvite> Invites, FriendsPushInfo? Push = null);

/// <summary>Why the friends server said no ("profile" = create a profile first, "license", "offline"…).</summary>
public sealed class FriendsException : Exception
{
	public FriendsException(string status, string message)
		: base(message)
	{
		Status = status;
	}

	public string Status { get; }
}

/// <summary>
/// Friends, "ouvindo agora" and "ouvir junto" invites (site/api/friends.js). Calls carry the license; other people are
/// named only by their profile id. Every card that comes back is checked here before it is shown.
/// </summary>
public sealed class FriendsClient
{
	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

	private readonly BetaAccessService _beta;

	private readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

	/// <summary>The version of the friends protocol this app speaks: 2 = push (no polling). The server keeps older apps paused.</summary>
	private const int ProtocolVersion = 2;

	private readonly FriendsPush _push = new FriendsPush();

	/// <summary>What each friend is hearing, as it arrives through the push (pid → song).</summary>
	private readonly Dictionary<string, FriendNow?> _now = new Dictionary<string, FriendNow?>();

	private readonly object _nowGate = new object();

	public FriendsClient(BetaAccessService beta)
	{
		_beta = beta;
		_http.DefaultRequestHeaders.UserAgent.ParseAdd("Audial");
		_push.Pinged += delegate
		{
			Pinged?.Invoke(this, EventArgs.Empty);
		};
		_push.PresenceChanged += (_, e) =>
		{
			FriendsState? last;
			lock (_nowGate)
			{
				_now[e.Pid] = e.Now;
				last = Last;
				if (last != null)
				{
					last = last with { Friends = last.Friends.Select(f => f.Pid == e.Pid ? f with { Now = f.Live != null ? e.Now : null } : f).ToList() };
					Last = last;
				}
			}
			PresenceUpdated?.Invoke(this, EventArgs.Empty);
		};
	}

	/// <summary>The server has news for this person (a request, an accept, an invite…): ask for the state once.</summary>
	public event EventHandler? Pinged;

	/// <summary>A friend's song changed; <see cref="Last"/> already has it.</summary>
	public event EventHandler? PresenceUpdated;

	/// <summary>The last state fetched (null before the first one).</summary>
	public FriendsState? Last { get; private set; }

	public event EventHandler? Changed;

	public async Task<FriendsState> StateAsync(CancellationToken ct = default)
	{
		JsonElement root = await CallAsync("state", null, ct);
		long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		JsonElement me = root.GetProperty("me");
		List<FriendEntry> People(string name)
		{
			List<FriendEntry> list = new List<FriendEntry>();
			foreach (JsonElement e in root.GetProperty(name).EnumerateArray())
			{
				ProfileCard? card = ProfileCard.Read(Str(e, "card"), Str(e, "signature"), now);
				if (card == null || card.Pid != Str(e, "pid"))
				{
					continue;
				}
				FriendLive? live = null;
				if (e.TryGetProperty("live", out JsonElement l) && l.ValueKind == JsonValueKind.Object && Str(l, "topic") is string topic && Str(l, "key") is string key)
				{
					live = new FriendLive(topic, key);
				}
				FriendNow? playing = null;
				if (live != null)
				{
					lock (_nowGate)
					{
						_now.TryGetValue(card.Pid, out playing);
					}
				}
				list.Add(new FriendEntry(card.Pid, card, playing, e.TryGetProperty("follow", out JsonElement fw) && fw.ValueKind == JsonValueKind.True, live));
			}
			return list;
		}
		List<FriendEntry> friends = People("friends");
		List<ListenInvite> invites = new List<ListenInvite>();
		foreach (JsonElement e in root.GetProperty("invites").EnumerateArray())
		{
			// from a friend, or (to the Creator) from someone who follows him: then the signed card comes with the invite
			ProfileCard? from = friends.FirstOrDefault(f => f.Pid == Str(e, "pid"))?.Profile ?? ProfileCard.Read(Str(e, "card"), Str(e, "signature"), now);
			if (from != null && from.Pid == Str(e, "pid"))
			{
				invites.Add(new ListenInvite(from.Pid, from, e.GetProperty("at").GetInt64()));
			}
		}
		FriendsPushInfo? push = null;
		if (me.TryGetProperty("push", out JsonElement pu) && pu.ValueKind == JsonValueKind.Object && Str(pu, "inbox") is string inbox && Str(pu, "now") is string nowTopic && Str(pu, "key") is string myKey)
		{
			push = new FriendsPushInfo(inbox, nowTopic, myKey);
		}
		FriendsState state = new FriendsState(Str(me, "pid") ?? "", me.GetProperty("share").GetBoolean(), me.GetProperty("invisible").GetBoolean(), friends, People("incoming"), People("outgoing"), invites, push);
		lock (_nowGate)
		{
			Last = state;
		}
		_push.Update(push, friends.Where(f => f.Live != null).Select(f => (f.Pid, f.Live!)));
		Changed?.Invoke(this, EventArgs.Empty);
		return state;
	}

	/// <summary>Stops following the Creator (everyone follows him from the start; the server remembers this).</summary>
	public Task UnfollowAsync(string pid) => CallAsync("unfollow", new Dictionary<string, object?> { ["pid"] = pid }, default);

	/// <summary>"friends" (already, or they had asked too), "following" (the Creator again) or "requested".</summary>
	public async Task<string> RequestAsync(string pid)
	{
		JsonElement root = await CallAsync("request", new Dictionary<string, object?> { ["pid"] = pid.Trim() }, default);
		return Str(root, "result") ?? "requested";
	}

	public Task AcceptAsync(string pid) => CallAsync("accept", new Dictionary<string, object?> { ["pid"] = pid }, default);

	public Task DeclineAsync(string pid) => CallAsync("decline", new Dictionary<string, object?> { ["pid"] = pid }, default);

	public Task CancelAsync(string pid) => CallAsync("cancel", new Dictionary<string, object?> { ["pid"] = pid }, default);

	public Task RemoveAsync(string pid) => CallAsync("remove", new Dictionary<string, object?> { ["pid"] = pid }, default);

	public Task SettingsAsync(bool? share = null, bool? invisible = null)
	{
		Dictionary<string, object?> data = new Dictionary<string, object?>();
		if (share != null)
		{
			data["share"] = share.Value;
		}
		if (invisible != null)
		{
			data["invisible"] = invisible.Value;
		}
		return CallAsync("settings", data, default);
	}

	/// <summary>The song playing now (null when the music stops), straight to this person's encrypted push topic.
	/// Only call it while sharing is on and not invisible.</summary>
	public void PublishNow(string? title, string? artist, string? art, TimeSpan? duration)
	{
		_push.Publish(title == null ? null : new FriendNow(title, artist ?? "", art, 0, (long)(duration?.TotalSeconds ?? 0)));
	}

	public Task InviteAsync(string pid, string room) => CallAsync("invite", new Dictionary<string, object?> { ["pid"] = pid, ["room"] = room }, default);

	/// <summary>The room code when accepted (and still valid), otherwise null.</summary>
	public async Task<string?> RespondAsync(string pid, bool accept)
	{
		JsonElement root = await CallAsync("respond", new Dictionary<string, object?> { ["pid"] = pid, ["accept"] = accept }, default);
		return Str(root, "room");
	}

	private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	private async Task<JsonElement> CallAsync(string action, Dictionary<string, object?>? data, CancellationToken ct)
	{
		(string License, string Signature)? credentials = _beta.Credentials;
		if (credentials == null)
		{
			throw new FriendsException("license", "Os amigos são para quem tem um convite válido neste computador.");
		}
		Dictionary<string, object?> body = data ?? new Dictionary<string, object?>();
		body["action"] = action;
		body["v"] = ProtocolVersion;
		body["license"] = credentials.Value.License;
		body["signature"] = credentials.Value.Signature;
		HttpResponseMessage response;
		try
		{
			response = await _http.PostAsJsonAsync(_beta.Server + "/api/friends", body, ct);
		}
		catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
		{
			throw new FriendsException("offline", "Sem conexão com o servidor do Audial.");
		}
		using (response)
		{
			JsonElement root;
			try
			{
				root = (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).Clone();
			}
			catch (Exception ex) when (ex is JsonException || ex is NotSupportedException)
			{
				throw new FriendsException("error", $"O servidor do Audial respondeu de um jeito inesperado (erro {(int)response.StatusCode}).");
			}
			string status = Str(root, "status") ?? "error";
			if (response.IsSuccessStatusCode && status == "ok")
			{
				return root;
			}
			string message = Str(root, "message") ?? "";
			throw new FriendsException(status, string.IsNullOrEmpty(message) ? "Algo deu errado. Tente de novo." : message);
		}
	}
}
