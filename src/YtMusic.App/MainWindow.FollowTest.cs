using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.App.Platform;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Services.Import;
using YtMusic.Services.Library;

namespace YtMusic.App;

/// <summary>
/// `--follow-test` (with --music-public and AUDIAL_DIAGNOSTICS, in a data folder of its own): checks the link reader,
/// then brings a public Spotify playlist (AUDIAL_FOLLOW_SPOTIFY, a link) and a public YouTube Music playlist (the first
/// one a search finds), syncs each again (the second Spotify read must reuse every match) and stops following.
/// Logs "FOLLOW ..." lines and ends with "FOLLOW TEST PASS" or "FOLLOW TEST FAIL".
/// </summary>
public sealed partial class MainWindow
{
	private async Task RunFollowTestAsync()
	{
		bool ok = true;
		void Check(bool cond, string what)
		{
			App.Diagnose((cond ? "FOLLOW ok   " : "FOLLOW FAIL ") + what);
			ok &= cond;
		}
		try
		{
			Check(PlaylistLinks.Parse("https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M?si=abc")?.Id == "37i9dQZF1DXcBWIGoYBM5M", "link do Spotify com ?si=");
			Check(PlaylistLinks.Parse("https://open.spotify.com/intl-pt/playlist/37i9dQZF1DXcBWIGoYBM5M")?.Kind == PlaylistLinkKind.Spotify, "link do Spotify com /intl-pt/");
			Check(PlaylistLinks.Parse("spotify:playlist:37i9dQZF1DXcBWIGoYBM5M") != null, "spotify:playlist:");
			Check(PlaylistLinks.Parse("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PLx0sYbCqOb8TBPRdmBHs5Iftvv9TPboYG")?.Id == "PLx0sYbCqOb8TBPRdmBHs5Iftvv9TPboYG", "link do YouTube com watch e list");
			Check(PlaylistLinks.Parse("https://music.youtube.com/playlist?list=RDCLAK5uy_kmPRjHDECIcuVwnKsx2Ng7fyNgFKWNJFs") == null, "mix do YouTube é recusado");
			Check(PlaylistLinks.Parse("https://open.spotify.com/track/0KZi2EIPlUGzm75Mcp9MGo") == null, "link de música (não playlist) é recusado");
			Check(PlaylistLinks.Parse("oi, tudo bem?") == null, "texto qualquer é recusado");

			ILocalPlaylists store = App.GetService<ILocalPlaylists>();
			string spotifyUrl = Environment.GetEnvironmentVariable("AUDIAL_FOLLOW_SPOTIFY") ?? "https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M";
			PlaylistLinkInfo spotify = PlaylistLinks.Parse(spotifyUrl)!;
			Stopwatch watch = Stopwatch.StartNew();
			LocalPlaylist? fromSpotify = await PlaylistFollowService.FollowAsync(spotify, null, CancellationToken.None);
			Check(fromSpotify?.Link != null && fromSpotify.Tracks.Count > 0, $"Spotify trazida: {fromSpotify?.Title} com {fromSpotify?.Tracks.Count} músicas, {fromSpotify?.Link?.Missing} não achadas, em {watch.Elapsed.TotalSeconds:0} s");
			if (fromSpotify?.Link != null)
			{
				int read = fromSpotify.Link.Matches?.Count ?? 0;
				Check(fromSpotify.Tracks.Count >= read * 0.8, $"achou pelo menos 80% ({fromSpotify.Tracks.Count} de {read})");
				foreach (Track t in fromSpotify.Tracks.Take(5))
				{
					App.Diagnose($"FOLLOW   {t.Title} — {t.Artist} ({t.Id})");
				}
				watch.Restart();
				bool synced = await PlaylistFollowService.SyncAsync(fromSpotify, retryMissing: false, null, CancellationToken.None);
				LocalPlaylist again = store.Get(fromSpotify.Id)!;
				Check(synced && again.Tracks.Count == fromSpotify.Tracks.Count, $"sincronizou de novo em {watch.Elapsed.TotalSeconds:0.0} s com {again.Tracks.Count} músicas");
				Check(watch.Elapsed < TimeSpan.FromSeconds(15), "a segunda leitura reaproveitou as músicas já achadas (rápida)");
				LocalPlaylist? twice = await PlaylistFollowService.FollowAsync(spotify, null, CancellationToken.None);
				Check(twice?.Id == fromSpotify.Id && store.All.Count((LocalPlaylist p) => p.Link?.SourceId == spotify.Id) == 1, "trazer o mesmo link de novo não duplica");
				App.Diagnose("FOLLOW   legenda: " + YtMusic.App.Views.FollowPlaylistDialog.Describe(again.Link!));
			}

			YouTubeMusicLibraryProvider music = App.GetService<YouTubeMusicLibraryProvider>();
			PlaylistSummary? yt = (await music.SearchAsync("top 100 brasil", SearchKind.Playlists, CancellationToken.None)).Playlists.FirstOrDefault();
			Check(yt != null, "achou uma playlist pública do YouTube Music pra testar: " + yt?.Title);
			if (yt != null)
			{
				PlaylistLinkInfo youtube = PlaylistLinks.Parse("https://music.youtube.com/playlist?list=" + (yt.Id.StartsWith("VL", StringComparison.Ordinal) ? yt.Id.Substring(2) : yt.Id))!;
				LocalPlaylist? fromYouTube = await PlaylistFollowService.FollowAsync(youtube, null, CancellationToken.None);
				Check(fromYouTube?.Link?.Kind == PlaylistLinkKind.YouTube && fromYouTube.Tracks.Count > 0, $"YouTube trazida: {fromYouTube?.Title} com {fromYouTube?.Tracks.Count} músicas");
				if (fromYouTube != null)
				{
					store.Unlink(fromYouTube.Id);
					Check(store.Get(fromYouTube.Id)?.Link == null && store.Get(fromYouTube.Id)?.Tracks.Count == fromYouTube.Tracks.Count, "parar de sincronizar mantém as músicas");
				}
			}
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			Check(false, "erro: " + ex.GetType().Name + " " + ex.Message);
		}
		App.Diagnose(ok ? "FOLLOW TEST PASS" : "FOLLOW TEST FAIL");
	}
}
