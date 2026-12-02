using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;

namespace YtMusic.Linux;

/// <summary>
/// Fotos das telas para comparar com o Stitch, sem mexer no PC:
///   audial --shots &lt;pasta&gt; [--query "busca"]
/// Busca, toca a 1ª música (use AUDIAL_MUTE_OUTPUT=1) e salva search.png, nowplaying.png e queue.png; depois fecha.
/// </summary>
internal static class Shots
{
	public static void StartIfAsked()
	{
		string[] args = Environment.GetCommandLineArgs();
		int at = Array.IndexOf(args, "--shots");
		if (at < 0 || at + 1 >= args.Length)
		{
			return;
		}
		string folder = args[at + 1];
		int q = Array.IndexOf(args, "--query");
		string query = q >= 0 && q + 1 < args.Length ? args[q + 1] : "Daft Punk";
		// janela coberta não é redesenhada (e a foto sai velha): durante as fotos ela fica por cima
		if (App.MainWindow.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
		{
			presenter.IsAlwaysOnTop = true;
		}
		_ = RunAsync(folder, query);
	}

	private static async Task RunAsync(string folder, string query)
	{
		try
		{
			Directory.CreateDirectory(folder);
			await Task.Delay(9000);
			await SaveAsync(Path.Combine(folder, "home.png"));
			MainPage.Current.Search(query);
			await Task.Delay(700);
			await SaveAsync(Path.Combine(folder, "loading.png"));
			await Task.Delay(9000);
			await SaveAsync(Path.Combine(folder, "search.png"));

			var library = App.Services.GetRequiredService<ILibraryProvider>();
			SearchResults results = await library.SearchAsync(query, SearchKind.Tracks, CancellationToken.None);
			var playback = App.Services.GetRequiredService<PlaybackCoordinator>();
			await playback.PlayQueueAsync(results.Tracks, 0);
			await Task.Delay(12000);
			await SaveAsync(Path.Combine(folder, "search-playing.png"));
			MainPage.Current.Navigate("home");
			await Task.Delay(6000);
			await SaveAsync(Path.Combine(folder, "home-playing.png"));
			MainPage.Current.Navigate("together");
			await Task.Delay(1500);
			await SaveAsync(Path.Combine(folder, "together.png"));
			// estados: sem conexão + erro ao tocar (só para a foto)
			MainPage.Current.ShowOffline(true);
			MainPage.Current.ShowError("Não deu para tocar esta música agora. Pulando para a próxima.");
			await Task.Delay(800);
			await SaveAsync(Path.Combine(folder, "states.png"));
			MainPage.Current.ShowOffline(false);
			MiniPlayer.Open();
			await Task.Delay(3000);
			if (MiniPlayer.Window?.Content is UIElement mini)
			{
				await SaveAsync(Path.Combine(folder, "mini.png"), mini);
			}
			MiniPlayer.Close();
			if (Environment.GetEnvironmentVariable("AUDIAL_SHOTS_ALL") != "1")
			{
				Console.WriteLine("Fotos salvas em " + folder);
				Application.Current.Exit();
				return;
			}
			MainPage.Current.Navigate("nowplaying");
			await Task.Delay(8000);
			await SaveAsync(Path.Combine(folder, "nowplaying.png"));
			MainPage.Current.Navigate("queue");
			await Task.Delay(3000);
			await SaveAsync(Path.Combine(folder, "queue.png"));

			SearchResults albums = await library.SearchAsync(query, SearchKind.Albums, CancellationToken.None);
			if (albums.Playlists.Count > 0)
			{
				MainPage.Current.Navigate("playlist", new Views.PlaylistView(albums.Playlists[0], "Álbum"));
				await Task.Delay(8000);
				await SaveAsync(Path.Combine(folder, "playlist.png"));
			}
			SearchResults artists = await library.SearchAsync(query, SearchKind.Artists, CancellationToken.None);
			if (artists.Channels.Count > 0)
			{
				MainPage.Current.Navigate("artist", artists.Channels[0]);
				await Task.Delay(9000);
				await SaveAsync(Path.Combine(folder, "artist.png"));
			}
			MainPage.Current.Navigate("computer");
			await Task.Delay(1500);
			await SaveAsync(Path.Combine(folder, "computer.png"));
			MainPage.Current.Navigate("settings");
			MainPage.Current.ToggleSound(true);
			await Task.Delay(1500);
			await SaveAsync(Path.Combine(folder, "settings-sound.png"));
			Console.WriteLine("Fotos salvas em " + folder);
		}
		catch (Exception ex)
		{
			Console.WriteLine("Fotos falharam: " + ex);
		}
		Application.Current.Exit();
	}

	private static async Task SaveAsync(string path, UIElement? element = null)
	{
		var target = new RenderTargetBitmap();
		await target.RenderAsync(element ?? (UIElement)App.MainWindow.Content);
		byte[] pixels = (await target.GetPixelsAsync()).ToArray();
		var info = new SKImageInfo(target.PixelWidth, target.PixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var bitmap = new SKBitmap(info);
		Marshal.Copy(pixels, 0, bitmap.GetPixels(), Math.Min(pixels.Length, info.BytesSize));
		using SKData? png = bitmap.Encode(SKEncodedImageFormat.Png, 90);
		if (png == null)
		{
			// a janela não foi desenhada nesse instante (coberta/minimizada): pula esta foto em vez de parar todas
			Console.WriteLine($"Foto pulada (tela vazia {target.PixelWidth}x{target.PixelHeight}): {path}");
			return;
		}
		await File.WriteAllBytesAsync(path, png.ToArray());
		Console.WriteLine($"Foto: {path} ({target.PixelWidth}x{target.PixelHeight})");
	}
}
