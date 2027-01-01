using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using WinRT;
using WinRT.Interop;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI;
using Windows.UI.ViewManagement;
using YtMusic.App.Platform;
using YtMusic.App.Views;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Services.Together;
using YtMusic.Presentation.ViewModels;
using YtMusic.Services.Auth;
using YtMusic.Services.Library;
using YtMusic.Services.Settings;
using YtMusic.Services.Updates;
using YtMusic.Core.Localization;

namespace YtMusic.App;
public sealed partial class MainWindow : Window
{








	private readonly AppSettings _settings;

	private readonly ISettingsStore _settingsStore;

	private bool _exiting;

	private MediaTransportService? _mediaTransport;

	private readonly bool _enterDemo;

	private readonly SettingsViewModel _appearance;

	private MiniPlayerWindow? _miniPlayer;



































	public ShellViewModel Shell { get; }

	public IRelayCommand ShowWindowCommand { get; }

	public IRelayCommand ExitCommand { get; }

	// The container this window was built with: App.OpenSession builds the next one before closing this window,
	// so App.GetService in PersistAndDispose would dispose the new session's services instead of ours.
	private readonly IServiceProvider _ownServices = App.Services;

	public MainWindow(bool enterDemo = false)
	{
		_enterDemo = enterDemo;
		Shell = App.GetService<ShellViewModel>();
		_settings = App.GetService<AppSettings>();
		_settingsStore = App.GetService<ISettingsStore>();
		_appearance = App.GetService<SettingsViewModel>();
		App.GetService<ListeningHistory>();
		// the local library answers the player for files on this PC (a restored queue may start with one)
		App.GetService<ILocalMusicLibrary>();
		TrackListViewModel.GeneratedLists = App.GetService<Platform.Recommendations.Recommender>().Get;
		ShowWindowCommand = new RelayCommand(ShowFromTray);
		ExitCommand = new RelayCommand(ExitApp);
		App.Diagnose("MainWindow initialize XAML");
		InitializeComponent();
		App.Diagnose("MainWindow XAML ready");
		SearchSuggestionsPopup.Attach(GlobalSearch, _ => NavigateTo("search"));
		// the startup screen's motion; with "Reduzir animações" it stays still (everything already visible)
		// (each part starts hidden in the XAML and appears on its own cue, so nothing blinks before its turn)
		if (!_settings.ReduceMotion && new UISettings().AnimationsEnabled)
		{
			((Storyboard)StartupLoading.Resources["StartupMotion"]).Begin();
		}
		else
		{
			StartupLogo.Opacity = StartupTitle.Opacity = StartupSlogan.Opacity = StartupEq.Opacity = 1.0;
			StartupStatus.Opacity = 0.75;
		}
		ApplyAppearance();
		_appearance.PropertyChanged += OnAppearanceChanged;
		App.Diagnose("Startup: appearance applied");
		App.GetService<DiscordPresenceService>().ApplySettings();
		App.GetService<LiveOverlayService>().ApplySettings();
		_ = App.GetService<PhoneRemote>().InitAsync();
		App.GetService<Platform.Games.GameRadioServer>().ApplySettings();
		App.GetService<Platform.Games.CabinMode>().ApplySettings();
		App.GetService<Platform.Games.GameButtons>().ApplySettings();
		App.GetService<Platform.Mixer.DjController>().ApplySettings();
		App.GetService<Platform.AudialStatus>().Start();
		AddImportIndicator();
		App.Diagnose("Startup: integrations applied (" + (Platform.LivesBuild.On ? "lives" : "public") + " build)");
		Shell.PropertyChanged += OnShellChanged;
		base.ExtendsContentIntoTitleBar = true;
		SetTitleBar(TitleBar);
		base.AppWindow.Resize(new SizeInt32(1440, 960));
		base.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
		ContentFrame.Navigated += OnContentNavigated;
		RegisterShortcuts();
		base.AppWindow.Closing += OnClosing;
		base.Closed += delegate
		{
			PersistAndDispose();
		};
		App.Diagnose("Creating tray");
		Tray.ForceCreate();
		// AUDIAL_NO_MEDIA_KEYS keeps a test copy away from the keyboard's media keys (Windows sends them to the newest session)
		if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_NO_MEDIA_KEYS")))
		{
			App.Diagnose("Creating media transport");
			_mediaTransport = new MediaTransportService(this, App.GetService<PlaybackCoordinator>(), App.GetService<IUiDispatcher>());
		}
		base.Activated += OnFirstActivated;
		base.Activated += delegate(object _, WindowActivatedEventArgs e)
		{
			Controls.SearchSnow.SetWindowActive(e.WindowActivationState != WindowActivationState.Deactivated);
			if (e.WindowActivationState != WindowActivationState.Deactivated)
			{
				Controls.FriendsPanel.CatchUpCurrent();
			}
		};
		App.Diagnose("Window initialization complete");
	}

	/// <summary>
	/// "Importando do Spotify" in the sidebar while an import searches in the background (the person may be anywhere
	/// else in the app), then "Importação pronta" until it is reviewed; a click opens the import page.
	/// </summary>
	private void AddImportIndicator()
	{
		TextBlock title = new TextBlock { FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
		TextBlock detail = new TextBlock { FontSize = 12, Foreground = (Brush)Application.Current.Resources["Brush.TextSecondary"], TextTrimming = TextTrimming.CharacterEllipsis };
		ProgressBar bar = new ProgressBar { Height = 4, Margin = new Thickness(0, 4, 0, 0) };
		StackPanel text = new StackPanel { Spacing = 1 };
		text.Children.Add(title);
		text.Children.Add(detail);
		text.Children.Add(bar);
		Grid row = new Grid { ColumnSpacing = 12 };
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		FontIcon icon = new FontIcon { Glyph = "", FontSize = 18, Foreground = (Brush)Application.Current.Resources["Brush.Rose"], VerticalAlignment = VerticalAlignment.Top };
		row.Children.Add(icon);
		Grid.SetColumn(text, 1);
		row.Children.Add(text);
		Button indicator = new Button
		{
			Content = row,
			Style = (Style)Application.Current.Resources["Button.Nav"],
			HorizontalAlignment = HorizontalAlignment.Stretch,
			HorizontalContentAlignment = HorizontalAlignment.Stretch,
			Visibility = Visibility.Collapsed
		};
		Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(indicator, L.T("Importação de playlists"));
		indicator.Click += delegate
		{
			if (ContentFrame.Content is not SpotifyImportPage)
			{
				ContentFrame.Navigate(typeof(SpotifyImportPage));
			}
		};
		void Update()
		{
			SpotifyImportJob? job = SpotifyImportJob.Current;
			if (job == null)
			{
				indicator.Visibility = Visibility.Collapsed;
				return;
			}
			indicator.Visibility = Visibility.Visible;
			bool running = job.State == SpotifyImportJob.JobState.Running;
			title.Text = running ? L.T("Importando playlists…") : L.T("Importação pronta");
			detail.Text = running ? L.F("{0} de {1} músicas", job.Done, job.Total) : L.T("Clique para revisar e criar");
			bar.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
			bar.Maximum = Math.Max(1, job.Total);
			bar.Value = job.Done;
			ToolTipService.SetToolTip(indicator, running ? L.T("A busca continua enquanto você usa o Audial. Clique para ver.") : L.T("Abrir o resultado da importação"));
		}
		SpotifyImportJob.Changed += (_, _) => Update();
		SidebarFooter.Children.Insert(0, indicator);
		Update();
	}

	private Button CreateNavButton(string tag, string label, string glyph)
	{
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 10.0
		};
		stackPanel.Children.Add(new FontIcon
		{
			Glyph = glyph,
			FontSize = 18.0
		});
		stackPanel.Children.Add(new TextBlock
		{
			Text = label
		});
		Button button = new Button();
		button.Tag = tag;
		button.Content = stackPanel;
		button.Style = (Style)Application.Current.Resources["Button.Nav"];
		button.HorizontalAlignment = HorizontalAlignment.Stretch;
		button.Click += OnSidebarClick;
		return button;
	}

