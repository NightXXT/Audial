using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.App.Platform.Recommendations;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;

namespace YtMusic.App.Platform;

/// <summary>
/// --recs-test (with AUDIAL_DIAGNOSTICS and --music-public; query in AUDIAL_RECS_QUERY): a short queue of one style
/// plays to its end, "Continuar tocando" must carry on (logged track by track, some skipped, to see the genre hold),
/// then the smart shuffle mixes suggestions into a list, then the weekly discoveries and daily mixes are made.
/// Ends with "RECS TEST PASS" or "RECS TEST FAIL".
/// </summary>
internal static class RecommendationsTest
{
	private static Action<string> _navigate = delegate { };

	private static Func<Microsoft.UI.Xaml.UIElement> _root = () => null!;

	/// <summary>Saves what the app shows (or one element of it) as a PNG in AUDIAL_RECS_SHOTS, rendered by the app
	/// itself: nothing on the screen is touched.</summary>
	private static async Task ShotAsync(string name, Microsoft.UI.Xaml.UIElement? element = null)
	{
		string? folder = Environment.GetEnvironmentVariable("AUDIAL_RECS_SHOTS");
		if (string.IsNullOrWhiteSpace(folder))
		{
			return;
		}
		try
		{
			Microsoft.UI.Xaml.UIElement target = element ?? _root();
			Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap bitmap = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
			await bitmap.RenderAsync(target);
			Windows.Storage.Streams.IBuffer pixels = await bitmap.GetPixelsAsync();
			System.IO.Directory.CreateDirectory(folder);
			using System.IO.FileStream file = System.IO.File.Create(System.IO.Path.Combine(folder, name + ".png"));
			using Windows.Storage.Streams.IRandomAccessStream stream = file.AsRandomAccessStream();
			Windows.Graphics.Imaging.BitmapEncoder encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
			encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(pixels));
			await encoder.FlushAsync();
			App.Diagnose($"RECS TEST print {name}: {bitmap.PixelWidth}x{bitmap.PixelHeight}");
		}
		catch (Exception ex)
		{
			App.Diagnose($"RECS TEST print {name} falhou: {ex.GetType().Name} {ex.Message}");
		}
	}

	/// <summary>The element whose TextBlock says this text, climbed up to its card (a Border) or section.</summary>
	private static Microsoft.UI.Xaml.FrameworkElement? FindCard(Microsoft.UI.Xaml.DependencyObject node, string text, string? name = null)
	{
		if (node is Microsoft.UI.Xaml.FrameworkElement fe && name != null && fe.Name == name)
		{
			return fe;
		}
		if (name == null && node is Microsoft.UI.Xaml.Controls.TextBlock tb && tb.Text == text)
		{
			Microsoft.UI.Xaml.DependencyObject? up = tb;
			while (up != null && !(up is Microsoft.UI.Xaml.Controls.Border b && b.Style != null))
			{
				up = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(up);
			}
			return up as Microsoft.UI.Xaml.FrameworkElement;
		}
		int count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node);
		for (int i = 0; i < count; i++)
		{
			Microsoft.UI.Xaml.FrameworkElement? found = FindCard(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node, i), text, name);
			if (found != null)
			{
				return found;
			}
		}
		return null;
	}

	public static async Task RunAsync(string query, Action<string> navigate, Func<Microsoft.UI.Xaml.UIElement> root)
	{
		_navigate = navigate;
		_root = root;
		PlaybackCoordinator pc = App.GetService<PlaybackCoordinator>();
		IPlayer player = pc.Player;
		AppSettings settings = App.GetService<AppSettings>();
		Recommender rec = App.GetService<Recommender>();
		try
		{
			settings.ContinuePlaying = true;
			pc.Repeat = RepeatMode.Off;
			pc.SmartShuffle = false;
			pc.Shuffle = false;
			Track[] found = (await App.GetService<ILibraryProvider>().SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks.ToArray();
			Track[] queue = found.Take(3).ToArray();
			App.Diagnose($"RECS TEST fila escolhida ({query}): " + string.Join(" | ", queue.Select(Line)));
			await pc.PlayQueueAsync(queue, 0);
			// the chosen songs play to their end
			for (int i = 0; i < queue.Length; i++)
			{
				await FinishCurrentAsync(pc);
			}
			// the continuation: 12 songs, one in three skipped at 5 s
			int suggested = 0;
			for (int n = 1; n <= 12; n++)
			{
				await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 1.0, 60);
				Track current = pc.CurrentTrack!;
				bool isSuggestion = pc.IsSuggested(current.Id);
				suggested += isSuggestion ? 1 : 0;
				bool skip = n % 3 == 0;
				App.Diagnose($"RECS TEST continuar {n:00}: {Line(current)}{(isSuggestion ? " [sugerida]" : "")} — {rec.ReasonFor(current.Id)}{(skip ? " → PULADA" : "")} (fila {pc.Queue.CurrentIndex + 1}/{pc.Queue.Items.Count})");
				if (skip)
				{
					await Task.Delay(4000);
					await pc.NextAsync();
					await Task.Delay(1500);
				}
				else
				{
					await FinishCurrentAsync(pc);
				}
			}
			if (suggested < 10)
			{
				throw new InvalidOperationException($"Continuar tocando: só {suggested} sugestões");
			}
			App.Diagnose("RECS TEST continuar OK");
			// smart shuffle on a list of 12
			Track[] list = found.Skip(3).Take(12).ToArray();
			if (list.Length < 8)
			{
				list = found.Take(12).ToArray();
			}
			pc.Shuffle = true;
			pc.SmartShuffle = true;
			await pc.PlayQueueAsync(list, 0);
			await UntilAsync(() => pc.Queue.Items.Skip(pc.Queue.CurrentIndex + 1).Any(t => pc.IsSuggested(t.Id)), 40);
			await Task.Delay(1500);
			IReadOnlyList<Track> items = pc.Queue.Items.ToArray();
			for (int i = 0; i < items.Count; i++)
			{
				App.Diagnose($"RECS TEST aleatório {i + 1:00}: {Line(items[i])}{(pc.IsSuggested(items[i].Id) ? " [SUGERIDA] " + rec.ReasonFor(items[i].Id) : "")}");
			}
			int marks = items.Count(t => pc.IsSuggested(t.Id));
			bool adjacent = items.Zip(items.Skip(1)).Any(p => pc.IsSuggested(p.First.Id) && pc.IsSuggested(p.Second.Id));
			if (marks == 0 || adjacent)
			{
				throw new InvalidOperationException($"Aleatório esperto: {marks} sugestões, seguidas={adjacent}");
			}
			App.Diagnose($"RECS TEST aleatório esperto OK ({marks} sugestões em {items.Count})");
			await player.PauseAsync();
			_navigate("queue");
			await Task.Delay(3000);
			await ShotAsync("fila-aleatorio-esperto");
			_navigate("settings");
			await Task.Delay(3000);
			Microsoft.UI.Xaml.FrameworkElement? card = FindCard(_root(), "Recomendações");
			await ShotAsync("configuracoes-recomendacoes", card);
			// Home: weekly discoveries and daily mixes
			await rec.RefreshAsync(CancellationToken.None);
			GeneratedList? weekly = rec.Discoveries;
			App.Diagnose($"RECS TEST descobertas: {weekly?.Tracks.Count ?? 0} — {weekly?.Subtitle}");
			foreach (Track t in weekly?.Tracks.Take(10) ?? Enumerable.Empty<Track>())
			{
				App.Diagnose("RECS TEST   descoberta: " + Line(t));
			}
			foreach (GeneratedList mix in rec.DailyMixes)
			{
				App.Diagnose($"RECS TEST mix: {mix.Title} ({mix.Tracks.Count}) {mix.Subtitle}");
			}
			if ((weekly?.Tracks.Count ?? 0) == 0 || rec.DailyMixes.Count == 0)
			{
				throw new InvalidOperationException("Descobertas ou mixes vazios");
			}
			_navigate("home");
			await Task.Delay(6000);
			await ShotAsync("inicio");
			Microsoft.UI.Xaml.FrameworkElement? forYou = FindCard(_root(), "", "ForYouSection");
			if (forYou != null)
			{
				forYou.StartBringIntoView();
				await Task.Delay(1500);
				await ShotAsync("inicio-feito-para-voce", forYou);
			}
			App.Diagnose("RECS TEST PASS");
		}
		catch (Exception ex)
		{
			await player.PauseAsync();
			App.Diagnose("RECS TEST FAIL " + ex.GetType().Name + ": " + ex.Message);
		}
	}

	/// <summary>
	/// --song-mix-test (AUDIAL_SONGMIX_QUERY, searches split by ';'): for each, the first song found plays and then
	/// "Mix desta música" is made from it while it plays; the mix is logged song by song to see the style hold. Checks:
	/// the song goes on playing at the top of the queue, ~25 songs follow, all marked suggested, never the same artist
	/// twice in a row; a mix song skipped at 3 s does not come back in the next mix of the same song.
	/// Ends with "SONGMIX TEST PASS" or "SONGMIX TEST FAIL".
	/// </summary>
	public static async Task RunSongMixAsync(string queries)
	{
		PlaybackCoordinator pc = App.GetService<PlaybackCoordinator>();
		Recommender rec = App.GetService<Recommender>();
		try
		{
			pc.Repeat = RepeatMode.Off;
			pc.SmartShuffle = false;
			pc.Shuffle = false;
			bool first = true;
			foreach (string query in queries.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			{
				Track seed = (await App.GetService<ILibraryProvider>().SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks.First();
				App.Diagnose($"SONGMIX semente ({query}): {Line(seed)} [{seed.Id}]");
				await pc.PlayQueueAsync(new[] { seed }, 0);
				await UntilAsync(() => pc.Player.State == PlayerState.Playing && pc.Player.Position.TotalSeconds > 2.0, 60);
				TimeSpan before = pc.Player.Position;
				IReadOnlyList<Track> mix = await rec.SongMixAsync(seed, 25, CancellationToken.None);
				await pc.PlayMixAsync(seed, mix, new PlaySource(PlaySourceKind.Mix, seed.Title, "audial:song-mix:" + seed.Id));
				await Task.Delay(1500);
				IReadOnlyList<Track> q = pc.Queue.Items;
				for (int i = 0; i < q.Count; i++)
				{
					App.Diagnose($"SONGMIX {i:00}: {Line(q[i])}{(pc.IsSuggested(q[i].Id) ? " [SUGERIDA]" : "")}");
				}
				bool kept = pc.CurrentTrack?.Id == seed.Id && pc.Queue.CurrentIndex == 0 && pc.Player.Position >= before;
				bool allSuggested = q.Skip(1).All(t => pc.IsSuggested(t.Id));
				bool repeat = q.Zip(q.Skip(1)).Any(p => Recommender.MainArtist(p.First.Artist) == Recommender.MainArtist(p.Second.Artist));
				App.Diagnose($"SONGMIX checagem: continua tocando={kept} faixas={q.Count - 1} sugeridas={allSuggested} artista repetido em sequência={repeat}");
				if (!kept || q.Count < 16 || !allSuggested || repeat)
				{
					throw new InvalidOperationException("mix fora do esperado para " + query);
				}
				if (first)
				{
					first = false;
					// the first mix song is skipped at 3 s: it must not come back in the next mix of the same song
					Track skipped = q[1];
					await pc.NextAsync();
					await UntilAsync(() => pc.CurrentTrack?.Id == skipped.Id && pc.Player.State == PlayerState.Playing && pc.Player.Position.TotalSeconds > 3.0, 60);
					await pc.NextAsync();
					await Task.Delay(1500);
					IReadOnlyList<Track> again = await rec.SongMixAsync(seed, 25, CancellationToken.None);
					bool back = again.Any(t => t.Id == skipped.Id);
					App.Diagnose($"SONGMIX pulada: {Line(skipped)} voltou no mix seguinte={back}");
					if (back)
					{
						throw new InvalidOperationException("música pulada voltou");
					}
				}
			}
			await pc.Player.PauseAsync();
			App.Diagnose("SONGMIX TEST PASS");
		}
		catch (Exception ex)
		{
			await pc.Player.PauseAsync();
			App.Diagnose("SONGMIX TEST FAIL " + ex.GetType().Name + ": " + ex.Message);
		}
	}

	private static string Line(Track t)
	{
		return t.Artist + " – " + t.Title;
	}

	/// <summary>Lets the current song end by itself: jumps to 6 s before its end and waits for the next one.</summary>
	/// <summary>
	/// --recs-off-test: "Continuar tocando" desligado não recomenda nada. Liga o aleatório esperto, espera as sugestões,
	/// desliga a chave pela tela de Configurações e confere: as sugestões da frente saem, o aleatório esperto desliga, o
	/// botão de aleatório não volta a ligá-lo e o fim da fila não ganha músicas novas.
	/// </summary>
	public static async Task RunOffAsync(string query)
	{
		PlaybackCoordinator pc = App.GetService<PlaybackCoordinator>();
		AppSettings settings = App.GetService<AppSettings>();
		var vm = App.GetService<YtMusic.Presentation.ViewModels.SettingsViewModel>();
		var playerVm = App.GetService<YtMusic.Presentation.ViewModels.PlayerViewModel>();
		try
		{
			vm.ContinuePlaying = true;
			pc.Repeat = RepeatMode.Off;
			Track[] found = (await App.GetService<ILibraryProvider>().SearchAsync(query, SearchKind.Tracks, CancellationToken.None)).Tracks.ToArray();
			Track[] list = found.Take(12).ToArray();
			pc.Shuffle = true;
			pc.SmartShuffle = true;
			await pc.PlayQueueAsync(list, 0);
			await UntilAsync(() => pc.Queue.Items.Skip(pc.Queue.CurrentIndex + 1).Any(t => pc.IsSuggested(t.Id)), 40);
			int before = pc.Queue.Items.Skip(pc.Queue.CurrentIndex + 1).Count(t => pc.IsSuggested(t.Id));
			App.Diagnose($"RECS OFF: com a chave ligada, {before} sugestões na frente");

			vm.ContinuePlaying = false;
			await Task.Delay(500);
			int after = pc.Queue.Items.Skip(pc.Queue.CurrentIndex + 1).Count(t => pc.IsSuggested(t.Id));
			App.Diagnose($"RECS OFF: chave desligada → {after} sugestões na frente, aleatório esperto={pc.SmartShuffle}");
			if (after != 0 || pc.SmartShuffle)
			{
				throw new InvalidOperationException("as sugestões ficaram na fila");
			}

			// o botão de aleatório: ligado → (pularia o esperto) → desligado → ligado; nunca esperto
			for (int i = 0; i < 4; i++)
			{
				playerVm.ShuffleCommand.Execute(null);
				if (pc.SmartShuffle)
				{
					throw new InvalidOperationException("o botão de aleatório ligou o aleatório esperto");
				}
			}
			pc.Shuffle = false;
			App.Diagnose("RECS OFF: botão de aleatório não liga o esperto");

			// fim da fila: duas músicas tocam até o fim e a música para
			Track[] two = found.Skip(12).Take(2).ToArray();
			if (two.Length < 2)
			{
				two = found.Take(2).ToArray();
			}
			await pc.PlayQueueAsync(two, 0);
			await FinishCurrentAsync(pc);
			Track last = pc.CurrentTrack!;
			await UntilAsync(() => pc.Player.State == PlayerState.Playing && pc.Player.Position.TotalSeconds > 1.0, 60);
			await pc.SeekAsync((last.Duration ?? TimeSpan.FromMinutes(3.0)) - TimeSpan.FromSeconds(6.0));
			await Task.Delay(15000);
			App.Diagnose($"RECS OFF: fim da fila → {pc.Queue.Items.Count} na fila, tocando={pc.CurrentTrack?.Id} estado={pc.Player.State}");
			if (pc.Queue.Items.Count != 2 || pc.Queue.Items.Any(t => pc.IsSuggested(t.Id)))
			{
				throw new InvalidOperationException("o fim da fila ganhou sugestões");
			}

			// clicar numa música da busca: desligado, só ela entra na fila; ligado, os resultados continuam vindo
			var search = App.GetService<YtMusic.Presentation.ViewModels.SearchViewModel>();
			search.Query = query;
			await search.SearchCommand.ExecuteAsync(null);
			await UntilAsync(() => search.Tracks.Count > 5, 40);
			Track picked = search.Tracks[2];
			await search.PlayTrackCommand.ExecuteAsync(picked);
			int offCount = pc.Queue.Items.Count;
			bool offRight = pc.CurrentTrack?.Id == picked.Id;
			vm.ContinuePlaying = true;
			await search.PlayTrackCommand.ExecuteAsync(picked);
			int onCount = pc.Queue.Items.Count;
			vm.ContinuePlaying = false;
			App.Diagnose($"RECS OFF: clique na busca → {offCount} na fila desligado, {onCount} ligado (resultados: {search.Tracks.Count})");
			if (offCount != 1 || !offRight || onCount < 5)
			{
				throw new InvalidOperationException("clicar na busca encheu a fila");
			}

			// reabrir o app: o que era sugestão volta marcado (ligado) ou não volta (desligado)
			foreach (bool on in new[] { true, false })
			{
				var again = new PlaybackCoordinator(new YtMusic.Services.Demo.DemoPlayer(), new PlaybackQueue()) { KeepsGoing = () => on };
				again.RestoreQueue(found.Take(6).ToArray(), 1, TimeSpan.Zero, new[] { found[3].Id, found[5].Id });
				int marked = again.Queue.Items.Count(t => again.IsSuggested(t.Id));
				App.Diagnose($"RECS OFF: reabrir com a chave {(on ? "ligada" : "desligada")} → {again.Queue.Items.Count} na fila, {marked} sugeridas");
				if (again.Queue.Items.Count != (on ? 6 : 4) || marked != (on ? 2 : 0))
				{
					throw new InvalidOperationException("reabrir trouxe as sugestões erradas");
				}
			}
			App.Diagnose("RECS OFF TEST OK");
		}
		catch (Exception ex)
		{
			App.Diagnose("RECS OFF TEST FALHOU: " + ex.Message);
		}
	}

	private static async Task FinishCurrentAsync(PlaybackCoordinator pc)
	{
		IPlayer player = pc.Player;
		await UntilAsync(() => player.State == PlayerState.Playing && player.Position.TotalSeconds > 1.0, 60);
		Track current = pc.CurrentTrack!;
		TimeSpan length = current.Duration ?? TimeSpan.FromMinutes(3.0);
		await pc.SeekAsync(length - TimeSpan.FromSeconds(6.0));
		await UntilAsync(() => (object?)pc.CurrentTrack != current && pc.CurrentTrack?.Id != current.Id, 60);
	}

	private static async Task UntilAsync(Func<bool> condition, double seconds)
	{
		DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);
		while (!condition())
		{
			if (DateTime.UtcNow > deadline)
			{
				throw new TimeoutException();
			}
			await Task.Delay(250);
		}
	}
}
