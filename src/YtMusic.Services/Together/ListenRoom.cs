using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Services.Beta;
using YtMusic.Core.Localization;

namespace YtMusic.Services.Together;

public enum RoomRole
{
	None,
	Host,
	Guest
}

/// <summary>A guest as the host sees it: who it is and whether it may drive the music.</summary>
public sealed record RoomGuest(string Id, string Name, bool CanControl);

/// <summary>Someone at the door of a room that asks before letting in (see <see cref="ListenRoom.AskBeforeJoin"/>).</summary>
public sealed record RoomKnock(string Id, string Name, ProfileCard? Profile);

/// <summary>
/// A listening room: the host owns the music and each guest plays the same track on their own
/// computer. Only small sync messages travel between peers, never audio.
/// All state changes run on the UI dispatcher.
/// </summary>
public sealed class ListenRoom : IDisposable
{
	public const int MaxGuests = 7;

	private const string HostId = "host";

	private const int NameLimit = 24;

	private const int TextLimit = 256;

	private const int MessageLimit = 16384;

	private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(4.0);

	private static readonly TimeSpan PeerTimeout = TimeSpan.FromSeconds(20.0);

	private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(30.0);

	private static readonly TimeSpan DriftTolerance = TimeSpan.FromSeconds(2.0);

	private static readonly TimeSpan SeekCooldown = TimeSpan.FromSeconds(4.0);

	private static readonly Regex TrackId = new Regex("^[A-Za-z0-9_-]{6,32}$", RegexOptions.Compiled);

	public static readonly IReadOnlyList<string> Reactions = new string[4] { "🔥", "💖", "🎧", "⚡" };

	private sealed class Peer
	{
		public required string Id { get; init; }

		public required RoomLink Link { get; init; }

		public string Name { get; set; } = "Convidado";

		public bool Joined { get; set; }

		/// <summary>Said hello while <see cref="AskBeforeJoin"/> was on: connected, but waits for the host's yes.</summary>
		public bool Waiting { get; set; }

		/// <summary>The guest's beta profile, only when the server's signature and the guest's room proof both check out.</summary>
		public ProfileCard? Profile { get; set; }

		public string? Proof { get; set; }

		public DateTime LastSeen { get; set; } = DateTime.UtcNow;

		/// <summary>The host let this guest drive the music (play, pause, skip, seek, choose songs).</summary>
		public bool CanControl { get; set; }

		public long CommandWindowAt { get; set; }

		public int CommandsInWindow { get; set; }

		public long MessageWindowAt;

		public int MessagesInWindow;

		public long ReactWindowAt;

		public int ReactsInWindow;
	}

	private const int CommandsPerSecond = 5;

	/// <summary>Messages of any kind a second from one guest; past it the rest of that second is dropped unread.</summary>
	private const int MessagesPerSecond = 40;

	/// <summary>Reactions a second from one guest, since the host passes each one on to everyone in the room.</summary>
	private const int ReactsPerSecond = 2;

	private const int PlayLimit = 20;

	private static string NoControl => L.T("Só quem criou a sala, ou quem recebeu o controle, muda a música.");

	private Func<Task>? _savedToggle;

	private Func<TimeSpan, Task>? _savedSeek;

	private Func<IReadOnlyList<Track>, int, Task>? _savedPlay;

	private Func<Track, Task>? _savedEnqueue;

	private readonly PlaybackCoordinator _playback;

	private readonly IUiDispatcher _ui;

	private readonly Dictionary<string, Peer> _peers = new Dictionary<string, Peer>(StringComparer.Ordinal);

	private readonly Dictionary<string, List<string>> _earlyCandidates = new Dictionary<string, List<string>>(StringComparer.Ordinal);

	private readonly Stopwatch _clock = Stopwatch.StartNew();

	private readonly string _selfId = Guid.NewGuid().ToString("N");

	private RoomSignal? _signal;

	private Timer? _timer;

	private TaskCompletionSource<bool>? _joining;

	private string _name = "";

	private bool _answered;

	/// <summary>
	/// The guest's first try (guest calls, host answers) did not connect, so the host now calls the guest. Which side
	/// starts decides which NAT has to let the first packets in, so the other direction often works when one fails.
	/// </summary>
	private bool _reversed;

	private bool _answeredReverse;

	/// <summary>Guests the host already called back, so a guest can't make the host call again and again.</summary>
	private readonly HashSet<string> _calledBack = new HashSet<string>();

	/// <summary>How long the guest's own call gets before the room asks the host to call instead.</summary>
	private static readonly TimeSpan ReverseAfter = TimeSpan.FromSeconds(10.0);

	/// <summary>Test only (--room-test): the guest's first call carries no network addresses, so it always fails.</summary>
	public bool SimulateBlockedFirstTry { get; set; }

	private Func<Task>? _savedNext;

	private Func<Task>? _savedPrevious;

	private TimeSpan _lastPosition;

	private long _lastPositionAt;

	private Track? _hostTrack;

	private TimeSpan _hostPosition;

	private bool _hostPlaying;

	private long _hostStateAt;

	private TimeSpan _roundTrip;

	private long _lastSeekAt = long.MinValue / 2;

	private bool _disposed;

	private Track? _resolved;

	private string? _resolvingId;

	private Task<Track>? _resolving;

	private string? _startingId;

	private static readonly Regex PeerId = new Regex("^[0-9a-f]{32}$", RegexOptions.Compiled);

	private const int EarlySenderLimit = 16;

	private const int EarlyCandidateLimit = 32;

	private const double MaxSeconds = 86400.0;

	/// <summary>
	/// Looks a track up on YouTube Music by its id. A guest only takes the id from the host and reads the title, artist and
	/// cover from here, so whoever runs the room can't put words or images of their own on the guest's Discord or live overlay.
	/// </summary>
	public Func<string, CancellationToken, Task<Track?>>? TrackResolver { get; set; }

	public RoomRole Role { get; private set; }

	public string? Code { get; private set; }

	public IReadOnlyList<string> Members { get; private set; } = Array.Empty<string>();

