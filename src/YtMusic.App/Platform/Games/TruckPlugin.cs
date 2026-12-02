using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace YtMusic.App.Platform.Games;

/// <summary>
/// Installs / removes the Audial telemetry plugin (audial_truck.dll, shipped next to the app in TruckPlugin\) in
/// &lt;game&gt;\bin\win_x64\plugins of every ETS2/ATS install found through Steam's libraryfolders.vdf.
/// </summary>
internal static class TruckPlugin
{
	public const string DllName = "audial_truck.dll";

	public static string Source => Path.Combine(AppContext.BaseDirectory, "TruckPlugin", DllName);

	public static List<(string Game, string Folder)> FindGames()
	{
		var found = new List<(string, string)>();
		foreach (string library in SteamLibraries())
		{
			foreach (var g in TruckSimRadio.Games)
			{
				string dir = Path.Combine(library, "steamapps", "common", g.Folder);
				if (File.Exists(Path.Combine(dir, "bin", "win_x64", g.Process + ".exe")))
				{
					found.Add((g.Name, dir));
				}
			}
		}
		return found;
	}

	public static string PluginPath(string gameFolder) => Path.Combine(gameFolder, "bin", "win_x64", "plugins", DllName);

	public static void Install(string gameFolder)
	{
		string target = PluginPath(gameFolder);
		Directory.CreateDirectory(Path.GetDirectoryName(target)!);
		File.Copy(Source, target, overwrite: true);
	}

	public static bool Remove(string gameFolder)
	{
		string target = PluginPath(gameFolder);
		if (!File.Exists(target))
		{
			return false;
		}
		File.Delete(target);
		return true;
	}

	private static IEnumerable<string> SteamLibraries()
	{
		string? steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
			?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
		var result = new List<string>();
		if (string.IsNullOrEmpty(steam))
		{
			return result;
		}
		steam = steam.Replace('/', '\\');
		result.Add(steam);
		string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
		try
		{
			foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
			{
				result.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
			}
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
		return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
	}
}
