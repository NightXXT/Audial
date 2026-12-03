using Uno.UI.Hosting;

namespace YtMusic.Mobile;

/// <summary>
/// Prévia no Windows (só para ver as telas): janela do tamanho de um celular, sem som (SilentPlayer).
///   dotnet run -p:AudialPreview=true                       → abre a janela
///   dotnet run -p:AudialPreview=true -- --shots &lt;pasta&gt;   → tira as fotos das telas e fecha
/// </summary>
internal static class Program
{
	[STAThread]
	public static void Main(string[] args)
	{
		// dados da prévia numa pasta própria, longe do Audial em uso
		if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DATA_DIR")))
		{
			Environment.SetEnvironmentVariable("AUDIAL_DATA_DIR",
				Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Audial-celular-previa"));
		}
		var host = UnoPlatformHostBuilder.Create()
			.App(() => new App())
			.UseWin32()
			.Build();
		host.Run();
	}
}
