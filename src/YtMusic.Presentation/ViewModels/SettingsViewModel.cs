using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Localization;

namespace YtMusic.Presentation.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
	private readonly AppSettings _settings;

	private readonly ISettingsStore _store;

	private readonly IAuthProvider _auth;

	private string _message = "";

	public bool IsDemo { get; }

	/// <summary>Properties whose change must reach the audio engine.</summary>
	public static readonly HashSet<string> SoundProperties = new HashSet<string>
	{
		nameof(EqualizerEnabled), nameof(EqualizerPresetIndex), nameof(EqualizerBands), nameof(EqualizerLinkIndex), nameof(SpatialModeIndex), nameof(SpatialIntensity), nameof(AutomixEnabled), nameof(AutomixLengthIndex),
		nameof(NormalizeVolume), nameof(HeadphoneCorrectionEnabled), nameof(HeadphoneModel), nameof(DuckOnVoice), nameof(DuckAmount), nameof(HearingEnabled)
	};

	// ---------- Som e efeitos ----------

	public IReadOnlyList<string> EqualizerPresetNames { get; } = SoundOptions.Presets.Select(p => p.Name).ToList();

	public IReadOnlyList<string> EqualizerLinkNames { get; } = SoundOptions.EqualizerLinks.Select(c => c.Name).ToList();

	public int EqualizerLinkIndex
	{
		get
		{
			return SoundOptions.IndexOf(SoundOptions.EqualizerLinks, _settings.EqualizerLink);
		}
		set
		{
			if (value < 0 || value >= SoundOptions.EqualizerLinks.Count || value == EqualizerLinkIndex)
			{
				return;
			}
			_settings.EqualizerLink = SoundOptions.EqualizerLinks[value].Id;
			Save();
			OnPropertyChanged(nameof(EqualizerLinkIndex));
		}
	}

	public double[] EqualizerLinkWeights => SoundOptions.LinkWeights(_settings.EqualizerLink);

	public IReadOnlyList<string> SpatialModeNames { get; } = SoundOptions.SpatialModes.Select(c => c.Name).ToList();

	public IReadOnlyList<string> AutomixLengthNames { get; } = SoundOptions.AutomixLengths.Select(c => c.Name).ToList();

	public bool EqualizerEnabled
	{
		get
		{
			return _settings.EqualizerEnabled;
		}
		set
		{
			if (_settings.EqualizerEnabled != value)
			{
				_settings.EqualizerEnabled = value;
				Save();
				OnPropertyChanged(nameof(EqualizerEnabled));
			}
		}
	}

	public int EqualizerPresetIndex
	{
		get
		{
			return SoundOptions.PresetIndex(_settings.EqualizerPreset);
		}
		set
		{
			if (value < 0 || value >= SoundOptions.Presets.Count || value == EqualizerPresetIndex)
			{
				return;
			}
			SoundOptions.EqualizerPreset preset = SoundOptions.Presets[value];
			_settings.EqualizerPreset = preset.Id;
			if (preset.Id != SoundOptions.CustomPreset)
			{
				_settings.EqualizerBands = preset.Gains.ToArray();
			}
			// picking a preset means wanting to hear it
			_settings.EqualizerEnabled = _settings.EqualizerEnabled || preset.Id != "flat";
			Save();
			OnPropertyChanged(nameof(EqualizerPresetIndex));
			OnPropertyChanged(nameof(EqualizerBands));
			OnPropertyChanged(nameof(EqualizerEnabled));
		}
	}

	/// <summary>The ten gains in dB (read-only copy; change them with <see cref="SetBand"/>).</summary>
	public double[] EqualizerBands => SoundOptions.NormalizeBands(_settings.EqualizerBands);

	public void SetBand(int index, double db)
	{
		double[] bands = SoundOptions.NormalizeBands(_settings.EqualizerBands);
		if (index < 0 || index >= bands.Length)
		{
			return;
		}
		db = Math.Round(Math.Clamp(db, -12, 12) * 2) / 2;
		if (bands[index] == db)
		{
			return;
		}
		bands[index] = db;
		_settings.EqualizerBands = bands;
		_settings.EqualizerPreset = SoundOptions.CustomPreset;
		_settings.EqualizerEnabled = true;
		Save();
		OnPropertyChanged(nameof(EqualizerBands));
		OnPropertyChanged(nameof(EqualizerPresetIndex));
		OnPropertyChanged(nameof(EqualizerEnabled));
	}

	/// <summary>Several bands at once (a bar dragged with its neighbours following), to 0.1 dB.</summary>
	public void SetBands(double[] gains)
	{
		double[] bands = SoundOptions.NormalizeBands(gains);
		for (int i = 0; i < bands.Length; i++)
		{
			bands[i] = Math.Round(bands[i], 1);
		}
		if (bands.SequenceEqual(SoundOptions.NormalizeBands(_settings.EqualizerBands)))
		{
			return;
		}
		_settings.EqualizerBands = bands;
		_settings.EqualizerPreset = SoundOptions.CustomPreset;
		_settings.EqualizerEnabled = true;
		Save();
		OnPropertyChanged(nameof(EqualizerBands));
		OnPropertyChanged(nameof(EqualizerPresetIndex));
		OnPropertyChanged(nameof(EqualizerEnabled));
	}

	public void ResetEqualizer()
	{
		_settings.EqualizerPreset = "flat";
		_settings.EqualizerBands = new double[10];
		Save();
		OnPropertyChanged(nameof(EqualizerBands));
		OnPropertyChanged(nameof(EqualizerPresetIndex));
	}

	public int SpatialModeIndex
	{
		get
		{
			return SoundOptions.IndexOf(SoundOptions.SpatialModes, _settings.SpatialMode);
		}
		set
		{
			if (value >= 0 && value < SoundOptions.SpatialModes.Count && value != SpatialModeIndex)
			{
				_settings.SpatialMode = SoundOptions.SpatialModes[value].Id;
				Save();
				OnPropertyChanged(nameof(SpatialModeIndex));
				OnPropertyChanged(nameof(SpatialDescription));
			}
		}
	}

	public string SpatialDescription => _settings.SpatialMode switch
	{
		"wide" => L.T("Abre o estéreo para os lados e mantém o grave no centro. Bom em caixas de som e fones."),
		"room" => L.T("Coloca a música numa sala pequena, com as reflexões das paredes."),
		"headphones" => L.T("Para fone de ouvido: cada ouvido também escuta o outro lado, um pouco depois e mais abafado, como com caixas de som na sua frente. Tira o som de dentro da cabeça."),
		"voice-headphones" => L.T("Para fone de ouvido: a voz fica seca, nos dois ouvidos, colada na sua cabeça, como se o cantor estivesse com a boca no microfone. A banda abre em volta e fica um passo atrás, sem eco, como num fone fechado. A intensidade decide o quanto a voz cola. Funciona melhor em músicas com a voz no centro."),
		"voice-speakers" => L.T("Para duas caixas de som: a voz vem para a frente, seca e próxima, e a banda abre em volta e fica um pouco atrás. Fica melhor sentado no meio das caixas."),
		_ => L.T("O som chega como foi gravado."),
	};

	public double SpatialIntensity
	{
		get
		{
			return _settings.SpatialIntensity;
		}
		set
		{
			value = Math.Round(Math.Clamp(value, 0, 100));
			if (_settings.SpatialIntensity != value)
			{
				_settings.SpatialIntensity = value;
				Save();
				OnPropertyChanged(nameof(SpatialIntensity));
			}
		}
	}

	public bool HasHearingTest => _settings.HearingLeft != null && _settings.HearingRight != null;

	public bool HearingEnabled
	{
		get => _settings.HearingEnabled && HasHearingTest;
		set
		{
			if (_settings.HearingEnabled != value)
			{
				_settings.HearingEnabled = value;
				Save();
				OnPropertyChanged(nameof(HearingEnabled));
			}
		}
	}

	/// <summary>"Teste feito em 25/11/2026. Reforço nos agudos do ouvido direito." etc.</summary>
	public string HearingSummary
	{
		get
		{
			if (!HasHearingTest || _settings.HearingTestedAt == null)
			{
				return L.T("Você ainda não fez o teste. Leva uns 6 minutos, de fone, num lugar silencioso.");
			}
			var (l, r) = YtMusic.Core.Audio.HearingCompensation.Gains(_settings.HearingLeft, _settings.HearingRight);
			return L.T("Teste feito em ") + _settings.HearingTestedAt.Value.ToLocalTime().ToString("dd/MM/yyyy") + ". " + YtMusic.Core.Audio.HearingCompensation.Describe(l, r);
		}
	}

	public double[]? HearingLeft => _settings.HearingLeft;

	public double[]? HearingRight => _settings.HearingRight;

	/// <summary>Keeps a finished test and turns the adjustment on.</summary>
	public void SaveHearing(double[] left, double[] right)
	{
		_settings.HearingLeft = left;
		_settings.HearingRight = right;
		_settings.HearingTestedAt = DateTime.UtcNow;
		_settings.HearingEnabled = true;
		Save();
		OnPropertyChanged(nameof(HasHearingTest));
		OnPropertyChanged(nameof(HearingSummary));
		OnPropertyChanged(nameof(HearingEnabled));
	}

	public bool DuckOnVoice
	{
		get => _settings.DuckOnVoice;
		set
		{
			if (_settings.DuckOnVoice != value)
			{
				_settings.DuckOnVoice = value;
				Save();
				OnPropertyChanged(nameof(DuckOnVoice));
			}
		}
	}

	public double DuckAmount
	{
		get => _settings.DuckAmount;
		set
		{
			double v = Math.Clamp(Math.Round(value), 20, 90);
			if (_settings.DuckAmount != v)
			{
				_settings.DuckAmount = v;
				Save();
				OnPropertyChanged(nameof(DuckAmount));
			}
		}
	}

	public bool NormalizeVolume
	{
		get
		{
			return _settings.NormalizeVolume;
		}
		set
		{
			if (_settings.NormalizeVolume != value)
			{
				_settings.NormalizeVolume = value;
				Save();
				OnPropertyChanged(nameof(NormalizeVolume));
			}
		}
	}

	public bool HeadphoneCorrectionEnabled
	{
		get
		{
			return _settings.HeadphoneCorrectionEnabled;
		}
		set
		{
			if (_settings.HeadphoneCorrectionEnabled != value)
			{
				_settings.HeadphoneCorrectionEnabled = value;
				Save();
				OnPropertyChanged(nameof(HeadphoneCorrectionEnabled));
			}
		}
	}

	/// <summary>The headphone picked in "Correção do fone" (display name), or empty.</summary>
	public string HeadphoneModel => _settings.HeadphoneModel ?? "";

	public string HeadphoneStatus => string.IsNullOrEmpty(_settings.HeadphoneModel)
		? L.T("Nenhum fone escolhido. Digite a marca ou o modelo para buscar.")
		: L.T("Fone: ") + _settings.HeadphoneModel + L.T(". Curva do projeto AutoEQ, baixada uma vez e guardada no computador.");

	public void SetHeadphone(string? display, string? path)
	{
		_settings.HeadphoneModel = display;
		_settings.HeadphoneProfilePath = path;
		if (path != null)
		{
			_settings.HeadphoneCorrectionEnabled = true;
		}
		Save();
		OnPropertyChanged(nameof(HeadphoneModel));
		OnPropertyChanged(nameof(HeadphoneStatus));
		OnPropertyChanged(nameof(HeadphoneCorrectionEnabled));
	}

	public bool AutomixEnabled
	{
		get
		{
			return _settings.AutomixEnabled;
		}
		set
		{
			if (_settings.AutomixEnabled != value)
			{
				_settings.AutomixEnabled = value;
				Save();
				OnPropertyChanged(nameof(AutomixEnabled));
			}
		}
	}

	public int AutomixLengthIndex
	{
		get
		{
			return SoundOptions.IndexOf(SoundOptions.AutomixLengths, _settings.AutomixLength);
		}
		set
		{
			if (value >= 0 && value < SoundOptions.AutomixLengths.Count && value != AutomixLengthIndex)
			{
				_settings.AutomixLength = SoundOptions.AutomixLengths[value].Id;
				Save();
				OnPropertyChanged(nameof(AutomixLengthIndex));
			}
		}
	}

	public bool WindowGlowEnabled
	{
		get
		{
			return _settings.WindowGlowEnabled;
		}
		set
		{
			if (_settings.WindowGlowEnabled != value)
			{
				_settings.WindowGlowEnabled = value;
				Save();
				OnPropertyChanged(nameof(WindowGlowEnabled));
			}
		}
	}

	public bool UseTransparency
	{
		get
		{
			return _settings.UseTransparency;
		}
		set
		{
			if (_settings.UseTransparency != value)
			{
				_settings.UseTransparency = value;
				Save();
				OnPropertyChanged("UseTransparency");
			}
		}
	}

	private static readonly string[] LanguageIds = { "auto", "pt", "en" };

	/// <summary>"Automático (Windows)", "Português", "English": each language keeps its own name.</summary>
	public IReadOnlyList<string> LanguageNames { get; } = new[] { L.T("Automático (idioma do Windows)"), "Português (Brasil)", "English" };

	/// <summary>The app's language; it applies when Audial opens again.</summary>
	public int LanguageIndex
	{
		get
		{
			int i = System.Array.IndexOf(LanguageIds, _settings.Language ?? "auto");
			return i < 0 ? 0 : i;
		}
		set
		{
			if (value >= 0 && value < LanguageIds.Length && value != LanguageIndex)
			{
				_settings.Language = LanguageIds[value];
				Save();
				OnPropertyChanged(nameof(LanguageIndex));
			}
		}
	}

	public bool ReduceMotion
	{
		get
		{
			return _settings.ReduceMotion;
		}
		set
		{
			if (_settings.ReduceMotion != value)
			{
				_settings.ReduceMotion = value;
				Save();
				OnPropertyChanged("ReduceMotion");
			}
		}
	}

	public bool SearchSnow
	{
		get
		{
			return _settings.SearchSnow;
		}
		set
		{
			if (_settings.SearchSnow != value)
			{
				_settings.SearchSnow = value;
				Save();
				OnPropertyChanged(nameof(SearchSnow));
			}
		}
	}

	public bool PreferDataSaver
	{
		get
		{
			return _settings.PreferDataSaver;
		}
		set
		{
			if (_settings.PreferDataSaver != value)
			{
				_settings.PreferDataSaver = value;
				Save();
				OnPropertyChanged("PreferDataSaver");
			}
		}
	}

	public bool ShowExplicitVersions
	{
		get
		{
			return _settings.ShowExplicitVersions;
		}
		set
		{
			if (_settings.ShowExplicitVersions != value)
			{
				_settings.ShowExplicitVersions = value;
				Save();
				OnPropertyChanged("ShowExplicitVersions");
			}
		}
	}

	public bool DiscordPresenceEnabled
	{
		get
		{
			return _settings.DiscordPresenceEnabled;
		}
		set
		{
			if (_settings.DiscordPresenceEnabled != value)
			{
				_settings.DiscordPresenceEnabled = value;
				Save();
				OnPropertyChanged("DiscordPresenceEnabled");
			}
		}
	}

	public bool LiveOverlayEnabled
	{
		get
		{
			return _settings.LiveOverlayEnabled;
		}
		set
		{
			if (_settings.LiveOverlayEnabled != value)
			{
				_settings.LiveOverlayEnabled = value;
				Save();
				OnPropertyChanged("LiveOverlayEnabled");
			}
		}
	}

	public bool LiveAlertsEnabled
	{
		get => _settings.LiveAlertsEnabled;
		set
		{
			if (_settings.LiveAlertsEnabled != value)
			{
				_settings.LiveAlertsEnabled = value;
				Save();
				OnPropertyChanged("LiveAlertsEnabled");
			}
		}
	}

	public bool LiveOverlayChristmas
	{
		get => _settings.LiveOverlayChristmas;
		set
		{
			if (_settings.LiveOverlayChristmas != value)
			{
				_settings.LiveOverlayChristmas = value;
				Save();
				OnPropertyChanged("LiveOverlayChristmas");
			}
		}
	}

	/// <summary>0 = Audial, 1 = Neon Vice (index of the combo box).</summary>
	/// <summary>The overlay looks, in the order of the "Tema" list (the page knows the same names).</summary>
	private static readonly string[] OverlayThemes = { "audial", "vice", "vidro", "espaco", "rosas" };

	public int LiveOverlayThemeIndex
	{
		get => Array.IndexOf(OverlayThemes, _settings.LiveOverlayTheme) is int i and >= 0 ? i : 0;
		set
		{
			string theme = value >= 0 && value < OverlayThemes.Length ? OverlayThemes[value] : "audial";
			if (_settings.LiveOverlayTheme != theme)
			{
				_settings.LiveOverlayTheme = theme;
				Save();
				OnPropertyChanged("LiveOverlayThemeIndex");
			}
		}
	}

	public bool SongRequestsEnabled
	{
		get => _settings.SongRequestsEnabled;
		set
		{
			if (_settings.SongRequestsEnabled != value)
			{
				_settings.SongRequestsEnabled = value;
				Save();
				OnPropertyChanged("SongRequestsEnabled");
			}
		}
	}

	public string SongRequestBlockedWords
	{
		get => _settings.SongRequestBlockedWords;
		set
		{
			value = (value ?? "").Length > 4000 ? value!.Substring(0, 4000) : (value ?? "");
			if (_settings.SongRequestBlockedWords != value)
			{
				_settings.SongRequestBlockedWords = value;
				Save();
				OnPropertyChanged("SongRequestBlockedWords");
			}
		}
	}

	public bool SongRequestsNeedGift
	{
		get => _settings.SongRequestsNeedGift;
		set
		{
			if (_settings.SongRequestsNeedGift != value)
			{
				_settings.SongRequestsNeedGift = value;
				Save();
				OnPropertyChanged("SongRequestsNeedGift");
			}
		}
	}

	public string SongRequestGift
	{
		get => _settings.SongRequestGift;
		set
		{
			value = (value ?? "").Trim();
			value = value.Length > 60 ? value.Substring(0, 60) : value;
			if (_settings.SongRequestGift != value)
			{
				_settings.SongRequestGift = value;
				Save();
				OnPropertyChanged("SongRequestGift");
			}
		}
	}

	/// <summary>0 = TikFinity, 1 = Streamer.bot (index of the combo box).</summary>
	public int LiveAlertsSourceIndex
	{
		get => _settings.LiveAlertsSource == "streamerbot" ? 1 : 0;
		set
		{
			string source = value == 1 ? "streamerbot" : "tikfinity";
			if (_settings.LiveAlertsSource != source)
			{
				_settings.LiveAlertsSource = source;
				// each tool has its own usual port
				_settings.LiveAlertsPort = value == 1 ? 8080 : 21213;
				Save();
				OnPropertyChanged("LiveAlertsSourceIndex");
				OnPropertyChanged("LiveAlertsPort");
			}
		}
	}

	public double LiveAlertsPort
	{
		get => _settings.LiveAlertsPort;
		set
		{
			int port = double.IsNaN(value) ? 0 : (int)Math.Clamp(value, 1024, 65535);
			if (port != 0 && _settings.LiveAlertsPort != port)
			{
				_settings.LiveAlertsPort = port;
				Save();
				OnPropertyChanged("LiveAlertsPort");
			}
		}
	}

	public bool GameRadioEnabled
	{
		get => _settings.GameRadioEnabled;
		set
		{
			if (_settings.GameRadioEnabled != value)
			{
				_settings.GameRadioEnabled = value;
				Save();
				OnPropertyChanged("GameRadioEnabled");
			}
		}
	}

	public bool GameRadioMuteLocal
	{
		get => _settings.GameRadioMuteLocal;
		set
		{
			if (_settings.GameRadioMuteLocal != value)
			{
				_settings.GameRadioMuteLocal = value;
				Save();
				OnPropertyChanged("GameRadioMuteLocal");
			}
		}
	}

	public bool CabinModeEnabled
	{
		get => _settings.CabinModeEnabled;
		set
		{
			if (_settings.CabinModeEnabled != value)
			{
				_settings.CabinModeEnabled = value;
				Save();
				OnPropertyChanged("CabinModeEnabled");
			}
		}
	}

	/// <summary>Modo Cabine on/off for the camera: flip it (e.g. from a wheel button) when leaving the inside view.</summary>
	public bool CabinInside
	{
		get => _settings.CabinInside;
		set
		{
			if (_settings.CabinInside != value)
			{
				_settings.CabinInside = value;
				Save();
				OnPropertyChanged("CabinInside");
			}
		}
	}

	public bool CabinSpeakerTone
	{
		get => _settings.CabinSpeakerTone;
		set
		{
			if (_settings.CabinSpeakerTone != value)
			{
				_settings.CabinSpeakerTone = value;
				Save();
				OnPropertyChanged("CabinSpeakerTone");
			}
		}
	}

	public double GameRadioPort
	{
		get => _settings.GameRadioPort;
		set
		{
			int port = double.IsNaN(value) ? 0 : (int)Math.Clamp(value, 1024, 65535);
			if (port != 0 && _settings.GameRadioPort != port)
			{
				_settings.GameRadioPort = port;
				Save();
				OnPropertyChanged("GameRadioPort");
			}
		}
	}

	public string DiscordApplicationId
	{
		get
		{
			return _settings.DiscordApplicationId;
		}
		set
		{
			if (value == null)
			{
				value = "";
			}
			if (!(_settings.DiscordApplicationId == value))
			{
				_settings.DiscordApplicationId = value.Trim();
				Save();
				OnPropertyChanged("DiscordApplicationId");
			}
		}
	}

	public string PlayerName { get; }

	public IAsyncRelayCommand ForgetSessionCommand { get; }

	public bool ContinuePlaying
	{
		get
		{
			return _settings.ContinuePlaying;
		}
		set
		{
			if (_settings.ContinuePlaying != value)
			{
				_settings.ContinuePlaying = value;
				Save();
				if (!value)
				{
					_player.StopSuggestions();
				}
				OnPropertyChanged("ContinuePlaying");
			}
		}
	}

	public bool ContinueWithHits
	{
		get
		{
			return _settings.ContinueWithHits;
		}
		set
		{
			if (_settings.ContinueWithHits != value)
			{
				_settings.ContinueWithHits = value;
				Save();
				OnPropertyChanged("ContinueWithHits");
			}
		}
	}

	public bool MinimizeToTray
	{
		get
		{
			return _settings.MinimizeToTray;
		}
		set
		{
			if (_settings.MinimizeToTray != value)
			{
				_settings.MinimizeToTray = value;
				Save();
				OnPropertyChanged("MinimizeToTray");
			}
		}
	}

	public bool DemoMode
	{
		get
		{
			return _settings.DemoMode;
		}
		set
		{
			if (_settings.DemoMode != value)
			{
				_settings.DemoMode = value;
				Save();
				OnPropertyChanged("DemoMode");
				Message = L.T("Reinicie o aplicativo para aplicar a mudança de modo.");
			}
		}
	}

	public string Message
	{
		get
		{
			return _message;
		}
		private set
		{
			SetProperty(ref _message, value, "Message");
		}
	}

	private readonly PlayerViewModel _player;

	public SettingsViewModel(AppSettings settings, ISettingsStore store, IAuthProvider auth, PlayerViewModel player, bool isDemo)
	{
		_settings = settings;
		_store = store;
		_auth = auth;
		IsDemo = isDemo;
		_player = player;
		PlayerName = player.PlayerName;
		ForgetSessionCommand = new AsyncRelayCommand(ForgetSessionAsync);
	}

	public void Save()
	{
		_store.Save(_settings);
	}

	private async Task ForgetSessionAsync()
	{
		try
		{
			await _auth.SignOutAsync(CancellationToken.None);
			Message = L.T("Sessão apagada deste computador.");
		}
		catch (ProviderException ex)
		{
			Message = ex.Message;
		}
	}
}
