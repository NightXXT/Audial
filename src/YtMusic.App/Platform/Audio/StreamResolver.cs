using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using YoutubeExplode;
using YoutubeExplode.Exceptions;
using YoutubeExplode.Videos.Streams;

namespace YtMusic.App.Platform.Audio;

/// <summary>
/// Finds the audio stream of a track and remembers it for a while, so the player and the Automix analysis never ask
/// YouTube twice for the same track. The best is Opus (WebM, about 160 kbps): a newer codec than the AAC/MP4 one
/// (about 128 kbps), clearer in the highs. AAC stays as the fallback when a track has no Opus. With "Preferir
/// economia de dados" on, the lightest Opus (about 50–70 kbps) is taken instead.
/// </summary>
internal sealed class StreamResolver
{
	private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(90);

	/// <summary>
	/// Replaced by a client on fresh connections when YouTube stops giving addresses (see <see cref="ManifestAsync"/>).
	/// </summary>
	private volatile YoutubeClient _youtube;

	private readonly HttpMessageHandler? _fake;

	private readonly ConcurrentDictionary<string, (Task<string> Url, DateTime At)> _cache = new ConcurrentDictionary<string, (Task<string>, DateTime)>();

	/// <summary>What each looked-up stream is ("Opus · 160 kbps"), for the quality badge.</summary>
	private readonly ConcurrentDictionary<string, string> _formats = new ConcurrentDictionary<string, string>();

	private readonly Func<bool> _dataSaver;

	private readonly bool _adapts;

	private long _slowUntil;

	private static readonly TimeSpan SlowFor = TimeSpan.FromMinutes(3);

	/// <summary>The internet is too slow for the best quality (a crowded network): the lightest Opus plays until it gets better.</summary>
	public bool SlowNet => _adapts && Environment.TickCount64 < Interlocked.Read(ref _slowUntil);

	/// <summary>Taking the lightest stream now: the person's choice, or a slow internet.</summary>
	public bool Light => _dataSaver() || SlowNet;

	public void NoteSlow(string why)
	{
		if (_adapts)
		{
			if (!SlowNet)
			{
				App.Diagnose("Slow internet (" + why + "): lighter songs, and the music first");
			}
			Interlocked.Exchange(ref _slowUntil, Environment.TickCount64 + (long)SlowFor.TotalMilliseconds);
		}
	}

	public void NoteFast()
	{
		if (SlowNet)
		{
			App.Diagnose("The internet is fast again: best quality from the next song on");
			Interlocked.Exchange(ref _slowUntil, 0);
		}
	}

	/// <param name="adapts">Takes the lightest stream by itself while the internet is slow.</param>
	/// <param name="fake">Answers in YouTube's place (tests).</param>
	public StreamResolver(Func<bool>? dataSaver = null, HttpMessageHandler? fake = null, bool adapts = false)
	{
		_dataSaver = dataSaver ?? (() => false);
		_adapts = adapts;
		_fake = fake;
		_youtube = NewClient();
	}

