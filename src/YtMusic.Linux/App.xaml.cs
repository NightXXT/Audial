using Microsoft.UI.Dispatching;
using YtMusic.Linux.Platform;

namespace YtMusic.Linux;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();
		// um erro numa tela não derruba o app: vai para o console (e a tela segue)
		UnhandledException += (_, e) =>
		{
			YtMusic.App.App.Diagnose("Erro na interface: " + e.Exception);
			e.Handled = true;
		};
		TaskScheduler.UnobservedTaskException += (_, e) =>
		{
			YtMusic.App.App.Diagnose("Erro em segundo plano: " + e.Exception);
			e.SetObserved();
		};
	}

	public static ServiceProvider Services { get; private set; } = null!;

	public static Window MainWindow { get; private set; } = null!;

	private static async void RunSmoke(string query)
	{
		int code = await SmokeTest.RunAsync(query);
		// fecha o motor (e o WAV do AUDIAL_RECORD) antes de sair
		Services.Dispose();
		Environment.Exit(code);
	}

	protected override void OnLaunched(LaunchActivatedEventArgs args)
	{
		Services = AudialServices.Build(new UiDispatcher(DispatcherQueue.GetForCurrentThread()));
		// volume e equalizador salvos voltam ao abrir
		var settings = Services.GetRequiredService<YtMusic.Core.Abstractions.AppSettings>();
		var player = Services.GetRequiredService<ISound>();
		_ = player.SetVolumeAsync(settings.Volume);
		player.ApplySoundSettings();
		if (SmokeTest.Query() is string query)
		{
			// teste do motor: sem janela, na thread da tela (o motor usa o relógio dela); sai com o código do teste
			RunSmoke(query);
			return;
		}
		MainWindow = new Window { Title = "Audial" };
		MainWindow.AppWindow.Resize(new Windows.Graphics.SizeInt32(1440, 900));
		MainWindow.Content = new MainPage();
		// com a bandeja ativa, fechar só esconde a janela (a música segue); "Sair" no menu da bandeja fecha de verdade
		MainWindow.AppWindow.Closing += (window, e) =>
		{
			if (_hideOnClose && !_quitting)
			{
				e.Cancel = true;
				MiniPlayer.Close();
				// o AppWindow.Hide() do Uno 7 não tira a janela da tela (nem no X11/XWayland, testado no CachyOS):
				// no Linux ela sai pelo X11; onde não der (Windows de teste), minimiza
				window.Hide();
				bool gone = X11Window.Hide(MainWindow.Title);
				if (!gone && window.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
				{
					presenter.Minimize();
				}
				_hiddenOnce = true;
				YtMusic.App.App.Diagnose("Janela escondida na bandeja" + (gone ? " (X11)" : " (minimizada)"));
			}
		};
		MainWindow.Activate();
		SetIcon(MainWindow);
		_ = Services.GetRequiredService<MprisBridge>().StartAsync();
		_ = StartTrayAsync();
		Shots.StartIfAsked();
	}

	/// <summary>
	/// O logo do Audial na janela e na barra de tarefas; sem isto fica o ícone do modelo do Uno. O AppWindow.SetIcon
	/// do Uno 7 não muda nada no X11 (testado no CachyOS/KDE), então lá o _NET_WM_ICON é posto direto
	/// (<see cref="X11Window.SetIcon"/>), assim que a janela aparece na lista do gerenciador.
	/// </summary>
	public static void SetIcon(Window window)
	{
		string logo = Path.Combine(AppContext.BaseDirectory, "Assets", "Logo.png");
		try
		{
			if (File.Exists(logo))
			{
				window.AppWindow.SetIcon(logo);
			}
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose("Ícone da janela: " + ex.Message);
		}
		if (OperatingSystem.IsLinux())
		{
			_ = SetX11IconAsync(window.Title, logo);
		}
	}

	private static async Task SetX11IconAsync(string title, string logo)
	{
		// a janela entra na lista do gerenciador um pouco depois do Activate
		for (int i = 0; i < 20; i++)
		{
			if (X11Window.SetIcon(title, logo))
			{
				YtMusic.App.App.Diagnose($"Ícone do Audial na janela \"{title}\"");
				return;
			}
			await Task.Delay(250);
		}
		YtMusic.App.App.Diagnose($"Ícone: janela \"{title}\" não achada no X11");
	}

	private static bool _hideOnClose;

	private static bool _quitting;

	/// <summary>Sem bandeja (GNOME sem a extensão AppIndicator) o fechar continua fechando: a janela não some sem volta.</summary>
	private static async Task StartTrayAsync()
	{
		bool tray = await Services.GetRequiredService<TrayIcon>().StartAsync();
		// AUDIAL_TEST_HIDE_ON_CLOSE=1: testar o esconder no Windows, que não tem bandeja do Linux
		bool test = Environment.GetEnvironmentVariable("AUDIAL_TEST_HIDE_ON_CLOSE") == "1";
		_hideOnClose = tray || test;
		if (test)
		{
			// ciclo do teste: espera alguém fechar a janela (WM_CLOSE de fora), mostra de novo depois de 3 s e sai 3 s depois
			while (!_hiddenOnce)
			{
				await Task.Delay(200);
			}
			await Task.Delay(3000);
			ShowMainWindow();
			await Task.Delay(3000);
			Quit();
		}
	}

	private static bool _hiddenOnce;

	/// <summary>Traz a janela de volta (clique na bandeja, "Mostrar o Audial", Raise do MPRIS).</summary>
	public static void ShowMainWindow()
	{
		if (MainWindow == null)
		{
			return;
		}
		X11Window.Show(MainWindow.Title);
		MainWindow.AppWindow.Show();
		if (MainWindow.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } presenter)
		{
			presenter.Restore();
		}
		MainWindow.Activate();
		YtMusic.App.App.Diagnose("Janela mostrada");
	}

	/// <summary>Fecha de verdade ("Sair" na bandeja, Quit do MPRIS).</summary>
	public static void Quit()
	{
		_quitting = true;
		MiniPlayer.Close();
		Current.Exit();
	}
}
