using YtMusic.App.Platform.Audio;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;
using YtMusic.Services.Auth;
using YtMusic.Services.Library;
using YtMusic.Services.Settings;

namespace YtMusic.Mobile;

/// <summary>
/// As mesmas peças do app Windows (YouTube Music sem conta, fila, coordenador, busca, letra), com o player do Android.
/// </summary>
public static class AudialServices
{
	public static ServiceProvider Build(IUiDispatcher ui)
	{
		var services = new ServiceCollection();
		services.AddSingleton(ui);
		services.AddSingleton(new HttpClient { Timeout = TimeSpan.FromSeconds(30) });
		services.AddSingleton<IAuthProvider, PublicMusicAuthProvider>();
		services.AddSingleton(sp => new YouTubeMusicLibraryProvider(sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<IAuthProvider>(), authenticate: false));
		services.AddSingleton<ILibraryProvider>(sp => sp.GetRequiredService<YouTubeMusicLibraryProvider>());
		services.AddSingleton(sp => new LrcLibClient(sp.GetRequiredService<HttpClient>()));
		services.AddSingleton(_ => new StreamResolver());
#if __ANDROID__
		services.AddSingleton<IPlayer>(sp => new Platforms.Android.ExoPlayerBackend(sp.GetRequiredService<StreamResolver>()));
#else
		services.AddSingleton<IPlayer>(_ => new Platform.SilentPlayer());
#endif
		services.AddSingleton<PlaybackQueue>();
		services.AddSingleton(sp => new PlaybackCoordinator(sp.GetRequiredService<IPlayer>(), sp.GetRequiredService<PlaybackQueue>())
		{
			ArtworkResolver = sp.GetRequiredService<YouTubeMusicLibraryProvider>().GetSongArtworkAsync,
			SongResolver = sp.GetRequiredService<YouTubeMusicLibraryProvider>().GetSongVersionAsync,
		});
		services.AddSingleton(sp => new ListeningHistory(sp.GetRequiredService<PlaybackCoordinator>()));
		services.AddSingleton<LocalPlaylistStore>();
		services.AddSingleton<Platform.Likes>();
		services.AddTransient(sp => new SearchViewModel(sp.GetRequiredService<IAuthProvider>(), sp.GetRequiredService<ILibraryProvider>(), sp.GetRequiredService<PlaybackCoordinator>()));
		return services.BuildServiceProvider();
	}
}
