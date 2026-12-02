using Uno.UI.Hosting;

namespace YtMusic.Linux;

internal static class Program
{
	[STAThread]
	public static void Main(string[] args)
	{
		// No Windows (só para testar) os ajustes e as músicas do PC ficam numa pasta própria, longe do Audial em uso.
		if (OperatingSystem.IsWindows() && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DATA_DIR")))
		{
			Environment.SetEnvironmentVariable("AUDIAL_DATA_DIR",
				Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Audial-Linux-teste"));
		}
		// audial --smoke "busca": teste do motor sem janela; roda dentro do app (ver App.OnLaunched e SmokeTest).
		var host = UnoPlatformHostBuilder.Create()
			.App(() => new App())
			.UseX11()
			.UseLinuxFrameBuffer()
			.UseMacOS()
			.UseWin32()
			.Build();
		host.Run();
	}
}
