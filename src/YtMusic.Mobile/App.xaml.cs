using Microsoft.UI.Dispatching;
using YtMusic.Mobile.Platform;

namespace YtMusic.Mobile;

public partial class App : Application
{
	public App()
	{
		// texto em Roboto, como no Android
		Uno.UI.FeatureConfiguration.Font.DefaultTextFontFamily = "ms-appx:///Uno.Fonts.Roboto/Fonts/Roboto.ttf";
		InitializeComponent();
		// um erro numa tela não derruba o app: vai para o logcat (e a tela segue)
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

	protected override void OnLaunched(LaunchActivatedEventArgs args)
	{
		// a Activity pode ser recriada com o app vivo (a música segue no serviço): as peças são feitas uma vez só
		Services ??= AudialServices.Build(new UiDispatcher(DispatcherQueue.GetForCurrentThread()));
		MainWindow = new Window { Title = "Audial" };
		Theme.Apply();
#if !__ANDROID__
		// prévia no Windows: janela do tamanho de um celular; --shots começa do zero e tira as fotos
		MainWindow.AppWindow.Resize(new Windows.Graphics.SizeInt32(412, 915));
		string? shots = Shots.Folder();
		if (shots != null)
		{
			string data = YtMusic.Services.AppPaths.DataDirectory;
			if (Directory.Exists(data))
			{
				Directory.Delete(data, true);
			}
		}
#endif
		MainWindow.Content = new MainPage();
		MainWindow.Activate();
#if !__ANDROID__
		if (shots != null)
		{
			Shots.Start(shots);
		}
#endif
	}
}