	/// <summary>
	/// Parallel to <see cref="Members"/>: each member's beta profile (name, avatar, badges), or null. Only filled when the
	/// card has the Audial server's signature AND the member proved, with their own PC's key, that the card is theirs in
	/// this room. Whatever the host relays, a guest checks each card again here.
	/// </summary>
	public IReadOnlyList<ProfileCard?> MemberProfiles { get; private set; } = Array.Empty<ProfileCard?>();

	/// <summary>This PC's profile, to show in rooms (null = only the typed name).</summary>
	public ProfileService? Profiles { get; set; }

	/// <summary>Parallel to <see cref="Members"/>: who has control of the music (the host always does).</summary>
	public IReadOnlyList<bool> MemberControl { get; private set; } = Array.Empty<bool>();

	/// <summary>For the host: the guests in the room, to give or take control.</summary>
	public IReadOnlyList<RoomGuest> Guests => (Role != RoomRole.Host) ? Array.Empty<RoomGuest>() : _peers.Values.Where((Peer p) => p.Joined).Select((Peer p) => new RoomGuest(p.Id, p.Name, p.CanControl)).ToArray();

	/// <summary>For a guest: the host gave this PC control of the music.</summary>
	public bool HasControl { get; private set; }

	public string? Notice { get; private set; }

	/// <summary>Guest: the host is playing a file from their own PC, which is not sent to the room (the guest waits).</summary>
	public bool HostOnLocalFile { get; private set; }

	/// <summary>Host: what plays now is a file on this PC, so the guests don't hear it.</summary>
	public bool PlayingLocalFile => Role == RoomRole.Host && _playback.CurrentTrack?.IsLocal == true;

	/// <summary>What plays after the current song in the room (the host's queue), with who added each guest's song.</summary>
	public IReadOnlyList<RoomQueueItem> Upcoming { get; private set; } = Array.Empty<RoomQueueItem>();

	private const int MaxUpcoming = 20;

	/// <summary>Host: who put each song in the queue (track id → name), for the "adicionada por" of the guests.</summary>
	private readonly Dictionary<string, string> _addedBy = new Dictionary<string, string>();

	/// <summary>
	/// Host: whoever arrives asks first and waits for <see cref="Admit"/>. On while the room's code is out in the open
	/// (the "Juntar-se" button on Discord), so a code someone saw there is not a way in by itself.
	/// </summary>
	public bool AskBeforeJoin { get; set; }

	/// <summary>Host: profiles invited through Amigos, who already said yes there and do not ask again.</summary>
	private readonly HashSet<string> _expected = new HashSet<string>(StringComparer.Ordinal);

	/// <summary>Host: lets this profile (a friend just invited) straight in, even with <see cref="AskBeforeJoin"/>.</summary>
	public void Expect(string pid)
	{
		_expected.Add(pid);
	}

	/// <summary>Host: who is waiting at the door (see <see cref="AskBeforeJoin"/>).</summary>
	public IReadOnlyList<RoomKnock> Knocking => (Role != RoomRole.Host) ? Array.Empty<RoomKnock>() : _peers.Values.Where((Peer p) => p.Waiting).Select((Peer p) => new RoomKnock(p.Id, p.Name, p.Profile)).ToArray();

	/// <summary>Host: lets a waiting guest in, or sends them away.</summary>
	public void Admit(string guestId, bool accept)
	{
		if (Role != RoomRole.Host || !_peers.TryGetValue(guestId, out Peer? peer) || !peer.Waiting)
		{
			return;
		}
		peer.Waiting = false;
		if (!accept)
		{
			peer.Link.Send(JsonSerializer.Serialize(new { t = "denied" }));
			RemovePeer(guestId);
			RaiseChanged();
			return;
		}
		Notice = peer.Name + L.T(" entrou na sala.");
		Welcome(peer);
	}

	private void Welcome(Peer peer)
	{
		peer.Joined = true;
		PublishMembers();
		SendState(peer);
		SendQueue(peer);
		RaiseChanged();
	}

	public event EventHandler? Changed;

	public event Action<string, string>? ReactionReceived;

	/// <summary>Gives the TURN servers (relay) for networks where the direct connection is blocked. Optional.</summary>
	public Func<CancellationToken, Task<IReadOnlyList<RoomIceServer>>>? RelayProvider { get; init; }

	/// <summary>Writes a line to the diagnostics log. Optional.</summary>
	public Action<string>? Log { get; init; }

	private IReadOnlyList<RoomIceServer> _relays = Array.Empty<RoomIceServer>();

	private static readonly TimeSpan RelayWait = TimeSpan.FromSeconds(6.0);

	/// <summary>Fetches the relay servers (cached by the provider); a failure only means the room stays direct-only.</summary>
	private async Task LoadRelaysAsync()
	{
		Func<CancellationToken, Task<IReadOnlyList<RoomIceServer>>>? provider = RelayProvider;
		if (provider == null)
		{
			return;
		}
		try
		{
			using CancellationTokenSource timeout = new CancellationTokenSource(RelayWait);
			IReadOnlyList<RoomIceServer> relays = await provider(timeout.Token);
			if (relays.Count > 0)
			{
				_relays = relays;
			}
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			Log?.Invoke("Room relay: " + ex.GetType().Name);
		}
	}

	public ListenRoom(PlaybackCoordinator playback, IUiDispatcher ui)
	{
		_playback = playback;
		_ui = ui;
		_playback.CurrentTrackChanged += OnCurrentTrackChanged;
		_playback.Queue.Changed += OnQueueChanged;
		_playback.Player.StateChanged += OnPlayerStateChanged;
		_playback.Player.PositionChanged += OnPositionChanged;
	}

	public void Create(string name)
	{
		Reset();
		_name = CleanName(name);
		Code = RoomSignal.NewCode();
		Role = RoomRole.Host;
		Members = new string[1] { Profiles?.Current?.Name ?? _name };
		MemberControl = new bool[1] { true };
		MemberProfiles = new ProfileCard?[1] { Profiles?.Current };
		Notice = null;
		// guests take a while to type the code, so the relay is ready long before the first one knocks
		_ = LoadRelaysAsync();
		OpenSignal();
		StartTimer();
		RaiseChanged();
	}

