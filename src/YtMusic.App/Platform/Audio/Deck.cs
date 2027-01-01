using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using LibVLCSharp.Shared;
using YtMusic.App.Platform.Audio.Dsp;
using YtMusic.Core.Models;

namespace YtMusic.App.Platform.Audio;

/// <summary>
/// One track being decoded by LibVLC and handed to the engine's mixer through the amem callbacks (48 kHz stereo,
/// 16-bit, turned into floats here). LibVLC delivers about two seconds ahead of time; the deck keeps those blocks and gives them out as the
/// sound card asks, so pausing, fading and the position are exact to the sample.
/// Threads: the LibVLC callbacks fill the queue, the audio thread empties it (<see cref="Render"/>), and the UI
/// thread controls the deck. LibVLC is never called back from inside its own events (that deadlocks).
/// </summary>
internal sealed class Deck : IDisposable
{
	private sealed class Block
	{
		public float[] Data = null!;

		public int Frames;

		public int Read;

		public double Start;

		public double Rate;
	}

	private const int Rate = AudioEngine.SampleRate;

	private static readonly long FlushTimeout = Stopwatch.Frequency * 3;

	private readonly LibVLC _vlc;

	private readonly string _url;

	private Media _media;

	private readonly MediaPlayer _player;

	// the callbacks are kept in fields so the garbage collector never frees what LibVLC still calls
	private readonly MediaPlayer.LibVLCAudioPlayCb _playCallback;

	private readonly MediaPlayer.LibVLCAudioPauseCb _pauseCallback;

	private readonly MediaPlayer.LibVLCAudioResumeCb _resumeCallback;

	private readonly MediaPlayer.LibVLCAudioFlushCb _flushCallback;

	private readonly MediaPlayer.LibVLCAudioDrainCb _drainCallback;

	private readonly object _lock = new object();

	private readonly Queue<Block> _queue = new Queue<Block>();

	private int _queued;

	private double _deliveryTime;

	private double _deliveryRate;

	private bool _deliveredAny;

	private bool _awaitingFlush;

	private bool _restarting;

	private double _seekTarget;

	private long _seekIssued;

	private volatile bool _disposed;

	private volatile bool _eos;

	private volatile bool _error;

	private int _firstAudio;

	private long _lengthMs;

	// ---- audio thread ----
	private double _played;

	private double _playedRate;

	private bool _started;

	private float _gain = 1;

	private float _gainTarget = 1;

	private float _run;

	private volatile float _runTarget = 1;

	private float _fadeStep = 1f / (0.01f * Rate);

	private double _bassDb;

	private Biquad _bass = Biquad.Identity;

	private BiquadState _bassL, _bassR;

	private float[] _work = new float[8192];

	public Track Track { get; }

	/// <summary>Automix coupling, when this deck is one side of a transition.</summary>
	public MixLink? Link { get; set; }

	/// <summary>For the incoming deck of a mix: everything before this time of the track is dropped.</summary>
	public double SkipTo { get; init; }

	/// <summary>Time of the track (seconds) of the next frame that will be heard.</summary>
	public double PlayedTime => Volatile.Read(ref _played);

	public double CurrentRate => Volatile.Read(ref _deliveryRate);

	/// <summary>Length reported by LibVLC (0 until known).</summary>
	public double Length => Interlocked.Read(ref _lengthMs) / 1000.0;

	public bool HasError => _error;

	public bool Drained => _eos && Volatile.Read(ref _queued) == 0;

	public bool Paused => _runTarget == 0 && !Stopping;

	public bool Stopping { get; private set; }

	/// <summary>Faded out after <see cref="Stop"/>: the engine can drop it.</summary>
	public bool Finished => (Stopping && _run == 0) || _disposed;

	/// <summary>Currently sending sound to the mixer (used to close the sound card when nothing plays).</summary>
	public bool Active => !_disposed && !(_runTarget == 0 && _run == 0) && !Drained;

	public int Underruns;

	/// <summary>Should be sounding and has nothing to play: the internet didn't keep up.</summary>
	public bool Dry => _dry && !_eos && !_error;

	private volatile bool _dry;

	/// <summary>A seek empties what was ready: a moment of silence right after one says nothing about the internet.</summary>
	public bool JustMoved => _seekIssued != 0 && Stopwatch.GetElapsedTime(Interlocked.Read(ref _seekIssued)).TotalSeconds < 3;

	/// <summary>Sound is reaching the speakers.</summary>
	public bool Flowing => Volatile.Read(ref _firstAudio) != 0 && !_dry;

