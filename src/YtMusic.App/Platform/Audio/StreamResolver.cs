using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YoutubeExplode;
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
	/// Replaced by a client on fresh connections when YouTube refuses every track (see <see cref="ManifestAsync"/>).
	/// Starts on YoutubeExplode's shared HttpClient, like before.
	/// </summary>
	private volatile YoutubeClient _youtube = new YoutubeClient();

	private readonly ConcurrentDictionary<string, (Task<string> Url, DateTime At)> _cache = new ConcurrentDictionary<string, (Task<string>, DateTime)>();

	/// <summary>What each looked-up stream is ("Opus · 160 kbps"), for the quality badge.</summary>
	private readonly ConcurrentDictionary<string, string> _formats = new ConcurrentDictionary<string, string>();

	private readonly Func<bool> _dataSaver;

	public StreamResolver(Func<bool>? dataSaver = null)
	{
		_dataSaver = dataSaver ?? (() => false);
	}

	/// <summary>The file of a "Músicas do PC" track (set by the app); those play straight from the disk.</summary>
	public static Func<string, string?>? LocalPath { get; set; }

	public Task<string> GetAudioUrlAsync(string videoId, CancellationToken ct)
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
		var entry = _cache.AddOrUpdate(Key(videoId),
			_ => (Observed(ResolveAsync(videoId)), now),
			(_, old) => old.Url.IsFaulted || old.Url.IsCanceled || now - old.At > KeepFor ? (Observed(ResolveAsync(videoId)), now) : old);
		return entry.Url.WaitAsync(ct);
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
	}

	private string Key(string videoId)
	{
		return _dataSaver() ? videoId + "|leve" : videoId;
	}

	/// <summary>The stream this track plays from ("Opus · 160 kbps"), once it was looked up; null before.</summary>
	public string? FormatOf(string videoId)
	{
		return _formats.TryGetValue(Key(videoId), out string? format) ? format : null;
	}

	/// <summary>
	/// The stream list, with two more tries on fresh connections. YoutubeExplode asks YouTube once for a "visitor"
	/// identity and keeps it, over one shared HttpClient whose connections live as long as the app. Every so often that
	/// pair goes bad: from then on every track says "Video '…' is not available" (or its stream answers 403) until the
	/// app is closed, which on Android (the process stays alive) looked like music had stopped playing for good. A new
	/// client on a new HttpClient gets a new identity and new connections, and plays again in one or two tries.
	/// Since late 2026 a part of the addresses only opens the first minute of the song and answers 403 past it, which
	/// YoutubeExplode notices here; it changes from one lookup to the next, so that one gets two tries more.
	/// </summary>
	private async Task<StreamManifest> ManifestAsync(string videoId, CancellationToken ct)
	{
		for (int attempt = 1; ; attempt++)
		{
			YoutubeClient youtube = _youtube;
			try
			{
				return await youtube.Videos.Streams.GetManifestAsync(videoId, ct);
			}
			catch (Exception ex) when (attempt < (ex is System.Net.Http.HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden } ? 5 : 3) && !ct.IsCancellationRequested
				&& ex is YoutubeExplode.Exceptions.VideoUnavailableException or YoutubeExplode.Exceptions.VideoUnplayableException or System.Net.Http.HttpRequestException)
			{
				App.Diagnose($"Stream for {videoId}, try {attempt}: {ex.GetType().Name}: {ex.Message} (new YouTube connection)");
				// several lookups can fail at once: only the first swaps the client, the others retry on that one
				if (ReferenceEquals(_youtube, youtube))
				{
					_youtube = new YoutubeClient(new System.Net.Http.HttpClient());
				}
				await Task.Delay(attempt * 400, ct);
			}
		}
	}

	private async Task<string> ResolveAsync(string videoId)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
		bool light = _dataSaver();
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
