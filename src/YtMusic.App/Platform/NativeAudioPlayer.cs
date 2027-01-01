using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using LibVLCSharp.Shared;
using Microsoft.UI.Dispatching;
using YtMusic.App.Platform.Audio;
using YtMusic.App.Platform.Audio.Analysis;
using YtMusic.App.Platform.Audio.Dsp;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform;

/// <summary>
/// The player. LibVLC decodes each track; Audial's own engine (Platform\Audio) mixes, applies the equaliser and the
/// spatial sound, and plays through WASAPI. On top of <see cref="IPlayer"/> it runs the Automix: while a track plays,
/// the next one is analysed, and before the end it starts the next track on a beat and crossfades into it
/// (<see cref="IGaplessPlayer"/> tells the coordinator when that happened).
/// </summary>
public sealed class NativeAudioPlayer : IPlayer, IGaplessPlayer, IDisposable
{
	private sealed class MixSession
	{
		public MixSession(Deck from, Track next)
		{
			From = from;
			Next = next;
		}

		public Deck From { get; }

		public Track Next { get; }

		public Task<TrackAnalysis?>? AnalysisA;

		public Task<TrackAnalysis?>? AnalysisB;

		public Task<string>? Url;

		public MixPlan? Plan;

		public Deck? In;

		public MixLink? Link;

		public bool Switched;
	}

	private readonly IUiDispatcher _ui;

	private readonly AppSettings _settings;

	private readonly DispatcherQueueTimer _timer;

	private readonly Task<LibVLC> _vlc;

	private readonly AudioEngine _engine = new AudioEngine();

	private readonly StreamResolver _streams;

	private Stopwatch? _loadWatch;

	/// <summary>Times the current track was reopened after an error (at most 2 before giving up).</summary>
	private int _retries;

	private readonly TrackAnalyzer _analyzer;

	private Deck? _main;

	private Deck? _outgoing;

	private MixSession? _mix;

	private (Deck From, string Next)? _gaveUp;

	private Track? _upcoming;

	private Deck? _glide;

	private DateTime _lastGlide;

	private long _generation;

	/// <summary>The deck that plays was opened with the light stream.</summary>
	private bool _mainLight;

	/// <summary>Since when the song has had nothing to play (0: it has).</summary>
	private long _drySince;

	/// <summary>Paused while the song was still loading: it opens paused.</summary>
	private bool _openPaused;

	private bool _endHandled;

	/// <summary>"Modo show": the track ended on its own, so the next one opens paused, waiting for Play.</summary>
	private bool _armNext;

	/// <summary>A "Fade e parar" in progress (cancelled by Play, a new track or another fade).</summary>
	private int _fadeId;

	/// <summary>Pré-escuta: a second engine on the DJ's headphones, with the next track.</summary>
	private AudioEngine? _cueEngine;

	private Deck? _cueDeck;

	private bool _disposed;

	public string Name => L.T("Áudio nativo · motor do Audial (LibVLC + WASAPI)");

	public PlayerState State { get; private set; }

	public TimeSpan Position { get; private set; }

	public TimeSpan Duration { get; private set; }

	/// <summary>The live analysis of what is playing, for the lights.</summary>
	internal LiveMeter Meter => _engine.Meter;

	/// <summary>The Automix analysis of a track (tempo, beats, sections) if it is already in memory; null otherwise.</summary>
	internal Audio.Analysis.TrackAnalysis? PeekAnalysis(string trackId) => _analyzer.Peek(trackId);

	/// <summary>Loads (from disk) or makes the analysis of a track, one at a time; for the live overlays' beat.</summary>
	internal Task<Audio.Analysis.TrackAnalysis?> AnalyzeAsync(string trackId) => _analyzer.GetAsync(trackId);

	/// <summary>
	/// What this track plays from, for the quality badge: "Opus · 160 kbps" (once its stream was looked up) or, for a
	/// file on this PC, "FLAC · 16 bits · 44,1 kHz". Null when not known yet.
	/// </summary>
	public string? QualityOf(Track track)
	{
		if (track.IsLocal)
		{
			string? path = StreamResolver.LocalPath?.Invoke(track.Id);
			return path == null ? null : _localFormats.GetOrAdd(path, static p => YtMusic.Services.Library.LocalMusicLibrary.DescribeFile(p));
		}
		return _streams.FormatOf(track.Id);
	}

	private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> _localFormats = new System.Collections.Concurrent.ConcurrentDictionary<string, string?>();

	public event EventHandler<PlayerState>? StateChanged;

	public event EventHandler? PositionChanged;

	public event EventHandler? TrackEnded;

	public event EventHandler<PlaybackFailure>? Failed;

	public event EventHandler<Track>? AdvancedToUpcoming;

