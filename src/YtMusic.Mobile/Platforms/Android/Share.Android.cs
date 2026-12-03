using Android.Content;

namespace YtMusic.Mobile.Platforms.Android;

/// <summary>A folha "Compartilhar" do Android (WhatsApp, Telegram…).</summary>
public static class Share
{
	public static void Text(string subject, string text)
	{
		var send = new Intent(Intent.ActionSend);
		send.SetType("text/plain");
		send.PutExtra(Intent.ExtraSubject, subject);
		send.PutExtra(Intent.ExtraText, $"{subject}\n{text}");
		Intent chooser = Intent.CreateChooser(send, "Compartilhar música")!;
		chooser.AddFlags(ActivityFlags.NewTask);
		global::Android.App.Application.Context.StartActivity(chooser);
	}
}
