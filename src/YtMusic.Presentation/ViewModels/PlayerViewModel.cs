using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Core.Localization;

namespace YtMusic.Presentation.ViewModels;

public sealed class PlayerViewModel : ObservableObject
{
	private readonly PlaybackCoordinator _playback;

	private readonly IUiDispatcher _ui;

	private readonly AppSettings _settings;

	private bool _updatingFromPlayer;

	private bool _isSeeking;

	private double _positionSeconds;

	private double _durationSeconds = 1.0;

	private double _volume;

	private PlayerState _state;

	public IAsyncRelayCommand PlayPauseCommand { get; }

	public IAsyncRelayCommand NextCommand { get; }

	public IAsyncRelayCommand PreviousCommand { get; }

	public IRelayCommand ShuffleCommand { get; }

	/// <summary>Cycles repeat: off, the queue, the current track.</summary>
	public IRelayCommand RepeatCommand { get; }

	public bool IsShuffleOn => _playback.Shuffle;

	public bool IsRepeatOn => _playback.Repeat != RepeatMode.Off;

	/// <summary>Segoe Fluent icon: "repeat" or "repeat one" (with the 1).</summary>
	public string RepeatGlyph => _playback.Repeat == RepeatMode.One ? "" : "";

	/// <summary>Shuffle with suggestions mixed in ("Aleatório esperto").</summary>
	public bool IsSmartShuffleOn => _playback.Shuffle && _playback.SmartShuffle;

	public string ShuffleLabel => !_playback.Shuffle ? L.T("Ordem aleatória: desligada") : (_playback.SmartShuffle ? L.T("Aleatório esperto: com sugestões") : L.T("Ordem aleatória: ligada"));

	public string RepeatLabel => _playback.Repeat switch
	{
		RepeatMode.All => L.T("Repetir: fila"),
		RepeatMode.One => L.T("Repetir: esta música"),
		_ => L.T("Repetir: desligado")
	};

	public PlaybackCoordinator Playback => _playback;

	public Track? CurrentTrack => _playback.CurrentTrack;

	public bool HasTrack => (object)CurrentTrack != null;

	public string Title => CurrentTrack?.Title ?? L.T("Nada tocando");

	public string Artist => CurrentTrack?.Artist ?? "";

	public string Album => CurrentTrack?.Album ?? "";

	public string? ArtworkUrl => CurrentTrack?.ArtworkUrl;

	public bool IsDemoTrack => CurrentTrack?.IsDemo ?? false;

	/// <summary>Where the queue came from.</summary>
	public PlaySource? Source => _playback.Source;

	public bool HasSource => _playback.Source != null && HasTrack;

	/// <summary>"Tocando da playlist Músicas pra estudar" (player bar).</summary>
	public string SourceText => _playback.Source is PlaySource s ? L.T("Tocando ") + s.Phrase : "";

	/// <summary>"TOCANDO DA PLAYLIST MÚSICAS PRA ESTUDAR" or "TOCANDO AGORA" (Tocando agora).</summary>
	public string SourceKicker => _playback.Source is PlaySource s ? (L.T("Tocando ") + s.Phrase).ToUpperInvariant() : L.T("TOCANDO AGORA");

	public PlayerState State => _state;

	public bool IsPlaying => _state == PlayerState.Playing;

	public bool IsLoading => _state == PlayerState.Loading;

	public string PlayerName => _playback.Player.Name;

	public double DurationSeconds
	{
		get
		{
			return _durationSeconds;
		}
		private set
		{
			SetProperty(ref _durationSeconds, value, "DurationSeconds");
		}
	}

	public double PositionSeconds
	{
		get
		{
			return _positionSeconds;
		}
		set
		{
			if (SetProperty(ref _positionSeconds, value, "PositionSeconds"))
			{
				RaiseTimeTexts();
				if (!_updatingFromPlayer)
				{
					_playback.SeekAsync(TimeSpan.FromSeconds(value));
				}
			}
		}
	}

	public double Volume
	{
		get
		{
			return _volume * 100.0;
		}
		set
		{
			double num = Math.Clamp(value / 100.0, 0.0, 1.0);
			if (!(Math.Abs(num - _volume) < 0.001))
			{
				_volume = num;
				_settings.Volume = num;
				OnPropertyChanged(L.T("Volume"));
				_playback.SetVolumeAsync(num);
			}
		}
	}

	public string ElapsedText => HasTrack ? Format(TimeSpan.FromSeconds(_positionSeconds)) : "0:00";

	public string DurationText => HasTrack ? Format(TimeSpan.FromSeconds(_durationSeconds)) : "0:00";

	public string PositionText
	{
		get
		{
			if (!HasTrack)
			{
				return "0:00 / 0:00";
			}
			return Format(TimeSpan.FromSeconds(_positionSeconds)) + " / " + Format(TimeSpan.FromSeconds(_durationSeconds));
		}
	}

	public event EventHandler<string>? ErrorRaised;

