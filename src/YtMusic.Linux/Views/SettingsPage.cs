using YtMusic.Core.Abstractions;
using YtMusic.Services;

namespace YtMusic.Linux.Views;

/// <summary>Configurações do Stitch: cartões com ícone (Conta, Som, Aparência, Atalhos, Integrações, Armazenamento, Sobre).</summary>
public sealed partial class SettingsPage : Page
{
	public SettingsPage()
	{
		var page = new StackPanel { Padding = new Thickness(32, 28, 32, 32), Spacing = 24 };
		page.Children.Add(Ui.Text("Configurações", "Headline"));

		var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 360, ItemHeight = 214 };
		grid.Children.Add(Card("", "Conta", "Sem conta: busca e toca o catálogo público, sem anúncio e sem rastreamento. Entrar com a conta chega depois no Linux.", null));
		grid.Children.Add(Card("", "Som", "Equalizador de 10 bandas e saída de som (PipeWire/PulseAudio).", ("Abrir Som e efeitos", () => MainPage.Current.ToggleSound(true))));
		grid.Children.Add(Card("", "Aparência", "Tema escuro do Audial, com fundo sólido (sem efeitos de vidro, leve nos compositores do Linux).", null));
		grid.Children.Add(Card("", "Atalhos", "Ctrl+K: buscar  •  Enter: tocar o que achou\nOs botões de mídia do teclado (MPRIS) chegam depois.", null));
		grid.Children.Add(Card("", "Integrações", "Discord e luzes RGB (OpenRGB) ainda vão chegar no Linux.", null));
		grid.Children.Add(Card("", "Armazenamento", "Ajustes e índice das músicas do PC:\n" + AppPaths.DataDirectory, null));
		grid.Children.Add(Card("", "Sobre", "Audial 9.2.0 para Linux (prévia)\nProjeto independente, sem afiliação com o YouTube ou o Google.", null));
		page.Children.Add(grid);
		Content = new ScrollViewer { Content = page };
	}

	private static UIElement Card(string glyph, string title, string text, (string Label, Action Click)? action)
	{
		var panel = new StackPanel { Spacing = 10 };
		var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
		head.Children.Add(new Border
		{
			Width = 40,
			Height = 40,
			CornerRadius = new CornerRadius(12),
			Background = Ui.Brush("SelectedBrush"),
			Child = Ui.Icon(glyph, 18, "AccentLightBrush"),
		});
		TextBlock name = Ui.Text(title, "Section");
		name.VerticalAlignment = VerticalAlignment.Center;
		head.Children.Add(name);
		panel.Children.Add(head);
		TextBlock body = Ui.Text(text, "Body");
		body.TextWrapping = TextWrapping.Wrap;
		body.TextTrimming = TextTrimming.None;
		panel.Children.Add(body);
		if (action is (string label, Action click))
		{
			var button = new Button { Style = (Style)Application.Current.Resources["SecondaryPill"], Content = label, Padding = new Thickness(16, 6, 16, 6) };
			button.Click += (_, _) => click();
			panel.Children.Add(button);
		}
		return new Border
		{
			Background = Ui.Brush("RaisedBrush"),
			BorderBrush = Ui.Brush("StrokeBrush"),
			BorderThickness = new Thickness(1),
			CornerRadius = new CornerRadius(24),
			Padding = new Thickness(24),
			Margin = new Thickness(0, 0, 20, 20),
			Child = panel,
		};
	}
}
