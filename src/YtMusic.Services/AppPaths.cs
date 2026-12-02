using System;
using System.IO;

namespace YtMusic.Services;

public static class AppPaths
{
	/// <summary>
	/// Where settings, history and sessions live. AUDIAL_DATA_DIR points a test run at another folder,
	/// so it can be measured or debugged without touching the copy of the app in daily use.
	/// </summary>
	public static string DataDirectory
	{
		get
		{
			string text = Environment.GetEnvironmentVariable("AUDIAL_DATA_DIR");
			if (string.IsNullOrWhiteSpace(text))
			{
				text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YtMusicDesktop");
			}
			Directory.CreateDirectory(text);
			return text;
		}
	}
}
