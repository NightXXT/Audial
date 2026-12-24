using YtMusic.Core.Localization;
namespace YtMusic.Core.Abstractions;

public sealed class AppSettings
{
	public bool MinimizeToTray { get; set; }

	public bool UseTransparency { get; set; } = true;


	public bool ReduceMotion { get; set; }

	/// <summary>"Neve na busca": snow falling inside the search boxes.</summary>
	public bool SearchSnow { get; set; } = true;

	public bool PreferDataSaver { get; set; }

	/// <summary>"Mostrar versões explícitas": where a song has an explicit and a clean version, the explicit one is shown and played.</summary>
	public bool ShowExplicitVersions { get; set; } = true;

	public double Volume { get; set; } = 0.8;

	/// <summary>Shuffle in the player bar.</summary>
	public bool ShuffleEnabled { get; set; }

	/// <summary>"Aleatório esperto": with shuffle on, suggestions like the list are mixed into it.</summary>
	public bool SmartShuffleEnabled { get; set; }

	/// <summary>Menu lateral encolhido: só os ícones (o botão ao lado do logo).</summary>
	public bool SidebarCompact { get; set; }

	/// <summary>"Continuar tocando": when the queue ends, similar songs keep playing.</summary>
	public bool ContinuePlaying { get; set; } = true;

	/// <summary>"Pedrada atrás da outra": continuing picks the hits youtube.com would autoplay (in the same style) instead of the taste profile's picks.</summary>
	public bool ContinueWithHits { get; set; } = true;

	/// <summary>Repeat in the player bar: "off", "all" (the queue) or "one" (the current track).</summary>
	public string RepeatMode { get; set; } = "off";

	/// <summary>The app's language: "auto" (follows Windows), "pt" or "en". Applied when the app opens.</summary>
	public string Language { get; set; } = "auto";


	/// <summary>The name last used in Ouvir junto (empty: "Convidado"). The Windows account name is never sent in its place.</summary>
	public string RoomName { get; set; } = "";

	public bool DiscordPresenceEnabled { get; set; }

	public string DiscordApplicationId { get; set; } = "";

	public bool LiveOverlayEnabled { get; set; }

	public string LiveOverlayId { get; set; } = "";

	/// <summary>Follow and gift alerts on the overlay, read from a local tool the streamer already runs.</summary>
	public bool LiveAlertsEnabled { get; set; }

	/// <summary>Christmas decorations on the overlay (lights and a Santa hat), shown only from Nov 12 to Jan 6.</summary>
	public bool LiveOverlayChristmas { get; set; } = true;

	/// <summary>The overlay's look: "audial" (the usual card) or "vice" (Neon Vice, a Miami sunset in neon).</summary>
	public string LiveOverlayTheme { get; set; } = "audial";

	/// <summary>The styles the person picked in "O que você curte?" (ids of HomeGenres); they shape "Em alta".</summary>
	public System.Collections.Generic.List<string> FavoriteGenres { get; set; } = new System.Collections.Generic.List<string>();

	/// <summary>"O que você curte?" was answered or set aside, so the home stops asking.</summary>
	public bool GenresAsked { get; set; }

	/// <summary>"tikfinity" (its local WebSocket) or "streamerbot" (Fetch URL into a local address of the app).</summary>
	public string LiveAlertsSource { get; set; } = "tikfinity";

	public int LiveAlertsPort { get; set; } = 21213;

	/// <summary>"Rádio Audial": MP3 stream of what plays, on 127.0.0.1, for the ETS2/ATS radio.</summary>
	public bool GameRadioEnabled { get; set; }

	public int GameRadioPort { get; set; } = 8642;

	/// <summary>Silences the PC output while the game is tuned in, so the song is not heard twice.</summary>
	public bool GameRadioMuteLocal { get; set; } = true;

	/// <summary>"Modo Cabine": reacts to ETS2/ATS telemetry (pause, ignition, speed) through the Audial plugin.</summary>
	public bool CabinModeEnabled { get; set; }

	/// <summary>Cabin speaker tone on the Audial sound while the truck is running (Modo Cabine).</summary>
	public bool CabinSpeakerTone { get; set; }

	/// <summary>Modo Cabine "inside the cab" (camera inside): cabin tone and speed compensation apply. Remembered.</summary>
	public bool CabinInside { get; set; } = true;

	/// <summary>Modo Cabine wheel/joystick buttons (Raw Input): "VID:PID#button#device name", or null.</summary>
	public string? WheelButtonNext { get; set; }

	public string? WheelButtonPrevious { get; set; }

	public string? WheelButtonPlayPause { get; set; }

	/// <summary>Flips <see cref="CabinInside"/> (pressed when leaving the inside camera).</summary>
	public string? WheelButtonCabin { get; set; }

	/// <summary>Song requests from the live chat ("!musica name"), read from the same source as the alerts.</summary>
	public bool SongRequestsEnabled { get; set; }

	/// <summary>Comma-separated words that refuse a request (title, artist, album or what was typed).</summary>
	public string SongRequestBlockedWords { get; set; } = DefaultBlockedWords;

	/// <summary>Only who sent a gift (or a Super Chat, bits) may ask for a song: one gift, one request.</summary>
	public bool SongRequestsNeedGift { get; set; }