	/// <summary>Connects to a room. On failure, returns false and leaves the reason in <see cref="Notice"/>.</summary>
	public async Task<bool> JoinAsync(string code, string name)
	{
		Reset();
		_name = CleanName(name);
		Code = code;
		Role = RoomRole.Guest;
		Members = new string[1] { Profiles?.Current?.Name ?? _name };
		MemberControl = new bool[1] { false };
		MemberProfiles = new ProfileCard?[1] { Profiles?.Current };
		Notice = null;
		TaskCompletionSource<bool> joining = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		_joining = joining;
		_savedNext = _playback.RemoteNext;
		_savedPrevious = _playback.RemotePrevious;
		_savedToggle = _playback.RemoteToggle;
		_savedSeek = _playback.RemoteSeek;
		_savedPlay = _playback.RemotePlay;
		_savedEnqueue = _playback.RemoteEnqueue;
		// A guest's controls go to the host, who plays them for everyone (only with control; otherwise a note).
		// The player moving on by itself at the end of a song is not a command: the host moves on too.
		_playback.RemoteNext = () => (_playback.Player.State == PlayerState.Ended) ? Task.CompletedTask : CommandAsync("next");
		_playback.RemotePrevious = () => CommandAsync("prev");
		_playback.RemoteToggle = () => CommandAsync("toggle");
		_playback.RemoteSeek = (TimeSpan pos) => CommandAsync("seek", pos.TotalSeconds);
		_playback.RemotePlay = RequestPlayAsync;
		_playback.RemoteEnqueue = RequestEnqueueAsync;
		OpenSignal();
		RaiseChanged();
		await LoadRelaysAsync();
		if (_joining != joining)
		{
			return false;
		}
		try
		{
			Peer peer = AddPeer(HostId);
			await peer.Link.OfferAsync();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			Fail(L.T("Não foi possível iniciar a conexão."));
			return false;
		}
		bool opened = await Task.WhenAny(joining.Task, Task.Delay(ReverseAfter)) == joining.Task && joining.Task.Result;
		if (!opened && !joining.Task.IsCompleted && _joining == joining)
		{
			if (_answered)
			{
				// the host got the call but the connection didn't open: let the host call this side instead
				Reverse();
			}
			opened = await Task.WhenAny(joining.Task, Task.Delay(JoinTimeout - ReverseAfter)) == joining.Task && joining.Task.Result;
		}
		if (_joining != joining && !opened)
		{
			return false;
		}
		if (!opened)
		{
			if (Role == RoomRole.Guest)
			{
				Fail(_answered ? L.T("A sala respondeu, mas a rede de um de vocês bloqueou a conexão direta. Desligue a VPN, evite rede de empresa, escola ou faculdade, ou tente com um dos dois em outra internet: basta um lado estar numa rede que deixe passar.") : L.T("Sala não encontrada. Confira o código e se quem criou ainda está nela."));
			}
			return false;
		}
		StartTimer();
		return true;
	}

	private void Reverse()
	{
		_reversed = true;
		Log?.Invoke("Room link: trying the other direction");
		if (_peers.Remove(HostId, out Peer old))
		{
			old.Link.Dispose();
		}
		AddPeer(HostId);
		_ = SendSignalAsync(HostId, "callme", "");
	}

	public void Leave()
	{
		if (Role != RoomRole.None)
		{
			Broadcast(new
			{
				t = "bye"
			});
			Reset();
			Notice = null;
			RaiseChanged();
		}
	}

	public void React(string emoji)
	{
		if (Role != RoomRole.None && Reactions.Contains(emoji))
		{
			Broadcast(new
			{
				t = "react",
				name = _name,
				emoji = emoji
			});
			this.ReactionReceived?.Invoke(L.T("Você"), emoji);
		}
	}

	/// <summary>For the host: lets a guest drive the music, or takes that back.</summary>
	public void SetControl(string guestId, bool allowed)
	{
		if (Role != RoomRole.Host || !_peers.TryGetValue(guestId, out Peer peer) || !peer.Joined || peer.CanControl == allowed)
		{
			return;
		}
		peer.CanControl = allowed;
		peer.Link.Send(JsonSerializer.Serialize(new
		{
			t = "control",
			allowed = allowed
		}));
		Notice = allowed ? (peer.Name + L.T(" agora controla a música.")) : (peer.Name + L.T(" não controla mais a música."));
		PublishMembers();
	}

	private Task CommandAsync(string op, double pos = 0.0)
	{
		if (!GuestMayControl())
		{
			return Task.CompletedTask;
		}
		Broadcast(new
		{
			t = "cmd",
			op = op,
			pos = pos
		});
		return Task.CompletedTask;
	}

	private Task RequestPlayAsync(IReadOnlyList<Track> tracks, int index)
	{
		if (!GuestMayControl() || tracks.Count == 0)
		{
			return Task.CompletedTask;
		}
		// at most PlayLimit songs, from the chosen one on
		int start = Math.Clamp(index, 0, tracks.Count - 1);
		string[] ids = tracks.Skip(start).Where((Track x) => !x.IsDemo && TrackId.IsMatch(x.Id)).Take(PlayLimit).Select((Track x) => x.Id).ToArray();
		if (ids.Length > 0)
		{
			Broadcast(new
			{
				t = "play",
				ids = ids
			});
		}
		return Task.CompletedTask;
	}

	private Task RequestEnqueueAsync(Track track)
	{
		if (GuestMayControl() && !track.IsDemo && TrackId.IsMatch(track.Id))
		{
			Broadcast(new
			{
				t = "enqueue",
				id = track.Id
			});
		}
		return Task.CompletedTask;
	}

	private bool GuestMayControl()
	{
		if (Role != RoomRole.Guest)
		{
			return false;
		}
		if (!HasControl)
		{
			Notice = NoControl;
			RaiseChanged();
			return false;
		}
		return true;
	}

	private void OpenSignal()
	{
		_signal = new RoomSignal(Code!);
		_signal.Received += delegate(RoomSignalMessage message)
		{
			_ui.Post(delegate
			{
				OnSignal(message);
			});
		};
		_signal.Start();
	}

	private void StartTimer()
	{
		_timer = new Timer(delegate
		{
			_ui.Post(Tick);
		}, null, HeartbeatInterval, HeartbeatInterval);
	}

