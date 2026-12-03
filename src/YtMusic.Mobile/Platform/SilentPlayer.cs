#if !__ANDROID__
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;

namespace YtMusic.Mobile.Platform;

/// <summary>Player mudo da prévia no Windows: finge tocar (o relógio anda), para as telas terem o que mostrar.</summary>
public sealed class SilentPlayer : IPlayer
{
	private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _timer;

	private DateTime _startedAt;

	private TimeSpan _offset;

	public SilentPlayer()
	{
		_timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
		_timer.Interval = TimeSpan.FromMilliseconds(500);
		_timer.Tick += (_, _) => PositionChanged?.Invoke(this, EventArgs.Empty);
	}

	public string Name => "Prévia (sem som)";

	public PlayerState State { get; private set; }

	public TimeSpan Position => State == PlayerState.Playing ? _offset + (DateTime.UtcNow - _startedAt) : _offset;

	public TimeSpan Duration { get; private set; }

	public event EventHandler<PlayerState>? StateChanged;

	public event EventHandler? PositionChanged;

	public event EventHandler? TrackEnded;

	public event EventHandler<PlaybackFailure>? Failed;

	public Task LoadAndPlayAsync(Track track, CancellationToken ct)
	{
		Duration = track.Duration ?? TimeSpan.FromMinutes(3.5);
		_offset = TimeSpan.Zero;
		_startedAt = DateTime.UtcNow;
		Set(PlayerState.Playing);
		_timer.Start();
		return Task.CompletedTask;
	}

	public Task PauseAsync()
	{
		_offset = Position;
		Set(PlayerState.Paused);
		return Task.CompletedTask;
	}

	public Task ResumeAsync()
	{
		_startedAt = DateTime.UtcNow;
		Set(PlayerState.Playing);
		return Task.CompletedTask;
	}

	public Task SeekAsync(TimeSpan position)
	{
		_offset = position;
		_startedAt = DateTime.UtcNow;
		PositionChanged?.Invoke(this, EventArgs.Empty);
		return Task.CompletedTask;
	}

	public Task SetVolumeAsync(double volume) => Task.CompletedTask;

	private void Set(PlayerState state)
	{
		State = state;
		StateChanged?.Invoke(this, state);
	}

	// só para não avisar que nunca são usados
	internal void Unused()
	{
		TrackEnded?.Invoke(this, EventArgs.Empty);
		Failed?.Invoke(this, new PlaybackFailure("", false));
	}
}
#endif
