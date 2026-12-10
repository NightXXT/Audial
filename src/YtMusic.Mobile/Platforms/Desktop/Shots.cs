using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Mobile.Views;

namespace YtMusic.Mobile;

/// <summary>
/// Fotos das telas da prévia para comparar com o Stitch: dotnet run -p:AudialPreview=true -- --shots &lt;pasta&gt; [--query "busca"].
/// Começa do zero (apaga os dados da prévia), passa por todas as telas e fecha.
/// </summary>
internal static class Shots
{
	public static string? Folder()
	{
		string[] args = Environment.GetCommandLineArgs();
		int at = Array.IndexOf(args, "--shots");
		return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
	}

	public static void Start(string folder)
	{
		string[] args = Environment.GetCommandLineArgs();
		int q = Array.IndexOf(args, "--query");
		string query = q >= 0 && q + 1 < args.Length ? args[q + 1] : "Duda Beat";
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
			await Task.Delay(4000);
			await SaveAsync(folder, "01-boas-vindas");
			MainPage.Current.CloseFull();
			MainPage.Current.SelectTab(0);
			await Task.Delay(6000);
			await SaveAsync(folder, "02-inicio-vazio");
			MainPage.Current.SelectTab(1);
			await Task.Delay(800);
			await SaveAsync(folder, "03-buscar-antes");
			MainPage.Current.SearchFor(query);
			await Task.Delay(500);
			await SaveAsync(folder, "04-buscar-carregando");
			await Task.Delay(9000);
			await SaveAsync(folder, "05-buscar-resultados");

			var library = App.Services.GetRequiredService<ILibraryProvider>();
			SearchResults results = await library.SearchAsync(query, SearchKind.Tracks, CancellationToken.None);
			var playback = App.Services.GetRequiredService<PlaybackCoordinator>();
			await playback.PlayQueueAsync(results.Tracks.ToList(), 0);
			await Task.Delay(4000);
			await SaveAsync(folder, "06-buscar-tocando");
			MainPage.Current.ShowTrackMenu(results.Tracks[0]);
			await Task.Delay(1500);
			await SaveAsync(folder, "07-menu-musica");
			MainPage.Current.CloseFull();
			await playback.NextAsync();
			await Task.Delay(1000);
			MainPage.Current.SelectTab(0);
			await Task.Delay(6000);
			await SaveAsync(folder, "08-inicio");
			MainPage.Current.OpenNowPlaying();
			await Task.Delay(5000);
			await SaveAsync(folder, "09-tocando-agora");
			if (MainPage.Current.TopFull is NowPlayingView now)
			{
				now.ShowMode("lyrics");
				await Task.Delay(8000);
				await SaveAsync(folder, "10-letra");
				now.ShowMode("queue");
				await Task.Delay(1000);
				await SaveAsync(folder, "11-fila");
			}
			MainPage.Current.CloseFull();
			App.Services.GetRequiredService<Platform.Likes>().Toggle(results.Tracks[0]);
			MainPage.Current.SelectTab(2);
			await Task.Delay(1000);
			await SaveAsync(folder, "12-biblioteca");
			SearchResults albums = await library.SearchAsync(query, SearchKind.Albums, CancellationToken.None);
			if (albums.Playlists.Count > 0)
			{
				MainPage.Current.Push(new PlaylistView(albums.Playlists[0], kind: "Álbum"));
				await Task.Delay(8000);
				await SaveAsync(folder, "13-album");
			}
			MainPage.Current.Push(new SettingsView());
			await Task.Delay(800);
			await SaveAsync(folder, "15-configuracoes");
			Platform.Sound.Set(Platform.SoundSettings.Default);
			MainPage.Current.Push(new SoundView());
			await Task.Delay(800);
			await SaveAsync(folder, "16-som");
			MainPage.Current.Pop();
			Platform.Sound.Set(Platform.SoundSettings.Default with { EqualizerEnabled = true, Preset = "bass", Bands = new double[] { 6, 5.5, 4.5, 2.5, 0.5, 0, 0, 0, 0, 0 }, Spatial = "voice-headphones", Intensity = 100 });
			MainPage.Current.Push(new SoundView());
			await Task.Delay(800);
			await SaveAsync(folder, "17-som-ligado");
			MainPage.Current.Pop();
			MainPage.Current.Pop();
			MainPage.Current.ShowError("Não deu para tocar esta música agora.");
			await Task.Delay(500);
			await SaveAsync(folder, "14-erro");
			Console.WriteLine("Fotos salvas em " + folder);
		}
		catch (Exception ex)
		{
			Console.WriteLine("Fotos falharam: " + ex);
		}
		Application.Current.Exit();
	}

	private static async Task SaveAsync(string folder, string name)
	{
		var target = new RenderTargetBitmap();
		await target.RenderAsync((UIElement)App.MainWindow.Content);
		byte[] pixels = (await target.GetPixelsAsync()).ToArray();
		var info = new SKImageInfo(target.PixelWidth, target.PixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var bitmap = new SKBitmap(info);
		Marshal.Copy(pixels, 0, bitmap.GetPixels(), Math.Min(pixels.Length, info.BytesSize));
		using SKData? png = bitmap.Encode(SKEncodedImageFormat.Png, 90);
		if (png == null)
		{
			Console.WriteLine($"Foto pulada (tela vazia): {name}");
			return;
		}
		string path = Path.Combine(folder, name + ".png");
		await File.WriteAllBytesAsync(path, png.ToArray());
		Console.WriteLine($"Foto: {path}");
	}
}