	private void RegisterShortcuts()
	{
		// Space and Ctrl+arrows belong to the text while something is being typed (a space in the search, jumping a word),
		// so these three only control the music when no text box has the focus.
		AddShortcut(VirtualKey.Space, VirtualKeyModifiers.None, delegate(KeyboardAccelerator _, KeyboardAcceleratorInvokedEventArgs args)
		{
			if (IsTyping())
			{
				args.Handled = false;
				return;
			}
			args.Handled = true;
			Shell.Player.PlayPauseCommand.ExecuteAsync(null);
		});
		AddShortcut(VirtualKey.Right, VirtualKeyModifiers.Control, delegate(KeyboardAccelerator _, KeyboardAcceleratorInvokedEventArgs args)
		{
			if (IsTyping())
			{
				args.Handled = false;
				return;
			}
			args.Handled = true;
			Shell.Player.NextCommand.ExecuteAsync(null);
		});
		AddShortcut(VirtualKey.Left, VirtualKeyModifiers.Control, delegate(KeyboardAccelerator _, KeyboardAcceleratorInvokedEventArgs args)
		{
			if (IsTyping())
			{
				args.Handled = false;
				return;
			}
			args.Handled = true;
			Shell.Player.PreviousCommand.ExecuteAsync(null);
		});
		AddShortcut(VirtualKey.Q, VirtualKeyModifiers.Control, delegate
		{
			NavigateTo("queue");
		});
		AddShortcut(VirtualKey.L, VirtualKeyModifiers.Control, delegate
		{
			NavigateTo("playing");
		});
		AddShortcut(VirtualKey.M, VirtualKeyModifiers.Control, delegate
		{
			ShowMiniPlayer();
		});
	}

	/// <summary>True when the keyboard focus is in a place where keys become text (the search boxes, the room code, names).</summary>
	private bool IsTyping()
	{
		object? focused = (Root.XamlRoot == null) ? null : FocusManager.GetFocusedElement(Root.XamlRoot);
		return focused is TextBox || focused is PasswordBox || focused is RichEditBox || focused is AutoSuggestBox;
	}

	private void AddShortcut(VirtualKey key, VirtualKeyModifiers modifiers, TypedEventHandler<KeyboardAccelerator, KeyboardAcceleratorInvokedEventArgs> handler)
	{
		KeyboardAccelerator keyboardAccelerator = new KeyboardAccelerator
		{
			Key = key,
			Modifiers = modifiers
		};
		keyboardAccelerator.Invoked += handler;
		Root.KeyboardAccelerators.Add(keyboardAccelerator);
	}

	private readonly TaskCompletionSource _started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

	/// <summary>Done once the startup screen is gone and the workspace is in place (an audial:// link waits for it).</summary>
	internal Task Started => _started.Task;

	public void ShowMiniPlayer()
	{
		if ((object)_miniPlayer == null)
		{
			_miniPlayer = new MiniPlayerWindow(Shell.Player);
			_miniPlayer.Closed += delegate
			{
				_miniPlayer = null;
			};
		}
		_miniPlayer.Activate();
	}