	/// <summary>The whole song already came from the internet (true for a file on this PC).</summary>
	public bool AllRead
	{
		get
		{
			if (_eos || _size <= 0)
			{
				return true;
			}
			try
			{
				return !_disposed && _media.Statistics.ReadBytes >= _size * 0.97;
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
				return true;
			}
		}
	}

	private readonly long _size;

	private readonly int _caching;

	// snapshot taken by the engine at the start of each audio block, before any deck renders
	internal double BlockStartTime;

	internal double BlockRate = 1;

	public Deck(LibVLC vlc, Track track, string url, double startAt, double rate, bool startPaused = false, bool slowNet = false)
	{
		// "Modo show": LibVLC opens and buffers the track, then waits on its first frame for Play (SetPaused(false))
		_startPaused = startPaused;
		if (startPaused)
		{
			_runTarget = 0;
		}
		// how much is kept before the first sound; a light song on a slow network can afford more of it
		_caching = slowNet ? 3000 : 1000;
		System.Text.RegularExpressions.Match size = System.Text.RegularExpressions.Regex.Match(url, @"[?&]clen=(\d+)");
		double length = track.Duration?.TotalSeconds ?? 0;
		double left = length > 1 ? Math.Clamp(1 - startAt / length, 0, 1) : startAt > 0.05 ? 0 : 1;
		_size = size.Success && long.TryParse(size.Groups[1].Value, out long bytes) ? (long)(bytes * left) : 0;
		_vlc = vlc;
		_url = url;
		Track = track;
		_deliveryRate = rate;
		_playedRate = rate;
		_deliveryTime = startAt;
		_played = startAt;
		_media = CreateMedia(startAt);
		_player = new MediaPlayer(_media);
		_playCallback = OnPlay;
		_pauseCallback = delegate { };
		_resumeCallback = delegate { };
		_flushCallback = OnFlush;
		_drainCallback = delegate { };
		// LibVLC 3's amem only delivers 16-bit integers (it ignores "FL32"); they become floats in OnPlay
		_player.SetAudioFormat("S16N", Rate, 2);
		_player.SetAudioCallbacks(_playCallback, _pauseCallback, _resumeCallback, _flushCallback, _drainCallback);
		_player.EndReached += delegate
		{
			_eos = true;
		};
		_player.EncounteredError += delegate
		{
			_error = true;
		};
		_player.LengthChanged += delegate(object? _, MediaPlayerLengthChangedEventArgs e)
		{
			Interlocked.Exchange(ref _lengthMs, e.Length);
		};
		if (Math.Abs(rate - 1) > 1e-4)
		{
			_player.SetRate((float)rate);
		}
	}

	private bool _startPaused;

	private Media CreateMedia(double startAt)
	{
		var media = new Media(_vlc, _url, FromType.FromLocation);
		media.AddOption(":no-video");
		if (_startPaused)
		{
			media.AddOption(":start-paused");
		}
		media.AddOption(":network-caching=" + _caching);
		if (startAt > 0.05)
		{
			media.AddOption(":start-time=" + startAt.ToString("0.000", CultureInfo.InvariantCulture));
		}
		return media;
	}

	public void Play()
	{
		if (!_disposed)
		{
			_player.Play();
		}
	}

	public void SetPaused(bool paused)
	{
		if (_disposed || Stopping)
		{
			return;
		}
		_fadeStep = 1f / (0.01f * Rate);
		_runTarget = paused ? 0 : 1;
		if (!paused)
		{
			_startPaused = false; // a later seek reopens the media playing
		}
		_player.SetPause(paused);
	}

	/// <summary>Fades out and lets the engine drop the deck.</summary>
	public void Stop(double fadeSeconds = 0.03)
	{
		if (Stopping)
		{
			return;
		}
		_fadeStep = 1f / (float)Math.Max(1, fadeSeconds * Rate);
		Stopping = true;
		_runTarget = 0;
	}

	/// <summary>Levelling gain in dB (Automix); glides over about half a second.</summary>
	public void SetLevel(double db)
	{
		_gainTarget = (float)Math.Pow(10, Math.Clamp(db, -24, 6) / 20);
	}

	public void SetRate(double rate)
	{
		if (_disposed)
		{
			return;
		}
		lock (_lock)
		{
			_deliveryRate = rate;
		}
		_player.SetRate((float)rate);
	}

