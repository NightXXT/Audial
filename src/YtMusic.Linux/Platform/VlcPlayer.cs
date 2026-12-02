using LibVLCSharp.Shared;
using YtMusic.App.Platform.Audio;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;

namespace YtMusic.Linux.Platform;

/// <summary>
/// Plano B (AUDIAL_PLAYER=vlc): o LibVLC toca direto na saída do sistema (PipeWire/PulseAudio), sem o motor
/// próprio (Deck + DSP + Automix). O padrão é o <see cref="EnginePlayer"/>.
/// AUDIAL_MUTE_OUTPUT=1 manda o som para uma saída muda (testes).
/// </summary>
public sealed class VlcPlayer : ISound, IDisposable
{
	private readonly LibVLC _vlc;
	private readonly MediaPlayer _player;
	private readonly StreamResolver _streams = new StreamResolver();
	private readonly IUiDispatcher _ui;
	private readonly AppSettings _settings;
	private Media? _media;
	private int _generation;

	public VlcPlayer(IUiDispatcher ui, AppSettings settings)
	{
		_ui = ui;
		_settings = settings;
		string? dir = Environment.GetEnvironmentVariable("AUDIAL_LIBVLC_DIR");
		if (string.IsNullOrEmpty(dir))
		{
			LibVLCSharp.Shared.Core.Initialize();
		}
		else
		{
			LibVLCSharp.Shared.Core.Initialize(dir);
		}
		var options = new List<string> { "--no-video", "--quiet", "--http-reconnect" };
		if (Environment.GetEnvironmentVariable("AUDIAL_MUTE_OUTPUT") == "1")
		{
			options.Add("--aout=adummy");
		}
		_vlc = new LibVLC(options.ToArray());
		_player = new MediaPlayer(_vlc);
		// os eventos do LibVLC chegam na thread dele, que não pode chamar o LibVLC de volta: tudo vai para a thread da tela
		_player.Playing += (_, _) => Post(() => SetState(PlayerState.Playing));
		_player.Paused += (_, _) => Post(() => SetState(PlayerState.Paused));
		_player.EndReached += (_, _) => Post(() =>
		{
			SetState(PlayerState.Ended);
			TrackEnded?.Invoke(this, EventArgs.Empty);
		});
		_player.EncounteredError += (_, _) => Post(() => Fail("O LibVLC não conseguiu tocar esta música."));
		_player.TimeChanged += (_, e) => Post(() =>
		{
			Position = TimeSpan.FromMilliseconds(e.Time);
			PositionChanged?.Invoke(this, EventArgs.Empty);
		});
		_player.LengthChanged += (_, e) => Post(() => Duration = TimeSpan.FromMilliseconds(e.Length));
	}

	public string Name => "LibVLC · saída do sistema (Linux)";

	public PlayerState State { get; private set; }

	public TimeSpan Position { get; private set; }

	public TimeSpan Duration { get; private set; }

	/// <summary>"Opus · 160 kbps", depois que a música foi encontrada.</summary>
	public string? Format { get; private set; }

	public event EventHandler<PlayerState>? StateChanged;

	public event EventHandler? PositionChanged;

	public event EventHandler? TrackEnded;

	public event EventHandler<PlaybackFailure>? Failed;

	public async Task LoadAndPlayAsync(Track track, CancellationToken ct)
	{
		int generation = ++_generation;
		SetState(PlayerState.Loading);
		Position = TimeSpan.Zero;
		Duration = track.Duration ?? TimeSpan.Zero;
		PositionChanged?.Invoke(this, EventArgs.Empty);
		string url;
		try
		{
			url = await _streams.GetAudioUrlAsync(track.Id, ct);
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose($"Stream de {track.Id} falhou: {ex.Message}");
			Fail("Não deu para encontrar o áudio desta música.");
			return;
		}
		if (generation != _generation)
		{
			return;
		}
		Format = _streams.FormatOf(track.Id);
		Media? old = _media;
		_media = new Media(_vlc, new Uri(url));
		_player.Play(_media);
		old?.Dispose();
	}

	public Task PauseAsync()
	{
		_player.SetPause(true);
		return Task.CompletedTask;
	}

	public Task ResumeAsync()
	{
		_player.SetPause(false);
		return Task.CompletedTask;
	}

	public Task SeekAsync(TimeSpan position)
	{
		_player.Time = (long)position.TotalMilliseconds;
		Position = position;
		PositionChanged?.Invoke(this, EventArgs.Empty);
		return Task.CompletedTask;
	}

	public Task SetVolumeAsync(double volume)
	{
		_player.Volume = (int)Math.Round(Math.Clamp(volume, 0, 1) * 100);
		return Task.CompletedTask;
	}

	/// <summary>Bandas do equalizador do LibVLC (Hz). São 10, como as predefinições do Audial.</summary>
	public IReadOnlyList<float> EqualizerBands
	{
		get
		{
			using var eq = new Equalizer();
			return Enumerable.Range(0, (int)eq.BandCount).Select(i => eq.BandFrequency((uint)i)).ToList();
		}
	}

	public bool OwnEngine => false;

	/// <summary>No LibVLC direto só o equalizador existe.</summary>
	public void ApplySoundSettings() => SetEqualizer(_settings.EqualizerEnabled ? _settings.EqualizerBands : null);

	/// <summary>Ganhos em dB (10 valores) ou null para desligar o equalizador.</summary>
	public void SetEqualizer(IReadOnlyList<double>? gains)
	{
		if (gains == null)
		{
			_player.UnsetEqualizer();
			return;
		}
		using var eq = new Equalizer();
		for (uint i = 0; i < eq.BandCount && i < gains.Count; i++)
		{
			eq.SetAmp((float)Math.Clamp(gains[(int)i], -20, 20), i);
		}
		_player.SetEqualizer(eq);
	}

	/// <summary>Saídas de som que o LibVLC enxerga (PipeWire/PulseAudio/ALSA no Linux).</summary>
	public IReadOnlyList<(string Id, string Name)> OutputDevices()
	{
		return _player.AudioOutputDeviceEnum.Select(d => (d.DeviceIdentifier, d.Description)).ToList();
	}

	public string? OutputDevice => _player.OutputDevice;

	public void SetOutputDevice(string id) => _player.SetOutputDevice(id);

	private volatile bool _disposed;

	private void Post(Action action)
	{
		if (!_disposed)
		{
			_ui.Post(() =>
			{
				if (!_disposed)
				{
					action();
				}
			});
		}
	}

	private void SetState(PlayerState state)
	{
		if (State != state)
		{
			State = state;
			StateChanged?.Invoke(this, state);
		}
	}

	private void Fail(string message)
	{
		SetState(PlayerState.Error);
		Failed?.Invoke(this, new PlaybackFailure(message, false));
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		_player.Stop();
		_player.Dispose();
		_media?.Dispose();
		_vlc.Dispose();
	}
}
