using System;

namespace YtMusic.Core.Abstractions;

/// <summary>
/// YouTube refused a search because of too many requests from this network: searches typed by the person rest for
/// 1, 3, then 5 minutes, asking nothing, since insisting only makes the refusal last. The first good answer resets it.
/// </summary>
public static class SearchPause
{
	private static readonly int[] Waits = { 60, 180, 300 };

	private static readonly object Gate = new object();

	private static long _until;

	private static int _times;

	/// <summary>Seconds left before a search may be asked again (0: now).</summary>
	public static int SecondsLeft
	{
		get
		{
			lock (Gate)
			{
				return (int)((Math.Max(0, _until - Environment.TickCount64) + 999) / 1000);
			}
		}
	}

	public static void Refused()
	{
		lock (Gate)
		{
			long now = Environment.TickCount64;
			if (_until > now)
			{
				return; // requests that were already on their way count once
			}
			_until = now + Waits[Math.Min(_times, Waits.Length - 1)] * 1000L;
			_times++;
		}
	}

	public static void Answered()
	{
		lock (Gate)
		{
			_until = 0;
			_times = 0;
		}
	}
}
