using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;

namespace YtMusic.App;

/// <summary>
/// `--shots` (with --demo and AUDIAL_SHOTS_DIR): prints of the main screens for the site, in demo mode (made-up songs
/// and friends). Plays the demo queue, walks Início, Tocando agora, Busca, Fila, Ouvir junto and Playlists, saves a
/// PNG of the window for each one and closes. Nothing is clicked: the user's mouse and keyboard stay theirs.
/// </summary>
public sealed partial class MainWindow
{
	private async Task RunShotsAsync(string folder)
	{
		await Started;
		try
		{
			Directory.CreateDirectory(folder);
			// AUDIAL_SHOTS_UPDATE=1: o cartão de atualização aparece nas fotos (só para conferir o visual; o botão não faz nada)
			if (Environment.GetEnvironmentVariable("AUDIAL_SHOTS_UPDATE") == "1")
			{
				ShowUpdateCard("1.0.22", null);
			}
			AppWindow.Resize(new SizeInt32(1440, 960));
			ILibraryProvider library = App.GetService<ILibraryProvider>();
			Track[] tracks = (await library.SearchAsync("a", SearchKind.Tracks, CancellationToken.None)).Tracks.Take(8).ToArray();
			if (tracks.Length > 0)
			{
				await App.GetService<PlaybackCoordinator>().PlayQueueAsync(tracks, 0);
			}
			await Task.Delay(1500);
			SearchResults all = await library.SearchAsync("a", SearchKind.Artists, CancellationToken.None);
			ChannelSummary? artist = all.Channels.FirstOrDefault();
			PlaylistSummary? playlist = (await library.GetPlaylistsAsync(null, CancellationToken.None)).Items.FirstOrDefault();
			(string Name, Action Go)[] screens = new (string, Action)[]
			{
				("inicio", () => NavigateTo("home")),
				("tocando", () => NavigateTo("playing")),
				("busca-vazia", () => NavigateTo("search")),
				("busca", () => OpenSearch("Neon")),
				("fila", () => NavigateTo("queue")),
				("ouvir-junto", () => NavigateTo("together")),
				("dispositivos", () => NavigateTo("devices")),
				("playlists", () => NavigateTo("playlists")),
				("configuracoes", () => ContentFrame.Navigate(typeof(Views.SettingsPage))),
				("artista", () => { if (artist != null) ContentFrame.Navigate(typeof(Views.ArtistPage), artist); }),
				("equalizador", () => ContentFrame.Navigate(typeof(Views.SettingsPage))),
				("mesa-de-som", () => ContentFrame.Navigate(typeof(Views.SettingsPage))),
				("mesa-de-som-dj", () => { }),
				("status-no-app", () => { }),
				("audicao", () => ContentFrame.Navigate(typeof(Views.HearingTestPage))),
				("audicao-resultado", () => { }),
				("audicao-config", () => { }),
				("playlist", () => { if (playlist != null) ContentFrame.Navigate(typeof(Views.TrackListPage), new YtMusic.Presentation.ViewModels.TrackListRequest(YtMusic.Presentation.ViewModels.TrackListKind.Playlist, playlist.Id, playlist.Title)); })
			};
			foreach ((string name, Action go) in screens)
			{
				go();
				await Task.Delay(2500);
				if (name == "audicao-resultado" && ContentFrame.Content is Views.HearingTestPage hearing)
				{
					// the whole test with the made-up listener (AUDIAL_HEARING_SIM=1) and the output muted
					DateTime t0 = DateTime.UtcNow;
					await hearing.StartAsync();
					App.Diagnose($"HEARING TEST done in {(DateTime.UtcNow - t0).TotalSeconds:0} s");
					await Task.Delay(800);
				}
				if (name == "audicao-config" && ContentFrame.Content is Views.HearingTestPage used)
				{
					used.Use(); // back to Configurações, adjustment on
					await Task.Delay(1500);
					if (ContentFrame.Content is Views.SettingsPage sp)
					{
						sp.ShowHearingForShot();
					}
					await Task.Delay(1200);
				}
				if (name == "equalizador" && ContentFrame.Content is Views.SettingsPage settingsPage)
				{
					settingsPage.PrepareEqualizerShot();
					await Task.Delay(1500);
				}
				if (name == "status-no-app" && ContentFrame.Content is Views.SettingsPage statusPage)
				{
					statusPage.ShowStatusForShot();
					await Task.Delay(1500);
				}
				if ((name == "mesa-de-som" || name == "mesa-de-som-dj") && ContentFrame.Content is Views.SettingsPage mixerPage)
				{
					mixerPage.ShowMixerForShot(name == "mesa-de-som-dj");
					await Task.Delay(1500);
				}
				await SaveShotAsync(Path.Combine(folder, name + ".png"));
				App.Diagnose("SHOT " + name);
			}
			App.Diagnose("SHOTS DONE");
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("SHOTS FAIL " + ex.GetType().Name + ": " + ex.Message);
		}
		Application.Current.Exit();
	}

	private async Task SaveShotAsync(string path, UIElement? element = null)
	{
		if ((element ?? Content) is not UIElement root)
		{
			return;
		}
		RenderTargetBitmap bitmap = new RenderTargetBitmap();
		await bitmap.RenderAsync(root);
		IBuffer pixels = await bitmap.GetPixelsAsync();
		using InMemoryRandomAccessStream stream = new InMemoryRandomAccessStream();
		BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
		encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96.0, 96.0, pixels.ToArray());
		await encoder.FlushAsync();
		stream.Seek(0);
		byte[] bytes = new byte[stream.Size];
		await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
		await File.WriteAllBytesAsync(path, bytes);
	}
}
