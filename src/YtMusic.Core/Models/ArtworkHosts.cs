using System;

namespace YtMusic.Core.Models;

/// <summary>
/// Covers only come from YouTube's image servers. Anything that leaves this computer with a cover (the live overlay,
/// Discord) or arrives from someone else (a listening room) is checked here, so nobody can slip in an image of their own.
/// </summary>
public static class ArtworkHosts
{
	private static readonly string[] Suffixes = new string[3] { ".ytimg.com", ".googleusercontent.com", ".ggpht.com" };

	public static bool IsAllowed(string? url)
	{
		if (url == null || url.Length > 2048 || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
		{
			return false;
		}
		if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length > 0)
		{
			return false;
		}
		string host = uri.IdnHost.ToLowerInvariant();
		foreach (string suffix in Suffixes)
		{
			if (host.EndsWith(suffix, StringComparison.Ordinal) && host.Length > suffix.Length)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// A frame of a video (i.ytimg.com/vi/...), not an album cover: these show the video's own picture, often with the
	/// channel's text on it. Audial shows its own cover in their place, here and wherever a cover leaves the computer.
	/// </summary>
	public static bool IsVideoFrame(string? url)
	{
		if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
		{
			return false;
		}
		string host = uri.IdnHost.ToLowerInvariant();
		if (host != "ytimg.com" && !host.EndsWith(".ytimg.com", StringComparison.Ordinal))
		{
			return false;
		}
		string path = uri.AbsolutePath;
		return path.StartsWith("/vi/", StringComparison.Ordinal) || path.StartsWith("/vi_webp/", StringComparison.Ordinal)
			|| path.StartsWith("/an_webp/", StringComparison.Ordinal);
	}
}