	public void Seek(double seconds)
	{
		if (_disposed)
		{
			return;
		}
		seconds = Math.Max(0, seconds);
		double length = Length;
		if (length > 1)
		{
			seconds = Math.Min(seconds, length - 0.5);
		}
		bool restart;
		lock (_lock)
		{
			ClearQueueLocked();
			restart = !_deliveredAny || _eos || _error;
			_awaitingFlush = !restart;
			_restarting = restart;
			_seekTarget = seconds;
			_seekIssued = Stopwatch.GetTimestamp();
			_deliveryTime = seconds;
			_eos = false;
		}
		Volatile.Write(ref _played, seconds);
		if (restart)
		{
			// nothing decoded yet, or LibVLC already stopped at the end: start over at the new time
			Media old = _media;
			Media fresh = CreateMedia(seconds);
			_media = fresh;
			_error = false;
			Task.Run(delegate
			{
				try
				{
					_player.Stop();
					lock (_lock)
					{
						// the old input is gone: whatever arrives from now on belongs to the new start time
						ClearQueueLocked();
						_restarting = false;
						_deliveryTime = seconds;
					}
					if (!_disposed)
					{
						_player.Play(fresh);
					}
				}
				catch (Exception ex) when (!(ex is OutOfMemoryException))
				{
					_error = true;
				}
				old.Dispose();
			});
		}
		else
		{
			_player.Time = (long)(seconds * 1000);
		}
	}

	/// <summary>True once, when the first decoded audio reached the speakers.</summary>
	public bool TakeFirstAudio()
	{
		return Interlocked.CompareExchange(ref _firstAudio, 2, 1) == 1;
	}

	// ---------- LibVLC threads ----------

	private void OnPlay(IntPtr data, IntPtr samples, uint count, long pts)
	{
		if (_disposed || count == 0)
		{
			return;
		}
		int frames = (int)count;
		int n = frames * 2;
		short[] raw = ArrayPool<short>.Shared.Rent(n);
		float[] buffer = ArrayPool<float>.Shared.Rent(n);
		Marshal.Copy(samples, raw, 0, n);
		for (int i = 0; i < n; i++)
		{
			buffer[i] = raw[i] * (1f / 32768f);
		}
		ArrayPool<short>.Shared.Return(raw);
		lock (_lock)
		{
			if (_restarting)
			{
				ArrayPool<float>.Shared.Return(buffer);
				return;
			}
			if (_awaitingFlush)
			{
				if (Stopwatch.GetTimestamp() - _seekIssued < FlushTimeout)
				{
					// left over from before the seek
					ArrayPool<float>.Shared.Return(buffer);
					return;
				}
				ClearQueueLocked();
				_awaitingFlush = false;
				_deliveryTime = _seekTarget;
			}
			_deliveredAny = true;
			_queue.Enqueue(new Block
			{
				Data = buffer,
				Frames = frames,
				Start = _deliveryTime,
				Rate = _deliveryRate
			});
			_deliveryTime += frames * _deliveryRate / Rate;
			_queued += frames;
			if (!Volatile.Read(ref _started) && SkipTo > 0)
			{
				TrimLocked(SkipTo);
			}
		}
	}

	private void OnFlush(IntPtr data, long pts)
	{
		lock (_lock)
		{
			// LibVLC also flushes when the stream ends; only a flush we asked for (a seek) may empty the queue,
			// otherwise the last two seconds of every track would be lost
			if (!_awaitingFlush)
			{
				return;
			}
			ClearQueueLocked();
			_awaitingFlush = false;
			_deliveryTime = _seekTarget;
		}
	}

	// ---------- audio thread ----------

	internal void BeginBlock()
	{
		BlockStartTime = Volatile.Read(ref _played);
		BlockRate = _playedRate;
	}

