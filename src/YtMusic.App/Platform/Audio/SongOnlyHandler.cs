using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace YtMusic.App.Platform.Audio;

/// <summary>Why YouTube gave no address for a song.</summary>
internal enum StreamTrouble
{
	/// <summary>"Confirm you're not a bot", or too many requests: it holds for the whole network, so waiting is all there is.</summary>
	Refused,

	/// <summary>The address only opens the first minute of the song.</summary>
	OnlyTheStart,

	/// <summary>YouTube answered with an error.</summary>
	Answer,

	/// <summary>No answer at all.</summary>
	Offline
}

/// <summary>
/// Not an HttpRequestException on purpose: YoutubeExplode asks everything again, up to six times and without a pause,
/// when it sees one of those. How many times to try is for <see cref="StreamResolver"/> alone to say.
/// </summary>
internal sealed class StreamException : Exception
{
	public StreamTrouble Trouble { get; }

	public int? Status { get; }

	/// <summary>How long nothing will be asked, after a refusal.</summary>
	public TimeSpan Wait { get; init; }

	public StreamException(StreamTrouble trouble, int? status = null, Exception? inner = null)
		: base(trouble + (status.HasValue ? " (HTTP " + status + ")" : ""), inner)
	{
		Trouble = trouble;
		Status = status;
	}
}

/// <summary>
/// Under YoutubeExplode, leaves only the one audio stream that will play in YouTube's answer. YoutubeExplode tries
/// every stream it finds, the video ones too: 29 requests for a song, and one video stream that failed made it start
/// over until it gave up, more than 500 requests later (measured 1/1/2027) — with the song itself fine. So many
/// requests are what makes YouTube refuse a network. With a single stream left, a song costs two.
/// </summary>
internal sealed class SongOnlyHandler : DelegatingHandler
{
	private readonly Func<bool> _dataSaver;

	/// <summary>Gets what else each answer said: the song, the address of its lightest stream, its bitrate, and how long the answer took.</summary>
	private readonly Action<string, string, long, TimeSpan>? _answered;

	public SongOnlyHandler(HttpMessageHandler inner, Func<bool> dataSaver, Action<string, string, long, TimeSpan>? answered = null)
		: base(inner)
	{
		_dataSaver = dataSaver;
		_answered = answered;
	}

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		string path = request.RequestUri?.AbsolutePath ?? "";
		HttpResponseMessage response;
		long asked = Stopwatch.GetTimestamp();
		try
		{
			response = await base.SendAsync(request, cancellationToken);
		}
		catch (HttpRequestException ex)
		{
			throw new StreamException(StreamTrouble.Offline, null, ex);
		}
		int status = (int)response.StatusCode;
		bool media = path.Contains("/videoplayback", StringComparison.Ordinal);
		// YoutubeExplode reads a 404 itself: a stream that isn't there
		if (status >= 400 && status != 404)
		{
			response.Dispose();
			throw new StreamException(status is 403 or 410 or 429 ? (media && status != 429 ? StreamTrouble.OnlyTheStart : StreamTrouble.Refused) : StreamTrouble.Answer, status);
		}
		if (path.EndsWith("/youtubei/v1/player", StringComparison.Ordinal) && response.StatusCode == HttpStatusCode.OK)
		{
			string text = await response.Content.ReadAsStringAsync(cancellationToken);
			HttpContent old = response.Content;
			TimeSpan took = Stopwatch.GetElapsedTime(asked);
			response.Content = new StringContent(KeepSong(text, _dataSaver(), (id, url, bitrate) => _answered?.Invoke(id, url, bitrate, took)), Encoding.UTF8, "application/json");
			old.Dispose();
		}
		return response;
	}

	/// <summary>The answer with one stream: the best Opus (or the lightest, saving data), AAC when there is no Opus.</summary>
	internal static string KeepSong(string answer, bool light, Action<string, string, long>? lightest = null)
	{
		JsonNode? root;
		try
		{
			root = JsonNode.Parse(answer);
		}
		catch (JsonException)
		{
			return answer;
		}
		if (root?["streamingData"] is not JsonObject data || data["adaptiveFormats"] is not JsonArray formats)
		{
			return answer;
		}
		JsonObject[] audio = formats.OfType<JsonObject>().Where(f => Text(f, "mimeType").StartsWith("audio/", StringComparison.Ordinal)
			&& (Text(f, "url").Length > 0 || Text(f, "signatureCipher").Length > 0 || Text(f, "cipher").Length > 0)).ToArray();
		// a dubbed video has one audio per language, and some songs a second version with the loudness squeezed (DRC)
		audio = Prefer(audio, f => f["audioTrack"] == null || f["audioTrack"]?["audioIsDefault"]?.ToString() == "true");
		audio = Prefer(audio, f => f["isDrc"]?.ToString() != "true");
		audio = Prefer(audio, f => Text(f, "mimeType").Contains("opus", StringComparison.OrdinalIgnoreCase));
		JsonObject? song = light ? audio.MinBy(Bitrate) : audio.MaxBy(Bitrate);
		if (song == null)
		{
			return answer;
		}
		JsonObject small = audio.MinBy(Bitrate)!;
		lightest?.Invoke(root["videoDetails"]?["videoId"]?.ToString() ?? "", Text(small, "url"), Bitrate(small));
		data["adaptiveFormats"] = new JsonArray(song.DeepClone());
		data.Remove("formats");
		data.Remove("dashManifestUrl");
		return root.ToJsonString();
	}

	private static JsonObject[] Prefer(JsonObject[] all, Func<JsonObject, bool> better)
	{
		JsonObject[] some = all.Where(better).ToArray();
		return some.Length > 0 ? some : all;
	}

	private static string Text(JsonObject format, string name)
	{
		return format[name]?.ToString() ?? "";
	}

	private static long Bitrate(JsonObject format)
	{
		return long.TryParse(Text(format, "bitrate"), out long bitrate) ? bitrate : 0;
	}
}
