using Microsoft.UI.Xaml.Navigation;

namespace YtMusic.Linux.Views;

/// <summary>Telas que o Stitch já desenhou e ainda não foram montadas no Linux.</summary>
public sealed partial class SoonPage : Page
{
	private static readonly Dictionary<string, string> Names = new()
	{
		["home"] = "Início",
		["library"] = "Biblioteca",
		["liked"] = "Curtidas",
		["playlists"] = "Playlists",
		["albums"] = "Seus álbuns",
		["computer"] = "Músicas do PC",
		["together"] = "Ouvir junto",
		["devices"] = "Dispositivos",
		["settings"] = "Configurações",
	};

	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		base.OnNavigatedTo(e);
		string name = e.Parameter is string key && Names.TryGetValue(key, out string? n) ? n : "Esta tela";
		var panel = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		panel.Children.Add(Ui.Icon("", 40, "TextMutedBrush"));
		TextBlock title = Ui.Text(name, "Headline");
		title.HorizontalAlignment = HorizontalAlignment.Center;
		panel.Children.Add(title);
		TextBlock body = Ui.Text("Ainda não chegou na versão Linux. Por enquanto: Buscar, Tocando agora e Fila.", "Body");
		body.HorizontalAlignment = HorizontalAlignment.Center;
		panel.Children.Add(body);
		Content = panel;
	}
}