	private YoutubeClient NewClient()
	{
		return new YoutubeClient(new HttpClient(new SongOnlyHandler(_fake ?? new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }, () => Light, Answered), disposeHandler: _fake == null));
	}

	/// <summary>The answer already has the light address too: kept, so going down to it never costs another request.</summary>
	private void Answered(string videoId, string url, long bitrate, TimeSpan took)
	{
		if (took > SlowAnswer)
		{
			NoteSlow($"YouTube's answer took {took.TotalSeconds:0.0} s");
		}
		if (_adapts && videoId.Length > 0 && url.Length > 0)
		{
			string key = videoId + "|leve";
			_formats[key] = $"Opus · {Math.Round(bitrate / 1000.0)} kbps";
			if (_light.Count > 500)
			{
				_light.Clear();
			}
			_light[videoId] = (url, DateTime.UtcNow);
		}
	}

	private static readonly TimeSpan SlowAnswer = TimeSpan.FromSeconds(3);

	private readonly ConcurrentDictionary<string, (string Url, DateTime At)> _light = new ConcurrentDictionary<string, (string, DateTime)>();

	/// <summary>The quality each song was last opened in, for the badge.</summary>
	private readonly ConcurrentDictionary<string, string> _opened = new ConcurrentDictionary<string, string>();

	/// <summary>The light stream of this song is known, without asking YouTube.</summary>
	public bool KnowsLight(string videoId) => _light.TryGetValue(videoId, out var light) && DateTime.UtcNow - light.At <= KeepFor;

	/// <summary>
	/// YouTube asked to "confirm you're not a bot", or said these are too many requests. That is about the network, not
	/// the song: for 1, 2, then 5 minutes no song is asked for, since insisting only makes it last. A song found resets it.
	/// </summary>
	private static readonly int[] RefusalWaits = { 60, 120, 300 };

	private readonly object _gate = new object();

	private long _refusedUntil;

	private int _refusals;

	/// <summary>How long the songs still rest after a refusal (zero: not resting).</summary>
	public TimeSpan Resting
	{
		get
		{
			lock (_gate)
			{
				return TimeSpan.FromMilliseconds(Math.Max(0, _refusedUntil - Environment.TickCount64));
			}
		}
	}

	private void Refused()
	{
		lock (_gate)
		{
			long now = Environment.TickCount64;
			if (_refusedUntil <= now) // the ones already on their way count once
			{
				_refusedUntil = now + RefusalWaits[Math.Min(_refusals, RefusalWaits.Length - 1)] * 1000L;
				_refusals++;
			}
		}
	}

	/// <summary>Songs that just failed: getting the next one ready doesn't ask for them again; playing one does.</summary>
	private readonly ConcurrentDictionary<string, DateTime> _failed = new ConcurrentDictionary<string, DateTime>();

	private static readonly TimeSpan FailedFor = TimeSpan.FromMinutes(10);

	/// <summary>The file of a "Músicas do PC" track (set by the app); those play straight from the disk.</summary>
	public static Func<string, string?>? LocalPath { get; set; }

	/// <param name="ahead">Not for playing now (the next song, the Automix analysis): gives up where playing would try.</param>
	public Task<string> GetAudioUrlAsync(string videoId, CancellationToken ct, bool ahead = false)
	{
		if (YtMusic.Core.Models.LocalTrackId.IsLocal(videoId))
		{
			string? path = LocalPath?.Invoke(videoId);
			if (path == null || !System.IO.File.Exists(path))
			{
				return Task.FromException<string>(new System.IO.FileNotFoundException("Local file missing"));
			}
			return Task.FromResult(new Uri(path).AbsoluteUri);
		}
		DateTime now = DateTime.UtcNow;
		// the data saver choice is part of the key: switching it takes effect on the next track, not 90 min later
		string key = Key(videoId);
		if (!ahead)
		{
			_opened[videoId] = key;
		}
		lock (_cache)
		{
			if (key != videoId && KnowsLight(videoId))
			{
				return Task.FromResult(_light[videoId].Url);
			}
			if (_cache.TryGetValue(key, out var known) && !known.Url.IsFaulted && !known.Url.IsCanceled && now - known.At <= KeepFor)
			{
				return known.Url.WaitAsync(ct);
			}
			TimeSpan wait = Resting;
			if (wait > TimeSpan.Zero)
			{
				return Task.FromException<string>(new StreamException(StreamTrouble.Refused) { Wait = wait });
			}
			if (ahead && _failed.TryGetValue(videoId, out DateTime at) && now - at < FailedFor)
			{
				return Task.FromException<string>(new InvalidOperationException("Failed a while ago"));
			}
			Task<string> lookup = Observed(ResolveAsync(videoId));
			_cache[key] = (lookup, now);
			return lookup.WaitAsync(ct);
		}
	}

	/// <summary>
	/// A lookup can fail after every caller stopped waiting (a timeout, a skipped track): its error is read here so it
	/// isn't reported later as an unobserved task. The callers that still wait get the error as before.
	/// </summary>
	private static Task<string> Observed(Task<string> lookup)
	{
		_ = lookup.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
		return lookup;
	}

	/// <summary>Drops a cached address (after it failed to play, for example), so the next request asks again.</summary>
	public void Forget(string videoId)
	{
		_cache.TryRemove(videoId, out _);
		_cache.TryRemove(videoId + "|leve", out _);
		_light.TryRemove(videoId, out _);
	}

	private string Key(string videoId)
	{
		return Light ? videoId + "|leve" : videoId;
	}

	/// <summary>The stream this track plays from ("Opus · 160 kbps"), once it was looked up; null before.</summary>
	public string? FormatOf(string videoId)
	{
		return _formats.TryGetValue(_opened.TryGetValue(videoId, out string? opened) ? opened : Key(videoId), out string? format) ? format : null;
	}

	/// <summary>
	/// The stream list. YoutubeExplode asks YouTube once for a "visitor" identity and keeps it, over connections that
	/// live as long as the app. Every so often that pair goes bad: from then on every track says "Video '…' is not
	/// available" until the app is closed. A new client gets a new identity and new connections, and plays again in one
	/// try. Since late 2026 a part of the addresses only opens the first minute of the song and answers 403 past it,
	/// which YoutubeExplode notices here; it changes from one lookup to the next, so that one gets more tries.
	/// A refusal is never tried again (see <see cref="Resting"/>).
	/// </summary>
	private async Task<StreamManifest> ManifestAsync(string videoId, CancellationToken ct)
	{
		for (int attempt = 1; ; attempt++)
		{
			YoutubeClient youtube = _youtube;
			try
			{
				StreamManifest manifest = await youtube.Videos.Streams.GetManifestAsync(videoId, ct);
				lock (_gate)
				{
					_refusals = 0;
				}
				_failed.TryRemove(videoId, out _);
				return manifest;
			}
			catch (Exception ex) when (!ct.IsCancellationRequested && ex is StreamException or YoutubeExplodeException)
			{
				StreamTrouble? trouble = (ex as StreamException)?.Trouble;
				if (trouble == StreamTrouble.Refused || ex is RequestLimitExceededException || ex.Message.Contains("not a bot", StringComparison.OrdinalIgnoreCase))
				{
					Refused();
					App.Diagnose($"Stream for {videoId}: YouTube is refusing this network, resting {Resting.TotalSeconds:0} s");
					throw new StreamException(StreamTrouble.Refused, (ex as StreamException)?.Status, ex) { Wait = Resting };
				}
				int tries = trouble switch { StreamTrouble.OnlyTheStart => 5, StreamTrouble.Offline => 3, _ => 2 };
				App.Diagnose($"Stream for {videoId}, try {attempt} of {tries}: {ex.GetType().Name}: {ex.Message}");
				if (attempt >= tries)
				{
					if (_failed.Count > 500)
					{
						_failed.Clear();
					}
					// with no internet it isn't the song's fault
					if (trouble != StreamTrouble.Offline)
					{
						_failed[videoId] = DateTime.UtcNow;
					}
					throw;
				}
				// several lookups can fail at once: only the first swaps the client, the others retry on that one
				lock (_gate)
				{
					if (ReferenceEquals(_youtube, youtube))
					{
						_youtube = NewClient();
					}
				}
				await Task.Delay(attempt * 400, ct);
				if (Resting > TimeSpan.Zero) // another song was refused meanwhile
				{
					throw new StreamException(StreamTrouble.Refused) { Wait = Resting };
				}
			}
		}
	}

	private async Task<string> ResolveAsync(string videoId)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
		bool light = Light;
		string key = light ? videoId + "|leve" : videoId;
		StreamManifest manifest = await ManifestAsync(videoId, timeout.Token);
		AudioOnlyStreamInfo[] audio = manifest.GetAudioOnlyStreams().ToArray();
		AudioOnlyStreamInfo[] opus = audio.Where(x => x.Container == Container.WebM && x.AudioCodec.Contains("opus", StringComparison.OrdinalIgnoreCase)).ToArray();
		AudioOnlyStreamInfo[] aac = audio.Where(x => x.Container == Container.Mp4).ToArray();
		AudioOnlyStreamInfo? info = light
			? opus.OrderBy(x => x.Bitrate).FirstOrDefault() ?? aac.OrderBy(x => x.Bitrate).FirstOrDefault()
			: opus.OrderByDescending(x => x.Bitrate).FirstOrDefault() ?? aac.OrderByDescending(x => x.Bitrate).FirstOrDefault();
		if (info == null)
		{
			throw new InvalidOperationException("Audio unavailable");
		}
		string codec = info.Container == Container.WebM ? "Opus" : "AAC";
		_formats[key] = $"{codec} · {Math.Round(info.Bitrate.KiloBitsPerSecond)} kbps";
		App.Diagnose($"Stream for {videoId}: {_formats[key]} (opus {opus.Length}, aac {aac.Length}{(light ? ", economia" : "")})");
		return info.Url;
	}
}
