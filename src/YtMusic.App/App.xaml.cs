using System;
using System.CodeDom.Compiler;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;
using WinRT;
using YtMusic.App.Platform;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Services.Together;
using YtMusic.Presentation.ViewModels;
using YtMusic.Services;
using YtMusic.Services.Auth;
using YtMusic.Services.Beta;
using YtMusic.Services.Demo;
using YtMusic.Services.Library;
using YtMusic.Services.Settings;

namespace YtMusic.App;
public partial class App : Application
{
	private static IServiceProvider? _services;

	private Window? _window;







	public App()
	{
		Diagnose("Application constructor");
		// An error escaping a screen's event handler used to close the whole app (the "it closes by itself after a while"
		// crashes, 0xc000027b in Microsoft.UI.Xaml.dll). It is written to crash.log and the app keeps playing instead.
		base.UnhandledException += delegate(object _, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
		{
			Diagnose("Unhandled: " + e.Exception.GetType().Name + " " + e.Message + Environment.NewLine + e.Exception.StackTrace);
			LogCrash("ui", e.Exception);
			e.Handled = true;
		};
		TaskScheduler.UnobservedTaskException += delegate(object? _, UnobservedTaskExceptionEventArgs e)
		{
			LogCrash("task", e.Exception);
			e.SetObserved();
		};
		AppDomain.CurrentDomain.UnhandledException += delegate(object _, System.UnhandledExceptionEventArgs e)
		{
			LogCrash("fatal", e.ExceptionObject as Exception);
		};
		InitializeComponent();
		Diagnose("Application XAML initialized");
	}

	/// <summary>Appends the error to crash.log in the data folder; the file is restarted once it passes 512 KB.</summary>
	internal static void LogCrash(string kind, Exception? error)
	{
		try
		{
			string path = Path.Combine(AppPaths.DataDirectory, "crash.log");
			if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
			{
				File.Delete(path);
			}
			File.AppendAllText(path, $"{DateTime.Now:O} [{kind}] {error}{Environment.NewLine}{Environment.NewLine}");
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}

	internal static void Diagnose(string stage)
	{
		string environmentVariable = Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS");
		if (string.IsNullOrWhiteSpace(environmentVariable))
		{
			return;
		}
		try
		{
			File.AppendAllText(environmentVariable, $"{DateTime.UtcNow:O} {stage}{Environment.NewLine}");
		}
		catch (IOException)
		{
		}
	}

	/// <summary>The current container; a window keeps its own, since a new session swaps it before the old window closes.</summary>
	internal static IServiceProvider Services => _services ?? throw new InvalidOperationException("Serviços ainda não inicializados.");

	public static T GetService<T>() where T : notnull
	{
		return (_services ?? throw new InvalidOperationException("Serviços ainda não inicializados.")).GetRequiredService<T>();
	}

	/// <summary>The main window's handle (file pickers need an owner).</summary>
	internal nint MainWindowHandle => _window == null ? 0 : WinRT.Interop.WindowNative.GetWindowHandle(_window);

	public void NavigateTo(string destination)
	{
		(_window as MainWindow)?.NavigateTo(destination);
	}

	public void ToggleQueue()
	{
		(_window as MainWindow)?.ToggleQueue();
	}

	public void OpenSearch(string query)
	{
		(_window as MainWindow)?.OpenSearch(query);
	}

	/// <summary>Goes back to where the queue came from ("Tocando da playlist …").</summary>
	public void OpenSource(YtMusic.Core.Playback.PlaySource source)
	{
		(_window as MainWindow)?.OpenSource(source);
	}

	public void ShowMiniPlayer()
	{
		(_window as MainWindow)?.ShowMiniPlayer();
	}

	public Task<string> CheckForUpdatesAsync()
	{
		return (_window as MainWindow)?.CheckForUpdatesAsync() ?? Task.FromResult("");
	}

	public Task SwitchAccountAsync()
	{
		return (_window as MainWindow)?.SwitchAccountAsync() ?? Task.CompletedTask;
	}

	public void ShowMainWindow()
	{
		(_window as MainWindow)?.ActivateMainWindow();
	}

	/// <summary>An audial:// link that arrived before the main window was ready (invite screen, startup).</summary>
	private string? _pendingLink;

	private DispatcherQueue? _ui;

	protected override void OnLaunched(LaunchActivatedEventArgs args)
	{
		Diagnose("OnLaunched");
		_ui = DispatcherQueue.GetForCurrentThread();
		// the language goes in before any screen or text is made
		try
		{
			YtMusic.Core.Localization.L.Apply(new JsonSettingsStore().Load().Language);
			// the built-in WinUI texts (toggle "On/Off", menus, pickers) follow the same language as Audial's own
			string tag = YtMusic.Core.Localization.L.English ? "en-US" : "pt-BR";
			Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = tag;
			System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = new System.Globalization.CultureInfo(tag);
			System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.DefaultThreadCurrentUICulture;
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException)) { Diagnose("Language: " + ex.Message); }
		// test hook: run a recording through the spatial modes offline and exit (see SpatialRender)
		string[] cli = Environment.GetCommandLineArgs();
		if (Array.IndexOf(cli, "--duck-scan") >= 0)
		{
			try { YtMusic.App.Platform.Audio.VoiceDucker.Scan(); }
			catch (Exception ex) when (!(ex is OutOfMemoryException)) { Diagnose("DUCK SCAN FAIL " + ex.Message); }
			Exit();
			return;
		}
		int hr = Array.IndexOf(cli, "--hearing-render");
		if (hr >= 0 && hr + 2 < cli.Length)
		{
			try { YtMusic.App.Platform.Audio.SpatialRender.Hearing(cli[hr + 1], cli[hr + 2]); }
			catch (Exception ex) when (!(ex is OutOfMemoryException)) { Diagnose("HEARING RENDER FAIL " + ex.Message); }
			Exit();
			return;
		}
		int sr = Array.IndexOf(cli, "--spatial-render");
		if (sr >= 0 && sr + 2 < cli.Length)
		{
			try { YtMusic.App.Platform.Audio.SpatialRender.Run(cli[sr + 1], cli[sr + 2]); }
			catch (Exception ex) when (!(ex is OutOfMemoryException)) { Diagnose("SPATIAL RENDER FAIL " + ex.Message); }
			Exit();
			return;
		}
		string? link = LinkHandoff.FromArgs();
		if (link != null && LinkHandoff.TrySendToRunning(link))
		{
			// the Audial already open takes it
			Diagnose("Link handed to the open window");
			Exit();
			return;
		}
		if (!LinkHandoff.ClaimInstance())
		{
			// one Audial at a time: this copy brings the open one to the front (with its link, if any) and closes
			bool handed = LinkHandoff.HandToFirst(link ?? LinkHandoff.ShowMessage);
			Diagnose("Second copy closed, " + (handed ? "handed to the open window" : "the open window did not answer"));
			Exit();
			return;
		}
		_pendingLink = link;
		LinkHandoff.Listen(delegate(string l)
		{
			_ui?.TryEnqueue(delegate
			{
				if (l == LinkHandoff.ShowMessage)
				{
					ShowMainWindow();
					return;
				}
				_pendingLink = l;
				_ = OpenPendingLinkAsync();
			});
		});
		BetaState beta = Beta.Current;
		Diagnose($"Beta: lock {(Beta.LockEnabled ? "on" : "off")}, {beta.Access}");
		if (Beta.LockEnabled && !beta.IsValid)
		{
			ShowInvite(null);
			return;
		}
		StartApp();
	}

	// ---------- Closed beta (see BetaAccessService) ----------

	private static BetaAccessService? _beta;

	private InviteWindow? _invite;

	private DispatcherQueueTimer? _betaTimer;

	private DateTime _betaCheckedAt = DateTime.MinValue;

	internal static BetaAccessService Beta => _beta ??= new BetaAccessService();

	private static ProfileService? _profiles;

	/// <summary>The beta profile of this invite (name, avatar, signed badges).</summary>
	internal static ProfileService Profiles => _profiles ??= new ProfileService(Beta);

	private static FriendsClient? _friends;

	/// <summary>Friends, "ouvindo agora" and "ouvir junto" invites (site/api/friends.js).</summary>
	internal static FriendsClient Friends => _friends ??= new FriendsClient(Beta);

	/// <summary>
	/// Test hook AUDIAL_NO_PROFILE=1: a test copy that uses the real invite (beta.bin) neither moves the profile card to its
	/// own key nor shows up to friends as "ouvindo agora".
	/// </summary>
	internal static bool ProfileOff => Environment.GetEnvironmentVariable("AUDIAL_NO_PROFILE") == "1";

	private void ShowInvite(string? reason)
	{
		InviteWindow invite = new InviteWindow(Beta, reason);
		_invite = invite;
		invite.Unlocked += delegate
		{
			_invite = null;
			StartApp();
			invite.Close();
		};
		invite.Activate();
	}

	/// <summary>Checks with the server on startup and every 6 hours, and the saved license every hour.</summary>
	private void StartBetaChecks()
	{
		if (_betaTimer != null)
		{
			return;
		}
		_betaTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
		_betaTimer.Interval = TimeSpan.FromHours(1.0);
		_betaTimer.Tick += async delegate
		{
			await CheckBetaAsync();
		};
		_betaTimer.Start();
		_ = CheckBetaAsync();
	}

	private async Task CheckBetaAsync()
	{
		// with the invite lock off (the released app) nothing depends on the answer: the old invite code and this PC's id
		// don't go to the server at all
		if (Beta.LockEnabled && Beta.Code != null && DateTime.UtcNow - _betaCheckedAt >= TimeSpan.FromHours(6.0))
		{
			BetaResult result = await Beta.RefreshAsync();
			Diagnose("Beta check: " + result.Status);
			if (!result.Offline)
			{
				_betaCheckedAt = DateTime.UtcNow;
			}
			if (result.Ok && !ProfileOff)
			{
				// a fresh signed profile card (badges may have changed in the admin panel; cards last 7 days)
				try
				{
					await Profiles.RefreshAsync();
				}
				catch (ProfileException ex)
				{
					Diagnose("Profile refresh: " + ex.Status);
				}
			}
		}
		BetaState state = Beta.Current;
		if (Beta.LockEnabled && !state.IsValid && _window is MainWindow)
		{
			LockToInvite(InviteWindow.ReasonFor(state));
		}
	}

	/// <summary>Access ended while the app was open: back to the invite screen. Settings and data stay as they are.</summary>
	private void LockToInvite(string? reason)
	{
		Diagnose("Beta: locking, " + reason);
		MainWindow? main = _window as MainWindow;
		IDisposable? services = _services as IDisposable;
		ShowInvite(reason);
		_window = null;
		main?.CloseForRestart();
		DisposeOldSession(services);
		_services = null;
	}

	/// <summary>The previous session's services go away one by one; one that fails to close is logged and the others
	/// still close (the old audio player has to stop, or the new session plays nothing).</summary>
	private static void DisposeOldSession(IDisposable? services)
	{
		try
		{
			services?.Dispose();
		}
		catch (Exception ex)
		{
			LogCrash("session", ex);
		}
	}

	private void StartApp()
	{
		ResetTasteOnce();
		JsonSettingsStore jsonSettingsStore = new JsonSettingsStore();
		AppSettings appSettings = jsonSettingsStore.Load();
		bool flag = appSettings.DemoMode || Environment.GetCommandLineArgs().Contains("--demo");
		bool flag2 = Environment.GetCommandLineArgs().Contains("--music-public");
		OpenSession(jsonSettingsStore, appSettings, !flag2 && flag, enterDemo: false, flag2);
		StartBetaChecks();
	}

	/// <summary>
	/// Once per PC (1.0.4): the taste profile, the listening history and the mixes made from them start over. Until then
	/// the home called the charts playlists "Continuar ouvindo" and "Seus mixes", and every song the app played on its own
	/// counted as much as one the person chose, so profiles filled with things nobody picked (praise songs for someone
	/// who never played one). Playlists, liked songs and settings stay. A marker file makes it happen only once.
	/// </summary>
	private static void ResetTasteOnce()
	{
		try
		{
			string folder = AppPaths.DataDirectory;
			string marker = Path.Combine(folder, "taste-reset-1");
			if (File.Exists(marker))
			{
				return;
			}
			foreach (string name in new[] { "taste-profile.json", "listening-history.json", "discover-weekly.json", "daily-mixes.json" })
			{
				string file = Path.Combine(folder, name);
				if (File.Exists(file))
				{
					File.Delete(file);
				}
			}
			File.WriteAllText(marker, DateTimeOffset.Now.ToString("O"));
			Diagnose("Taste profile and history started over (once)");
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			Diagnose("Taste reset failed: " + ex.GetType().Name);
		}
	}

	public void OpenDemo()
	{
		JsonSettingsStore jsonSettingsStore = new JsonSettingsStore();
		OpenSession(jsonSettingsStore, jsonSettingsStore.Load(), demo: true, enterDemo: true);
	}

	public void OpenPublicMusic()
	{
		JsonSettingsStore jsonSettingsStore = new JsonSettingsStore();
		OpenSession(jsonSettingsStore, jsonSettingsStore.Load(), demo: false, enterDemo: false, publicMusic: true);
	}

	public void OpenMusicAccount()
	{
		JsonSettingsStore jsonSettingsStore = new JsonSettingsStore();
		OpenSession(jsonSettingsStore, jsonSettingsStore.Load(), demo: false);
	}

	private void OpenSession(ISettingsStore store, AppSettings settings, bool demo, bool enterDemo = false, bool publicMusic = false)
	{
		MainWindow mainWindow = _window as MainWindow;
		IDisposable obj = _services as IDisposable;
		mainWindow?.ReleaseSessionServices();
		_services = BuildServices(store, settings, demo, publicMusic);
		Diagnose("Services ready");
		// the chosen colours go in before any screen reads them
		GetService<YtMusic.App.Theme.ThemeService>().ApplySaved();
		_window = new MainWindow(enterDemo || demo);
		Diagnose("Window constructed");
		_window.Activate();
		// an invite clicked on Discord ("Entrar") goes the same way as an audial://sala/ link
		GetService<YtMusic.App.Platform.DiscordPresenceService>().JoinRequested += (_, code) =>
		{
			Diagnose("Discord: invite accepted");
			_pendingLink = "audial://sala/" + code;
			_ = OpenPendingLinkAsync();
		};
		mainWindow?.CloseForRestart();
		DisposeOldSession(obj);
		_ = OpenPendingLinkAsync();
	}

	/// <summary>
	/// audial://sala/AUD-XXXXX-XXXXX: brings the window up and enters that room (leaving the one it was in). The host may
	/// ask first: the room page then says it is waiting.
	/// </summary>
	private async Task OpenPendingLinkAsync()
	{
		if (_pendingLink == null || _window is not MainWindow main)
		{
			return;
		}
		string link = _pendingLink;
		await main.Started;
		if (_window != main || _pendingLink != link)
		{
			return;
		}
		_pendingLink = null;
		main.ActivateMainWindow();
		string? code = RoomSignal.ParseCode(link);
		if (code == null)
		{
			return;
		}
		ListenRoom room = GetService<ListenRoom>();
		if (room.Code == code && room.Role != RoomRole.None)
		{
			NavigateTo("together");
			return;
		}
		// any page (or a fake invite) can open audial://: nothing happens to the room this PC is in, and nothing goes to a
		// stranger's room, until the person says so
		if (!await main.ConfirmJoinRoomAsync(code, room.Role))
		{
			Diagnose("Link: room declined");
			return;
		}
		if (_window != main || GetService<ListenRoom>() != room || (room.Code == code && room.Role != RoomRole.None))
		{
			return;
		}
		if (room.Role != RoomRole.None)
		{
			room.Leave();
		}
		Diagnose("Link: joining a room");
		NavigateTo("together");
		await room.JoinAsync(code, RoomName());
	}

	/// <summary>The name for a room joined from a link or an invite: the one typed in Ouvir junto, never the Windows account's.</summary>
	internal static string RoomName()
	{
		return Profiles.Current?.Name ?? GetService<AppSettings>().RoomName;
	}

	private static IServiceProvider BuildServices(ISettingsStore settingsStore, AppSettings settings, bool demo, bool publicMusic)
	{
		ServiceCollection services = new ServiceCollection();
		services.AddSingleton(settingsStore);
		services.AddSingleton(settings);
		// "Mostrar versões explícitas": which of the two versions of a song the catalog keeps
		YtMusic.Core.Models.ExplicitVersions.Prefer = () => settings.ShowExplicitVersions;
		services.AddSingleton<UpdateService>();
		((IServiceCollection)services).AddSingleton((IUiDispatcher)new DispatcherQueueDispatcher(DispatcherQueue.GetForCurrentThread()));
		if (demo)
		{
			services.AddSingleton<IAuthProvider, DemoAuthProvider>();
			services.AddSingleton<ILibraryProvider, DemoLibraryProvider>();
			services.AddSingleton<IPlayer, DemoPlayer>();
		}
		else
		{
			// compressed: YouTube's answers shrink to a fraction, which on a crowded network is most of the wait
			services.AddSingleton(new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All })
			{
				Timeout = TimeSpan.FromSeconds(30.0)
			});
			((IServiceCollection)services).AddSingleton((ISecureTokenStore)new DpapiTokenStore(Path.Combine(AppPaths.DataDirectory, "music-session.bin")));
			services.AddSingleton<IBrowserLauncher, ShellBrowserLauncher>();
			if (publicMusic)
			{
				services.AddSingleton<IAuthProvider, PublicMusicAuthProvider>();
			}
			else
			{
				((IServiceCollection)services).AddSingleton((Func<IServiceProvider, IAuthProvider>)((IServiceProvider sp) => new GoogleOAuthProvider(sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<ISecureTokenStore>(), sp.GetRequiredService<IBrowserLauncher>(), null, GoogleOAuthProvider.ReadOnlyScope)));
			}
			services.AddSingleton((IServiceProvider sp) => new LrcLibClient(sp.GetRequiredService<HttpClient>()));
			services.AddSingleton((IServiceProvider sp) => new YouTubeMusicLibraryProvider(sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<IAuthProvider>(), !publicMusic));
			((IServiceCollection)services).AddSingleton((Func<IServiceProvider, ILibraryProvider>)delegate(IServiceProvider sp)
			{
				YouTubeMusicLibraryProvider music = sp.GetRequiredService<YouTubeMusicLibraryProvider>();
				return publicMusic ? music : new HybridLibraryProvider(music, new YouTubeDataApiLibraryProvider(sp.GetRequiredService<HttpClient>(), sp.GetRequiredService<IAuthProvider>()));
			});
			services.AddSingleton<IPlayer, NativeAudioPlayer>();
			services.AddSingleton<StyleShelf>();
		}
		services.AddSingleton<PlaybackQueue>();
		// "Músicas do PC": files in the folders the person picked; they play from the disk and never leave the PC
		((IServiceCollection)services).AddSingleton((Func<IServiceProvider, ILocalMusicLibrary>)delegate
		{
			LocalMusicLibrary library = new LocalMusicLibrary { Log = Diagnose };
			Platform.Audio.StreamResolver.LocalPath = library.PathOf;
			return library;
		});
		services.AddSingleton((IServiceProvider sp) => new PlaybackCoordinator(sp.GetRequiredService<IPlayer>(), sp.GetRequiredService<PlaybackQueue>())
		{
			ArtworkResolver = demo ? null : sp.GetRequiredService<YouTubeMusicLibraryProvider>().GetSongArtworkAsync,
			SongResolver = demo ? null : sp.GetRequiredService<YouTubeMusicLibraryProvider>().GetSongVersionAsync,
			AlternativesResolver = demo ? null : sp.GetRequiredService<YouTubeMusicLibraryProvider>().GetOtherUploadsAsync
		});
		services.AddSingleton<ListeningHistory>();
		services.AddSingleton((IServiceProvider sp) => new Platform.Recommendations.Recommender(sp.GetRequiredService<PlaybackCoordinator>(), sp.GetRequiredService<ListeningHistory>(), sp.GetRequiredService<ILocalPlaylists>(), sp.GetRequiredService<AppSettings>(), demo ? null : sp.GetRequiredService<YouTubeMusicLibraryProvider>()));
		services.AddSingleton<ILocalPlaylists, LocalPlaylistStore>();
		services.AddSingleton<GoogleMusicReceiver>();
		services.AddSingleton<PhoneRemote>();
		services.AddSingleton<DiscordPresenceService>();
		services.AddSingleton((IServiceProvider sp) => new ListenRoom(sp.GetRequiredService<PlaybackCoordinator>(), sp.GetRequiredService<IUiDispatcher>())
		{
			TrackResolver = demo ? null : sp.GetRequiredService<YouTubeMusicLibraryProvider>().GetTrackAsync,
			// TURN relay from the Audial server, for networks where the direct connection is blocked
			RelayProvider = demo ? null : new RelayClient(Beta, Diagnose).GetAsync,
			Profiles = demo ? null : Profiles,
			Log = Diagnose
		});
		services.AddSingleton<LiveOverlayService>();
		services.AddSingleton<Platform.Games.GameRadioServer>();
		services.AddSingleton<Platform.Games.CabinMode>();
		services.AddSingleton<Platform.Games.GameButtons>();
		services.AddSingleton<Platform.Mixer.DjController>();
		services.AddSingleton<Platform.AudialStatus>();
		services.AddSingleton<PlaybackMemory>();
		services.AddSingleton<YtMusic.App.Theme.ThemeService>();
		services.AddSingleton<PlayerViewModel>();
		services.AddSingleton((IServiceProvider sp) => new ShellViewModel(sp.GetRequiredService<IAuthProvider>(), sp.GetRequiredService<PlayerViewModel>(), sp.GetRequiredService<IUiDispatcher>(), demo));
		services.AddSingleton((IServiceProvider sp) => new SettingsViewModel(sp.GetRequiredService<AppSettings>(), sp.GetRequiredService<ISettingsStore>(), sp.GetRequiredService<IAuthProvider>(), sp.GetRequiredService<PlayerViewModel>(), demo));
		services.AddTransient<LibraryViewModel>();
		services.AddTransient<TrackListViewModel>();
		services.AddTransient((IServiceProvider sp) => new SearchViewModel(sp.GetRequiredService<IAuthProvider>(), sp.GetRequiredService<ILibraryProvider>(), sp.GetRequiredService<PlaybackCoordinator>())
		{
			// YouTube links pasted into the search box open that song, playlist or album (public catalog)
			TrackResolver = demo ? null : sp.GetRequiredService<YouTubeMusicLibraryProvider>().GetTrackAsync,
			PlaylistResolver = demo ? null : sp.GetRequiredService<YouTubeMusicLibraryProvider>().GetPlaylistAsync,
			Computer = demo ? null : sp.GetRequiredService<ILocalMusicLibrary>(),
			Own = demo ? null : () => sp.GetRequiredService<ILocalPlaylists>().All.SelectMany((LocalPlaylist p) => p.Tracks).Concat(sp.GetRequiredService<ListeningHistory>().Items),
			LazyRest = true
		});
		services.AddSingleton<QueueViewModel>();
		return services.BuildServiceProvider();
	}








}