	private async void OnFirstActivated(object sender, WindowActivatedEventArgs args)
	{
		base.Activated -= OnFirstActivated;
		App.Diagnose("Window shown");
		await Task.Yield();
		try
		{
			await Shell.InitializeAsync();
			App.Diagnose("Startup: session restored");
			if (Shell.IsPublicMusic || (Shell.IsSignedIn && (!Shell.IsDemo || _enterDemo)))
			{
				EnterWorkspace();
				App.Diagnose("Startup: workspace in place");
				if (ContentFrame.Content is HomePage homePage)
				{
					// The recent tracks are already there; the recommendations get a moment to arrive and then
					// keep loading on the page itself, with its own spinner, instead of holding the startup screen.
					// (measured 30/11/2026: the recommendations never made it in 400 ms, so that wait was pure delay)
					await Task.WhenAny(homePage.InitialLoadCompleted, Task.Delay(TimeSpan.FromMilliseconds(150.0)));
					App.Diagnose(homePage.InitialLoadCompleted.IsCompleted ? "Startup: home ready" : "Startup: home still loading");
				}
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--audio-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				await AudioSmokeTest.RunAsync();
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--net-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				_ = AudioSmokeTest.RunNetAsync(Environment.GetEnvironmentVariable("AUDIAL_SEARCH_QUERY") is { Length: > 0 } slow ? slow : "Alok Hear Me Now");
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--automix-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_AUTOMIX_QUERY");
				_ = AudioSmokeTest.RunAutomixAsync(string.IsNullOrWhiteSpace(query) ? "Alok" : query);
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--search-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_SEARCH_QUERY");
				if (!string.IsNullOrWhiteSpace(query))
				{
					OpenSearch(query);
					App.Diagnose("SEARCH TEST opened");
				}
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--pause-eq-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_AUTOMIX_QUERY");
				_ = AudioSmokeTest.RunPauseEqualizerAsync(string.IsNullOrWhiteSpace(query) ? "Alok" : query);
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--playlist-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_SEARCH_QUERY");
				_ = RunPlaylistTestAsync(string.IsNullOrWhiteSpace(query) ? "Coldplay" : query);
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--clip-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				_ = RunClipTestAsync();
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--spotify-import-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")) && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_IMPORT_SAMPLES")))
			{
				_ = RunSpotifyImportTestAsync(Environment.GetEnvironmentVariable("AUDIAL_IMPORT_SAMPLES")!);
			}
			if (Environment.GetCommandLineArgs().Contains("--local-music-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")) && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_LOCAL_TEST_DIR")))
			{
				_ = RunLocalMusicTestAsync(Environment.GetEnvironmentVariable("AUDIAL_LOCAL_TEST_DIR")!);
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--room-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				_ = RunRoomTestAsync();
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--recs-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_RECS_QUERY");
				_ = RecommendationsTest.RunAsync(string.IsNullOrWhiteSpace(query) ? "Jorge e Mateus" : query, NavigateTo, () => Content);
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--plays-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_PLAYS_QUERY");
				_ = PlaysTest.RunAsync(string.IsNullOrWhiteSpace(query) ? "dua lipa not my problem;luke combs fast car;henrique e juliano" : query);
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--explicit-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_EXPLICIT_QUERY");
				_ = ExplicitTest.RunAsync(string.IsNullOrWhiteSpace(query) ? "dua lipa;megan thee stallion;cardi b bodak yellow;dua lipa not my problem" : query);
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--follow-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				_ = RunFollowTestAsync();
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--recs-off-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_RECS_QUERY");
				_ = RecommendationsTest.RunOffAsync(string.IsNullOrWhiteSpace(query) ? "Jorge e Mateus" : query);
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--song-mix-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_SONGMIX_QUERY");
				_ = RecommendationsTest.RunSongMixAsync(string.IsNullOrWhiteSpace(query) ? "Luke Combs Fast Car" : query);
			}
			if (Environment.GetCommandLineArgs().Contains("--status-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				_ = App.GetService<Platform.AudialStatus>().RunTestAsync();
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--mixer-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_AUTOMIX_QUERY");
				_ = Platform.Mixer.MixerTest.RunAsync(string.IsNullOrWhiteSpace(query) ? "Alok" : query);
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--shuffle-repeat-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_AUTOMIX_QUERY");
				_ = AudioSmokeTest.RunShuffleRepeatAsync(string.IsNullOrWhiteSpace(query) ? "Alok" : query);
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--perf-test")&& !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_AUTOMIX_QUERY");
				_ = AudioSmokeTest.RunPerfAsync(string.IsNullOrWhiteSpace(query) ? "Alok" : query, NavigateTo, delegate(bool minimize)
				{
					if (base.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
					{
						if (minimize)
						{
							presenter.Minimize();
						}
						else
						{
							presenter.Restore();
						}
					}
				});
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--cpu-probe") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				_ = UiLagTest.RunCpuAsync("Alok", this, Root);
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--ui-lag-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				string? query = Environment.GetEnvironmentVariable("AUDIAL_AUTOMIX_QUERY");
				_ = UiLagTest.RunAsync(string.IsNullOrWhiteSpace(query) ? "Alok" : query, NavigateTo, () => ContentFrame.Content as UIElement, base.AppWindow);
			}
			if (Environment.GetCommandLineArgs().Contains("--analysis-read-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")) && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_WAV_DIR")))
			{
				string wavDir = Environment.GetEnvironmentVariable("AUDIAL_WAV_DIR")!;
				_ = Task.Run(() => Platform.Audio.Analysis.TrackAnalyzer.RunReadTest(wavDir));
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--memory-test") && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				_ = RunMemoryTestAsync();
			}
			if (Shell.IsPublicMusic && Environment.GetCommandLineArgs().Contains("--receiver-test") &&!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")))
			{
				await App.GetService<GoogleMusicReceiver>().StartAsync("Audial diagnóstico");
				NavigateTo("devices");
			}
		}
		finally
		{
			// test hook: AUDIAL_TEST_HOLD_STARTUP=<seconds> keeps the startup screen up to look at its motion
			if (int.TryParse(Environment.GetEnvironmentVariable("AUDIAL_TEST_HOLD_STARTUP"), out int hold) && hold > 0)
			{
				await Task.Delay(TimeSpan.FromSeconds(Math.Min(hold, 30)));
			}
			await HideStartupLoadingAsync();
			App.Diagnose("Startup screen hidden");
			if (Welcome.Visibility == Visibility.Visible)
			{
				StartWelcomeMotion();
			}
			Welcome.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) =>
			{
				if (Welcome.Visibility == Visibility.Visible)
				{
					StartWelcomeMotion();
				}
				else
				{
					WelcomeIntro.Stop();
					WelcomeLoop.Stop();
				}
			});
			_started.TrySetResult();
			string? shots = Environment.GetEnvironmentVariable("AUDIAL_SHOTS_DIR");
			if (Environment.GetCommandLineArgs().Contains("--shots") && Shell.IsDemo && !string.IsNullOrWhiteSpace(shots))
			{
				_ = RunShotsAsync(shots);
			}
		}
		// playlists that follow one on Spotify or YouTube catch up in the background (not in the demo)
		if (!Shell.IsDemo)
		{
			PlaylistFollowService.Start();
		}
		await CheckForUpdatesAsync();
	}

	private string? _updatePath;

	private DispatcherTimer? _updateTimer;

	private bool _checkingUpdate;

	/// <summary>
	/// Procura versão nova (ao abrir, a cada 6 horas com o app aberto e pelo "Procurar agora"). Quando acha, baixa e
	/// mostra o cartão "Atualização disponível" no canto do menu, sem janela no meio da tela: atualiza quando a pessoa
	/// clicar. Uma consulta ao GitHub a cada 6 h, longe do limite dele (60 por hora).
	/// </summary>
	public async Task<string> CheckForUpdatesAsync()
	{
		UpdateService updates = App.GetService<UpdateService>();
		if (!updates.IsInstalled)
		{
			return L.T("A atualização automática só funciona na versão instalada.");
		}
		if (_updateTimer == null)
		{
			_updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
			_updateTimer.Tick += async delegate
			{
				if (_updatePath == null)
				{
					await CheckForUpdatesAsync();
				}
			};
			_updateTimer.Start();
		}
		if (_checkingUpdate)
		{
			// the 6-hour timer and "Procurar agora" must not download into the same file at once
			return L.T("Já estou procurando atualizações.");
		}
		_checkingUpdate = true;
		try
		{
			AppUpdate update = await updates.CheckAsync(CancellationToken.None);
			if ((object)update == null)
			{
				return L.T("Você já está na versão mais recente.");
			}
			string path = await updates.DownloadAsync(update, CancellationToken.None);
			ShowUpdateCard(update.Version.ToString(3), path);
			return L.F("O Audial {0} está pronto: clique em Atualizar agora, no canto do menu.", update.Version);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("Update check failed: " + ex.GetType().Name);
			return L.T("Não foi possível procurar atualizações agora.");
		}
		finally
		{
			_checkingUpdate = false;
		}
	}

	/// <summary>Mostra o cartão de atualização no canto do menu (versão nova já baixada).</summary>
	private void ShowUpdateCard(string version, string? path)
	{
		_updatePath = path;
		UpdateCardText.Text = L.F("Versão {0} já baixada", version);
		UpdateCardButton.IsEnabled = true;
		UpdateCardButton.Content = _settings.SidebarCompact ? new FontIcon { Glyph = "\uE896", FontSize = 12 } : L.T("Atualizar agora");
		UpdateCard.Visibility = Visibility.Visible;
	}

	private void OnUpdateNow(object sender, RoutedEventArgs e)
	{
		if (_updatePath == null)
		{
			return;
		}
		UpdateCardButton.IsEnabled = false;
		UpdateCardButton.Content = L.T("Atualizando…");
		try
		{
			App.GetService<UpdateService>().StartInstaller(_updatePath);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			// the card can sit there for days: the file may be gone (temp cleanup), changed or blocked from starting.
			// Drop it and fetch the update again instead of leaving a dead "Atualizando…" button.
			App.Diagnose("Update start failed: " + ex.GetType().Name + " " + ex.Message);
			_updatePath = null;
			UpdateCard.Visibility = Visibility.Collapsed;
			_ = CheckForUpdatesAsync();
			return;
		}
		ExitApp();
	}

	private async Task HideStartupLoadingAsync()
	{
		if (_settings.ReduceMotion || !new UISettings().AnimationsEnabled)
		{
			StartupLoading.Visibility = Visibility.Collapsed;
			return;
		}
		DoubleAnimation doubleAnimation = new DoubleAnimation
		{
			From = 1.0,
			To = 0.0,
			Duration = new Duration(TimeSpan.FromMilliseconds(200.0))
		};
		Storyboard.SetTarget(doubleAnimation, StartupLoading);
		Storyboard.SetTargetProperty(doubleAnimation, "Opacity");
		Storyboard obj = new Storyboard
		{
			Children = { (Timeline)doubleAnimation }
		};
		TaskCompletionSource completion = new TaskCompletionSource();
		obj.Completed += delegate
		{
			completion.TrySetResult();
		};
		obj.Begin();
		await completion.Task;
		StartupLoading.Visibility = Visibility.Collapsed;
		StartupLoading.Opacity = 1.0;
		((Storyboard)StartupLoading.Resources["StartupMotion"]).Stop();
	}

	private void UpdateAlbumsVisibility()
	{
		// The official YouTube API has no saved albums, so the Google session has nothing to show here.
		bool hasAlbums = !(App.GetService<ILibraryProvider>() is HybridLibraryProvider);
		foreach (Button item in Sidebar.Children.OfType<Button>())
		{
			if (item.Tag as string == "albums")
			{
				item.Visibility = (hasAlbums ? Visibility.Visible : Visibility.Collapsed);
			}
		}
	}

	private void EnterWorkspace()
	{
		Welcome.Visibility = Visibility.Collapsed;
		Workspace.Visibility = Visibility.Visible;
		UpdateAlbumsVisibility();
		UpdateSidebar("home");
		ApplySidebarCompact(_settings.SidebarCompact);
		_ = LoadSidebarAsync();
		ContentFrame.Navigate(typeof(HomePage));
		// the last song of the previous session, ready in the player bar
		App.GetService<PlaybackMemory>().Restore();
		if (!_settings.ReduceMotion && new UISettings().AnimationsEnabled)
		{
			DoubleAnimation doubleAnimation = new DoubleAnimation
			{
				From = 0.0,
				To = 1.0,
				Duration = new Duration(TimeSpan.FromMilliseconds(350.0))
			};
			Storyboard.SetTarget(doubleAnimation, Workspace);
			Storyboard.SetTargetProperty(doubleAnimation, "Opacity");
			Storyboard storyboard = new Storyboard();
			storyboard.Children.Add(doubleAnimation);
			storyboard.Begin();
		}
	}

	private async void OnWelcomeSignIn(object sender, RoutedEventArgs e)
	{
		if (Shell.IsDemo)
		{
			Shell.StatusMessage = L.T("A demonstração usa uma conta fictícia. Abra o aplicativo sem --demo para conectar uma conta Google.");
		}
		else if ((object)GoogleOAuthOptions.Load() == null)
		{
			if (await ConfigureGoogleAsync())
			{
				Shell.StatusMessage = L.T("Configuração importada. Clique em Continuar com Google para autorizar sua conta.");
			}
		}
		else
		{
			await SignInFromWelcomeAsync();
		}
	}

	private async Task SignInFromWelcomeAsync()
	{
		Button loginButton = LoginButton;
		bool isEnabled = (DemoButton.IsEnabled = false);
		loginButton.IsEnabled = isEnabled;
		LoginProgress.Visibility = Visibility.Visible;
		try
		{
			await Shell.SignInCommand.ExecuteAsync(null);
			if (Shell.IsSignedIn)
			{
				EnterWorkspace();
			}
		}
		finally
		{
			LoginProgress.Visibility = Visibility.Collapsed;
			Button loginButton2 = LoginButton;
			isEnabled = (DemoButton.IsEnabled = true);
			loginButton2.IsEnabled = isEnabled;
		}
	}

	/// <summary>
	/// Revokes the current account and opens Google's account chooser right away.
	/// </summary>
	public async Task SwitchAccountAsync()
	{
		if (Shell.IsDemo || (object)GoogleOAuthOptions.Load() == null)
		{
			return;
		}
		await Shell.Player.Playback.Player.PauseAsync();
		await Shell.SignOutCommand.ExecuteAsync(null);
		await Shell.Player.Playback.ClearAsync();
		Workspace.Visibility = Visibility.Collapsed;
		Welcome.Visibility = Visibility.Visible;
		await SignInFromWelcomeAsync();
	}

	private async void OnConfigureGoogle(object sender, RoutedEventArgs e)
	{
		await ConfigureGoogleAsync();
	}

	private async Task<bool> ConfigureGoogleAsync()
	{
		StackPanel stackPanel = new StackPanel
		{
			Spacing = 14.0,
			MaxWidth = 500.0
		};
		bool builtIn = (object)GoogleOAuthOptions.BuiltIn != null;
		stackPanel.Children.Add(new TextBlock
		{
			Text = builtIn ? L.T("Opção avançada. O Audial já entra com Google sem configurar nada; use isto só se quiser usar o cliente OAuth do seu próprio projeto do Google Cloud. Ele identifica o aplicativo perante o Google; não é sua senha nem uma chave da assinatura Premium.") : L.T("Este protótipo precisa de um cliente OAuth próprio para iniciar o acesso. Ele identifica o aplicativo perante o Google; não é sua senha nem uma chave da assinatura Premium."),
			TextWrapping = TextWrapping.Wrap
		});
		stackPanel.Children.Add(new TextBlock
		{
			Text = L.T("1. Crie ou selecione um projeto no Google Cloud.\n2. Ative a YouTube Data API v3.\n3. Configure o consentimento OAuth e adicione sua conta como usuário de teste.\n4. Crie um cliente OAuth do tipo App para computador.\n5. Baixe o arquivo JSON e importe aqui."),
			TextWrapping = TextWrapping.Wrap,
			LineHeight = 24.0
		});
		stackPanel.Children.Add(new HyperlinkButton
		{
			Content = L.T("Abrir Google Cloud"),
			NavigateUri = new Uri("https://console.cloud.google.com/apis/credentials")
		});
		stackPanel.Children.Add(new TextBlock
		{
			Text = L.T("O arquivo fica apenas neste computador. O catálogo do Music usa uma integração experimental não oficial; os benefícios Premium ainda não estão validados."),
			TextWrapping = TextWrapping.Wrap,
			FontSize = 12.0
		});
		ContentDialogResult choice = await new ContentDialog
		{
			XamlRoot = Root.XamlRoot,
			RequestedTheme = ElementTheme.Dark,
			Title = L.T("Configurar acesso ao Google"),
			Content = stackPanel,
			PrimaryButtonText = L.T("Importar arquivo JSON"),
			SecondaryButtonText = (builtIn && GoogleOAuthOptions.HasImportedFile) ? L.T("Voltar ao padrão do Audial") : "",
			CloseButtonText = L.T("Agora não"),
			DefaultButton = ContentDialogButton.Primary
		}.ShowAsync();
		if (choice == ContentDialogResult.Secondary)
		{
			try
			{
				GoogleOAuthOptions.RemoveImportedFile();
				Shell.StatusMessage = L.T("Arquivo importado removido. O Audial volta a usar o acesso padrão.");
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				Shell.StatusMessage = L.T("Não foi possível remover o arquivo importado.");
			}
			return false;
		}
		if (choice != ContentDialogResult.Primary)
		{
			return false;
		}
		try
		{
			FileOpenPicker obj = new FileOpenPicker
			{
				FileTypeFilter = { ".json" }
			};
			InitializeWithWindow.Initialize(obj, WindowNative.GetWindowHandle(this));
			StorageFile storageFile = await obj.PickSingleFileAsync();
			if ((object)storageFile == null)
			{
				return false;
			}
			await GoogleOAuthOptions.ImportAsync(storageFile.Path);
			if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("YTMUSIC_GOOGLE_CLIENT_ID")))
			{
				Shell.StatusMessage = L.T("Arquivo importado. Uma configuração por variável de ambiente está ativa e tem prioridade.");
			}
			else
			{
				Shell.StatusMessage = L.T("Arquivo importado. Agora você pode continuar com Google.");
			}
			return true;
		}
		catch (Exception ex) when (((ex is JsonException || ex is FormatException) ? 1 : 0) != 0)
		{
			Shell.StatusMessage = ((ex is FormatException) ? ex.Message : L.T("O arquivo não é um JSON válido. Importe o arquivo original baixado do Google Cloud."));
			return false;
		}
		catch (Exception ex2) when (((ex2 is IOException || ex2 is UnauthorizedAccessException || ex2 is COMException) ? 1 : 0) != 0)
		{
			Shell.StatusMessage = L.T("Não foi possível importar o arquivo. Selecione um JSON salvo neste computador e tente novamente.");
			return false;
		}
	}

	private async void OnExploreDemo(object sender, RoutedEventArgs e)
	{
		if (Shell.IsDemo)
		{
			await Shell.SignInCommand.ExecuteAsync(null);
			EnterWorkspace();
		}
		else
		{
			((App)Application.Current).OpenDemo();
		}
	}

	private void OnCancelLogin(object sender, RoutedEventArgs e)
	{
		Shell.SignInCommand.Cancel();
	}

	private void OnPublicMusic(object sender, RoutedEventArgs e)
	{
		((App)Application.Current).OpenPublicMusic();
	}

	private async void OnConnectAccount(object sender, RoutedEventArgs e)
	{
		if (Shell.IsPublicMusic)
		{
			((App)Application.Current).OpenMusicAccount();
		}
		else
		{
			await Shell.SignInCommand.ExecuteAsync(null);
		}
	}

	private void OnStatusClosed(InfoBar sender, InfoBarClosedEventArgs args)
	{
		Shell.StatusMessage = "";
	}

	private void ApplyAppearance()
	{
		base.SystemBackdrop = (_settings.UseTransparency ? new MicaBackdrop
		{
			Kind = MicaKind.BaseAlt
		} : null);
		Root.Background = (_settings.UseTransparency ? ((Brush)Application.Current.Resources["Brush.Background"]) : new SolidColorBrush(Color.FromArgb(byte.MaxValue, 17, 19, 25)));
	}

	private void OnAppearanceChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == "UseTransparency")
		{
			ApplyAppearance();
		}
		if (e.PropertyName == "GameRadioEnabled" || e.PropertyName == "GameRadioPort" || e.PropertyName == "GameRadioMuteLocal")
		{
			App.GetService<Platform.Games.GameRadioServer>().ApplySettings();
		}
		if (e.PropertyName == "CabinModeEnabled" || e.PropertyName == "CabinSpeakerTone" || e.PropertyName == "CabinInside")
		{
			App.GetService<Platform.Games.CabinMode>().ApplySettings();
			App.GetService<Platform.Games.GameButtons>().ApplySettings();
		}
		if (e.PropertyName == "LiveOverlayEnabled" || e.PropertyName == "LiveAlertsEnabled" || e.PropertyName == "SongRequestsEnabled" || e.PropertyName == "LiveOverlayChristmas" || e.PropertyName == "LiveOverlayThemeIndex" || e.PropertyName == "LiveAlertsSourceIndex" || e.PropertyName == "LiveAlertsPort")
		{
			App.GetService<LiveOverlayService>().ApplySettings();
		}
		string propertyName = e.PropertyName;
		if ((propertyName == "DiscordPresenceEnabled" || propertyName == "DiscordApplicationId") ? true : false)
		{
			App.GetService<DiscordPresenceService>().ApplySettings();
		}
		if (SettingsViewModel.SoundProperties.Contains(propertyName))
		{
			(App.GetService<IPlayer>() as NativeAudioPlayer)?.ApplySoundSettings();
		}
	}

	private async void OnShellChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (!(e.PropertyName != "IsSignedIn") && !Shell.IsSignedIn && Workspace.Visibility == Visibility.Visible)
		{
			Workspace.Visibility = Visibility.Collapsed;
			Welcome.Visibility = Visibility.Visible;
			await Shell.Player.Playback.ClearAsync();
		}
	}

	private async void OnSignOut(object sender, RoutedEventArgs e)
	{
		await Shell.Player.Playback.Player.PauseAsync();
		await Shell.SignOutCommand.ExecuteAsync(null);
		if (!Shell.IsSignedIn)
		{
			Workspace.Visibility = Visibility.Collapsed;
			Welcome.Visibility = Visibility.Visible;
		}
	}

	/// <summary>The welcome comes in and then keeps breathing slowly (rings turning, glow, the logo and the tags
	/// floating), only while it is on screen and never with "reduce motion" on in the app or in Windows.</summary>
	private void StartWelcomeMotion()
	{
		if (_settings.ReduceMotion || !new UISettings().AnimationsEnabled)
		{
			return;
		}
		WelcomeIntro.Begin();
		WelcomeLoop.Begin();
	}

	private void OnWelcomeSizeChanged(object sender, SizeChangedEventArgs e)
	{
		bool flag = e.NewSize.Width < 1040.0;
		WelcomeArt.Visibility = (flag ? Visibility.Collapsed : Visibility.Visible);
		ArtColumn.Width = (flag ? new GridLength(0.0) : new GridLength(1.0, GridUnitType.Star));
	}

	private void OnBack(object sender, RoutedEventArgs e)
	{
		if (ContentFrame.CanGoBack)
		{
			ContentFrame.GoBack();
		}
	}

	private void OnSearch(object sender, RoutedEventArgs e)
	{
		NavigateTo("search");
	}

	public void CloseForRestart()
	{
		_exiting = true;
		_restarting = true;
		Close();
	}

	private bool _restarting;

	private async void OnSidebarClick(object sender, RoutedEventArgs e)
	{
		if (!(sender is FrameworkElement { Tag: string tag }))
		{
			return;
		}
		if (tag == "mini")
		{
			ShowMiniPlayer();
			return;
		}
		try
		{
			NavigateTo(tag);
		}
		catch (Exception ex)
		{
			App.Diagnose($"Navigation to '{tag}' failed: {ex}");
			await new ContentDialog
			{
				XamlRoot = Root.XamlRoot,
				RequestedTheme = ElementTheme.Dark,
				Title = L.T("Não foi possível abrir esta página"),
				Content = ex.Message,
				CloseButtonText = "OK"
			}.ShowAsync();
		}
	}

	private void OnNavigateBack(object sender, RoutedEventArgs e)
	{
		if (ContentFrame.CanGoBack)
		{
			ContentFrame.GoBack();
		}
	}

	private void OnNavigateForward(object sender, RoutedEventArgs e)
	{
		if (ContentFrame.CanGoForward)
		{
			ContentFrame.GoForward();
		}
	}

	/// <summary>The player bar's queue button: opens the queue, and a second click closes it (back to where you were).</summary>
	public void ToggleQueue()
	{
		if (ContentFrame.Content is not QueuePage)
		{
			NavigateTo("queue");
		}
		else if (ContentFrame.CanGoBack)
		{
			ContentFrame.GoBack();
		}
		else
		{
			NavigateTo("home");
		}
	}

	public void NavigateTo(string tag)
	{
		UpdateSidebar(tag);
		if (tag == null)
		{
			return;
		}
		if (tag == "community")
		{
			ContentFrame.Navigate(typeof(CommunityPage));
			return;
		}
		if (tag == "playlists")
		{
			ContentFrame.Navigate(typeof(PlaylistsPage));
			return;
		}
		if (tag == "pc")
		{
			ContentFrame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Computer, null, L.T("Músicas do PC")));
			return;
		}
		switch (tag.Length)
		{
		case 7:
			switch (tag[0])
			{
			case 'l':
				if (tag == "library")
				{
					ContentFrame.Navigate(typeof(LibraryPage));
				}
				break;
			case 'p':
				if (tag == "playing")
				{
					ContentFrame.Navigate(typeof(NowPlayingPage));
				}
				break;
			case 'd':
				if (tag == "devices")
				{
					ContentFrame.Navigate(typeof(DevicesPage));
				}
				break;
			}
			break;
		case 6:
			switch (tag[1])
			{
			case 'r':
				if (tag == "artist")
				{
					ContentFrame.Navigate(typeof(ArtistPage));
				}
				break;
			case 'l':
				if (tag == "albums")
				{
					ContentFrame.Navigate(typeof(LibraryPage), "albums");
				}
				break;
			case 'e':
				if (tag == "search")
				{
					ContentFrame.Navigate(typeof(SearchPage), GlobalSearch.Text);
				}
				break;
			}
			break;
		case 8:
			switch (tag[0])
			{
			case 't':
				if (tag == "together")
				{
					ContentFrame.Navigate(typeof(ListenTogetherPage));
				}
				break;
			case 's':
				if (tag == "settings")
				{
					ContentFrame.Navigate(typeof(SettingsPage));
				}
				break;
			}
			break;
		case 5:
			switch (tag[0])
			{
			case 'l':
				if (tag == "liked")
				{
					ContentFrame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Liked, null, L.T("Músicas curtidas")));
				}
				break;
			case 'q':
				if (tag == "queue")
				{
					ContentFrame.Navigate(typeof(QueuePage));
				}
				break;
			}
			break;
		case 4:
			if (tag == "home")
			{
				ContentFrame.Navigate(typeof(HomePage));
			}
			break;
		}
	}

	private void OnContentNavigated(object sender, NavigationEventArgs e)
	{
		// Back, forward and links inside pages also change the page, so the sidebar follows the frame.
		object content = ContentFrame.Content;
		UpdateSidebar((content is CommunityPage) ? "community" : (content is HomePage) ? "home" : ((content is SearchPage) ? "search" : ((content is ArtistPage) ? "artist" : ((content is LibraryPage) ? ((e.Parameter as string == "albums") ? "albums" : "library") : ((content is QueuePage) ? "queue" : ((content is DevicesPage) ? "devices" : ((content is NowPlayingPage) ? "playing" : ((content is ListenTogetherPage) ? "together" : ((content is SettingsPage) ? "settings" : ((content is PlaylistsPage || e.Parameter is TrackListRequest { Kind: TrackListKind.Local }) ? "playlists" : ((e.Parameter is TrackListRequest { Kind: TrackListKind.Liked }) ? "liked" : ((e.Parameter is TrackListRequest { Kind: TrackListKind.Computer }) ? "pc" : ""))))))))))));
	}

	public void OpenSearch(string query)
	{
		GlobalSearch.Text = query;
		NavigateTo("search");
	}

	/// <summary>The page the queue came from: the playlist, the artist, the search…</summary>
	public void OpenSource(YtMusic.Core.Playback.PlaySource source)
	{
		switch (source.Kind)
		{
		case YtMusic.Core.Playback.PlaySourceKind.Playlist:
		case YtMusic.Core.Playback.PlaySourceKind.Album:
			if (source.Id != null)
			{
				ContentFrame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Playlist, source.Id, source.Name));
			}
			break;
		case YtMusic.Core.Playback.PlaySourceKind.Mix:
			if (source.Id != null && !source.Id.StartsWith("audial:", StringComparison.Ordinal))
			{
				ContentFrame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Playlist, source.Id, source.Name));
			}
			else
			{
				NavigateTo("home");
			}
			break;
		case YtMusic.Core.Playback.PlaySourceKind.LocalPlaylist:
			ContentFrame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Local, source.Id, source.Name));
			break;
		case YtMusic.Core.Playback.PlaySourceKind.Liked:
			NavigateTo("liked");
			break;
		case YtMusic.Core.Playback.PlaySourceKind.Computer:
			ContentFrame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Computer, null, L.T("Músicas do PC")));
			break;
		case YtMusic.Core.Playback.PlaySourceKind.Artist:
			if (source.Id != null)
			{
				ContentFrame.Navigate(typeof(ArtistPage), new ChannelSummary(source.Id, source.Name, null));
			}
			else
			{
				NavigateTo("artist");
			}
			break;
		case YtMusic.Core.Playback.PlaySourceKind.Search:
			OpenSearch(source.Name);
			break;
		case YtMusic.Core.Playback.PlaySourceKind.Recent:
			NavigateTo("home");
			break;
		}
	}

	private Brush? _updateCardBackground;

	private void OnToggleSidebar(object sender, RoutedEventArgs e)
	{
		_settings.SidebarCompact = !_settings.SidebarCompact;
		_settingsStore.Save(_settings);
		ApplySidebarCompact(_settings.SidebarCompact);
	}

	/// <summary>
	/// Menu encolhido: 64 px, só os ícones (o nome de cada item vira dica ao parar o mouse); os títulos das seções, as
	/// coleções, o nome do Audial, a conta e o texto do cartão de atualização somem. O botão ao lado do logo alterna.
	/// </summary>
	private void ApplySidebarCompact(bool compact)
	{
		double width = compact ? 64 : 228;
		SidebarColumn.Width = new GridLength(width);
		TitleSidebarStrip.Width = width;
		BrandName.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
		BrandLogo.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
		BrandRow.Padding = compact ? new Thickness(0) : new Thickness(19, 0, 10, 0);
		CompactButton.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Right;
		CompactGlyph.Glyph = compact ? "\uE76C" : "\uE76B";
		string tip = compact ? L.T("Abrir o menu") : L.T("Encolher o menu");
		ToolTipService.SetToolTip(CompactButton, tip);
		Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(CompactButton, tip);
		SidebarCollections.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
		AccountInfo.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
		AccountChip.ColumnSpacing = compact ? 0 : 9;
		// encolhido, o cartão vira só um botão redondo rosa de atualizar
		UpdateCardHead.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
		UpdateCard.Padding = compact ? new Thickness(0) : new Thickness(12, 11, 12, 11);
		UpdateCard.BorderThickness = compact ? new Thickness(0) : new Thickness(1);
		UpdateCard.Background = compact ? null : _updateCardBackground ??= UpdateCard.Background;
		UpdateCardButton.Width = compact ? 38 : double.NaN;
		UpdateCardButton.Height = compact ? 38 : double.NaN;
		UpdateCardButton.Padding = compact ? new Thickness(0) : new Thickness(0, 6, 0, 6);
		UpdateCardButton.CornerRadius = new CornerRadius(compact ? 19 : 15);
		UpdateCardButton.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
		ToolTipService.SetToolTip(UpdateCardButton, compact ? L.T("Atualização disponível") : null);
		UpdateCardButton.Content = compact ? new FontIcon { Glyph = "\uE896", FontSize = 14 } : L.T("Atualizar agora");
		foreach (UIElement child in Sidebar.Children)
		{
			if (child is TextBlock label)
			{
				label.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
			}
		}
		foreach (Button item in Sidebar.Children.OfType<Button>().Concat(SidebarFooter.Children.OfType<Button>()))
		{
			if (item.Content is StackPanel row)
			{
				foreach (TextBlock text in row.Children.OfType<TextBlock>())
				{
					text.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
					if (compact)
					{
						ToolTipService.SetToolTip(item, text.Text);
					}
					else
					{
						ToolTipService.SetToolTip(item, null);
					}
				}
				item.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
			}
		}
	}

	private void UpdateSidebar(string tag)
	{
		foreach (Button item in Sidebar.Children.OfType<Button>().Concat(SidebarFooter.Children.OfType<Button>()))
		{
			bool flag = item.Tag as string == tag;
			// interface nova: vidro claro com a barrinha rosa à esquerda; o texto fica branco e só o ícone fica rosa
			item.Background = flag ? (Brush)Application.Current.Resources["Brush.NavActive"] : new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
			item.BorderThickness = flag ? new Thickness(2, 0, 0, 0) : new Thickness(0);
			item.Padding = flag ? new Thickness(9, 8, 11, 8) : new Thickness(11, 8, 11, 8);
			item.Foreground = (Brush)Application.Current.Resources[flag ? "Brush.TextPrimary" : "Brush.TextSecondary"];
			item.FontWeight = flag ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
			if (item.Content is StackPanel row && row.Children.OfType<FontIcon>().FirstOrDefault() is FontIcon icon)
			{
				if (flag)
				{
					icon.Foreground = (Brush)Application.Current.Resources["Brush.Rose"];
				}
				else
				{
					icon.ClearValue(FontIcon.ForegroundProperty);
				}
			}
		}
	}

	private async Task LoadSidebarAsync()
	{
		if (Shell.IsDemo)
		{
			SidebarCollections.ItemsSource = new PlaylistSummary[4]
			{
				new PlaylistSummary("demo-pl-1", L.T("Mix Relax"), 6, null, IsDemo: true),
				new PlaylistSummary("demo-pl-2", L.T("Foco Profundo"), 6, null, IsDemo: true),
				new PlaylistSummary("demo-pl-3", L.T("Descobertas da Semana"), 6, null, IsDemo: true),
				new PlaylistSummary("demo-pl-4", "Synthwave & Lo-Fi", 6, null, IsDemo: true)
			};
		}
		else if (Shell.IsSignedIn)
		{
			try
			{
				ItemsControl sidebarCollections = SidebarCollections;
				sidebarCollections.ItemsSource = (await App.GetService<ILibraryProvider>().GetPlaylistsAsync(null, CancellationToken.None)).Items.Take(5).ToArray();
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
			}
		}
	}

	private void OnCollectionClick(object sender, RoutedEventArgs e)
	{
		if (sender is FrameworkElement { DataContext: PlaylistSummary dataContext })
		{
			ContentFrame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Playlist, dataContext.Id, dataContext.Title));
		}
	}

	private void OnGlobalSearchKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == VirtualKey.Enter)
		{
			NavigateTo("search");
			e.Handled = true;
		}
	}

	private void OnFocusSearch(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
	{
		GlobalSearch.Focus(FocusState.Keyboard);
		GlobalSearch.SelectAll();
		args.Handled = true;
	}

	private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
	{
		if (!_exiting && _settings.MinimizeToTray)
		{
			args.Cancel = true;
			sender.Hide();
			return;
		}
		// closing for real: the window goes away at once, the services are shut down behind it
		sender.Hide();
		if (!_restarting)
		{
			// and if one of them hangs (a device, a pipe, the player stopping), the app still ends: never a window
			// that looks closed with the process left running
			Thread watchdog = new Thread(() =>
			{
				Thread.Sleep(3000);
				App.Diagnose("Exit watchdog: shutdown took over 3 s, ending the process");
				Environment.Exit(0);
			})
			{
				IsBackground = true,
				Name = "Audial exit watchdog"
			};
			watchdog.Start();
		}
	}

	private void ShowFromTray()
	{
		base.AppWindow.Show();
		Activate();
	}

	public void ActivateMainWindow()
	{
		ShowFromTray();
	}

	/// <summary>
	/// Asks before an audial:// link or a Discord invite puts this PC in someone's room: any page can open such a link,
	/// and joining shows the name and the IP to whoever hosts it. Says what happens to the room this PC is in.
	/// False when the person says no, or when another dialog is already open (WinUI shows one at a time).
	/// </summary>
	internal async Task<bool> ConfirmJoinRoomAsync(string code, RoomRole current)
	{
		string text = L.F("Você vai entrar na sala {0} e ouvir o que quem criou estiver tocando. Quem está na sala vê seu nome e o IP deste PC.", code);
		if (current == RoomRole.Host)
		{
			text += "\n\n" + L.T("A sala que você criou será encerrada para todos que estão nela.");
		}
		else if (current == RoomRole.Guest)
		{
			text += "\n\n" + L.T("Você sai da sala em que está agora.");
		}
		try
		{
			return await new ContentDialog
			{
				XamlRoot = Root.XamlRoot,
				RequestedTheme = ElementTheme.Dark,
				Title = L.T("Entrar na sala?"),
				Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
				PrimaryButtonText = L.T("Entrar"),
				CloseButtonText = L.T("Cancelar"),
				DefaultButton = ContentDialogButton.Close
			}.ShowAsync() == ContentDialogResult.Primary;
		}
		catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException)
		{
			return false;
		}
	}

	private void ExitApp()
	{
		_exiting = true;
		Close();
	}

	private T Own<T>() where T : notnull => (T)(_ownServices.GetService(typeof(T)) ?? throw new InvalidOperationException(typeof(T).Name));

	private bool _servicesReleased;

	/// <summary>
	/// Stops this session's background services (radio port, cabin, wheel buttons, overlay...). App.OpenSession calls it
	/// before building the next window, so the new session can take the same port and devices.
	/// </summary>
	internal void ReleaseSessionServices()
	{
		if (_servicesReleased)
		{
			return;
		}
		_servicesReleased = true;
		ShutdownStep("room", () => Own<ListenRoom>().Dispose());
		ShutdownStep("overlay", () => Own<LiveOverlayService>().Dispose());
		ShutdownStep("cabin", () => Own<Platform.Games.CabinMode>().Dispose());
		ShutdownStep("game buttons", () => Own<Platform.Games.GameButtons>().Dispose());
		ShutdownStep("dj controller", () => Own<Platform.Mixer.DjController>().Dispose());
		ShutdownStep("audial status", () => Own<Platform.AudialStatus>().Dispose());
		ShutdownStep("game radio", () => Own<Platform.Games.GameRadioServer>().Dispose());
		ShutdownStep("discord", () => Own<DiscordPresenceService>().Dispose());
		ShutdownStep("receiver", () => Own<GoogleMusicReceiver>().Dispose());
		ShutdownStep("phone remote", () => Own<PhoneRemote>().Dispose());
		ShutdownStep("playback memory", () => Own<PlaybackMemory>().Dispose());
	}

	/// <summary>One step of closing: one that fails doesn't stop the others; a slow one is logged.</summary>
	private static void ShutdownStep(string name, Action step)
	{
		Stopwatch watch = Stopwatch.StartNew();
		try
		{
			step();
		}
		catch (Exception ex)
		{
			App.Diagnose($"Shutdown {name} failed: {ex.GetType().Name}: {ex.Message}");
		}
		if (watch.ElapsedMilliseconds >= 50)
		{
			App.Diagnose($"Shutdown {name}: {watch.ElapsedMilliseconds} ms");
		}
	}

	private void PersistAndDispose()
	{
		// what must not be lost first (the settings, the tray icon), then the rest, each step timed in the log
		ShutdownStep("settings", () =>
		{
			try
			{
				_settingsStore.Save(_settings);
			}
			catch (IOException)
			{
			}
		});
		ShutdownStep("tray", () => Tray.Dispose());
		ShutdownStep("services", ReleaseSessionServices);
		ShutdownStep("player", () => (Shell.Player.Playback.Player as IDisposable)?.Dispose());
		ShutdownStep("media keys", () => _mediaTransport?.Dispose());
		_appearance.PropertyChanged -= OnAppearanceChanged;
		Shell.PropertyChanged -= OnShellChanged;
	}






}
