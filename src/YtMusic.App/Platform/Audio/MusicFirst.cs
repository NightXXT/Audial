using System.Threading;
using System.Threading.Tasks;

namespace YtMusic.App.Platform.Audio;

/// <summary>
/// On a crowded network everything the app asks for slows down the song: while it opens, or while the internet is slow
/// and the song hasn't all come, what can wait (the analyses, the covers made for the home page) does.
/// </summary>
internal static class MusicFirst
{
	private static volatile bool _now;

	public static bool Now
	{
		get => _now;
		set => _now = value;
	}

	/// <summary>At most 5 minutes, so a song left on a bad network doesn't hold the rest forever.</summary>
	public static async Task WaitAsync(CancellationToken ct = default)
	{
		for (int i = 0; i < 1000 && _now; i++)
		{
			await Task.Delay(300, ct);
		}
	}
}