	/// <summary>The gift that pays for a request ("Rose"); empty means any gift.</summary>
	public string SongRequestGift { get; set; } = "";

	/// <summary>Default blocked words: explicit funk and lyrics, memes and edited versions. Editable in the settings; empty means no filter.</summary>
	public const string DefaultBlockedWords = "funk, putaria, proibidão, mandelão, tamborzão, bruxaria, automotivo, montagem, mtg, mc, " +
		"safada, safadinha, novinha, sentada, sentar, xereca, buceta, piroca, puta, porra, caralho, foder, transar, " +
		"meme, paródia, zueira, zoeira, trolagem, earrape, ear rape, bass boosted, acelerada, acelerado, sped up, slowed, 8d";



	public bool DemoMode { get; set; }


	// ---- Som e efeitos (ids in SoundOptions) ----

	public bool EqualizerEnabled { get; set; }

	public string EqualizerPreset { get; set; } = "flat";

	/// <summary>Ten gains in dB, 31 Hz to 16 kHz.</summary>
	public double[] EqualizerBands { get; set; } = new double[10];

	/// <summary>How the other bars follow a dragged one (ids in SoundOptions.EqualizerLinks).</summary>
	public string EqualizerLink { get; set; } = "free";

	public string SpatialMode { get; set; } = "off";

	/// <summary>0–100.</summary>
	public double SpatialIntensity { get; set; } = 60;

	public bool AutomixEnabled { get; set; }

	/// <summary>"Volume igual entre as músicas": every track is brought to about -14 LUFS.</summary>
	public bool NormalizeVolume { get; set; } = true;

	/// <summary>Bring the music down while a voice or call app (Discord, Teams…) is playing sound.</summary>
	public bool DuckOnVoice { get; set; }

	/// <summary>How much to bring it down, in percent (60 = the music at 40 %).</summary>
	public double DuckAmount { get; set; } = 60;

	/// <summary>"Som ajustado pra você": apply the boosts from the hearing test.</summary>
	public bool HearingEnabled { get; set; }

	/// <summary>Hearing test thresholds in dBFS per test frequency (250 Hz – 8 kHz), left ear; null before the first test.</summary>
	public double[]? HearingLeft { get; set; }

	public double[]? HearingRight { get; set; }

	public System.DateTime? HearingTestedAt { get; set; }

	/// <summary>"Correção do fone": apply the AutoEQ curve of <see cref="HeadphoneProfilePath"/>.</summary>
	public bool HeadphoneCorrectionEnabled { get; set; }

	/// <summary>What the user picked, as shown ("Sennheiser HD 650 — oratory1990").</summary>
	public string? HeadphoneModel { get; set; }

	/// <summary>Folder of the curve inside AutoEQ's results ("oratory1990/over-ear/Sennheiser HD 650").</summary>
	public string? HeadphoneProfilePath { get; set; }

	public string AutomixLength { get; set; } = "auto";

	/// <summary>The glow in the player bar and on Tocando agora.</summary>
	public bool WindowGlowEnabled { get; set; } = true;

	/// <summary>Accent colour: a theme id ("audial", "oceano"…), "capa" (follows the cover) or "#RRGGBB".</summary>
	public string AccentTheme { get; set; } = "audial";

	/// <summary>Background: "obsidiana", "tingido" (tinted with the accent) or "preto".</summary>
	public string BackgroundStyle { get; set; } = "obsidiana";

	// ---------- Mesa de som e DJ ----------

	/// <summary>Where the sound goes: a WASAPI endpoint id, or null for the Windows default (follows it when it changes).</summary>
	public string? OutputDeviceId { get; set; }

	/// <summary>"shared" (normal), "exclusive" (WASAPI exclusive, less delay, only Audial on that device) or "asio".</summary>
	public string OutputMode { get; set; } = "shared";

	/// <summary>ASIO driver name (as in HKLM\SOFTWARE\ASIO), for OutputMode "asio".</summary>
	public string? AsioDriver { get; set; }

	/// <summary>First ASIO output channel (0 = outputs 1-2, 2 = outputs 3-4…).</summary>
	public int AsioChannel { get; set; }

	/// <summary>"Som direto para a mesa": no equaliser, spatial sound, corrections or limiter; the mixer does the rest.</summary>
	public bool CleanOutput { get; set; }

	/// <summary>"Modo show": no Automix, and at the end of each track the next one waits, ready, for Play.</summary>
	public bool ShowMode { get; set; }

	/// <summary>Seconds of "Fade e parar".</summary>
	public double ShowFadeSeconds { get; set; } = 3;

	/// <summary>Headphones for "Pré-escuta" (the next track before it goes out): a WASAPI endpoint id.</summary>
	public string? CueDeviceId { get; set; }

	/// <summary>Pré-escuta volume, 0–1.</summary>
	public double CueVolume { get; set; } = 0.8;

	public bool MidiEnabled { get; set; }

	/// <summary>MIDI input (DJ controller) by name; null = the first one found.</summary>
	public string? MidiDevice { get; set; }

	/// <summary>Action → control ("note:ch:n" or "cc:ch:n"), learned in Settings.</summary>
	public System.Collections.Generic.Dictionary<string, string> MidiMap { get; set; } = new System.Collections.Generic.Dictionary<string, string>();
}
