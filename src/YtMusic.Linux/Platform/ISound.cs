using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;

namespace YtMusic.Linux.Platform;

/// <summary>
/// O que as telas do Linux pedem do player além do <see cref="IPlayer"/>: o selo de qualidade, o equalizador, o
/// resto do "Som e efeitos" e a saída de som. Tem dois: o motor próprio do Audial (<see cref="EnginePlayer"/>, padrão)
/// e o LibVLC direto (<see cref="VlcPlayer"/>, com AUDIAL_PLAYER=vlc), que sobrou como plano B.
/// </summary>
public interface ISound : IPlayer
{
	/// <summary>"Opus · 160 kbps" da música atual, depois que ela foi encontrada.</summary>
	string? Format { get; }

	/// <summary>Motor próprio: som espacial, Automix e volume igual funcionam. No LibVLC direto, só o equalizador.</summary>
	bool OwnEngine { get; }

	/// <summary>Frequências das 10 bandas do equalizador (Hz).</summary>
	IReadOnlyList<float> EqualizerBands { get; }

	/// <summary>Lê de novo o "Som e efeitos" do AppSettings (equalizador, espacial, Automix, volume igual).</summary>
	void ApplySoundSettings();

	IReadOnlyList<(string Id, string Name)> OutputDevices();

	string? OutputDevice { get; }

	void SetOutputDevice(string id);
}

/// <summary>
/// O motor próprio do Audial, o mesmo do Windows (NativeAudioPlayer + Deck + DSP + Automix, por link), com a placa de
/// som aberta pelo SDL2 (Platform\Audio\AudioEngine.cs). Esta classe só dá às telas o que o <see cref="ISound"/> pede.
/// </summary>
public sealed class EnginePlayer : ISound, IGaplessPlayer, IDisposable
{
	private readonly YtMusic.App.Platform.NativeAudioPlayer _engine;
	private readonly AppSettings _settings;
	private Track? _current;

	public EnginePlayer(IUiDispatcher ui, AppSettings settings)
	{
		_settings = settings;
		_engine = new YtMusic.App.Platform.NativeAudioPlayer(ui, settings);
		_engine.AdvancedToUpcoming += (_, next) => _current = next;
	}

	public string Name => "Motor do Audial · SDL2 (PipeWire/PulseAudio/ALSA)";

	public bool OwnEngine => true;

	public PlayerState State => _engine.State;

	public TimeSpan Position => _engine.Position;

	public TimeSpan Duration => _engine.Duration;

	public string? Format => _current == null ? null : _engine.QualityOf(_current);

	public IReadOnlyList<float> EqualizerBands => YtMusic.App.Platform.Audio.Dsp.Equalizer.Frequencies.Select(f => (float)f).ToList();

	/// <summary>O medidor ao vivo (para as luzes e o visualizador, quando chegarem).</summary>
	internal YtMusic.App.Platform.Audio.LiveMeter Meter => _engine.Meter;

	public event EventHandler<PlayerState>? StateChanged
	{
		add => _engine.StateChanged += value;
		remove => _engine.StateChanged -= value;
	}

	public event EventHandler? PositionChanged
	{
		add => _engine.PositionChanged += value;
		remove => _engine.PositionChanged -= value;
	}

	public event EventHandler? TrackEnded
	{
		add => _engine.TrackEnded += value;
		remove => _engine.TrackEnded -= value;
	}

	public event EventHandler<PlaybackFailure>? Failed
	{
		add => _engine.Failed += value;
		remove => _engine.Failed -= value;
	}

	public event EventHandler<Track>? AdvancedToUpcoming
	{
		add => _engine.AdvancedToUpcoming += value;
		remove => _engine.AdvancedToUpcoming -= value;
	}

	public Task LoadAndPlayAsync(Track track, CancellationToken ct)
	{
		_current = track;
		return _engine.LoadAndPlayAsync(track, ct);
	}

	public Task PauseAsync() => _engine.PauseAsync();

	public Task ResumeAsync() => _engine.ResumeAsync();

	public Task SeekAsync(TimeSpan position) => _engine.SeekAsync(position);

	public Task SetVolumeAsync(double volume) => _engine.SetVolumeAsync(volume);

	public void SetUpcoming(Track? next) => _engine.SetUpcoming(next);

	public void ApplySoundSettings() => _engine.ApplySoundSettings();

	/// <summary>O SDL toca no aparelho padrão do sistema (e segue quando ele muda); escolher outro fica no controle de som do sistema.</summary>
	public IReadOnlyList<(string Id, string Name)> OutputDevices() => new[] { ("", "Saída padrão do sistema") };

	public string? OutputDevice => "";

	public void SetOutputDevice(string id)
	{
	}

	public void Dispose() => _engine.Dispose();
}