	public NativeAudioPlayer(IUiDispatcher ui, AppSettings settings)
	{
		_ui = ui;
		_settings = settings;
		_streams = new StreamResolver(() => _settings.PreferDataSaver, adapts: true);
		// LibVLC starts on a worker thread, so the window never waits for it; only a play that comes first does.
		_vlc = Task.Run(CreateEngine);
		_analyzer = new TrackAnalyzer(_vlc, _streams);
		_engine.SetVolume(0.8);
		ApplySoundSettings();
		_timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
		_timer.Interval = TimeSpan.FromMilliseconds(100.0);
		_timer.Tick += delegate
		{
			OnTick();
		};
		_timer.Start();
	}

	/// <summary>
	/// Starts LibVLC from its plugin cache (plugins.dat). Without the cache LibVLC loads all ~320 plugin DLLs, which
	/// takes seconds whenever Windows has to scan them again; with it, a fraction of a second. The cache ships with the
	/// installer and is rebuilt here when it is missing or was made for other DLLs (see installer\vlc-plugin-cache.ps1).
	/// </summary>
	private static LibVLC CreateEngine()
	{
		Stopwatch watch = Stopwatch.StartNew();
		LibVLCSharp.Shared.Core.Initialize();
		string plugins = Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64", "plugins");
		string stampPath = Path.Combine(plugins, "plugins.stamp");
		string? stamp = PluginStamp(plugins);
		bool cached = stamp != null && File.Exists(Path.Combine(plugins, "plugins.dat")) && ReadStamp(stampPath) == stamp;
		// The decks ask for 48 kHz and YouTube audio is usually 44.1 kHz, so LibVLC converts the rate. Left alone it
		// picks its "ugly" nearest-sample resampler (higher priority than speex, and soxr is not bundled), which
		// measured 27 dB signal-to-noise: the gritty "8-bit" sound on every bass hit. Speex at full quality: 90 dB.
		string[] options = { "--no-video", "--quiet", "--audio-resampler=speex_resampler", "--speex-resampler-quality=10" };
		LibVLC engine = cached ? new LibVLC(options) : new LibVLC(new[] { options[0], options[1], options[2], options[3], "--reset-plugins-cache" });
		if (!cached)
		{
			if (stamp != null)
			{
				try
				{
					File.WriteAllText(stampPath, stamp);
				}
				catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
				{
				}
			}
			// rebuilding the cache loads all ~320 plugin DLLs and they stay mapped while that instance lives; a fresh
			// instance from the new cache loads only the few the player uses (about 60)
			engine.Dispose();
			engine = new LibVLC(options);
		}
		App.Diagnose($"Audio engine ready in {watch.ElapsedMilliseconds} ms ({(cached ? "plugin cache" : "cache rebuilt")})");
		return engine;
	}

