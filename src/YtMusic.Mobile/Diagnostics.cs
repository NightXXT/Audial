namespace YtMusic.App
{
	/// <summary>
	/// O código compartilhado do app Windows (StreamResolver…) chama App.Diagnose; no celular vai para o logcat.
	/// </summary>
	internal static class App
	{
		public static void Diagnose(string message)
		{
#if __ANDROID__
			global::Android.Util.Log.Info("Audial", message);
#else
			Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");
#endif
		}
	}
}
