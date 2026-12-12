using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Localization;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;

namespace YtMusic.App.Platform;

/// <summary>
/// Feeds the public overlay page. Live apps only accept HTTPS links and browsers block public pages
/// from reading this computer, so the song goes through a private ntfy.sh topic that the page follows.
/// Messages are only sent when something changes, which keeps the relay's daily limit out of reach.
/// </summary>
public sealed class LiveOverlayService : IDisposable
{
	// served by the site (Vercel), so the overlay keeps working even when the repository has no releases
	private const string PageUrl = "https://audial.com.br/overlay";

	private const string RelayUrl = "https://ntfy.sh/audial-live-";

	private const int TextLimit = 200;

	private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1.0);

	private static readonly TimeSpan SeekTolerance = TimeSpan.FromSeconds(3.0);

	private readonly AppSettings _settings;

	private readonly ISettingsStore _store;

	private readonly PlaybackCoordinator _playback;

	private readonly HttpClient _http = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(10.0)
	};

	private readonly Timer _timer;

	private string? _lastKey;

	private DateTime? _startedAt;

	private bool _enabled;

	/// <summary>1 while a publish is already scheduled (Interlocked).</summary>
	private int _pending;

	private static readonly TimeSpan AlertGap = TimeSpan.FromSeconds(3.0);

	private const int AlertsPerMessage = 6;

	private readonly object _alertLock = new object();

	private readonly Queue<LiveAlert> _alerts = new Queue<LiveAlert>();

	private readonly Timer _alertTimer;

	private LiveAlertsSource? _alertsSource;

	private readonly SongRequests _requests;

	private string _alertsConfig = "";

	private bool _alertScheduled;

	/// <summary>The Christmas setting the page last received.</summary>
	private bool _christmas = true;

	/// <summary>The theme the page last received ("audial", "vice", "vidro", "espaco" or "rosas").</summary>
	private string _theme = "audial";

	private string Theme => _settings.LiveOverlayTheme is "vice" or "vidro" or "espaco" or "rosas" ? _settings.LiveOverlayTheme : "audial";

	// the link carries the theme too, so a page added with it starts in the right look before the first message
	public string Url => PageUrl + "#" + OverlayId() + (Theme == "audial" ? "" : "&theme=" + Theme);

	/// <summary>The requests overlay: the same private channel, read by another page (the song, who asked, what's next).</summary>
	public string RequestsUrl => "https://audial.com.br/pedidos#" + OverlayId();

	public LiveOverlayService(AppSettings settings, ISettingsStore store, PlaybackCoordinator playback, ILibraryProvider library)
	{
		_settings = settings;
		_store = store;
		_playback = playback;
		_requests = new SongRequests(settings, library, playback, OnAlert);
		_timer = new Timer(delegate
		{
			Interlocked.Exchange(ref _pending, 0);
			_ = PublishAsync();
		});
		_alertTimer = new Timer(delegate
		{
			_ = FlushAlertsAsync();
		});
		_playback.CurrentTrackChanged += OnChanged;
		_playback.Player.StateChanged += OnStateChanged;
		_playback.Player.PositionChanged += OnPositionChanged;
	}

	public void ApplySettings()
	{
		bool enabled = _settings.LiveOverlayEnabled;
		ApplyAlerts(enabled && (_settings.LiveAlertsEnabled || _settings.SongRequestsEnabled));
		if (enabled == _enabled)
		{
			if (enabled && (_settings.LiveOverlayChristmas != _christmas || Theme != _theme))
			{
				// the page only learns it with the next message: send the current song again
				_lastKey = null;
				_force = true;
				Schedule();
			}
			return;
		}
		_enabled = enabled;
		_lastKey = null;
		_force = true;
		if (enabled)
		{
			Schedule();
		}
		else
		{
			_ = SendAsync(Stopped());
		}
	}

	/// <summary>
	/// Retires the current link for good: the old channel gets a final "stopped" and a new random one takes its place.
	/// Whoever saw or kept the old link (which is also what lets someone write into the channel) is left with a dead page.
	/// </summary>
	public async Task<string> ResetLinkAsync()
	{
		await SendAsync(Stopped());
		_settings.LiveOverlayId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
		try
		{
			_store.Save(_settings);
		}
		catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
		{
		}
		_lastKey = null;
		_force = true;
		Schedule();
		return Url;
	}

	private string OverlayId()
	{
		if (string.IsNullOrEmpty(_settings.LiveOverlayId))
		{
			_settings.LiveOverlayId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
			try
			{
				_store.Save(_settings);
			}
			catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
			{
			}
		}
		return _settings.LiveOverlayId;
	}

	/// <summary>Starts, restarts (other source or port) or stops listening to the live events.</summary>
	private void ApplyAlerts(bool on)
	{
		string config = on ? (_settings.LiveAlertsSource + ":" + _settings.LiveAlertsPort + ":" + _settings.LiveAlertsEnabled + ":" + _settings.SongRequestsEnabled) : "";
		if (config == _alertsConfig)
		{
			return;
		}
		_alertsConfig = config;
		_alertsSource?.Dispose();
		_alertsSource = null;
		lock (_alertLock)
		{
			_alerts.Clear();
		}
		if (on)
		{
			if (_settings.LiveAlertsSource != "streamerbot" && _settings.LiveAlertsPort == 8080)
			{
				// an old setting: TikFinity with Streamer.bot's port, which never connected
				_settings.LiveAlertsPort = 21213;
				try
				{
					_store.Save(_settings);
				}
				catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
				{
				}
			}
			_alertsSource = new LiveAlertsSource(_settings.LiveAlertsSource, _settings.LiveAlertsPort);
			if (_settings.LiveAlertsEnabled)
			{
				_alertsSource.Alert += OnAlert;
			}
			if (_settings.SongRequestsEnabled)
			{
				_alertsSource.Chat += _requests.OnChat;
				_alertsSource.Request += _requests.OnRequest;
				// gifts pay for requests ("só com presente") even with the gift alerts off
				_alertsSource.Alert += _requests.OnSupport;
			}
		}
	}

	/// <summary>
	/// Alerts are gathered and sent at most one message every few seconds (the relay has a daily limit and a gift rain
	/// would burn it); the page shows them one after the other. A backlog keeps only the latest ones.
	/// </summary>
	private void OnAlert(LiveAlert alert)
	{
		lock (_alertLock)
		{
			_alerts.Enqueue(alert);
			while (_alerts.Count > 30)
			{
				_alerts.Dequeue();
			}
			if (!_alertScheduled)
			{
				_alertScheduled = true;
				_alertTimer.Change(TimeSpan.FromMilliseconds(400), Timeout.InfiniteTimeSpan);
			}
		}
	}

	private async Task FlushAlertsAsync()
	{
		List<LiveAlert> batch = new List<LiveAlert>();
		lock (_alertLock)
		{
			while (batch.Count < AlertsPerMessage && _alerts.Count > 0)
			{
				batch.Add(_alerts.Dequeue());
			}
			_alertScheduled = _alerts.Count > 0;
			if (_alertScheduled)
			{
				_alertTimer.Change(AlertGap, Timeout.InfiniteTimeSpan);
			}
		}
		if (!_enabled || batch.Count == 0)
		{
			return;
		}
		// the relay's daily limit: alerts wait for a free slot (a minute and a half at most between two alert messages),
		// gathering what comes meanwhile; past the day's cap they are dropped, the song keeps its messages
		if (!UnderCap())
		{
			return;
		}
		if (DateTime.UtcNow - _lastAlertSend < AlertSpacing && !TakeToken())
		{
			lock (_alertLock)
			{
				for (int i = batch.Count - 1; i >= 0; i--)
				{
					// back to the front of the line, in order
					List<LiveAlert> rest = new List<LiveAlert>(_alerts);
					_alerts.Clear();
					_alerts.Enqueue(batch[i]);
					foreach (LiveAlert a in rest)
					{
						_alerts.Enqueue(a);
					}
				}
				while (_alerts.Count > 30)
				{
					_alerts.Dequeue();
				}
				_alertScheduled = true;
				_alertTimer.Change(AlertSpacing - (DateTime.UtcNow - _lastAlertSend), Timeout.InfiniteTimeSpan);
			}
			return;
		}
		_lastAlertSend = DateTime.UtcNow;
		// the relay hands a reconnecting page only its latest message, so this one also carries the current song and what
		// comes next
		var (message, plan) = Snapshot();
		message["alerts"] = batch.ConvertAll(a => new { kind = a.Kind, user = a.User, gift = a.Gift, count = a.Count });
		await SendPlanAsync(message, plan);
	}

	// ---------- The relay's daily limit ----------
	// ntfy.sh takes 250 messages a day from one internet connection. One message per song would run out in 8 to 12 hours
	// of a 24-hour live, and the overlays would freeze. So each message carries the song playing and the next ones with
	// their lengths, and the pages move on by themselves; the app only writes again when what plays leaves that plan
	// (a skip, a pause, a request, the Automix starting the next song earlier than the plan said), and keeps to its own
	// budget: about 9 messages an hour (a few more in a burst) and never more than 230 in 24 hours.

	private const int DailyCap = 230;

	private const double TokensPerHour = 6.0;

	private const double MaxTokens = 6.0;

	/// <summary>The page is this close to what plays: nothing to correct.</summary>
	private const double Tight = 10.0;

	/// <summary>Off by less than this, a correction waits for the budget; more (or another song), it goes anyway.</summary>
	private const double Loose = 25.0;

	private const int UpcomingMax = 8;

	/// <summary>Under ntfy.sh's 4 KB, past which a message turns into an attachment the pages don't read.</summary>
	private const int MessageBytes = 3800;

	private static readonly TimeSpan AlertSpacing = TimeSpan.FromSeconds(90.0);

	private readonly object _budgetLock = new object();

	private readonly Queue<DateTime> _sentTimes = new Queue<DateTime>();

	private double _tokens = MaxTokens;

	private DateTime _tokensAt = DateTime.UtcNow;

	private DateTime _lastAlertSend = DateTime.MinValue;

	/// <summary>What the pages were last told: each song with the moment it starts (UTC seconds) and its length.</summary>
	private List<(string Id, double Start, double Length)> _plan = new List<(string, double, double)>();

	/// <summary>A message must go out (the overlay was turned on, a new link, the theme or Christmas changed).</summary>
	private bool _force = true;

	/// <summary>Messages sent in the last 24 hours, for the settings screen.</summary>
	public int SentToday
	{
		get
		{
			lock (_budgetLock)
			{
				Prune();
				return _sentTimes.Count;
			}
		}
	}

	private void Prune()
	{
		while (_sentTimes.Count > 0 && DateTime.UtcNow - _sentTimes.Peek() > TimeSpan.FromHours(24.0))
		{
			_sentTimes.Dequeue();
		}
	}

	private bool UnderCap()
	{
		lock (_budgetLock)
		{
			Prune();
			return _sentTimes.Count < DailyCap;
		}
	}

	private bool TakeToken()
	{
		lock (_budgetLock)
		{
			DateTime now = DateTime.UtcNow;
			_tokens = Math.Min(MaxTokens, _tokens + (now - _tokensAt).TotalHours * TokensPerHour);
			_tokensAt = now;
			if (_tokens >= 1.0)
			{
				_tokens -= 1.0;
				return true;
			}
			return false;
		}
	}

	private static double UtcSeconds()
	{
		return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
	}

	private static string? Artwork(Track track)
	{
		if (track.IsLocal)
		{
			return null;
		}
		string? artwork = track.ArtworkUrl;
		return (artwork != null && artwork.Length < 1000 && ArtworkHosts.IsAllowed(artwork) && !ArtworkHosts.IsVideoFrame(artwork)) ? artwork : null;
	}

	/// <summary>
	/// The whole picture for the pages: the song playing (or "stopped"), the requests, and the next songs with their
	/// lengths, as long as each length is known. Returns the plan those songs make, kept once the message is sent.
	/// </summary>
	private (Dictionary<string, object?> Message, List<(string Id, double Start, double Length)> Plan) Snapshot()
	{
		var plan = new List<(string, double, double)>();
		Dictionary<string, object?>? message = NowPlaying();
		if (message == null)
		{
			return (AddRequests(new Dictionary<string, object?> { ["playing"] = false, ["sentAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }, null), plan);
		}
		Track current = _playback.CurrentTrack!;
		double length = (double)message["duration"]!;
		double at = UtcSeconds() - (double)message["position"]!;
		plan.Add((current.Id, at, length));
		_beatMissingFor = AddBeat(message, current.Id) ? null : current.Id;
		var upcoming = new List<Dictionary<string, object?>>();
		if (length > 0)
		{
			at += length - _lead;
			foreach (Track t in _requests.Upcoming(UpcomingMax))
			{
				if (t.Duration is not TimeSpan d || d.TotalSeconds <= 0)
				{
					break;
				}
				var item = new Dictionary<string, object?>
				{
					["title"] = Limit(PublicTitle(t), 90),
					["artist"] = Limit(PublicArtist(t), 60),
					["artwork"] = Artwork(t),
					["duration"] = d.TotalSeconds
				};
				if (_settings.SongRequestsEnabled && _requests.RequesterOf(t.Id) is string by)
				{
					item["by"] = Limit(by, 40);
				}
				AddBeat(item, t.Id);
				upcoming.Add(item);
				plan.Add((t.Id, at, d.TotalSeconds));
				at += d.TotalSeconds - _lead;
			}
		}
		message["upcoming"] = upcoming;
		// how early the next song usually comes in (the Automix): the pages switch that much before the end
		message["lead"] = Math.Round(_lead, 1);
		// keep it under the relay's size: the last songs of the plan go first
		while (upcoming.Count > 0 && Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(message)) > MessageBytes)
		{
			upcoming.RemoveAt(upcoming.Count - 1);
			plan.RemoveAt(plan.Count - 1);
		}
		return (message, plan);
	}

	// ---------- The beat, for the visualizer (audial.com.br/visualizador) ----------
	// A page on the internet can't hear this computer (and the live app's browser won't talk to localhost), so the
	// visualizer moves to the Automix's analysis of each song: its tempo and where its beats fall, its downbeat, where
	// the body and the ending start. It rides on the same messages, so it costs no extra one, except one correction
	// (within the hourly budget) when the song playing gets its analysis after its message went out.

	/// <summary>Seconds the next song usually starts before the plan said (the Automix's overlap), learnt as songs change.</summary>
	private double _lead;

	/// <summary>The song whose message went out without its beat (its analysis wasn't ready yet).</summary>
	private string? _beatMissingFor;

	/// <summary>Its analysis arrived: worth a message if the budget allows.</summary>
	private bool _enrich;

	/// <summary>The visualizer: the same private channel, read by another page.</summary>
	public string VisualizerUrl => "https://audial.com.br/visualizador#" + OverlayId();

	/// <summary>Adds the song's beat to a message item; false when its analysis isn't ready (it is then started).</summary>
	private bool AddBeat(Dictionary<string, object?> item, string trackId)
	{
		// the beat only feeds the visualizer of the lives build; the public build analyses nothing extra for it
		if (!LivesBuild.On || _playback.Player is not NativeAudioPlayer native)
		{
			return true;
		}
		Audio.Analysis.TrackAnalysis? a = native.PeekAnalysis(trackId);
		if (a == null)
		{
			// read from disk or made now, one at a time, for the next message
			_ = native.AnalyzeAsync(trackId);
			return false;
		}
		if (a.HasReliableBeat)
		{
			double first = a.Beats[0], last = a.Beats[a.Beats.Length - 1];
			if (last > first)
			{
				// the average beat over the whole track: steadier than the rounded tempo over four minutes
				item["bpm"] = Math.Round(60.0 * (a.Beats.Length - 1) / (last - first), 3);
				item["beat"] = Math.Round(first, 3);
				item["bar"] = a.DownbeatPhase;
			}
		}
		item["body"] = Math.Round(a.BodyStart, 1);
		item["outro"] = Math.Round(a.OutroStart, 1);
		return true;
	}

	private async Task SendPlanAsync(Dictionary<string, object?> message, List<(string Id, double Start, double Length)> plan)
	{
		_plan = plan;
		_force = false;
		await SendAsync(JsonSerializer.Serialize(message));
	}

	private Dictionary<string, object?>? NowPlaying()
	{
		IPlayer player = _playback.Player;
		Track? track = _playback.CurrentTrack;
		if ((object?)track == null || player.State != PlayerState.Playing)
		{
			return null;
		}
		return AddRequests(new Dictionary<string, object?>
		{
			["playing"] = true,
			["title"] = Limit(PublicTitle(track)),
			["artist"] = Limit(PublicArtist(track)),
			["artwork"] = Artwork(track),
			["position"] = player.Position.TotalSeconds,
			["duration"] = (track.Duration ?? player.Duration).TotalSeconds,
			["sentAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
			["xmas"] = _christmas = _settings.LiveOverlayChristmas,
			["theme"] = _theme = Theme
		}, track);
	}

	/// <summary>
	/// For the requests overlay (/pedidos): who asked for the current song and the next requests in the queue. They ride
	/// on the messages already sent (a new song, an accepted request's alert), so the relay gets no extra message.
	/// </summary>
	private Dictionary<string, object?> AddRequests(Dictionary<string, object?> message, Track? current)
	{
		if (!_settings.SongRequestsEnabled)
		{
			return message;
		}
		if (LivesBuild.On && _settings.SongRequestsNeedGift)
		{
			// the requests overlay shows how to ask: "mande 🌹 + !musica nome"
			message["requestGift"] = _settings.SongRequestGift.Length > 0 ? Limit(_settings.SongRequestGift) : "presente";
		}
		message["requests"] = _requests.Pending(RequestsShown).ConvertAll(p => new { title = Limit(p.Track.Title), artist = Limit(p.Track.Artist), user = Limit(p.User) });
		if ((object?)current != null && _requests.RequesterOf(current.Id) is string by)
		{
			message["requestedBy"] = Limit(by);
		}
		return message;
	}

	private const int RequestsShown = 5;

	private void OnChanged(object? sender, EventArgs e)
	{
		Schedule();
	}

	private void OnStateChanged(object? sender, PlayerState e)
	{
		Schedule();
	}

	private void OnPositionChanged(object? sender, EventArgs e)
	{
		if (_enabled && _beatMissingFor is string waiting && _playback.CurrentTrack?.Id == waiting
			&& _playback.Player is NativeAudioPlayer native && native.PeekAnalysis(waiting) != null)
		{
			// the song playing got its analysis after its message: send its beat once, if the budget allows
			_beatMissingFor = null;
			_enrich = true;
			_lastKey = null;
			Schedule();
			return;
		}
		if (_enabled && _startedAt is DateTime startedAt && (DateTime.UtcNow - startedAt - _playback.Player.Position).Duration() > SeekTolerance)
		{
			// a seek (or a new track mixed in by the Automix, which starts from zero): publish once. Forgetting the start
			// keeps the next position ticks from asking again until the publish has measured it anew.
			_startedAt = null;
			_lastKey = null;
			Schedule();
		}
	}

	/// <summary>
	/// Publishes about a second after the first change, gathering whatever else changes in between. It must not push the
	/// deadline on every event: the audio engine reports the position several times a second, and a timer reset on each
	/// report never fired (the overlay froze after the first seek or Automix transition).
	/// </summary>
	private void Schedule()
	{
		if (_enabled && Interlocked.Exchange(ref _pending, 1) == 0)
		{
			_timer.Change(Debounce, Timeout.InfiniteTimeSpan);
		}
	}

	private async Task PublishAsync()
	{
		IPlayer player = _playback.Player;
		PlayerState state = player.State;
		if (!_enabled || state == PlayerState.Loading)
		{
			return;
		}
		Track? track = _playback.CurrentTrack;
		bool playing = (object?)track != null && state == PlayerState.Playing;
		string key = playing ? ("playing:" + track!.Id) : "stopped";
		if (key == _lastKey && !_force)
		{
			return;
		}
		_lastKey = key;
		if (!playing)
		{
			_startedAt = null;
			_plan = new List<(string, double, double)>();
			if (UnderCap())
			{
				_force = false;
				await SendAsync(Stopped());
			}
			return;
		}
		_startedAt = DateTime.UtcNow - player.Position;
		// does the plan the pages follow still match what plays? This song, at this point, with songs left after it
		double position = player.Position.TotalSeconds;
		double now = UtcSeconds();
		int index = _plan.FindIndex(p => p.Id == track.Id && Math.Abs(now - p.Start - position) < p.Length + Loose);
		double signed = index >= 0 ? now - _plan[index].Start - position : 0;
		double drift = index >= 0 ? Math.Abs(signed) : double.MaxValue;
		if (index >= 0 && drift <= Loose && position < 30)
		{
			// a song just started: learn how much earlier than the plan the Automix brings songs in (none without it)
			_lead = Math.Clamp(_lead * 0.7 + (_lead - signed) * 0.3, 0.0, 20.0);
		}
		int left = index >= 0 ? _plan.Count - index - 1 : 0;
		bool needed = !LivesBuild.On || _force || index < 0 || drift > Loose || left < 1;
		bool wanted = drift > Tight || _enrich;
		_enrich = false;
		if (!needed && !(wanted && TakeToken()))
		{
			App.Diagnose($"Overlay: no message needed for {track.Id} (drift {drift:0.0} s, {left} left, {SentToday} today)");
			return;
		}
		if (!UnderCap())
		{
			App.Diagnose("Overlay: daily message cap reached, the pages keep following the plan");
			return;
		}
		var (message, plan) = Snapshot();
		if (message["playing"] is true)
		{
			App.Diagnose($"Overlay: message for {track.Id} (drift {(index >= 0 ? drift.ToString("0.0") : "-")} s, {left} left, {plan.Count - 1} next, {SentToday + 1} today)");
			await SendPlanAsync(message, plan);
		}
	}

	private async Task SendAsync(string body)
	{
		try
		{
			using StringContent content = new StringContent(body, Encoding.UTF8);
			lock (_budgetLock)
			{
				_sentTimes.Enqueue(DateTime.UtcNow);
			}
			using (await _http.PostAsync(RelayUrl + OverlayId(), content))
			{
			}
		}
		catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is ObjectDisposedException)
		{
		}
	}

	private static string Stopped()
	{
		return "{\"playing\":false}";
	}

	// A file on this PC: its tags never go to the relay (anyone with the overlay link reads it, and ntfy.sh sees it in
	// the clear), the same as for the room, the lyrics and the recommendations. The overlay only says it is one.
	private static string PublicTitle(Track track) => track.IsLocal ? L.T("Música do PC") : track.Title;

	private static string PublicArtist(Track track) => track.IsLocal ? "" : track.Artist;

	private static string Limit(string text, int max = TextLimit)
	{
		return (text.Length <= max) ? text : text.Substring(0, max);
	}

	private int _disposed;

	public void Dispose()
	{
		// called by the window on close and again by the service container when a session is rebuilt
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}
		_playback.CurrentTrackChanged -= OnChanged;
		_playback.Player.StateChanged -= OnStateChanged;
		_playback.Player.PositionChanged -= OnPositionChanged;
		_timer.Dispose();
		_alertTimer.Dispose();
		_alertsSource?.Dispose();
		if (_enabled)
		{
			_enabled = false;
			SendAsync(Stopped()).Wait(TimeSpan.FromSeconds(2.0));
		}
	}
}
