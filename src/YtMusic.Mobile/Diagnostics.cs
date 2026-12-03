namespace YtMusic.App
{
	/// <summary>
	/// O código compartilhado do app Windows (StreamResolver…) chama App.Diagnose; no celular vai para o logcat e para
	/// as últimas linhas guardadas aqui, que a tela "Log" mostra (para testar sem cabo nem adb).
	/// </summary>
	internal static class App
	{
		private const int Keep = 300;

		private static readonly LinkedList<string> Lines = new();

		public static event Action? Changed;

		public static void Diagnose(string message)
		{
			string line = $"{DateTime.Now:HH:mm:ss} {message}";
			lock (Lines)
			{
				Lines.AddLast(line);
				while (Lines.Count > Keep)
				{
					Lines.RemoveFirst();
				}
			}
#if __ANDROID__
			global::Android.Util.Log.Info("Audial", message);
#else
			Console.WriteLine(line);
#endif
			Changed?.Invoke();
		}

		public static string Text()
		{
			lock (Lines)
			{
				return string.Join("\n", Lines.Reverse());
			}
		}
	}
}