	internal void Render(float[] mix, int offset, int frames, long engineFrame)
	{
		if (_disposed)
		{
			return;
		}
		MixLink? link = Link;
		bool incoming = link != null && ReferenceEquals(link.In, this);
		int from = 0;
		if (!_started)
		{
			if (incoming)
			{
				if (!TryTrigger(link!, frames, engineFrame, out from))
				{
					return;
				}
			}
			Volatile.Write(ref _started, true);
		}
		if (_run == 0 && _runTarget == 0)
		{
			return;
		}
		int n = frames - from;
		if (_work.Length < n * 2)
		{
			_work = new float[n * 2];
		}
		int got = Pull(_work, n);
		if (got < n)
		{
			Array.Clear(_work, got * 2, (n - got) * 2);
			if (!_eos && _deliveredAny)
			{
				Underruns++;
				_dry = got == 0;
			}
		}
		else
		{
			_dry = false;
		}
		if (got > 0)
		{
			Interlocked.CompareExchange(ref _firstAudio, 1, 0);
		}
		float levelStep = 1f / (0.5f * Rate);
		for (int i = 0; i < n; i++)
		{
			long frame = engineFrame + from + i;
			if (_run != _runTarget)
			{
				_run = _run < _runTarget ? Math.Min(_runTarget, _run + _fadeStep) : Math.Max(_runTarget, _run - _fadeStep);
			}
			if (_gain != _gainTarget)
			{
				_gain = Math.Abs(_gainTarget - _gain) <= levelStep ? _gainTarget : _gain + Math.Sign(_gainTarget - _gain) * levelStep;
			}
			float g = _gain * _run;
			double bassDb = 0;
			if (link != null)
			{
				if (incoming)
				{
					g *= link.InGain(frame);
					bassDb = link.InBassDb(frame);
				}
				else
				{
					g *= link.OutGain(frame);
					bassDb = link.OutBassDb(frame);
				}
			}
			float l = _work[i * 2], r = _work[i * 2 + 1];
			if (bassDb < -0.01 || _bassDb < -0.01)
			{
				if ((i & 31) == 0 && Math.Abs(bassDb - _bassDb) > 0.05)
				{
					_bassDb = bassDb > -0.05 ? 0 : bassDb;
					_bass = _bassDb == 0 ? Biquad.Identity : Biquad.LowShelf(Rate, 180, _bassDb);
				}
				l = _bassL.Process(in _bass, l);
				r = _bassR.Process(in _bass, r);
			}
			int j = offset + (from + i) * 2;
			mix[j] += l * g;
			mix[j + 1] += r * g;
		}
		_bassL.Sanitize();
		_bassR.Sanitize();
	}

	/// <summary>The incoming deck starts when the outgoing one reaches the trigger time, at that exact frame.</summary>
	private bool TryTrigger(MixLink link, int frames, long engineFrame, out int from)
	{
		from = 0;
		lock (_lock)
		{
			TrimLocked(SkipTo);
		}
		Deck outgoing = link.Out;
		double toTrigger = (link.TriggerAt - outgoing.BlockStartTime) * Rate / Math.Max(0.01, outgoing.BlockRate);
		if (outgoing.Drained || outgoing._disposed)
		{
			toTrigger = Math.Min(toTrigger, 0);
		}
		if (toTrigger >= frames)
		{
			return false;
		}
		if (Volatile.Read(ref _queued) == 0)
		{
			return false; // not decoded yet: wait, and catch up below once it is
		}
		if (toTrigger < 0)
		{
			// late: skip what would already have played, so the beats still line up
			double late = -toTrigger / Rate * CurrentRate;
			lock (_lock)
			{
				TrimLocked(SkipTo + late);
			}
		}
		from = (int)Math.Clamp(Math.Ceiling(toTrigger), 0, frames);
		link.StartFrame = engineFrame + from;
		link.Started = true;
		return true;
	}

	private int Pull(float[] destination, int frames)
	{
		int copied = 0;
		lock (_lock)
		{
			while (copied < frames && _queue.Count > 0)
			{
				Block block = _queue.Peek();
				int take = Math.Min(frames - copied, block.Frames - block.Read);
				Array.Copy(block.Data, block.Read * 2, destination, copied * 2, take * 2);
				block.Read += take;
				copied += take;
				_queued -= take;
				Volatile.Write(ref _played, block.Start + block.Read * block.Rate / Rate);
				_playedRate = block.Rate;
				if (block.Read >= block.Frames)
				{
					_queue.Dequeue();
					ArrayPool<float>.Shared.Return(block.Data);
				}
			}
		}
		return copied;
	}

	private void TrimLocked(double until)
	{
		while (_queue.Count > 0)
		{
			Block block = _queue.Peek();
			double readAt = block.Start + block.Read * block.Rate / Rate;
			double end = block.Start + block.Frames * block.Rate / Rate;
			if (end <= until)
			{
				_queued -= block.Frames - block.Read;
				_queue.Dequeue();
				ArrayPool<float>.Shared.Return(block.Data);
				continue;
			}
			int skip = (int)((until - readAt) * Rate / block.Rate);
			if (skip > 0)
			{
				skip = Math.Min(skip, block.Frames - block.Read);
				block.Read += skip;
				_queued -= skip;
			}
			Volatile.Write(ref _played, block.Start + block.Read * block.Rate / Rate);
			break;
		}
	}

	private void ClearQueueLocked()
	{
		while (_queue.Count > 0)
		{
			ArrayPool<float>.Shared.Return(_queue.Dequeue().Data);
		}
		_queued = 0;
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		// LibVLC's Stop can wait on the network: never on the UI or the audio thread
		Task.Run(delegate
		{
			try
			{
				_player.Stop();
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
			}
			_player.Dispose();
			_media.Dispose();
			lock (_lock)
			{
				ClearQueueLocked();
			}
			GC.KeepAlive(_playCallback);
			GC.KeepAlive(_flushCallback);
		});
	}
}