	/// <summary>Fingerprint of the plugin DLLs: count|bytes|newest write time in Unix seconds.</summary>
	private static string? PluginStamp(string plugins)
	{
		try
		{
			long count = 0L;
			long bytes = 0L;
			long newest = 0L;
			foreach (FileInfo file in new DirectoryInfo(plugins).EnumerateFiles("*", SearchOption.AllDirectories))
			{
				if (string.Equals(file.Extension, ".dll", StringComparison.OrdinalIgnoreCase))
				{
					count++;
					bytes += file.Length;
					newest = Math.Max(newest, new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeSeconds());
				}
			}
			return $"{count}|{bytes}|{newest}";
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static string? ReadStamp(string path)
	{
		try
		{
			return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>The output (device, exclusive/ASIO, clean) and the Pré-escuta device, from "Mesa de som e DJ".</summary>
	public void ApplyOutputSettings()
	{
		_engine.Configure(_settings.OutputDeviceId, _settings.OutputMode, _settings.AsioDriver, _settings.AsioChannel);
		_engine.Clean = _settings.CleanOutput;
		if (_cueEngine != null)
		{
			_cueEngine.Configure(_settings.CueDeviceId, "shared", null, 0);
			_cueEngine.SetVolume(Math.Clamp(_settings.CueVolume, 0, 1));
		}
		if (_settings.ShowMode && _mix != null && !_mix.Switched)
		{
			CancelMix();
		}
	}

	/// <summary>Where the sound is going now, and what went wrong with the chosen output (for Settings).</summary>
	internal (string? Device, string? Problem) OutputStatus => (_engine.DeviceName, _engine.OutputProblem);

	internal (string? Device, string? Problem, Track? Track) CueStatus => (_cueEngine?.DeviceName, _cueEngine?.OutputProblem, _cueDeck != null && !_cueDeck.Finished ? _cueDeck.Track : null);

	internal event EventHandler? OutputChanged
	{
		add => _engine.OutputChanged += value;
		remove => _engine.OutputChanged -= value;
	}

	/// <summary>The ASIO driver's own control panel (buffer size, sample rate), when the output is ASIO.</summary>
	internal void ShowAsioPanel() => _engine.ShowAsioPanel();

	/// <summary>The DJ knobs (grave, médio, agudo) in dB, from a MIDI controller.</summary>
	internal void SetDjEq(double low, double mid, double high) => _engine.DjEq.Set(low, mid, high);

	internal double[] DjEqGains => _engine.DjEq.Gains;

	/// <summary>"Fade e parar": the music goes down over a few seconds, then pauses. Play brings it back at full volume.</summary>
	public async Task FadeOutAndPauseAsync()
	{
		if (State != PlayerState.Playing || _main == null)
		{
			return;
		}
		int id = ++_fadeId;
		double seconds = Math.Clamp(_settings.ShowFadeSeconds, 0.5, 15);
		App.Diagnose($"Fade e parar: {seconds:0.0}s");
		_engine.FadeTo(0, seconds);
		await Task.Delay(TimeSpan.FromSeconds(seconds + 0.08));
		if (id != _fadeId || _disposed)
		{
			return;
		}
		await PauseAsync();
		_engine.FadeTo(1, 0); // the deck is paused (silent); on Play it fades in by itself
	}

	private void CancelFade()
	{
		_fadeId++;
		_engine.FadeTo(1, 0);
	}

	/// <summary>
	/// Pré-escuta: the next track in the queue, on the headphones chosen in Settings, from about a third in (where it
	/// usually has its chorus), without touching what the audience hears. Again stops it. Returns a message for the UI.
	/// </summary>
	public async Task<string> ToggleCueAsync()
	{
		if (_cueDeck != null && !_cueDeck.Finished)
		{
			StopCue();
			return L.T("Pré-escuta desligada.");
		}
		Track? next = _upcoming;
		if (next == null || next.IsDemo)
		{
			return L.T("Não tem próxima música na fila para ouvir antes.");
		}
		if (string.IsNullOrEmpty(_settings.CueDeviceId))
		{
			return L.T("Escolha o fone da pré-escuta em Configurações, Mesa de som e DJ.");
		}
		if (_settings.CueDeviceId == _settings.OutputDeviceId && _settings.OutputMode != "asio")
		{
			return L.T("O fone da pré-escuta é o mesmo aparelho do som principal: escolha outro, senão o público ouve.");
		}
		if (_cueEngine == null)
		{
			_cueEngine = new AudioEngine { IsCue = true };
			_cueEngine.Configure(_settings.CueDeviceId, "shared", null, 0);
		}
		_cueEngine.SetVolume(Math.Clamp(_settings.CueVolume, 0, 1));
		try
		{
			string url = await ResolveAsync(next.Id, CancellationToken.None);
			LibVLC vlc = await _vlc;
			if (_disposed)
			{
				return "";
			}
			double length = next.Duration?.TotalSeconds ?? 0;
			double at = length > 90 ? Math.Round(length / 3) : 0;
			StopCue();
			var deck = new Deck(vlc, next, url, at, 1);
			_cueDeck = deck;
			_cueEngine.Add(deck);
			deck.Play();
			App.Diagnose($"Pré-escuta: {next.Id} from {at:0}s");
			return L.F("Pré-escuta: {0}", next.Title);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			_streams.Forget(next.Id);
			App.Diagnose("Pré-escuta failed: " + ex.Message);
			return L.T("Não deu para abrir a próxima música na pré-escuta.");
		}
	}

	private void StopCue()
	{
		Deck? cue = _cueDeck;
		_cueDeck = null;
		cue?.Stop(0.05);
	}

	/// <summary>Reads the "Som e efeitos" settings again (equaliser, spatial sound, Automix).</summary>
	public void ApplySoundSettings()
	{
		ApplyOutputSettings();
		double[] bands = SoundOptions.NormalizeBands(_settings.EqualizerBands);
		_engine.Equalizer.SetGains(_settings.EqualizerEnabled ? bands : null);
		SpatialMode mode = _settings.SpatialMode switch
		{
			"wide" => SpatialMode.Wide,
			"room" => SpatialMode.Room,
			"headphones" => SpatialMode.Headphones,
			"voice-headphones" => SpatialMode.VoiceHeadphones,
			"voice-speakers" => SpatialMode.VoiceSpeakers,
			_ => SpatialMode.Off,
		};
		_engine.Spatializer.Set(mode, Math.Clamp(_settings.SpatialIntensity, 0, 100) / 100);
		_engine.Limiter.SoftKnee = _settings.NormalizeVolume;
		YtMusic.App.Platform.Audio.VoiceDucker.Instance.Configure(_settings.DuckOnVoice, _settings.DuckAmount / 100);
		ApplyHeadphoneCorrection();
		if (_settings.HearingEnabled && _settings.HearingLeft != null && _settings.HearingRight != null)
		{
			var (hl, hr) = YtMusic.Core.Audio.HearingCompensation.Gains(_settings.HearingLeft, _settings.HearingRight);
			_engine.Hearing.Set(hl, hr);
			App.Diagnose("Hearing: L " + string.Join(" ", hl) + " | R " + string.Join(" ", hr));
		}
		else
		{
			_engine.Hearing.Set(null, null);
		}
		App.Diagnose($"Sound settings: equalizer {(_settings.EqualizerEnabled ? string.Join(" ", bands) : "off")}, spatial {mode} {_settings.SpatialIntensity:0}%, automix {(_settings.AutomixEnabled ? _settings.AutomixLength : "off")}, " +
			$"volume igual {(_settings.NormalizeVolume ? "on" : "off")}, abaixar na voz {(_settings.DuckOnVoice ? _settings.DuckAmount.ToString("0") + "%" : "off")}, fone {(_settings.HeadphoneCorrectionEnabled ? _settings.HeadphoneModel ?? "-" : "off")}");
		if (!Levelling)
		{
			if (_mix != null && !_mix.Switched)
			{
				CancelMix();
			}
			_main?.SetLevel(0);
		}
		else if (_main != null)
		{
			Deck main = _main;
			_ = LevelWhenAnalysedAsync(main);
		}
	}

	public async Task LoadAndPlayAsync(Track track, CancellationToken ct)
	{
		long generation = ++_generation;
		bool startPaused = _armNext;
		_armNext = false;
		CancelFade();
		CancelMix();
		StopOutgoing(0.03);
		_main?.Stop(0.03);
		_main = null;
		_glide = null;
		_endHandled = false;
		Position = TimeSpan.Zero;
		Duration = track.Duration ?? TimeSpan.Zero;
		_retries = 0;
		_openPaused = false;
		MusicFirst.Now = !track.IsLocal;
		SetState(PlayerState.Loading);
		this.PositionChanged?.Invoke(this, EventArgs.Empty);
		_loadWatch = Stopwatch.StartNew();
		await OpenAsync(track, 0, generation, ct, startPaused);
	}

	/// <summary>
	/// Finds the stream address and starts a deck on it at <paramref name="startAt"/>. <see cref="StreamResolver"/> says
	/// how many times YouTube is asked; a deck that errors before or while playing is reopened with a fresh address (see
	/// OnTick) before the user sees an error.
	/// </summary>
	private async Task OpenAsync(Track track, double startAt, long generation, CancellationToken ct, bool startPaused = false)
	{
		try
		{
			string url = await ResolveAsync(track.Id, ct);
			if (_streams.SlowNet && _streams.KnowsLight(track.Id))
			{
				url = await ResolveAsync(track.Id, ct); // found slow on the way: the same answer had the light one
			}
			bool light = _streams.Light;
			App.Diagnose($"Load timing {track.Id}: stream address in {_loadWatch?.ElapsedMilliseconds} ms");
			// test hook: the first try of each track gets an address that can't open (or the one given), to exercise the reopen path
			if (_retries == 0 && Environment.GetEnvironmentVariable("AUDIAL_TEST_BROKEN_STREAM") is { Length: > 0 } broken)
			{
				url = broken == "1" ? "http://127.0.0.1:9/audial-broken-stream" : broken + (light && broken.Contains('?') ? "&light=1" : "");
			}
			LibVLC vlc = await _vlc;
			ct.ThrowIfCancellationRequested();
			if (_disposed || generation != _generation)
			{
				return;
			}
			var deck = new Deck(vlc, track, url, startAt, 1, startPaused, slowNet: _streams.SlowNet);
			_mainLight = light;
			_drySince = 0;
			deck.SetLevel(Levelling ? AutomixPlanner.LevelGainDb(_analyzer.Peek(track.Id), _settings.NormalizeVolume) : 0);
			_main = deck;
			_engine.Add(deck);
			deck.Play();
			if (startPaused)
			{
				// "Modo show": loaded and waiting on its first frame; Play starts it at once
				SetState(PlayerState.Paused);
				App.Diagnose($"Modo show: {track.Id} ready, waiting for Play");
			}
			else if (_openPaused)
			{
				deck.SetPaused(true);
			}
			if (Levelling)
			{
				_ = LevelWhenAnalysedAsync(deck);
			}
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested || _disposed || generation != _generation)
		{
			throw;
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			if (generation == _generation && !_disposed)
			{
				// no answer in 30 s is the internet, not the song
				StreamException? stream = ex as StreamException ?? (ex is OperationCanceledException ? new StreamException(StreamTrouble.Offline) : null);
				App.Diagnose($"Audio resolution failed for {track.Id}: {ex.GetType().Name} {stream?.Message}");
				if (stream?.Trouble == StreamTrouble.Refused)
				{
					Fail(L.T("O YouTube está recusando músicas da sua internet agora. Não é o seu PC."), retryAfter: stream.Wait + TimeSpan.FromSeconds(1));
				}
				else if (stream?.Trouble == StreamTrouble.Offline)
				{
					Fail(L.T("Sem conexão com o YouTube. Confira sua internet."), retryAfter: TimeSpan.FromSeconds(30));
				}
				else
				{
					Fail(track.IsLocal ? L.T("O arquivo desta música não está mais no PC (foi movido ou apagado).")
						: stream?.Trouble == StreamTrouble.OnlyTheStart ? L.T("O YouTube não liberou esta música inteira agora. Tente de novo daqui a pouco ou toque outra.")
						: stream?.Status == 400 ? L.T("O YouTube recusou a solicitação desta faixa (HTTP 400). Tente outra versão da música ou tente novamente mais tarde.")
						: L.T("Não foi possível abrir o áudio desta faixa. Tente outra música ou tente novamente."),
						// YouTube answered, but this upload has nothing to play here (a region, a removed video): another one of the same song may
						notAvailable: !track.IsLocal && ex is YoutubeExplode.Exceptions.YoutubeExplodeException);
				}
			}
		}
	}

	private async Task<string> ResolveAsync(string videoId, CancellationToken ct, bool ahead = false)
	{
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
		timeout.CancelAfter(TimeSpan.FromSeconds(30.0));
		return await _streams.GetAudioUrlAsync(videoId, timeout.Token, ahead);
	}

	/// <summary>The deck failed: reopen the same track where it was, with a fresh address.</summary>
	private async Task ReopenAsync(Deck failed)
	{
		long generation = _generation;
		double at = failed.PlayedTime;
		failed.Stop(0.03);
		if (_main == failed)
		{
			_main = null;
		}
		_endHandled = false;
		// the connection of a paused song ends by itself after a while: it must not start playing because of that
		_openPaused = State == PlayerState.Paused;
		if (!_openPaused)
		{
			SetState(PlayerState.Loading);
		}
		_loadWatch = Stopwatch.StartNew();
		await OpenAsync(failed.Track, at > 1 ? at : 0, generation, CancellationToken.None);
	}

	/// <summary>Looks up the next track's address while this one plays, so going to it doesn't wait for YouTube.</summary>
	private async Task PrefetchAsync(string videoId)
	{
		try
		{
			for (int i = 0; i < 150 && State is not (PlayerState.Playing or PlayerState.Paused); i++) // the song that was asked for goes first
			{
				await Task.Delay(200);
			}
			if (_upcoming?.Id != videoId)
			{
				return;
			}
			await ResolveAsync(videoId, CancellationToken.None, ahead: true);
			App.Diagnose($"Prefetched the stream address of {videoId}");
			if (_settings.NormalizeVolume && !_settings.AutomixEnabled)
			{
				// measured ahead, so the next track starts at its level instead of correcting it a second in
				_ = _analyzer.GetAsync(videoId);
			}
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			// asked again when its turn to play comes
		}
	}

	/// <summary>Each track gets a levelling gain when the Automix or "Volume igual" is on (same measurement for both).</summary>
	private bool Levelling => _settings.AutomixEnabled || _settings.NormalizeVolume;

	private string? _headphonePath;

	/// <summary>"Correção do fone": the chosen headphone's AutoEQ curve, from the cache or downloaded once.</summary>
	private void ApplyHeadphoneCorrection()
	{
		string? path = _settings.HeadphoneCorrectionEnabled ? _settings.HeadphoneProfilePath : null;
		if (string.IsNullOrEmpty(path))
		{
			_headphonePath = null;
			_engine.Correction.Set(null);
			return;
		}
		if (path == _headphonePath)
		{
			return;
		}
		_headphonePath = path;
		ParametricProfile? cached = AutoEqCatalog.Cached(path);
		if (cached != null)
		{
			_engine.Correction.Set(cached);
			return;
		}
		_engine.Correction.Set(null);
		_ = Task.Run(async delegate
		{
			try
			{
				ParametricProfile? profile = await AutoEqCatalog.GetProfileAsync(path);
				if (_headphonePath == path)
				{
					_engine.Correction.Set(profile);
				}
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
				App.Diagnose("Headphone correction download failed: " + ex.Message);
				if (_headphonePath == path)
				{
					_headphonePath = null; // tried again on the next settings change
				}
			}
		});
	}

	private async Task LevelWhenAnalysedAsync(Deck deck)
	{
		TrackAnalysis? analysis = await _analyzer.GetAsync(deck.Track.Id);
		_ui.Post(delegate
		{
			if (Levelling && !_disposed && (deck == _main || deck == _mix?.In))
			{
				deck.SetLevel(AutomixPlanner.LevelGainDb(analysis, _settings.NormalizeVolume));
			}
		});
	}

	public Task PauseAsync()
	{
		// a transition is not resumed half-way: pausing finishes it
		StopOutgoing(0.01);
		if (_mix != null && !_mix.Switched)
		{
			CancelMix();
		}
		if (_main != null)
		{
			_main.SetPaused(true);
			SetState(PlayerState.Paused);
		}
		else if (State == PlayerState.Loading)
		{
			_openPaused = true;
			SetState(PlayerState.Paused);
		}
		return Task.CompletedTask;
	}

	public Task ResumeAsync()
	{
		CancelFade();
		_openPaused = false;
		if (_main != null)
		{
			_main.SetPaused(false);
			_engine.EnsureOutput();
			SetState(PlayerState.Playing);
		}
		else if (State == PlayerState.Paused)
		{
			// still loading: it plays once it opens
			SetState(PlayerState.Loading);
		}
		return Task.CompletedTask;
	}

	public Task SeekAsync(TimeSpan position)
	{
		Deck? main = _main;
		if (main == null)
		{
			return Task.CompletedTask;
		}
		StopOutgoing(0.12);
		if (_mix != null && !_mix.Switched)
		{
			CancelMix();
		}
		_gaveUp = null;
		double length = main.Length > 0 ? main.Length : Duration.TotalSeconds;
		double target = Math.Max(0, position.TotalSeconds);
		if (length > 1)
		{
			target = Math.Min(target, length - 0.5);
		}
		main.Seek(target);
		_endHandled = false;
		Position = TimeSpan.FromSeconds(target);
		this.PositionChanged?.Invoke(this, EventArgs.Empty);
		App.Diagnose($"Seek to {target:0.0}s");
		return Task.CompletedTask;
	}

	public Task SetVolumeAsync(double volume)
	{
		_engine.SetVolume(volume);
		App.Diagnose($"Volume {volume:0.00}");
		return Task.CompletedTask;
	}

	public void SetUpcoming(Track? next)
	{
		_upcoming = next;
		if (next != null && !next.IsDemo)
		{
			_ = PrefetchAsync(next.Id);
		}
		if (_mix != null && !_mix.Switched && (next == null || next.Id != _mix.Next.Id))
		{
			CancelMix();
		}
	}

	private void OnTick()
	{
		if (_disposed)
		{
			return;
		}
		Deck? main = _main;
		if (main != null)
		{
			TimeSpan lastPosition = Position;
			TimeSpan lastDuration = Duration;
			Position = TimeSpan.FromSeconds(main.PlayedTime);
			if (main.Length > 0)
			{
				Duration = TimeSpan.FromSeconds(main.Length);
			}
			if (main.TakeFirstAudio() && State == PlayerState.Loading)
			{
				App.Diagnose($"Load timing {main.Track.Id}: first sound after {_loadWatch?.ElapsedMilliseconds} ms");
				SetState(PlayerState.Playing);
			}
			SlowNetTick(main);
			main = _main;
			if (main == null)
			{
				_engine.Maintain();
				return;
			}
			if (main.HasError && State != PlayerState.Error && _retries < 2)
			{
				_retries++;
				App.Diagnose($"Audio error for {main.Track.Id} at {main.PlayedTime:0.0}s, reopening with a fresh address (try {_retries})");
				_streams.Forget(main.Track.Id);
				CancelMix();
				_ = ReopenAsync(main);
			}
			else if (main.HasError && State != PlayerState.Error)
			{
				App.Diagnose($"Audio error for {main.Track.Id}");
				_streams.Forget(main.Track.Id);
				CancelMix();
				Fail(L.T("Não foi possível reproduzir o áudio desta faixa. Tente novamente ou escolha outra música."));
			}
			else if (main.Drained && !_endHandled && State != PlayerState.Error)
			{
				_endHandled = true;
				if (main.PlayedTime < 1.0 && Duration > TimeSpan.FromSeconds(5.0) && _retries < 2)
				{
					_retries++;
					App.Diagnose($"Stream of {main.Track.Id} ended before starting, reopening with a fresh address (try {_retries})");
					_streams.Forget(main.Track.Id);
					_ = ReopenAsync(main);
				}
				else if (main.PlayedTime < 1.0 && Duration > TimeSpan.FromSeconds(5.0))
				{
					Fail(L.T("O fluxo de áudio terminou antes de começar. Tente novamente ou escolha outra música."));
				}
				else if (!main.Track.IsLocal && main.Length - main.PlayedTime > 10.0 && _retries < 2)
				{
					// the connection was cut, not the song over: on from here instead of skipping to the next
					_retries++;
					App.Diagnose($"Stream of {main.Track.Id} was cut at {main.PlayedTime:0.0} of {main.Length:0.0}s, reopening with a fresh address (try {_retries})");
					_streams.Forget(main.Track.Id);
					CancelMix();
					_ = ReopenAsync(main);
				}
				else if (!main.Track.IsLocal && main.Length - main.PlayedTime > 10.0)
				{
					// cut again and again: it is the internet, so it stays on this song
					Fail(L.T("Sem conexão com o YouTube. Confira sua internet."), retryAfter: TimeSpan.FromSeconds(30));
				}
				else
				{
					SetState(PlayerState.Ended);
					_armNext = _settings.ShowMode;
					this.TrackEnded?.Invoke(this, EventArgs.Empty);
				}
			}
			// only when something moved: while paused or loading the bar, overlay and status have nothing to redraw
			if (Position != lastPosition || Duration != lastDuration)
			{
				this.PositionChanged?.Invoke(this, EventArgs.Empty);
			}
		}
		else
		{
			MusicFirst.Now = State == PlayerState.Loading;
		}
		AutomixTick();
		GlideTick();
		_engine.Maintain();
		if (_cueEngine != null)
		{
			if (_cueDeck != null && (_cueDeck.Drained || _cueDeck.HasError))
			{
				StopCue();
			}
			_cueEngine.Maintain();
		}
	}

	/// <summary>
	/// A crowded network: the song that runs dry (or takes long to start) shows as loading instead of silently standing
	/// still, and goes on from the same point in the light stream, whose address came with the other one.
	/// </summary>
	private void SlowNetTick(Deck main)
	{
		long now = Environment.TickCount64;
		bool opening = State == PlayerState.Loading && !main.Dry;
		bool dry = main.Dry && !main.JustMoved && State is PlayerState.Playing or PlayerState.Loading;
		if (main.Track.IsLocal || !(opening || dry))
		{
			_drySince = 0;
		}
		else if (_drySince == 0)
		{
			_drySince = now;
		}
		long waiting = _drySince == 0 ? 0 : now - _drySince;
		if (main.Dry && State == PlayerState.Playing && waiting > 600)
		{
			App.Diagnose($"Ran dry at {main.PlayedTime:0.0}s");
			_streams.NoteSlow("the song ran dry");
			SetState(PlayerState.Loading);
		}
		else if (State == PlayerState.Loading && !main.Dry && main.Flowing)
		{
			SetState(PlayerState.Playing);
		}
		if (!_mainLight && State == PlayerState.Loading && waiting > (main.Dry ? 1000 : 4000) && _streams.KnowsLight(main.Track.Id))
		{
			_streams.NoteSlow("the song didn't come");
			App.Diagnose($"Going on from {main.PlayedTime:0.0}s in the light stream");
			_mainLight = true;
			CancelMix();
			_ = ReopenAsync(main);
			return;
		}
		MusicFirst.Now = !main.Track.IsLocal && (State == PlayerState.Loading || (_streams.SlowNet && State == PlayerState.Playing && !main.AllRead));
	}

	private void AutomixTick()
	{
		MixSession? mix = _mix;
		if (mix != null && mix.Switched)
		{
			// a transition is running: wait for it to finish
			if (_outgoing == null || mix.Link!.IsFinished(_engine.Frame) || _outgoing.Drained || _outgoing.HasError)
			{
				StopOutgoing(0.05);
				mix.In!.Link = null;
				if (Math.Abs(mix.In.CurrentRate - 1) > 1e-4)
				{
					_glide = mix.In;
				}
				_mix = null;
				App.Diagnose("Automix: transition finished");
			}
			return;
		}
		Deck? main = _main;
		Track? next = _upcoming;
		if (!_settings.AutomixEnabled || _settings.ShowMode || main == null || next == null || main.HasError || next.Id == main.Track.Id || (State != PlayerState.Playing && mix?.In == null))
		{
			if (mix != null)
			{
				CancelMix();
			}
			return;
		}
		double duration = Duration.TotalSeconds;
		if (duration < 30 || (_gaveUp is { } gave && gave.From == main && gave.Next == next.Id))
		{
			return;
		}
		if (mix == null || mix.Next.Id != next.Id || mix.From != main)
		{
			CancelMix();
			mix = _mix = new MixSession(main, next)
			{
				AnalysisA = _analyzer.GetAsync(main.Track.Id),
				AnalysisB = _analyzer.GetAsync(next.Id),
				Url = _streams.GetAudioUrlAsync(next.Id, CancellationToken.None, ahead: true)
			};
		}
		double played = main.PlayedTime;
		if (mix.Plan == null)
		{
			bool analysed = mix.AnalysisA!.IsCompleted && mix.AnalysisB!.IsCompleted;
			if (!analysed && duration - played > 25)
			{
				return;
			}
			TrackAnalysis? a = mix.AnalysisA.IsCompletedSuccessfully ? mix.AnalysisA.Result : null;
			TrackAnalysis? b = mix.AnalysisB!.IsCompletedSuccessfully ? mix.AnalysisB.Result : null;
			mix.Plan = AutomixPlanner.Plan(a, duration, b, _settings.AutomixLength);
			App.Diagnose("Automix plan: " + mix.Plan.Summary);
		}
		MixPlan plan = mix.Plan;
		if (mix.In == null)
		{
			if (played < plan.PrerollAt || State != PlayerState.Playing)
			{
				return;
			}
			if (played > plan.MixStartA + 1.5 || (mix.Url!.IsCompleted && !mix.Url.IsCompletedSuccessfully))
			{
				GiveUp(mix, "the next track was not ready in time");
				return;
			}
			if (!mix.Url!.IsCompletedSuccessfully || !_vlc.IsCompletedSuccessfully)
			{
				return;
			}
			double startAt = plan.PrerollFromStart ? 0 : Math.Max(0, plan.StartB - 1.5);
			var incoming = new Deck(_vlc.Result, next, mix.Url.Result, startAt, plan.RateB)
			{
				SkipTo = plan.StartB
			};
			TrackAnalysis? b = mix.AnalysisB!.IsCompletedSuccessfully ? mix.AnalysisB.Result : null;
			incoming.SetLevel(AutomixPlanner.LevelGainDb(b, _settings.NormalizeVolume));
			var link = new MixLink
			{
				Out = main,
				In = incoming,
				TriggerAt = plan.MixStartA,
				LengthFrames = (long)(plan.Length * AudioEngine.SampleRate),
				SwapFrames = (long)(plan.SwapAfter * AudioEngine.SampleRate),
				SwapRampFrames = (long)(plan.SwapRamp * AudioEngine.SampleRate)
			};
			incoming.Link = link;
			main.Link = link;
			mix.In = incoming;
			mix.Link = link;
			_engine.Add(incoming);
			incoming.Play();
			App.Diagnose($"Automix: preparing {next.Id} at {played:0.0}s (B from {plan.StartB:0.00}s, rate {plan.RateB:0.000})");
			return;
		}
		if (mix.Link!.Started)
		{
			// the audio thread has started the next track: it is now the current one
			mix.Switched = true;
			_outgoing = main;
			_main = mix.In;
			_endHandled = false;
			_retries = 0;
			Duration = next.Duration ?? Duration;
			App.Diagnose($"Automix: mixing into {next.Id} at {played:0.00}s of the previous track (engine frame {mix.Link.StartFrame}, {plan.Length:0.00}s, bass swap at +{plan.SwapAfter:0.00}s)");
			this.AdvancedToUpcoming?.Invoke(this, next);
			return;
		}
		if (mix.In.HasError || played > plan.MixStartA + 3)
		{
			GiveUp(mix, mix.In.HasError ? "the next track failed to load" : "the next track did not start in time");
		}
	}

	private void GiveUp(MixSession mix, string why)
	{
		App.Diagnose("Automix: plain transition, " + why);
		_gaveUp = (mix.From, mix.Next.Id);
		CancelMix();
	}

	/// <summary>After a tempo-matched mix, the new track slowly goes back to its own tempo.</summary>
	private void GlideTick()
	{
		Deck? deck = _glide;
		if (deck == null)
		{
			return;
		}
		if (deck != _main || deck.Stopping)
		{
			_glide = null;
			return;
		}
		if (DateTime.UtcNow - _lastGlide < TimeSpan.FromSeconds(0.5))
		{
			return;
		}
		_lastGlide = DateTime.UtcNow;
		double rate = deck.CurrentRate;
		double next = Math.Abs(rate - 1) <= 0.004 ? 1 : rate + Math.Sign(1 - rate) * 0.004;
		deck.SetRate(next);
		if (next == 1)
		{
			_glide = null;
		}
	}

	private void CancelMix()
	{
		MixSession? mix = _mix;
		_mix = null;
		if (mix == null || mix.Switched)
		{
			return;
		}
		if (mix.In != null)
		{
			mix.In.Stop(0);
			mix.In.Link = null;
		}
		if (mix.From.Link == mix.Link)
		{
			mix.From.Link = null;
		}
	}

	private void StopOutgoing(double fade)
	{
		Deck? outgoing = _outgoing;
		_outgoing = null;
		if (outgoing != null)
		{
			outgoing.Stop(fade);
			if (_mix != null && _mix.Switched)
			{
				_mix.In!.Link = null;
				_mix = null;
			}
		}
	}

	private void SetState(PlayerState state)
	{
		if (State != state)
		{
			State = state;
			App.Diagnose($"Native audio state: {state}");
			this.StateChanged?.Invoke(this, state);
		}
	}

	private void Fail(string message, bool notAvailable = false, TimeSpan? retryAfter = null)
	{
		SetState(PlayerState.Error);
		this.Failed?.Invoke(this, new PlaybackFailure(message, IsNotEmbeddable: false, IsNotAvailable: notAvailable, RetryAfter: retryAfter));
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		_generation++;
		_timer.Stop();
		_engine.Dispose();
		_cueEngine?.Dispose();
		// LibVLC goes once the decks have stopped (they stop on the thread pool)
		_vlc.ContinueWith(async delegate(Task<LibVLC> t)
		{
			if (t.IsCompletedSuccessfully)
			{
				await Task.Delay(3000);
				t.Result.Dispose();
			}
		}, TaskScheduler.Default);
	}
}
