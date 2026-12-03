using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using AndroidX.Media3.Session;
using YtMusic.Core.Playback;
using YtMusic.Mobile.Platforms.Android;

namespace YtMusic.Mobile.Droid;

[Activity(
	MainLauncher = true,
	ConfigurationChanges = global::Uno.UI.ActivityHelper.AllConfigChanges,
	WindowSoftInputMode = SoftInput.AdjustResize | SoftInput.StateHidden,
	LaunchMode = LaunchMode.SingleTask,
	Exported = true
)]
public class MainActivity : Uno.UI.Runtime.Android.ApplicationActivity
{
	private const int NotificationsRequest = 1;

	// segura a conexão com o PlaybackService enquanto a tela existe (é ela que liga o serviço)
	private Java.Lang.Object? _controller;

	protected override void OnCreate(Bundle? savedInstanceState)
	{
		global::AndroidX.Core.SplashScreen.SplashScreen.InstallSplashScreen(this);
		base.OnCreate(savedInstanceState);
		// Android 13+: a notificação da música precisa dessa permissão
		if (OperatingSystem.IsAndroidVersionAtLeast(33)
			&& CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
		{
			RequestPermissions(new[] { global::Android.Manifest.Permission.PostNotifications }, NotificationsRequest);
		}
	}

	protected override void OnStart()
	{
		base.OnStart();
		ConnectPlayback();
	}

	protected override void OnStop()
	{
		if (_controller is Google.Common.Util.Concurrent.IListenableFuture future)
		{
			// mesmo que o MediaController.releaseFuture do Java: solta o controlador pronto ou cancela o que vinha
			if (future.IsDone && !future.IsCancelled)
			{
				(future.Get() as MediaController)?.Release();
			}
			else
			{
				future.Cancel(true);
			}
		}
		_controller = null;
		base.OnStop();
	}

	/// <summary>
	/// Liga a fila do Audial aos botões de próxima/anterior da notificação e conecta ao PlaybackService
	/// (o Media3 só põe o serviço em primeiro plano quando há um controlador conectado).
	/// </summary>
	private void ConnectPlayback()
	{
		if (App.Services == null || App.Services.GetService<PlaybackCoordinator>() is not PlaybackCoordinator playback
			|| ExoPlayerBackend.Current is not ExoPlayerBackend backend)
		{
			return;
		}
		backend.NextRequested = playback.NextAsync;
		backend.PreviousRequested = playback.PreviousAsync;
		var token = new SessionToken(this, new ComponentName(this, Java.Lang.Class.FromType(typeof(PlaybackService))));
		_controller = new MediaController.Builder(this, token).BuildAsync() as Java.Lang.Object;
	}
}
