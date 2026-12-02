using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Linux.Platform;

namespace YtMusic.Linux;

/// <summary>
/// audial --smoke "busca": sem abrir janela, busca no YouTube Music, toca o 1º resultado e confere que o som andou 5 s.
/// Com o motor próprio também liga equalizador + som espacial + volume igual e testa uma transição do Automix
/// (pula para perto do fim e espera a próxima música entrar sozinha). Roda dentro do app, na thread da tela (o motor
/// usa o relógio dela); os ajustes mudam só na memória. Use com AUDIAL_MUTE_OUTPUT=1.
/// </summary>
internal static class SmokeTest
{
	public static string? Query()
	{
		string[] args = Environment.GetCommandLineArgs();
		int at = Array.IndexOf(args, "--smoke");
		return at < 0 ? null : at + 1 < args.Length ? args[at + 1] : "Tim Maia Azul da Cor do Mar";
	}

	public static async Task<int> RunAsync(string query)
	{
		try
		{
			return await RunCoreAsync(query);
		}
		catch (Exception ex)
		{
			Console.WriteLine("FALHOU com erro: " + ex);
			return 5;
		}
	}

	private static async Task<int> RunCoreAsync(string query)
	{
		IServiceProvider sp = App.Services;
		var library = sp.GetRequiredService<ILibraryProvider>();
		var playback = sp.GetRequiredService<PlaybackCoordinator>();
		var player = sp.GetRequiredService<ISound>();
		var settings = sp.GetRequiredService<AppSettings>();
		Console.WriteLine($"Player: {player.Name}");
		bool mpris = await sp.GetRequiredService<MprisBridge>().StartAsync();
		Console.WriteLine(mpris ? "MPRIS: ligado no D-Bus" : "MPRIS: sem D-Bus (normal no Windows)");
		bool tray = await sp.GetRequiredService<TrayIcon>().StartAsync();
		Console.WriteLine(tray ? "Bandeja: ícone registrado" : "Bandeja: sem D-Bus/área de notificação (normal no Windows)");
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
		SearchResults results = await library.SearchAsync(query, SearchKind.Tracks, timeout.Token);
		if (results.Tracks.Count < 2)
		{
			Console.WriteLine("FALHOU: a busca não trouxe músicas suficientes");
			return 2;
		}
		Track track = results.Tracks[0];
		Console.WriteLine($"Busca \"{query}\": {results.Tracks.Count} músicas; tocando {track.Artist} — {track.Title}");
		var failed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		player.Failed += (_, f) => failed.TrySetResult(f.Message);

		settings.AutomixEnabled = false;
		player.ApplySoundSettings();
		await playback.PlayQueueAsync(results.Tracks, 0);
		if (!await WaitAsync(() => player.Position >= TimeSpan.FromSeconds(5), 60, failed.Task))
		{
			Console.WriteLine($"FALHOU (não andou 5 s), estado {player.State}{Why(failed)}");
			return 3;
		}
		Console.WriteLine($"OK 1: tocou até {player.Position:mm\\:ss} de {player.Duration:mm\\:ss} ({player.Format})");
		if (!player.OwnEngine)
		{
			return 0;
		}

		// efeitos: um preset do equalizador, som espacial no fone, volume igual
		SoundOptions.EqualizerPreset preset = SoundOptions.Presets.FirstOrDefault(p => p.Gains.Any(g => g != 0)) ?? SoundOptions.Presets[0];
		settings.EqualizerEnabled = true;
		settings.EqualizerPreset = preset.Id;
		settings.EqualizerBands = preset.Gains.ToArray();
		settings.SpatialMode = "headphones";
		settings.NormalizeVolume = true;
		player.ApplySoundSettings();
		TimeSpan before = player.Position;
		if (!await WaitAsync(() => player.Position >= before + TimeSpan.FromSeconds(3), 20, failed.Task))
		{
			Console.WriteLine($"FALHOU (parou depois de ligar os efeitos), estado {player.State}{Why(failed)}");
			return 3;
		}
		Console.WriteLine($"OK 2: com EQ \"{preset.Name}\" + espacial + volume igual, em {player.Position:mm\\:ss}");

		// Automix: perto do fim, a próxima entra sozinha
		settings.AutomixEnabled = true;
		player.ApplySoundSettings();
		Track first = playback.CurrentTrack!;
		await playback.SeekAsync(player.Duration - TimeSpan.FromSeconds(40));
		Console.WriteLine($"Automix: pulei para {player.Position:mm\\:ss} de {player.Duration:mm\\:ss}, esperando a próxima…");
		if (!await WaitAsync(() => playback.CurrentTrack != null && playback.CurrentTrack.Id != first.Id, 90, failed.Task))
		{
			Console.WriteLine($"FALHOU (o Automix não passou para a próxima), estado {player.State}{Why(failed)}");
			return 4;
		}
		Track second = playback.CurrentTrack!;
		// a posição precisa ser a da música nova (começa do zero), não a que sobrou da anterior
		if (!await WaitAsync(() => player.Position >= TimeSpan.FromSeconds(3) && player.Position < TimeSpan.FromSeconds(60) && player.State == PlayerState.Playing, 30, failed.Task))
		{
			Console.WriteLine($"FALHOU (a próxima entrou mas não andou), estado {player.State}{Why(failed)}");
			return 4;
		}
		Console.WriteLine($"OK 3: Automix passou para {second.Artist} — {second.Title}, em {player.Position:mm\\:ss}");
		return 0;
	}

	private static string Why(TaskCompletionSource<string> failed) => failed.Task.IsCompleted ? ": " + failed.Task.Result : "";

	/// <summary>Confere a condição a cada 200 ms até dar certo, falhar ou acabar o tempo.</summary>
	private static async Task<bool> WaitAsync(Func<bool> condition, int seconds, Task failed)
	{
		DateTime until = DateTime.UtcNow.AddSeconds(seconds);
		while (DateTime.UtcNow < until && !failed.IsCompleted)
		{
			if (condition())
			{
				return true;
			}
			await Task.Delay(200);
		}
		return condition();
	}
}