	private Peer AddPeer(string id)
	{
		Peer peer = null;
		RoomLink link = new RoomLink((string kind, string data) => SendSignalAsync(id, kind, data), _relays, Log)
		{
			Blind = SimulateBlockedFirstTry && Role == RoomRole.Guest && !_reversed
		};
		peer = new Peer
		{
			Id = id,
			Link = link
		};
		link.Opened += delegate
		{
			_ui.Post(delegate
			{
				OnPeerOpened(peer);
			});
		};
		link.Closed += delegate
		{
			_ui.Post(delegate
			{
				OnPeerClosed(peer);
			});
		};
		link.Received += delegate(string text)
		{
			_ui.Post(delegate
			{
				OnPeerMessage(peer, text);
			});
		};
		_peers[id] = peer;
		return peer;
	}

	private async Task SendSignalAsync(string to, string kind, string data)
	{
		RoomSignal? signal = _signal;
		if (signal == null)
		{
			return;
		}
		try
		{
			await signal.SendAsync(new RoomSignalMessage((Role == RoomRole.Host) ? HostId : _selfId, to, kind, data));
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
	}

	private void OnSignal(RoomSignalMessage message)
	{
		string me = (Role == RoomRole.Host) ? HostId : _selfId;
		if (Role == RoomRole.None || message.To != me || message.Data == null || message.Data.Length > MessageLimit)
		{
			return;
		}
		// A guest only listens to the host; the host only to guests with a well-formed id.
		if ((Role == RoomRole.Guest) ? (message.From != HostId) : !PeerId.IsMatch(message.From ?? ""))
		{
			return;
		}
		switch (message.Kind)
		{
		case "offer":
			if (Role == RoomRole.Host)
			{
				_ = AcceptGuestAsync(message.From, message.Data);
			}
			else if (_reversed && !_answeredReverse && _peers.TryGetValue(HostId, out Peer called))
			{
				_answeredReverse = true;
				_ = AnswerHostAsync(called, message.Data);
			}
			break;
		case "answer":
			// after the switch, the answer to the first call is stale
			if (Role == RoomRole.Guest && !_reversed && _peers.TryGetValue(HostId, out Peer host))
			{
				_answered = true;
				host.Link.AcceptAnswer(message.Data);
			}
			// the guest's answer when the host called back
			else if (Role == RoomRole.Host && _calledBack.Contains(message.From) && _peers.TryGetValue(message.From, out Peer calledGuest))
			{
				calledGuest.Link.AcceptAnswer(message.Data);
			}
			break;
		case "callme":
			if (Role == RoomRole.Host)
			{
				_ = CallGuestAsync(message.From);
			}
			break;
		case "ice":
			if (_peers.TryGetValue(message.From, out Peer peer))
			{
				peer.Link.AddCandidate(message.Data);
			}
			else if (Role == RoomRole.Host)
			{
				if (!_earlyCandidates.TryGetValue(message.From, out List<string> list))
				{
					if (_earlyCandidates.Count >= EarlySenderLimit)
					{
						break;
					}
					list = (_earlyCandidates[message.From] = new List<string>());
				}
				if (list.Count < EarlyCandidateLimit)
				{
					list.Add(message.Data);
				}
			}
			break;
		case "full":
			if (Role == RoomRole.Guest)
			{
				Fail(L.T("A sala está cheia."));
			}
			break;
		}
	}

	private async Task AcceptGuestAsync(string id, string sdp)
	{
		if (_peers.ContainsKey(id))
		{
			return;
		}
		if (_peers.Count >= MaxGuests)
		{
			await SendSignalAsync(id, "full", "");
			return;
		}
		try
		{
			Peer peer = AddPeer(id);
			await peer.Link.AnswerAsync(sdp);
			if (_earlyCandidates.Remove(id, out List<string> list))
			{
				foreach (string item in list)
				{
					peer.Link.AddCandidate(item);
				}
			}
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			RemovePeer(id);
		}
	}

	/// <summary>The guest asked to be called: only a guest whose own call is still pending, once.</summary>
	private async Task CallGuestAsync(string id)
	{
		if (!_peers.TryGetValue(id, out Peer pending) || pending.Joined || pending.Waiting || !_calledBack.Add(id))
		{
			return;
		}
		Log?.Invoke("Room link: calling the guest back");
		RemovePeer(id);
		_earlyCandidates.Remove(id);
		try
		{
			Peer peer = AddPeer(id);
			await peer.Link.OfferAsync();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			RemovePeer(id);
		}
	}

	private async Task AnswerHostAsync(Peer host, string sdp)
	{
		try
		{
			await host.Link.AnswerAsync(sdp);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			Fail(L.T("Não foi possível iniciar a conexão."));
		}
	}

	private void OnPeerOpened(Peer peer)
	{
		peer.LastSeen = DateTime.UtcNow;
		if (Role == RoomRole.Guest && _peers.ContainsKey(peer.Id))
		{
			peer.Link.Send(JsonSerializer.Serialize(new
			{
				t = "hello",
				name = _name,
				profile = HelloProfile()
			}));
			_signal?.Dispose();
			_signal = null;
			_joining?.TrySetResult(true);
			RaiseChanged();
		}
	}

	private void OnPeerClosed(Peer peer)
	{
		if (!_peers.TryGetValue(peer.Id, out Peer current) || current != peer)
		{
			return;
		}
		if (Role == RoomRole.Guest)
		{
			Fail(L.T("A conexão com a sala caiu."));
		}
		else
		{
			RemovePeer(peer.Id);
		}
	}

	private void RemovePeer(string id)
	{
		if (_peers.Remove(id, out Peer peer))
		{
			peer.Link.Dispose();
			if (peer.Joined)
			{
				PublishMembers();
			}
			else if (peer.Waiting)
			{
				// gave up at the door
				RaiseChanged();
			}
		}
	}

	private void OnPeerMessage(Peer peer, string text)
	{
		if (Role == RoomRole.None || text.Length > MessageLimit || !_peers.ContainsKey(peer.Id))
		{
			return;
		}
		peer.LastSeen = DateTime.UtcNow;
		if (!Within(ref peer.MessageWindowAt, ref peer.MessagesInWindow, MessagesPerSecond))
		{
			return;
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(text);
			JsonElement root = jsonDocument.RootElement;
			string kind = root.GetProperty("t").GetString() ?? "";
			if (Role == RoomRole.Host)
			{
				OnGuestMessage(peer, kind, root, text);
			}
			else
			{
				OnHostMessage(kind, root);
			}
		}
		catch (Exception ex) when (ex is JsonException || ex is KeyNotFoundException || ex is InvalidOperationException || ex is FormatException || ex is OverflowException || ex is ArgumentException)
		{
		}
	}

	/// <summary>Seconds from a peer, kept to a real number within a day (a huge one would overflow TimeSpan).</summary>
	private static TimeSpan Seconds(JsonElement value)
	{
		double seconds = value.GetDouble();
		return TimeSpan.FromSeconds(double.IsFinite(seconds) ? Math.Clamp(seconds, 0.0, MaxSeconds) : 0.0);
	}

	private void OnGuestMessage(Peer peer, string kind, JsonElement root, string text)
	{
		// at the door: only staying alive and leaving
		if (peer.Waiting && kind != "ping" && kind != "bye")
		{
			return;
		}
		switch (kind)
		{
		case "hello":
			if (peer.Joined)
			{
				break;
			}
			peer.Name = CleanName(root.GetProperty("name").GetString());
			if (root.TryGetProperty("profile", out JsonElement profile))
			{
				peer.Profile = ReadCard(profile, peer.Id);
				if (peer.Profile != null && _peers.Values.Any((Peer o) => o != peer && o.Profile?.Pid == peer.Profile.Pid))
				{
					peer.Profile = null;
				}
				if (peer.Profile != null)
				{
					peer.Name = peer.Profile.Name;
					peer.Proof = profile.GetProperty("p").GetString();
				}
			}
			if (AskBeforeJoin && !(peer.Profile != null && _expected.Contains(peer.Profile.Pid)))
			{
				peer.Waiting = true;
				peer.Link.Send(JsonSerializer.Serialize(new { t = "wait" }));
				RaiseChanged();
				break;
			}
			Welcome(peer);
			break;
		case "ping":
			peer.Link.Send(JsonSerializer.Serialize(new
			{
				t = "pong",
				at = root.GetProperty("at").GetInt64()
			}));
			break;
		case "bye":
			RemovePeer(peer.Id);
			break;
		case "cmd":
		case "play":
		case "enqueue":
			if (peer.CanControl && Allow(peer))
			{
				_ = RunGuestCommandAsync(peer, kind, root.Clone());
			}
			break;
		case "react":
		{
			string emoji = root.GetProperty("emoji").GetString() ?? "";
			if (Reactions.Contains(emoji) && Within(ref peer.ReactWindowAt, ref peer.ReactsInWindow, ReactsPerSecond))
			{
				this.ReactionReceived?.Invoke(peer.Name, emoji);
				foreach (Peer item in _peers.Values)
				{
					if (item != peer)
					{
						item.Link.Send(JsonSerializer.Serialize(new
						{
							t = "react",
							name = peer.Name,
							emoji = emoji
						}));
					}
				}
			}
			break;
		}
		}
	}

	/// <summary>A few commands a second per guest at most, so a guest can't flood the host's player.</summary>
	private bool Allow(Peer peer)
	{
		long now = _clock.ElapsedMilliseconds;
		if (now - peer.CommandWindowAt >= 1000)
		{
			peer.CommandWindowAt = now;
			peer.CommandsInWindow = 0;
		}
		return ++peer.CommandsInWindow <= CommandsPerSecond;
	}

	/// <summary>Counts one more in a one-second window and says whether it is still within the limit.</summary>
	private bool Within(ref long windowAt, ref int count, int limit)
	{
		long now = _clock.ElapsedMilliseconds;
		if (now - windowAt >= 1000)
		{
			windowAt = now;
			count = 0;
		}
		return ++count <= limit;
	}

	/// <summary>
	/// The host plays a controlling guest's command for the whole room. Songs come only as ids, and their names and
	/// covers are looked up on YouTube Music here, so a guest can't put words or images on the host's Discord or overlay.
	/// </summary>
	private async Task RunGuestCommandAsync(Peer peer, string kind, JsonElement root)
	{
		try
		{
			string? did = null;
			if (kind == "cmd")
			{
				switch (root.GetProperty("op").GetString())
				{
				case "toggle":
					await _playback.TogglePlayPauseAsync();
					did = (_playback.Player.State == PlayerState.Paused) ? L.T("pausou a música") : L.T("deu play na música");
					break;
				case "next":
					await _playback.NextAsync();
					did = L.T("pulou para a próxima");
					break;
				case "prev":
					await _playback.PreviousAsync();
					did = L.T("voltou a música");
					break;
				case "seek":
				{
					TimeSpan pos = Seconds(root.GetProperty("pos"));
					await _playback.SeekAsync(pos);
					did = L.T("mudou o tempo da música");
					break;
				}
				}
			}
			else if (kind == "play")
			{
				string[] ids = root.GetProperty("ids").EnumerateArray().Take(PlayLimit).Select((JsonElement e) => e.GetString() ?? "").Where((string id) => TrackId.IsMatch(id)).ToArray();
				if (ids.Length > 0)
				{
					Track[] tracks = await Task.WhenAll(ids.Select((string id) => LookUpAsync(new Track(id, "", "", null, null, null))));
					if (Role == RoomRole.Host && _peers.ContainsKey(peer.Id) && peer.CanControl)
					{
						await _playback.PlayFromRoomAsync(tracks, 0);
						did = L.T("trocou a música");
					}
				}
			}
			else if (kind == "enqueue")
			{
				string id = root.GetProperty("id").GetString() ?? "";
				if (TrackId.IsMatch(id))
				{
					Track track = await LookUpAsync(new Track(id, "", "", null, null, null));
					if (Role == RoomRole.Host && _peers.ContainsKey(peer.Id) && peer.CanControl)
					{
						_addedBy[track.Id] = peer.Name;
						_playback.Enqueue(track);
						did = L.T("pôs \u201c") + track.Title + L.T("\u201d na fila");
					}
				}
			}
			if (did != null)
			{
				Notice = peer.Name + " " + did + ".";
				RaiseChanged();
			}
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
	}

	private void OnHostMessage(string kind, JsonElement root)
	{
		switch (kind)
		{
		case "state":
			_hostTrack = ReadTrack(root.GetProperty("track"));
			bool onLocal = root.TryGetProperty("local", out JsonElement localFlag) && localFlag.ValueKind == JsonValueKind.True;
			if (onLocal != HostOnLocalFile)
			{
				HostOnLocalFile = onLocal;
				RaiseChanged();
			}
			_hostPosition = Seconds(root.GetProperty("pos"));
			_hostPlaying = root.GetProperty("playing").GetBoolean();
			_hostStateAt = _clock.ElapsedMilliseconds;
			_ = FollowHostAsync();
			break;
		case "queue":
			if (Role == RoomRole.Guest && root.TryGetProperty("items", out JsonElement queueItems) && queueItems.ValueKind == JsonValueKind.Array)
			{
				List<RoomQueueItem> read = new List<RoomQueueItem>();
				foreach (JsonElement item in queueItems.EnumerateArray().Take(MaxUpcoming))
				{
					Track? t = ReadTrack(item);
					if ((object?)t == null)
					{
						continue;
					}
					string? by = item.TryGetProperty("by", out JsonElement b) && b.ValueKind == JsonValueKind.String ? CleanName(b.GetString()) : null;
					read.Add(new RoomQueueItem(t, by));
				}
				Upcoming = read;
				RaiseChanged();
			}
			break;
		case "members":
			Members = root.GetProperty("list").EnumerateArray().Take(MaxGuests + 1).Select((JsonElement e) => CleanName(e.GetString())).ToArray();
			MemberControl = (root.TryGetProperty("ctl", out JsonElement ctl) && ctl.ValueKind == JsonValueKind.Array) ? ctl.EnumerateArray().Take(Members.Count).Select((JsonElement e) => e.ValueKind == JsonValueKind.True).ToArray() : Members.Select((string _, int i) => i == 0).ToArray();
			MemberProfiles = ReadMemberCards(root);
			RaiseChanged();
			break;
		case "wait":
			Notice = L.T("Pedido enviado. Esperando quem criou a sala aceitar.");
			RaiseChanged();
			break;
		case "denied":
			Fail(L.T("Quem criou a sala recusou o pedido."));
			break;
		case "control":
			HasControl = root.GetProperty("allowed").GetBoolean();
			Notice = HasControl ? L.T("Você recebeu o controle da sala: pode tocar, pausar, pular e escolher músicas.") : L.T("Quem criou a sala tirou seu controle da música.");
			RaiseChanged();
			break;
		case "pong":
			_roundTrip = TimeSpan.FromMilliseconds(Math.Max(0L, _clock.ElapsedMilliseconds - root.GetProperty("at").GetInt64()));
			break;
		case "react":
		{
			string emoji = root.GetProperty("emoji").GetString() ?? "";
			if (Reactions.Contains(emoji))
			{
				this.ReactionReceived?.Invoke(CleanName(root.GetProperty("name").GetString()), emoji);
			}
			break;
		}
		case "bye":
			Fail(L.T("Quem criou a sala encerrou a sessão."));
			break;
		}
	}

	private async Task FollowHostAsync()
	{
		if (Role != RoomRole.Guest)
		{
			return;
		}
		try
		{
			Track? track = _hostTrack;
			IPlayer player = _playback.Player;
			if ((object?)track == null)
			{
				if (player.State == PlayerState.Playing)
				{
					await player.PauseAsync();
				}
				return;
			}
			if (_playback.CurrentTrack?.Id != track.Id)
			{
				if (_startingId == track.Id)
				{
					return;
				}
				_startingId = track.Id;
				try
				{
					Track resolved = await ResolveAsync(track);
					if (Role == RoomRole.Guest && _hostTrack?.Id == track.Id && _playback.CurrentTrack?.Id != track.Id)
					{
						await _playback.PlayFromRoomAsync(new Track[1] { resolved }, 0);
					}
				}
				finally
				{
					if (_startingId == track.Id)
					{
						_startingId = null;
					}
				}
				return;
			}
			PlayerState state = player.State;
			if (state != PlayerState.Playing && state != PlayerState.Paused)
			{
				return;
			}
			if (_hostPlaying && state == PlayerState.Paused)
			{
				await player.ResumeAsync();
			}
			else if (!_hostPlaying && state == PlayerState.Playing)
			{
				await player.PauseAsync();
			}
			TimeSpan expected = ExpectedPosition();
			long now = _clock.ElapsedMilliseconds;
			if ((expected - player.Position).Duration() > DriftTolerance && now - _lastSeekAt > (long)SeekCooldown.TotalMilliseconds)
			{
				_lastSeekAt = now;
				await player.SeekAsync(expected);
			}
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
	}

	private TimeSpan ExpectedPosition()
	{
		if (!_hostPlaying)
		{
			return _hostPosition;
		}
		return _hostPosition + TimeSpan.FromMilliseconds(_clock.ElapsedMilliseconds - _hostStateAt) + _roundTrip / 2.0;
	}

	private void OnCurrentTrackChanged(object? sender, EventArgs e)
	{
		_ui.Post(BroadcastState);
		_ui.Post(BroadcastQueue);
	}

	private void OnQueueChanged(object? sender, EventArgs e)
	{
		_ui.Post(BroadcastQueue);
	}

	/// <summary>Host: the songs after the current one go to every guest (and to the host's own room screen).</summary>
	private void BroadcastQueue()
	{
		if (Role != RoomRole.Host)
		{
			return;
		}
		IReadOnlyList<Track> items = _playback.Queue.Items;
		List<RoomQueueItem> upcoming = new List<RoomQueueItem>();
		for (int i = Math.Max(0, _playback.Queue.CurrentIndex + 1); i < items.Count && upcoming.Count < MaxUpcoming; i++)
		{
			Track t = items[i];
			// files on the host's PC never go to the room: the other PCs don't have them
			if (!t.IsDemo && !t.IsLocal)
			{
				upcoming.Add(new RoomQueueItem(t, _addedBy.TryGetValue(t.Id, out string? by) ? by : null));
			}
		}
		bool same = upcoming.Count == Upcoming.Count && upcoming.Zip(Upcoming).All(p => p.First.Track.Id == p.Second.Track.Id && p.First.AddedBy == p.Second.AddedBy);
		if (same)
		{
			return;
		}
		Upcoming = upcoming;
		RaiseChanged();
		foreach (Peer peer in _peers.Values)
		{
			if (peer.Joined)
			{
				SendQueue(peer);
			}
		}
	}

	private void SendQueue(Peer peer)
	{
		peer.Link.Send(JsonSerializer.Serialize(new
		{
			t = "queue",
			items = Upcoming.Select(u => new
			{
				id = u.Track.Id,
				title = u.Track.Title,
				artist = u.Track.Artist,
				album = u.Track.Album,
				duration = u.Track.Duration?.TotalSeconds,
				artwork = u.Track.ArtworkUrl,
				by = u.AddedBy
			}).ToArray()
		}));
	}

	private void OnPlayerStateChanged(object? sender, PlayerState e)
	{
		_ui.Post(delegate
		{
			if (Role == RoomRole.Host)
			{
				BroadcastState();
			}
			else if (Role == RoomRole.Guest && _peers.Count > 0)
			{
				_ = FollowHostAsync();
			}
		});
	}

	private void OnPositionChanged(object? sender, EventArgs e)
	{
		if (Role != RoomRole.Host)
		{
			return;
		}
		TimeSpan position = _playback.Player.Position;
		long elapsed = _clock.ElapsedMilliseconds;
		bool jumped = (position - _lastPosition).Duration() > TimeSpan.FromMilliseconds(elapsed - _lastPositionAt) + DriftTolerance;
		_lastPosition = position;
		_lastPositionAt = elapsed;
		if (jumped)
		{
			_ui.Post(BroadcastState);
		}
	}

	private void Tick()
	{
		if (Role == RoomRole.None)
		{
			return;
		}
		DateTime utcNow = DateTime.UtcNow;
		foreach (Peer item in _peers.Values.Where((Peer p) => utcNow - p.LastSeen > PeerTimeout).ToArray())
		{
			if (Role == RoomRole.Guest)
			{
				Fail(L.T("A conexão com a sala caiu."));
				return;
			}
			RemovePeer(item.Id);
		}
		if (Role == RoomRole.Host)
		{
			BroadcastState();
			return;
		}
		Broadcast(new
		{
			t = "ping",
			at = _clock.ElapsedMilliseconds
		});
	}

	private void BroadcastState()
	{
		if (Role != RoomRole.Host)
		{
			return;
		}
		foreach (Peer value in _peers.Values)
		{
			if (value.Joined)
			{
				SendState(value);
			}
		}
	}

	private void SendState(Peer peer)
	{
		Track? track = _playback.CurrentTrack;
		// a file on this PC: nothing about it is sent (no id, title, tags or cover), only that the host is on one
		bool local = (object?)track != null && track.IsLocal;
		if ((object?)track != null && (track.IsDemo || local))
		{
			track = null;
		}
		PlayerState state = _playback.Player.State;
		peer.Link.Send(JsonSerializer.Serialize(new
		{
			t = "state",
			local,
			track = (((object?)track == null) ? null : new
			{
				id = track.Id,
				title = track.Title,
				artist = track.Artist,
				album = track.Album,
				duration = track.Duration?.TotalSeconds,
				artwork = track.ArtworkUrl
			}),
			pos = _playback.Player.Position.TotalSeconds,
			playing = (state == PlayerState.Playing || state == PlayerState.Loading)
		}));
	}

	private void PublishMembers()
	{
		(ProfileCard? own, string? ownProof) = OwnProfile(HostId);
		List<string> list = new List<string> { own?.Name ?? _name };
		List<bool> ctl = new List<bool> { true };
		List<string> ids = new List<string> { HostId };
		List<ProfileCard?> profiles = new List<ProfileCard?> { own };
		List<object?> cards = new List<object?> { CardMessage(own, ownProof) };
		foreach (Peer p in _peers.Values.Where((Peer p) => p.Joined))
		{
			list.Add(p.Name);
			ctl.Add(p.CanControl);
			ids.Add(p.Id);
			profiles.Add(p.Profile);
			cards.Add(CardMessage(p.Profile, p.Proof));
		}
		Members = list;
		MemberControl = ctl;
		MemberProfiles = profiles;
		Broadcast(new
		{
			t = "members",
			list = list,
			ctl = ctl,
			ids = ids,
			cards = cards
		});
		RaiseChanged();
	}

	private void Broadcast(object message)
	{
		string text = JsonSerializer.Serialize(message);
		foreach (Peer value in _peers.Values)
		{
			// someone still at the door does not hear the room
			if (!value.Waiting)
			{
				value.Link.Send(text);
			}
		}
	}

	private static Track? ReadTrack(JsonElement element)
	{
		if (element.ValueKind != JsonValueKind.Object)
		{
			return null;
		}
		string id = element.GetProperty("id").GetString() ?? "";
		if (!TrackId.IsMatch(id))
		{
			return null;
		}
		string? artwork = element.GetProperty("artwork").GetString();
		if (artwork != null && (artwork.Length > 2048 || !ArtworkHosts.IsAllowed(artwork)))
		{
			artwork = null;
		}
		JsonElement duration = element.GetProperty("duration");
		return new Track(id, Limit(element.GetProperty("title").GetString()), Limit(element.GetProperty("artist").GetString()), element.GetProperty("album").GetString() is string album ? Limit(album) : null, (duration.ValueKind == JsonValueKind.Number) ? new TimeSpan?(Seconds(duration)) : null, artwork);
	}

	/// <summary>The host's track with what YouTube Music says about it; only the id and the length come from the host.</summary>
	private async Task<Track> ResolveAsync(Track fromHost)
	{
		if (_resolved?.Id == fromHost.Id)
		{
			return _resolved;
		}
		if (_resolving == null || _resolvingId != fromHost.Id)
		{
			_resolvingId = fromHost.Id;
			_resolving = LookUpAsync(fromHost);
		}
		Track track = await _resolving;
		if (track.Id == fromHost.Id)
		{
			_resolved = track;
		}
		return track;
	}

	private async Task<Track> LookUpAsync(Track fromHost)
	{
		Track? found = null;
		if (TrackResolver != null)
		{
			try
			{
				using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10.0));
				found = await TrackResolver(fromHost.Id, timeout.Token);
				if ((object?)found == null)
				{
					Log?.Invoke("Room track lookup: no details");
				}
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
				Log?.Invoke("Room track lookup: " + ex.GetType().Name + " " + ex.Message);
			}
		}
		if ((object?)found != null && found.Id == fromHost.Id && found.Title.Length > 0)
		{
			return found with
			{
				Title = Limit(found.Title),
				Artist = Limit(found.Artist),
				Album = null,
				Duration = found.Duration ?? fromHost.Duration,
				ArtworkUrl = ArtworkHosts.IsAllowed(found.ArtworkUrl) ? found.ArtworkUrl : null,
				IsDemo = false
			};
		}
		// Without an answer from YouTube the guest still hears the song, under a neutral name.
		return new Track(fromHost.Id, L.T("Música da sala"), L.T("Ouvir junto"), null, fromHost.Duration, "https://i.ytimg.com/vi/" + fromHost.Id + "/hqdefault.jpg");
	}

	private static string Limit(string? text)
	{
		text ??= "";
		return (text.Length <= TextLimit) ? text : text.Substring(0, TextLimit);
	}

	private static string CleanName(string? name)
	{
		string text = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
		if (text.Length == 0)
		{
			return "Convidado";
		}
		return (text.Length <= NameLimit) ? text : text.Substring(0, NameLimit);
	}

	private void Fail(string notice)
	{
		_joining?.TrySetResult(false);
		Reset();
		Notice = notice;
		RaiseChanged();
	}

	private void Reset()
	{
		if (Role == RoomRole.Guest)
		{
			_playback.RemoteNext = _savedNext;
			_playback.RemotePrevious = _savedPrevious;
			_playback.RemoteToggle = _savedToggle;
			_playback.RemoteSeek = _savedSeek;
			_playback.RemotePlay = _savedPlay;
			_playback.RemoteEnqueue = _savedEnqueue;
		}
		HasControl = false;
		MemberControl = Array.Empty<bool>();
		MemberProfiles = Array.Empty<ProfileCard?>();
		_timer?.Dispose();
		_timer = null;
		_signal?.Dispose();
		_signal = null;
		foreach (Peer value in _peers.Values)
		{
			value.Link.Dispose();
		}
		_peers.Clear();
		_earlyCandidates.Clear();
		_expected.Clear();
		_joining = null;
		_answered = false;
		_reversed = false;
		_answeredReverse = false;
		_calledBack.Clear();
		_hostTrack = null;
		HostOnLocalFile = false;
		_resolved = null;
		_resolving = null;
		_resolvingId = null;
		_startingId = null;
		_roundTrip = TimeSpan.Zero;
		Code = null;
		Role = RoomRole.None;
		Members = Array.Empty<string>();
		Upcoming = Array.Empty<RoomQueueItem>();
		_addedBy.Clear();
	}

	/// <summary>Every card in a "members" message checked again on this PC (the host could relay anything).</summary>
	private ProfileCard?[] ReadMemberCards(JsonElement root)
	{
		ProfileCard?[] result = new ProfileCard?[Members.Count];
		if (Code == null || !root.TryGetProperty("ids", out JsonElement ids) || ids.ValueKind != JsonValueKind.Array || !root.TryGetProperty("cards", out JsonElement cards) || cards.ValueKind != JsonValueKind.Array)
		{
			return result;
		}
		JsonElement[] idList = ids.EnumerateArray().ToArray();
		JsonElement[] cardList = cards.EnumerateArray().ToArray();
		HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
		string[] names = Members.ToArray();
		for (int i = 0; i < result.Length && i < idList.Length && i < cardList.Length; i++)
		{
			string? id = idList[i].ValueKind == JsonValueKind.String ? idList[i].GetString() : null;
			// the host is always "host" at the top; a guest's id is its own random peer id
			if (id == null || (i == 0) != (id == HostId) || (i > 0 && !PeerId.IsMatch(id)))
			{
				continue;
			}
			ProfileCard? card = ReadCard(cardList[i], id);
			// the same profile twice in one room means someone relayed a copy: show it once
			if (card != null && seen.Add(card.Pid))
			{
				result[i] = card;
				names[i] = card.Name;
			}
		}
		Members = names;
		return result;
	}

	private object? HelloProfile()
	{
		(ProfileCard? card, string? proof) = OwnProfile(_selfId);
		return CardMessage(card, proof);
	}

	private static long UnixNow() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

	/// <summary>This PC's card and its proof for this room under <paramref name="peerId"/>, or nulls.</summary>
	private (ProfileCard? Card, string? Proof) OwnProfile(string peerId)
	{
		ProfileCard? card = Profiles?.Current;
		return card == null || Code == null || Profiles == null ? (null, null) : (card, Profiles.Prove(Code, peerId));
	}

	private static object? CardMessage(ProfileCard? card, string? proof) => card == null ? null : new { c = card.Card, s = card.Signature, p = proof };

	/// <summary>{ c: card, s: server signature, p: member's proof } checked for this room and this peer id.</summary>
	private ProfileCard? ReadCard(JsonElement e, string peerId)
	{
		if (Code == null || e.ValueKind != JsonValueKind.Object)
		{
			return null;
		}
		string? Get(string key) => e.TryGetProperty(key, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
		return ProfileCard.ReadForRoom(Get("c"), Get("s"), Get("p"), Code, peerId, UnixNow());
	}

	private void RaiseChanged()
	{
		this.Changed?.Invoke(this, EventArgs.Empty);
	}

	public void Dispose()
	{
		if (!_disposed)
		{
			_disposed = true;
			_playback.CurrentTrackChanged -= OnCurrentTrackChanged;
			_playback.Queue.Changed -= OnQueueChanged;
			_playback.Player.StateChanged -= OnPlayerStateChanged;
			_playback.Player.PositionChanged -= OnPositionChanged;
			Leave();
		}
	}
}

/// <summary>A song waiting in the room's queue, and the guest who added it (null: the host).</summary>
public sealed record RoomQueueItem(Track Track, string? AddedBy);
