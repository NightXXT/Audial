using YtMusic.App.Platform.Audio;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Playback;
using YtMusic.Linux.Platform;
using YtMusic.Presentation.ViewModels;
using YtMusic.Services.Auth;
using YtMusic.Services.Library;
using YtMusic.Services.Settings;
using YtMusic.Services.Together;

namespace YtMusic.Linux;

/// <summary>
/// As mesmas peças do app Windows (YouTube Music sem conta, fila, coordenador, busca, músicas do PC, ajustes),
/// com o player do Linux.
/// </summary>
public static class AudialServices
{
	public static ServiceProvider Build(IUiDispatcher ui)
	{
		var services = new ServiceCollection();
		services.AddSingleton(ui);
		var store = new JsonSettingsStore();
		services.AddSingleton<ISettingsStore>(store);
		services.AddSingleton(store.Load());
		services.AddSingleton(new HttpClient { Timeout = TimeSpan.FromSeconds(30) });
		services.AddSingleton<IAuthProvider, PublicMusicAuthProvider>();
		services.AddSingleton(sp => new YouTubeMusicLibraryProvider(sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<IAuthProvider>(), authenticate: false));
		services.AddSingleton<ILibraryProvider>(sp => sp.GetRequiredService<YouTubeMusicLibraryProvider>());
		services.AddSingleton(sp => new LrcLibClient(sp.GetRequiredService<HttpClient>()));
		// "Músicas do PC": tocam direto do disco e nunca saem do computador (igual ao Windows)
		services.AddSingleton<ILocalMusicLibrary>(_ =>
		{
			var library = new LocalMusicLibrary { Log = YtMusic.App.App.Diagnose };
			StreamResolver.LocalPath = library.PathOf;
			return library;
		});
		// motor próprio do Audial (Deck + DSP + Automix, saída SDL2); AUDIAL_PLAYER=vlc volta ao LibVLC direto
		services.AddSingleton<ISound>(sp => Environment.GetEnvironmentVariable("AUDIAL_PLAYER") == "vlc"
			? new VlcPlayer(sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<AppSettings>())
			: new EnginePlayer(sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<AppSettings>()));
		services.AddSingleton<IPlayer>(sp => sp.GetRequiredService<ISound>());
		services.AddSingleton<PlaybackQueue>();
		services.AddSingleton(sp => new PlaybackCoordinator(sp.GetRequiredService<IPlayer>(), sp.GetRequiredService<PlaybackQueue>()));
		services.AddSingleton(sp => new ListeningHistory(sp.GetRequiredService<PlaybackCoordinator>()));
		// teclas de mídia no Linux (MPRIS no D-Bus); no Windows não há D-Bus e ele fica quieto
		services.AddSingleton(sp => new MprisBridge(sp.GetRequiredService<PlaybackCoordinator>(), sp.GetRequiredService<ISound>(),
			sp.GetRequiredService<IUiDispatcher>(), sp.GetRequiredService<AppSettings>()));
		// ícone na bandeja (StatusNotifierItem); usa os mesmos comandos do MPRIS
		services.AddSingleton(sp =>
		{
			MprisBridge bridge = sp.GetRequiredService<MprisBridge>();
			var tray = new TrayIcon(bridge, Path.Combine(YtMusic.Services.AppPaths.DataDirectory, "icons")) { Log = YtMusic.App.App.Diagnose };
			bridge.Changed += tray.Update;
			return tray;
		});
		// Ouvir junto: o aperto de mão vai pelo ntfy.sh (sem conta); sem o relay TURN do servidor do Audial
		services.AddSingleton(sp => new ListenRoom(sp.GetRequiredService<PlaybackCoordinator>(), sp.GetRequiredService<IUiDispatcher>())
		{
			TrackResolver = sp.GetRequiredService<YouTubeMusicLibraryProvider>().GetTrackAsync,
			Log = YtMusic.App.App.Diagnose,
		});
		services.AddTransient(sp => new SearchViewModel(sp.GetRequiredService<IAuthProvider>(), sp.GetRequiredService<ILibraryProvider>(), sp.GetRequiredService<PlaybackCoordinator>())
		{
			Computer = sp.GetRequiredService<ILocalMusicLibrary>(),
		});
		return services.BuildServiceProvider();
	}
}