	public PlayerViewModel(PlaybackCoordinator playback, IUiDispatcher ui, AppSettings settings)
	{
		_playback = playback;
		_ui = ui;
		_settings = settings;
		_volume = settings.Volume;
		PlayPauseCommand = new AsyncRelayCommand(_playback.TogglePlayPauseAsync);
		NextCommand = new AsyncRelayCommand(_playback.NextAsync);
		PreviousCommand = new AsyncRelayCommand(_playback.PreviousAsync);
		_playback.KeepsGoing = () => _settings.ContinuePlaying;
		// recommendations off: smart shuffle (which mixes suggestions in) stays off too
		_playback.SmartShuffle = settings.SmartShuffleEnabled && settings.ContinuePlaying;
		_playback.Shuffle = settings.ShuffleEnabled;
		_playback.Repeat = settings.RepeatMode switch
		{
			"all" => RepeatMode.All,
			"one" => RepeatMode.One,
			_ => RepeatMode.Off
		};
		ShuffleCommand = new RelayCommand(delegate
		{
			// off → shuffle → smart shuffle (with suggestions) → off
			if (!_playback.Shuffle)
			{
				_playback.SmartShuffle = false;
				_playback.Shuffle = true;
			}
			else if (!_playback.SmartShuffle && _settings.ContinuePlaying)
			{
				_playback.SmartShuffle = true;
			}
			else
			{
				_playback.SmartShuffle = false;
				_playback.Shuffle = false;
			}
		});
		RepeatCommand = new RelayCommand(delegate
		{
			_playback.Repeat = _playback.Repeat switch
			{
				RepeatMode.Off => RepeatMode.All,
				RepeatMode.All => RepeatMode.One,
				_ => RepeatMode.Off
			};
		});
		_playback.ModesChanged += delegate
		{
			_settings.ShuffleEnabled = _playback.Shuffle;
			_settings.SmartShuffleEnabled = _playback.SmartShuffle;
			_settings.RepeatMode = _playback.Repeat switch
			{
				RepeatMode.All => "all",
				RepeatMode.One => "one",
				_ => "off"
			};
			_ui.Post(delegate
			{
				OnPropertyChanged("IsShuffleOn");
				OnPropertyChanged("IsSmartShuffleOn");
				OnPropertyChanged("IsRepeatOn");
				OnPropertyChanged("RepeatGlyph");
				OnPropertyChanged("ShuffleLabel");
				OnPropertyChanged("RepeatLabel");
			});
		};
		_playback.CurrentTrackChanged += delegate
		{
			_ui.Post(RefreshTrack);
		};
		_playback.SourceChanged += delegate
		{
			_ui.Post(delegate
			{
				OnPropertyChanged(nameof(Source));
				OnPropertyChanged(nameof(HasSource));
				OnPropertyChanged(nameof(SourceText));
				OnPropertyChanged(nameof(SourceKicker));
			});
		};
		_playback.PlaybackError += delegate(object? _, string msg)
		{
			string msg2 = msg;
			_ui.Post(delegate
			{
				this.ErrorRaised?.Invoke(this, msg2);
			});
		};
		_playback.Player.StateChanged += delegate(object? _, PlayerState s)
		{
			_ui.Post(delegate
			{
				_state = s;
				OnPropertyChanged("IsPlaying");
				OnPropertyChanged("IsLoading");
				OnPropertyChanged("State");
				RefreshPosition();
			});
		};
		_playback.Player.PositionChanged += delegate
		{
			_ui.Post(RefreshPosition);
		};
		_playback.SetVolumeAsync(_volume);
	}

	/// <summary>"Continuar tocando" turned off: smart shuffle goes back to plain shuffle and the suggestions
	/// already queued ahead leave (the one playing finishes).</summary>
	public void StopSuggestions()
	{
		_playback.SmartShuffle = false;
		_playback.RemoveSuggestionsAhead();
	}

	public void BeginSeeking()
	{
		_isSeeking = true;
	}

	public async Task SeekToAsync(double seconds)
	{
		double value = Math.Clamp(double.IsFinite(seconds) ? seconds : 0.0, 0.0, Math.Max(0.0, DurationSeconds));
		try
		{
			await _playback.SeekAsync(TimeSpan.FromSeconds(value));
		}
		finally
		{
			_isSeeking = false;
			RefreshPosition();
		}
	}

	/// <summary>True while the user holds a progress bar: the bar stops following the player until the seek lands.</summary>
	public bool IsSeeking => _isSeeking;

	public static string Format(TimeSpan t)
	{
		if (!(t.TotalHours >= 1.0))
		{
			return t.ToString("m\\:ss");
		}
		return t.ToString("h\\:mm\\:ss");
	}

	private void RefreshTrack()
	{
		_isSeeking = false;
		OnPropertyChanged("CurrentTrack");
		OnPropertyChanged("HasTrack");
		OnPropertyChanged(nameof(HasSource));
		OnPropertyChanged("Title");
		OnPropertyChanged("Artist");
		OnPropertyChanged("Album");
		OnPropertyChanged("ArtworkUrl");
		OnPropertyChanged("IsDemoTrack");
		RefreshPosition();
	}

	private void RefreshPosition()
	{
		if (_isSeeking)
		{
			return;
		}
		_updatingFromPlayer = true;
		try
		{
			double totalSeconds = _playback.Player.Duration.TotalSeconds;
			DurationSeconds = ((totalSeconds > 0.0) ? totalSeconds : (CurrentTrack?.Duration?.TotalSeconds).GetValueOrDefault(1.0));
			PositionSeconds = Math.Min(_playback.Player.Position.TotalSeconds, DurationSeconds);
			RaiseTimeTexts();
		}
		finally
		{
			_updatingFromPlayer = false;
		}
	}

	private string? _lastElapsed;

	private string? _lastDuration;

	/// <summary>The time labels change once a second, not on every position report: only then are they redrawn.</summary>
	private void RaiseTimeTexts()
	{
		string elapsed = ElapsedText;
		string duration = DurationText;
		if (elapsed == _lastElapsed && duration == _lastDuration)
		{
			return;
		}
		_lastElapsed = elapsed;
		_lastDuration = duration;
		OnPropertyChanged("PositionText");
		OnPropertyChanged("ElapsedText");
		OnPropertyChanged("DurationText");
	}
}
