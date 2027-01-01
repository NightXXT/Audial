using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LibVLCSharp.Shared;
using YtMusic.Services;

namespace YtMusic.App.Platform.Audio.Analysis;

/// <summary>
/// Analyses tracks for the Automix: LibVLC converts the stream to a mono 22 kHz WAV much faster than real time (a
/// four-minute song takes about a second), <see cref="BeatAnalysis"/> reads it, and the result is kept in memory and
/// in the data folder (analysis\&lt;id&gt;.json, at most 500 files). One track at a time, in the background.
/// </summary>
internal sealed class TrackAnalyzer
{
	private const int MaxCachedFiles = 500;

	private readonly Task<LibVLC> _vlc;

	private readonly StreamResolver _streams;

	private readonly string _folder = Path.Combine(AppPaths.DataDirectory, "analysis");

	private readonly ConcurrentDictionary<string, Task<TrackAnalysis?>> _results = new ConcurrentDictionary<string, Task<TrackAnalysis?>>();

	private readonly SemaphoreSlim _oneAtATime = new SemaphoreSlim(1, 1);

	private int _pruned;

	public TrackAnalyzer(Task<LibVLC> vlc, StreamResolver streams)
	{
		_vlc = vlc;
		_streams = streams;
		// an analysis cut short (the app closed or crashed mid-song) leaves its 20-40 MB WAV in the temp folder: clear
		// what an earlier run left behind (one Audial at a time, so nothing in there belongs to a running analysis yet)
		_ = Task.Run(delegate
		{
			try
			{
				DirectoryInfo temp = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "Audial-analysis"));
				if (temp.Exists)
				{
					foreach (FileInfo leftover in temp.GetFiles())
					{
						if (DateTime.UtcNow - leftover.LastWriteTimeUtc > TimeSpan.FromMinutes(10))
						{
							leftover.Delete();
						}
					}
				}
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
			}
		});
	}

	/// <summary>The analysis of a track, or null when it could not be made (the Automix then falls back to a plain crossfade).</summary>
	public Task<TrackAnalysis?> GetAsync(string videoId)
	{
		if (_results.Count > 200)
		{
			_results.Clear();
		}
		return _results.GetOrAdd(videoId, id => Task.Run(() => AnalyzeAsync(id)));
	}

	/// <summary>Already analysed (in memory or on disk), without starting anything.</summary>
	public TrackAnalysis? Peek(string videoId)
	{
		return _results.TryGetValue(videoId, out var task) && task.IsCompletedSuccessfully ? task.Result : null;
	}

	private async Task<TrackAnalysis?> AnalyzeAsync(string videoId)
	{
		string file = Path.Combine(_folder, Safe(videoId) + ".json");
		try
		{
			if (File.Exists(file))
			{
				var cached = JsonSerializer.Deserialize<TrackAnalysis>(await File.ReadAllTextAsync(file));
				if (cached != null && cached.Version == TrackAnalysis.CurrentVersion)
				{
					File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
					return cached;
				}
			}
		}
		catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
		{
		}
		await MusicFirst.WaitAsync();
		await _oneAtATime.WaitAsync();
		string wav = Path.Combine(Path.GetTempPath(), "Audial-analysis", Safe(videoId) + ".wav");
		string? downloaded = null;
		try
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			string url = await _streams.GetAudioUrlAsync(videoId, CancellationToken.None, ahead: true);
			LibVLC vlc = await _vlc;
			Directory.CreateDirectory(Path.GetDirectoryName(wav)!);
			long t0 = watch.ElapsedMilliseconds;
			// LibVLC reading the stream from the network went at ~5x real time with a core busy the whole time (40-50 s
			// per song, measured 1/12/2026): download the file first, in ranges as fast as the server sends them, and
			// convert from the disk (fractions of a second). Local files and failed downloads go straight to LibVLC.
			string source = url;
			if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
			{
				string download = Path.ChangeExtension(wav, ".src");
				downloaded = download;
				if (await DownloadAsync(url, download))
				{
					source = new Uri(download).AbsoluteUri;
				}
				else if (_streams.SlowNet)
				{
					// reading it again through LibVLC would take the internet from the song that plays
					throw new StreamException(StreamTrouble.Offline);
				}
			}
			long td = watch.ElapsedMilliseconds;
			await TranscodeAsync(vlc, source, wav);
			long t1 = watch.ElapsedMilliseconds;
			BeatAnalysis.Stream mono = ReadWavResampled(wav, BeatAnalysis.SampleRate, out BeatAnalysis.StereoLoudnessMeter? stereo);
			int rate = BeatAnalysis.SampleRate;
			long t2 = watch.ElapsedMilliseconds;
			TrackAnalysis result = BeatAnalysis.Analyze(mono);
			long t3 = watch.ElapsedMilliseconds;
			if (stereo != null && mono.Length >= rate * 5)
			{
				result.StereoLoudness = stereo.Result();
			}
			App.Diagnose($"Track analysis {videoId}: {result.Bpm:0.0} BPM (confiança {result.BeatConfidence:0.00}), intro {result.IntroStart:0.0}s, final {result.OutroStart:0.0}-{result.AudibleEnd:0.0}s de {result.Duration:0.0}s, {result.Loudness:0.0} LUFS (estéreo {result.StereoLoudness:0.0}), em {watch.ElapsedMilliseconds} ms (endereço {t0}, download {td - t0}, conversão {t1 - td}, leitura {t2 - t1}, batida {t3 - t2})");
			Save(file, result);
			// the song's samples (tens of MB) are done with: let the next full collection give that memory back
			System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
			return result;
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose($"Track analysis failed for {videoId}: {ex.GetType().Name}");
			if (ex is StreamException { Trouble: StreamTrouble.Refused or StreamTrouble.Offline })
			{
				_results.TryRemove(videoId, out _); // nothing wrong with the song: analysed the next time it is asked
			}
			return null;
		}
		finally
		{
			_oneAtATime.Release();
			try
			{
				File.Delete(wav);
				if (downloaded != null)
				{
					File.Delete(downloaded);
				}
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
			}
		}
	}

	/// <summary>
	/// LibVLC converts at the stream's own rate (Opus is always 48 kHz): its resampler to 22 kHz cost a whole core for
	/// 40 s a song (measured 1/12/2026), while the conversion without it takes ~3 s. The 22 kHz the beat analysis wants
	/// is made here instead (<see cref="Resample"/>), in a fraction of a second.
	/// </summary>
	private const int TranscodeRate = 48000;

	private const int Half = 32;

	/// <summary>The resampler's normalised 64-tap kernels, one per phase (output i uses phase i % up).</summary>
	private static float[] ResampleKernels(int from, int to, out int up, out int down)
	{
		int g = Gcd(from, to);
		up = to / g;
		down = from / g; // output i sits at input (i * down) / up: the phase repeats every `up` outputs
		if (up > 4096)
		{
			throw new ArgumentException("Unsupported rate pair");
		}
		double cutoff = 0.9 * Math.Min(1.0, (double)to / from);
		// one normalised 64-tap kernel per phase, computed once
		float[] kernels = new float[up * 2 * Half];
		for (int phase = 0; phase < up; phase++)
		{
			double frac = (double)((long)phase * down % up) / up;
			double total = 0;
			for (int k = 0; k < 2 * Half; k++)
			{
				double x = k - Half + 1 - frac;
				double w = 0.42 + 0.5 * Math.Cos(Math.PI * x / Half) + 0.08 * Math.Cos(2 * Math.PI * x / Half);
				double arg = Math.PI * cutoff * x;
				double h = w <= 0 ? 0 : (Math.Abs(arg) < 1e-9 ? 1.0 : Math.Sin(arg) / arg) * w;
				kernels[phase * 2 * Half + k] = (float)h;
				total += h;
			}
			for (int k = 0; k < 2 * Half; k++)
			{
				kernels[phase * 2 * Half + k] = (float)(kernels[phase * 2 * Half + k] / total);
			}
		}
		return kernels;
	}

	/// <summary>Windowed-sinc resampling (Blackman, 32 taps a side, cut at 90% of the lower Nyquist): what LibVLC's
	/// resampler did, for the analysis only (the music you hear never goes through here).</summary>
	internal static float[] Resample(float[] input, int from, int to)
	{
		if (from == to || input.Length == 0)
		{
			return input;
		}
		float[] kernels = ResampleKernels(from, to, out int up, out int down);
		int length = (int)((long)input.Length * up / down);
		float[] output = new float[length];
		System.Threading.Tasks.Parallel.For(0, (length + 65535) / 65536, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 2 }, block =>
		{
			int end = Math.Min(length, (block + 1) * 65536);
			for (int i = block * 65536; i < end; i++)
			{
				long position = (long)i * down;
				int first = (int)(position / up) - Half + 1;
				int k0 = (i % up) * 2 * Half;
				float sum = 0;
				if (first >= 0 && first + 2 * Half <= input.Length)
				{
					for (int k = 0; k < 2 * Half; k++)
					{
						sum += kernels[k0 + k] * input[first + k];
					}
				}
				else
				{
					for (int k = 0; k < 2 * Half; k++)
					{
						int j = first + k;
						if (j >= 0 && j < input.Length)
						{
							sum += kernels[k0 + k] * input[j];
						}
					}
				}
				output[i] = sum;
			}
		});
		return output;
	}

	private static int Gcd(int a, int b)
	{
		while (b != 0)
		{
			(a, b) = (b, a % b);
		}
		return a;
	}

	private static readonly System.Net.Http.HttpClient Http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };

	/// <summary>The whole audio file in ranges (the stream server slows down requests without one); false on any failure
	/// or past 60 s, and the analysis then reads the stream through LibVLC as before. Measures the internet on the way.</summary>
	private const double SlowSpeed = 40, FastSpeed = 120; // KB/s; the best quality needs about 20

	private async Task<bool> DownloadAsync(string url, string path)
	{
		using CancellationTokenSource limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
		try
		{
			await using FileStream file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);
			long start = 0, total = -1;
			while (total < 0 || start < total)
			{
				if (MusicFirst.Now)
				{
					limit.CancelAfter(Timeout.Infinite);
					await MusicFirst.WaitAsync();
					limit.CancelAfter(TimeSpan.FromSeconds(60));
				}
				long Chunk = _streams.SlowNet ? 1 << 18 : 1 << 20;
				long asked = System.Diagnostics.Stopwatch.GetTimestamp();
				using System.Net.Http.HttpRequestMessage request = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
				request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(start, start + Chunk - 1);
				using System.Net.Http.HttpResponseMessage response = await Http.SendAsync(request, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, limit.Token);
				if (response.StatusCode != System.Net.HttpStatusCode.PartialContent)
				{
					return false;
				}
				total = response.Content.Headers.ContentRange?.Length ?? -1;
				if (total <= 0 || total > 200L * 1024 * 1024)
				{
					return false;
				}
				await using Stream body = await response.Content.ReadAsStreamAsync(limit.Token);
				long before = file.Position;
				await body.CopyToAsync(file, limit.Token);
				if (file.Position == before)
				{
					return false;
				}
				start = file.Position;
				double speed = (start - before) / 1024.0 / Math.Max(0.001, System.Diagnostics.Stopwatch.GetElapsedTime(asked).TotalSeconds);
				if (start - before > 100_000 && speed < SlowSpeed)
				{
					_streams.NoteSlow($"{speed:0} KB/s");
				}
				else if (start - before > 100_000 && speed > FastSpeed)
				{
					_streams.NoteFast();
				}
				if (_streams.SlowNet)
				{
					limit.CancelAfter(TimeSpan.FromSeconds(60)); // slow, but coming
				}
			}
			return true;
		}
		catch (Exception ex) when (ex is System.Net.Http.HttpRequestException || ex is IOException || ex is OperationCanceledException || ex is UnauthorizedAccessException)
		{
			App.Diagnose("Track analysis download failed: " + ex.GetType().Name);
			return false;
		}
	}

	private static async Task TranscodeAsync(LibVLC vlc, string url, string wav)
	{
		File.Delete(wav);
		using var media = new Media(vlc, url, FromType.FromLocation);
		media.AddOption($":sout=#transcode{{acodec=s16l,channels=2,samplerate={TranscodeRate}}}:std{{access=file,mux=wav,dst='{wav.Replace('\\', '/')}'}}");
		media.AddOption(":no-sout-video");
		media.AddOption(":network-caching=1000");
		var player = new MediaPlayer(media);
		// the continuation must not run on LibVLC's event thread: calling LibVLC from there deadlocks
		var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		player.EndReached += delegate
		{
			done.TrySetResult(true);
		};
		player.EncounteredError += delegate
		{
			done.TrySetResult(false);
		};
		try
		{
			player.Play();
			Task finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(90)));
			if (finished != done.Task || !done.Task.Result)
			{
				throw new IOException("Transcode did not finish");
			}
		}
		finally
		{
			Task stop = Task.Run(delegate
			{
				player.Stop();
				player.Dispose();
			});
			await Task.WhenAny(stop, Task.Delay(TimeSpan.FromSeconds(10)));
		}
	}

	/// <summary>
	/// Reads LibVLC's 16-bit WAV a block at a time, resamples it to <paramref name="to"/> Hz and feeds the analysis as it
	/// goes: the same samples as <see cref="ReadWav"/> followed by <see cref="Resample"/>, bit for bit, without the song in
	/// memory (measured 10/12/2026: a 30-minute mix allocated 507 MB the old way, 27 MB this way).
	/// </summary>
	internal static BeatAnalysis.Stream ReadWavResampled(string path, int to, out BeatAnalysis.StereoLoudnessMeter? stereo)
	{
		using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
		ReadWavHeader(file, out int rate, out int channels, out long dataStart, out long dataLength);
		int frames = (int)Math.Min(int.MaxValue / 4, dataLength / (2 * channels));
		stereo = channels >= 2 ? new BeatAnalysis.StereoLoudnessMeter(rate) : null;
		if (rate == to || frames == 0)
		{
			file.Position = 0;
			float[] same = ReadWav(path, out _, out stereo);
			var direct = new BeatAnalysis.Stream(same.Length, to);
			foreach (float v in same)
			{
				direct.Add(v);
			}
			return direct;
		}
		float[] kernels = ResampleKernels(rate, to, out int up, out int down);
		int length = (int)((long)frames * up / down);
		var output = new BeatAnalysis.Stream(length, to);
		// the input still needed: samples [bufStart, bufStart + bufCount); unread ones (a short file) count as silence
		float[] buf = new float[1 << 17];
		long bufStart = 0;
		int bufCount = 0;
		int next = 0;
		long available = 0;
		file.Position = dataStart;
		byte[] block = new byte[65536 - 65536 % (2 * channels)];
		bool ended = false;
		while (next < length)
		{
			if (!ended && available < frames)
			{
				int want = (int)Math.Min(block.Length, (frames - available) * 2 * channels);
				int got = 0;
				while (got < want)
				{
					int n = file.Read(block, got, want - got);
					if (n <= 0)
					{
						break;
					}
					got += n;
				}
				int count = got / (2 * channels);
				if (count == 0)
				{
					ended = true;
				}
				// drop what no output needs any more, then make room
				long keepFrom = Math.Max(bufStart, (long)next * down / up - Half + 1);
				int drop = (int)Math.Max(0, Math.Min(bufCount, keepFrom - bufStart));
				if (drop > 0)
				{
					Array.Copy(buf, drop, buf, 0, bufCount - drop);
					bufStart += drop;
					bufCount -= drop;
				}
				if (bufCount + count > buf.Length)
				{
					Array.Resize(ref buf, Math.Max(buf.Length * 2, bufCount + count));
				}
				for (int k = 0; k < count; k++)
				{
					int sum = 0;
					for (int c = 0; c < channels; c++)
					{
						sum += BitConverter.ToInt16(block, (k * channels + c) * 2);
					}
					buf[bufCount++] = sum / (32768f * channels);
					stereo?.Add(BitConverter.ToInt16(block, k * channels * 2) / 32768f, BitConverter.ToInt16(block, (k * channels + 1) * 2) / 32768f);
				}
				available += count;
			}
			bool all = ended || available >= frames;
			for (; next < length; next++)
			{
				long position = (long)next * down;
				int first = (int)(position / up) - Half + 1;
				if (!all && first + 2 * Half > available)
				{
					break;
				}
				int k0 = (next % up) * 2 * Half;
				float sum = 0;
				for (int k = 0; k < 2 * Half; k++)
				{
					long j = first + k;
					// inside the song but past what the file held: silence, like the zeros left in ReadWav's array
					float x = j < 0 || j >= frames || j >= bufStart + bufCount ? 0f : buf[j - bufStart];
					sum += kernels[k0 + k] * x;
				}
				output.Add(sum);
			}
		}
		return output;
	}

	private static void ReadWavHeader(FileStream file, out int rate, out int channels, out long dataStart, out long dataLength)
	{
		using BinaryReader reader = new BinaryReader(file, System.Text.Encoding.ASCII, leaveOpen: true);
		rate = BeatAnalysis.SampleRate;
		long pos = 12;
		dataStart = -1;
		dataLength = 0;
		channels = 1;
		int bits = 16;
		while (pos + 8 <= file.Length)
		{
			file.Position = pos;
			string id = System.Text.Encoding.ASCII.GetString(reader.ReadBytes(4));
			int size = reader.ReadInt32();
			if (id == "fmt ")
			{
				file.Position = pos + 10;
				channels = reader.ReadInt16();
				rate = reader.ReadInt32();
				file.Position = pos + 22;
				bits = reader.ReadInt16();
			}
			else if (id == "data")
			{
				dataStart = pos + 8;
				dataLength = size <= 0 || dataStart + size > file.Length ? file.Length - dataStart : size;
				break;
			}
			pos += 8 + Math.Max(0, size) + (size & 1);
		}
		if (dataStart < 0 || bits != 16 || channels < 1 || channels > 8)
		{
			throw new InvalidDataException("Unexpected WAV");
		}
	}

	/// <summary>Reads LibVLC's 16-bit WAV (trusting the file size over the header, in case it was not finalised): the mono
	/// mix for the beat analysis and, for a stereo file, both channels for the loudness.</summary>
	private static float[] ReadWav(string path, out int rate, out BeatAnalysis.StereoLoudnessMeter? stereo)
	{
		// read in small blocks: the whole file (20+ MB for a song) used to sit in memory next to the samples
		using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
		using BinaryReader reader = new BinaryReader(file);
		rate = BeatAnalysis.SampleRate;
		long pos = 12, dataStart = -1, dataLength = 0;
		int channels = 1, bits = 16;
		while (pos + 8 <= file.Length)
		{
			file.Position = pos;
			string id = System.Text.Encoding.ASCII.GetString(reader.ReadBytes(4));
			int size = reader.ReadInt32();
			if (id == "fmt ")
			{
				file.Position = pos + 10;
				channels = reader.ReadInt16();
				rate = reader.ReadInt32();
				file.Position = pos + 22;
				bits = reader.ReadInt16();
			}
			else if (id == "data")
			{
				dataStart = pos + 8;
				dataLength = size <= 0 || dataStart + size > file.Length ? file.Length - dataStart : size;
				break;
			}
			pos += 8 + Math.Max(0, size) + (size & 1);
		}
		if (dataStart < 0 || bits != 16 || channels < 1 || channels > 8)
		{
			throw new InvalidDataException("Unexpected WAV");
		}
		int frames = (int)Math.Min(int.MaxValue / 4, dataLength / (2 * channels));
		float[] mono = new float[frames];
		stereo = channels >= 2 ? new BeatAnalysis.StereoLoudnessMeter(rate) : null;
		file.Position = dataStart;
		byte[] block = new byte[65536 - 65536 % (2 * channels)];
		int frame = 0;
		while (frame < frames)
		{
			int want = Math.Min(block.Length, (frames - frame) * 2 * channels);
			int got = 0;
			while (got < want)
			{
				int n = file.Read(block, got, want - got);
				if (n <= 0)
				{
					break;
				}
				got += n;
			}
			int count = got / (2 * channels);
			if (count == 0)
			{
				break;
			}
			for (int k = 0; k < count; k++, frame++)
			{
				int sum = 0;
				for (int c = 0; c < channels; c++)
				{
					sum += BitConverter.ToInt16(block, (k * channels + c) * 2);
				}
				mono[frame] = sum / (32768f * channels);
				stereo?.Add(BitConverter.ToInt16(block, k * channels * 2) / 32768f, BitConverter.ToInt16(block, (k * channels + 1) * 2) / 32768f);
			}
		}
		return mono;
	}

	private void Save(string file, TrackAnalysis result)
	{
		try
		{
			Directory.CreateDirectory(_folder);
			File.WriteAllText(file, JsonSerializer.Serialize(result));
			if (Interlocked.Exchange(ref _pruned, 1) == 0)
			{
				// once per session: keep only the most recently used analyses
				var old = new DirectoryInfo(_folder).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Skip(MaxCachedFiles);
				foreach (FileInfo f in old)
				{
					f.Delete();
				}
			}
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}

	private static string Safe(string videoId)
	{
		return new string(videoId.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
	}

	/// <summary>
	/// `--analysis-read-test` (with AUDIAL_DIAGNOSTICS and AUDIAL_WAV_DIR, a folder of 16-bit WAVs): checks that the block
	/// reader gives exactly the samples and loudness of the old whole-file read plus <see cref="Resample"/>, and logs how much
	/// memory each way allocates. Logs "ANALYSIS READ TEST PASS" or "ANALYSIS READ TEST FAIL".
	/// </summary>
	internal static void RunReadTest(string folder)
	{
		try
		{
			int files = 0;
			foreach (string wav in Directory.GetFiles(folder, "*.wav"))
			{
				long a0 = GC.GetAllocatedBytesForCurrentThread();
				float[] oldMono = ReadWav(wav, out int rate, out BeatAnalysis.StereoLoudnessMeter? oldStereo);
				if (rate != BeatAnalysis.SampleRate)
				{
					oldMono = Resample(oldMono, rate, BeatAnalysis.SampleRate);
				}
				long a1 = GC.GetAllocatedBytesForCurrentThread();
				TrackAnalysis r1 = BeatAnalysis.Analyze(oldMono, BeatAnalysis.SampleRate);
				long a2 = GC.GetAllocatedBytesForCurrentThread();
				BeatAnalysis.Stream newMono = ReadWavResampled(wav, BeatAnalysis.SampleRate, out BeatAnalysis.StereoLoudnessMeter? newStereo);
				TrackAnalysis r2 = BeatAnalysis.Analyze(newMono);
				long a3 = GC.GetAllocatedBytesForCurrentThread();
				double? l1 = oldStereo?.Result(), l2 = newStereo?.Result();
				string j1 = JsonSerializer.Serialize(r1), j2 = JsonSerializer.Serialize(r2);
				bool same = oldMono.Length == newMono.Length && Nullable.Equals(l1, l2) && j1 == j2;
				App.Diagnose($"ANALYSIS READ {Path.GetFileName(wav)}: {rate} Hz, {oldMono.Length} samples, {(same ? "identical" : $"DIFFERENT (length {oldMono.Length}/{newMono.Length}, loudness {l1}/{l2}) {j1} || {j2}")}, {r2.Bpm:0.0} BPM, allocated {(a2 - a0) / 1048576.0:0.0} MB before, {(a3 - a2) / 1048576.0:0.0} MB now");
				if (!same)
				{
					App.Diagnose("ANALYSIS READ TEST FAIL");
					return;
				}
				files++;
			}
			App.Diagnose(files > 0 ? "ANALYSIS READ TEST PASS" : "ANALYSIS READ TEST FAIL no wav files");
		}
		catch (Exception ex)
		{
			App.Diagnose("ANALYSIS READ TEST FAIL " + ex);
		}
	}

}
