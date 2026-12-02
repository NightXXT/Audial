using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace YtMusic.App.Platform.Games;

/// <summary>
/// Adds the "Audial" station to the Internet radio list of Euro Truck Simulator 2 / American Truck Simulator
/// (Documents\&lt;game&gt;\live_streams.sii). Backs the file up first, appends with the next index and an updated
/// counter, and never adds the station twice (an existing Audial entry just gets the current address).
/// </summary>
internal static class TruckSimRadio
{
	public const string StationName = "Audial";

	public static readonly (string Name, string Folder, string Process)[] Games =
	{
		("Euro Truck Simulator 2", "Euro Truck Simulator 2", "eurotrucks2"),
		("American Truck Simulator", "American Truck Simulator", "amtrucks"),
	};

	public static string DocumentsFolder(string folder) =>
		Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), folder);

	public static bool AnyGameRunning() =>
		Games.Any(g => Process.GetProcessesByName(g.Process).Length > 0);

	public enum Result { Added, Updated, AlreadyThere }

	/// <summary>Edits <paramref name="path"/> in place (backup next to it). Creates the file if the game never made one.</summary>
	public static Result AddStation(string path, string url)
	{
		string entry = $"{url}|{StationName}|Mix|PT|{GameRadioServer.Kbps}|1";
		string text;
		if (File.Exists(path))
		{
			byte[] raw = File.ReadAllBytes(path);
			text = new UTF8Encoding(false).GetString(raw);
			if (text.Length > 0 && text[0] == '﻿')
			{
				text = text.Substring(1);
			}
			if (text.StartsWith("ScsC", StringComparison.Ordinal) || !text.Contains("SiiNunit"))
			{
				throw new InvalidDataException("O arquivo live_streams.sii está num formato que o Audial não sabe editar (criptografado ou binário).");
			}
		}
		else
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			text = "SiiNunit\r\n{\r\nlive_stream_def : .live_streams {\r\n}\r\n}\r\n";
		}
		string nl = text.Contains("\r\n") ? "\r\n" : "\n";
		var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
		var dataLine = new Regex(@"^(\s*)stream_data\[(\d*)\]\s*:\s*""(.*)""\s*$");
		var countLine = new Regex(@"^(\s*)stream_data\s*:\s*(\d+)\s*$");
		int start = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*live_stream_def\s*:"));
		if (start < 0)
		{
			throw new InvalidDataException("O arquivo live_streams.sii não tem a lista de rádios (live_stream_def).");
		}
		int end = -1;
		int countAt = -1;
		var entries = new List<int>();
		bool indexed = false;
		for (int i = start + 1; i < lines.Count; i++)
		{
			string l = lines[i];
			if (Regex.IsMatch(l, @"^\s*}\s*$"))
			{
				end = i;
				break;
			}
			Match m = dataLine.Match(l);
			if (m.Success)
			{
				entries.Add(i);
				indexed |= m.Groups[2].Value.Length > 0;
			}
			else if (countLine.IsMatch(l))
			{
				countAt = i;
			}
		}
		if (end < 0)
		{
			throw new InvalidDataException("O arquivo live_streams.sii está incompleto (falta a chave de fechamento).");
		}
		foreach (int i in entries)
		{
			Match m = dataLine.Match(lines[i]);
			string[] fields = m.Groups[3].Value.Split('|');
			if (fields.Length >= 2 && fields[1].Trim() == StationName && fields[0].Contains("127.0.0.1"))
			{
				if (fields[0].Trim() == url)
				{
					return Result.AlreadyThere;
				}
				fields[0] = url;
				Backup(path);
				lines[i] = $"{m.Groups[1].Value}stream_data[{m.Groups[2].Value}]: \"{string.Join("|", fields)}\"";
				Save(path, lines, nl);
				return Result.Updated;
			}
		}
		string indent = entries.Count > 0 ? dataLine.Match(lines[entries[^1]]).Groups[1].Value : " ";
		if (countAt >= 0 || indexed || entries.Count == 0)
		{
			int count = entries.Count;
			if (countAt >= 0)
			{
				count = Math.Max(count, int.Parse(countLine.Match(lines[countAt]).Groups[2].Value));
			}
			lines.Insert(end, $"{indent}stream_data[{count}]: \"{entry}\"");
			string countText = $"{(countAt >= 0 ? countLine.Match(lines[countAt]).Groups[1].Value : indent)}stream_data: {count + 1}";
			if (countAt >= 0)
			{
				lines[countAt] = countText;
			}
			else
			{
				// The counter goes before the first item, as the game writes it.
				lines.Insert(entries.Count > 0 ? entries[0] : end, countText);
			}
		}
		else
		{
			// Old style list ("stream_data[]: ..."), no counter.
			lines.Insert(end, $"{indent}stream_data[]: \"{entry}\"");
		}
		if (File.Exists(path))
		{
			Backup(path);
		}
		Save(path, lines, nl);
		return Result.Added;
	}

	private static void Backup(string path)
	{
		string stem = path + ".audial-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
		string backup = stem + ".bak";
		for (int n = 2; File.Exists(backup); n++)
		{
			backup = stem + "-" + n + ".bak";
		}
		File.Copy(path, backup);
	}

	private static void Save(string path, List<string> lines, string nl)
	{
		string tmp = path + ".audial-tmp";
		File.WriteAllText(tmp, string.Join(nl, lines), new UTF8Encoding(false));
		File.Move(tmp, path, overwrite: true);
	}
}
