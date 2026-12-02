using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace YtMusic.Core.Models;

public enum YouTubeLinkKind
{
	/// <summary>A song or video (watch?v=, youtu.be, shorts, live, embed).</summary>
	Video,
	/// <summary>A playlist or an album (playlist?list=, browse/MPREb_…, browse/VL…).</summary>
	Playlist,
	/// <summary>A channel or artist page.</summary>
	Channel,
}

/// <summary>
/// A YouTube or YouTube Music link pasted into the search box. <see cref="PlaylistId"/> is the playlist a song link
/// was shared from (watch?v=…&amp;list=…), when there is one.
/// </summary>
public sealed record YouTubeLink(YouTubeLinkKind Kind, string Id, string? PlaylistId = null)
{
	private static readonly Regex VideoId = new Regex("^[A-Za-z0-9_-]{11}$", RegexOptions.CultureInvariant);

	private static readonly Regex ListId = new Regex("^[A-Za-z0-9_-]{2,64}$", RegexOptions.CultureInvariant);

	public static bool TryParse(string? text, out YouTubeLink? link)
	{
		link = null;
		string value = (text ?? "").Trim();
		if (value.Length == 0 || value.Length > 2000 || value.Contains(' '))
		{
			return false;
		}
		if (!value.Contains("://", StringComparison.Ordinal))
		{
			value = "https://" + value;
		}
		if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
		{
			return false;
		}
		string host = uri.Host.ToLowerInvariant();
		foreach (string prefix in new[] { "www.", "m.", "music." })
		{
			if (host.StartsWith(prefix, StringComparison.Ordinal))
			{
				host = host.Substring(prefix.Length);
			}
		}
		string[] path = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
		Dictionary<string, string> query = Query(uri.Query);
		query.TryGetValue("list", out string? list);
		if (list != null && !ListId.IsMatch(list))
		{
			list = null;
		}
		if (host == "youtu.be")
		{
			return path.Length >= 1 && Video(path[0], list, out link);
		}
		if (host != "youtube.com" && host != "youtube-nocookie.com")
		{
			return false;
		}
		string first = path.Length > 0 ? path[0].ToLowerInvariant() : "";
		switch (first)
		{
		case "watch":
			if (query.TryGetValue("v", out string? v) && Video(v, list, out link))
			{
				return true;
			}
			return list != null && Playlist(list, out link);
		case "shorts":
		case "live":
		case "embed":
		case "v":
			return path.Length >= 2 && Video(path[1], list, out link);
		case "playlist":
			return list != null && Playlist(list, out link);
		case "browse":
			if (path.Length < 2)
			{
				return false;
			}
			if (path[1].StartsWith("UC", StringComparison.Ordinal))
			{
				link = new YouTubeLink(YouTubeLinkKind.Channel, path[1]);
				return true;
			}
			return Playlist(path[1], out link);
		case "channel":
			if (path.Length >= 2 && path[1].StartsWith("UC", StringComparison.Ordinal) && ListId.IsMatch(path[1]))
			{
				link = new YouTubeLink(YouTubeLinkKind.Channel, path[1]);
				return true;
			}
			return false;
		default:
			// youtube.com/@artista
			if (first.StartsWith('@') && first.Length > 1)
			{
				link = new YouTubeLink(YouTubeLinkKind.Channel, path[0]);
				return true;
			}
			return false;
		}
	}

	private static bool Video(string id, string? list, out YouTubeLink? link)
	{
		link = VideoId.IsMatch(id) ? new YouTubeLink(YouTubeLinkKind.Video, id, list) : null;
		return link != null;
	}

	private static bool Playlist(string id, out YouTubeLink? link)
	{
		if (id.StartsWith("VL", StringComparison.Ordinal))
		{
			id = id.Substring(2);
		}
		link = ListId.IsMatch(id) ? new YouTubeLink(YouTubeLinkKind.Playlist, id) : null;
		return link != null;
	}

	private static Dictionary<string, string> Query(string query)
	{
		var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (string pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			int eq = pair.IndexOf('=');
			if (eq > 0)
			{
				result[Uri.UnescapeDataString(pair.Substring(0, eq))] = Uri.UnescapeDataString(pair.Substring(eq + 1));
			}
		}
		return result;
	}
}
