using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using YtMusic.App.Views;
using YtMusic.Services.Import;

namespace YtMusic.App;

/// <summary>
/// `--spotify-import-test` (with --music-public and AUDIAL_DIAGNOSTICS; samples from AUDIAL_IMPORT_SAMPLES):
/// checks the file reader against broken and hostile input, then imports the sample CSV and JSON through the
/// real screen, logging every match, the hit rate and "SHOT name" for each screen. Ends with
/// "IMPORT TEST PASS" or "IMPORT TEST FAIL".
/// </summary>
public sealed partial class MainWindow
{
	private static readonly string[] ImportTestFakes = { "Zzyzx", "Qwrtpl", "Fake Song" };

	private async Task RunSpotifyImportTestAsync(string samples)
	{
		bool ok = true;
		void Check(bool cond, string what)
		{
			App.Diagnose((cond ? "IMPORT ok   " : "IMPORT FAIL ") + what);
			ok &= cond;
		}
		try
		{
			// Reader: broken and hostile files must give a clear message, never a crash.
			Check(Throws(() => SpotifyExportReader.Read(Encoding.UTF8.GetBytes("a,b,c\n1,2,3\n"), "x", ".csv")), "CSV sem colunas de música é recusado");
			IReadOnlyList<ImportedPlaylist> broken = SpotifyExportReader.Read(Encoding.UTF8.GetBytes("\"Track Name\",\"Artist Name(s)\"\n\"Song A\",\"Art\"\n\"Song \"\"B\"\"\",\"X,Y\"\n\"Unclosed,\"Z\n"), "Minha_lista (1)", ".csv");
			Check(broken.Count == 1 && broken[0].Name == "Minha lista" && broken[0].Tracks.Count == 3 && broken[0].Tracks[1].Title == "Song \"B\"" && broken[0].Tracks[1].Artists.Count == 2, "CSV com aspas e aspa sem fechar é lido sem travar");
			Check(Throws(() => SpotifyExportReader.Read(Encoding.UTF8.GetBytes("{ \"playlists\": [ { \"name\": "), "x", ".json")), "JSON cortado é recusado");
			Check(Throws(() => SpotifyExportReader.Read(new byte[SpotifyExportReader.MaxFileBytes + 1], "x", ".csv")), "arquivo acima de 50 MB é recusado");
			StringBuilder huge = new StringBuilder("Track Name,Artist Name(s)\n");
			for (int i = 0; i < SpotifyExportReader.MaxTracks + 5; i++)
			{
				huge.Append("S").Append(i).Append(",A\n");
			}
			Check(Throws(() => SpotifyExportReader.Read(Encoding.UTF8.GetBytes(huge.ToString()), "x", ".csv")), "mais de 10 mil músicas é recusado");
			byte[] json = File.ReadAllBytes(Path.Combine(samples, "Playlist1.json"));
			using (MemoryStream zipBytes = new MemoryStream())
			{
				using (ZipArchive zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, leaveOpen: true))
				{
					using (Stream s = zip.CreateEntry("Spotify Account Data/Playlist1.json").Open())
					{
						s.Write(json);
					}
					using (Stream s = zip.CreateEntry("../../../Windows/evil.exe").Open())
					{
						s.Write(new byte[] { 1, 2, 3 });
					}
					using (Stream s = zip.CreateEntry("Spotify Account Data/StreamingHistory0.json").Open())
					{
						s.Write(Encoding.UTF8.GetBytes("[]"));
					}
				}
				IReadOnlyList<ImportedPlaylist> fromZip = SpotifyExportReader.Read(zipBytes.ToArray(), "dados", ".zip");
				Check(fromZip.Count == 2 && fromZip.Sum((ImportedPlaylist p) => p.Tracks.Count) == 14, "zip: só o Playlist1.json é lido (2 playlists, 14 músicas; podcast ignorado)");
			}

			// Matching through the real screen.
			NavigateTo("playlists");
			await Task.Delay(1500);
			await Shot("playlists-botao");
			ContentFrame.Navigate(typeof(SpotifyImportPage));
			await Task.Delay(1200);
			SpotifyImportPage page = (SpotifyImportPage)ContentFrame.Content;
			await Shot("importar-inicio");
			int total = 0, right = 0;

			Task csv = page.LoadAsync(Path.Combine(samples, "Minhas_Favoritas.csv"));
			await Task.Delay(2500);
			await Shot("importar-progresso");
			await csv;
			await Task.Delay(800);
			await Shot("importar-resumo-csv");
			Score(page, ref total, ref right);
			page.Save();
			await Task.Delay(800);
			await Shot("importar-criada");

			ContentFrame.Navigate(typeof(SpotifyImportPage));
			await Task.Delay(1000);
			page = (SpotifyImportPage)ContentFrame.Content;
			await page.LoadAsync(Path.Combine(samples, "Playlist1.json"));
			await Task.Delay(800);
			Check(page.Stage == "choose", "JSON com 2 playlists pede para escolher");
			await Shot("importar-escolher");
			IReadOnlyList<ImportedPlaylist> both = SpotifyExportReader.ReadFile(Path.Combine(samples, "Playlist1.json"));
			await page.RunAsync(both);
			await Task.Delay(800);
			await Shot("importar-resumo-json");
			Score(page, ref total, ref right);
			string[] knownIds = page.Results.SelectMany((SpotifyImportPage.PlaylistResult r) => r.Matches).Where((TrackMatch m) => m.Status == MatchStatus.Found && m.Best != null).Select((TrackMatch m) => m.Best!.Id).Distinct().Take(3).ToArray();
			page.Save();
			double rate = total == 0 ? 0 : 100.0 * right / total;
			App.Diagnose($"IMPORT RATE {right}/{total} = {rate:0.0}%");
			Check(rate >= 85.0, "taxa de acerto de pelo menos 85%");

			// Google Takeout: songs come by video id (looked up, never searched); a removed video is "missing".
			string takeout = Path.Combine(Path.GetTempPath(), "audial-takeout-test-" + Environment.ProcessId + ".zip");
			try
			{
				using (ZipArchive zip = ZipFile.Open(takeout, ZipArchiveMode.Create))
				{
					using (StreamWriter w = new StreamWriter(zip.CreateEntry("Takeout/YouTube e YouTube Music/playlists/Teste do Takeout-vídeos.csv").Open()))
					{
						w.Write("ID do vídeo,Carimbo de data/hora da criação do vídeo da playlist\n" + string.Join("", knownIds.Select((string id) => id + ",2026-01-01T00:00:00+00:00\n")) + "AAAAAAAAAAA,2026-01-01T00:00:00+00:00\n");
					}
					using (StreamWriter w = new StreamWriter(zip.CreateEntry("Takeout/YouTube e YouTube Music/playlists/Liked music-videos.csv").Open()))
					{
						w.Write("Video ID,Playlist Video Creation Timestamp\n" + knownIds[0] + ",2026\n");
					}
					using (StreamWriter w = new StreamWriter(zip.CreateEntry("Takeout/YouTube e YouTube Music/history/watch-history.html").Open()))
					{
						w.Write("<html></html>");
					}
				}
				ContentFrame.Navigate(typeof(SpotifyImportPage));
				await Task.Delay(1000);
				page = (SpotifyImportPage)ContentFrame.Content;
				await page.LoadAsync(takeout);
				await Task.Delay(800);
				Check(page.Stage == "choose", "Takeout com 2 playlists pede para escolher");
				await Shot("importar-takeout-escolher");
				IReadOnlyList<ImportedPlaylist> fromTakeout = SpotifyExportReader.ReadFile(takeout);
				Check(fromTakeout.Count == 2 && fromTakeout.Any((ImportedPlaylist p) => p.Name == "Músicas curtidas") && fromTakeout.Any((ImportedPlaylist p) => p.Name == "Teste do Takeout" && p.Tracks.Count == knownIds.Length + 1), "Takeout: 2 playlists, nomes certos, histórico ignorado");
				await page.RunAsync(fromTakeout);
				await Task.Delay(800);
				await Shot("importar-takeout-resumo");
				TrackMatch[] got = page.Results.SelectMany((SpotifyImportPage.PlaylistResult r) => r.Matches).ToArray();
				foreach (TrackMatch m in got)
				{
					App.Diagnose($"IMPORT TAKEOUT {m.Status,-7} {m.Source.VideoId} -> {m.Best?.Title} / {m.Best?.Artist}");
				}
				Check(got.Count((TrackMatch m) => m.Status == MatchStatus.Found && m.Best!.Id == m.Source.VideoId) == knownIds.Length + 1 && got.Count((TrackMatch m) => m.Status == MatchStatus.Missing) == 1, "Takeout: cada id vira a própria música e o vídeo removido fica de fora");
				SpotifyImportJob.Clear();
			}
			finally
			{
				File.Delete(takeout);
			}

			// The search goes on while the person is elsewhere, the sidebar shows it, and the result waits on the page.
			ContentFrame.Navigate(typeof(SpotifyImportPage));
			await Task.Delay(800);
			page = (SpotifyImportPage)ContentFrame.Content;
			_ = page.RunAsync(both);
			await Task.Delay(1500);
			NavigateTo("home");
			await Task.Delay(1500);
			SpotifyImportJob? job = SpotifyImportJob.Current;
			Check(job != null && !job.Cancelled && job.Done > 0, "a busca não para ao sair da tela");
			App.Diagnose($"IMPORT fora da tela: {job?.Done} de {job?.Total}");
			await Shot("importar-barra-lateral");
			if (job != null)
			{
				await job.Completion;
			}
			Check(SpotifyImportJob.Current == job && job!.Results.Count == 2 && !job.Cancelled, "terminou sozinha com as 2 playlists");
			await Shot("importar-pronta-barra-lateral");
			ContentFrame.Navigate(typeof(SpotifyImportPage));
			await Task.Delay(1000);
			page = (SpotifyImportPage)ContentFrame.Content;
			Check(page.Stage == "summary" && page.Results.Count == 2, "voltando à tela, o resumo está lá");
			page.Save();
			Check(SpotifyImportJob.Current == null, "depois de criar, o aviso some");
			NavigateTo("playlists");
			await Task.Delay(1500);
			await Shot("playlists-depois");
		}
		catch (Exception ex)
		{
			App.Diagnose("IMPORT FAIL exception " + ex);
			ok = false;
		}
		App.Diagnose(ok ? "IMPORT TEST PASS" : "IMPORT TEST FAIL");
	}

	private static bool Throws(Func<object> read)
	{
		try
		{
			read();
			return false;
		}
		catch (ImportFileException ex)
		{
			App.Diagnose("IMPORT       mensagem: " + ex.Message);
			return true;
		}
	}

	private static async Task Shot(string name)
	{
		App.Diagnose("SHOT " + name);
		await Task.Delay(2500);
	}

	/// <summary>A fake song is right when it is not found; a real one when the pick has its name and its first artist.</summary>
	private static void Score(SpotifyImportPage page, ref int total, ref int right)
	{
		foreach (SpotifyImportPage.PlaylistResult r in page.Results)
		{
			foreach (TrackMatch m in r.Matches)
			{
				bool fake = ImportTestFakes.Any((string f) => m.Source.Title.StartsWith(f, StringComparison.Ordinal));
				string got = m.Best == null ? "—" : $"{m.Best.Title} / {m.Best.Artist} / {m.Best.Duration} / {m.Best.Id}";
				bool correct;
				if (fake)
				{
					correct = m.Status == MatchStatus.Missing;
				}
				else if (m.Best == null)
				{
					correct = false;
				}
				else
				{
					string want = TrackMatcher.CoreTitle(m.Source.Title), have = TrackMatcher.CoreTitle(m.Best.Title);
					string artist = TrackMatcher.Fold(m.Source.Artists.FirstOrDefault() ?? "");
					correct = (have == want || have.StartsWith(want + " ") || want.StartsWith(have + " ")) && (TrackMatcher.Fold(m.Best.Artist + " " + m.Best.Title).Replace(" ", "").Contains(artist.Replace(" ", "")) || artist.Replace(" ", "").StartsWith(TrackMatcher.Fold(m.Best.Artist.Split(',')[0]).Replace(" ", ""), StringComparison.Ordinal));
				}
				total++;
				if (correct)
				{
					right++;
				}
				string score = m.Candidates.Count > 0 ? m.Candidates[0].Score.ToString("0.00") : "-";
				App.Diagnose($"IMPORT MATCH [{(correct ? "certo" : "ERRO ")}] {m.Status,-7} {score}  {m.Source.Title} / {m.Source.ArtistLine} / {m.Source.Duration}  ->  {got}");
			}
		}
	}
}
