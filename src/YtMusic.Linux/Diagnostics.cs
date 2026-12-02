namespace YtMusic.App
{
	/// <summary>
	/// O código compartilhado do app Windows (StreamResolver…) chama App.Diagnose; aqui ele só escreve no console.
	/// </summary>
	internal static class App
	{
		public static void Diagnose(string message)
		{
			Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");
		}
	}
}
