using YtMusic.Mobile.Controls;

namespace YtMusic.Mobile.Views;

/// <summary>Configurações (simples por enquanto): versão, o log do app (para mandar print quando algo falha) e o aviso.</summary>
public sealed class SettingsView : UserControl
{
	private readonly TextBlock _log = new()
	{
		FontSize = 12,
		TextWrapping = TextWrapping.Wrap,
		IsTextSelectionEnabled = true,
		FontFamily = new FontFamily("monospace"),
	};

	public SettingsView()
	{
		var page = new StackPanel { Spacing = 20, Padding = new Thickness(16, 0, 16, 24) };

		string version = typeof(SettingsView).Assembly.GetName().Version?.ToString(3) ?? "?";
		page.Children.Add(Row(Ui.Headphones, "Sobre o Audial", $"Versão {version} (prévia para Android)"));
		page.Children.Add(Row(Ui.Library, "Seus dados", "Curtidas, playlists e histórico ficam só neste aparelho."));

		var logCard = new StackPanel { Spacing = 12 };
		var head = new Grid();
		head.Children.Add(Ui.Section("Log do app (mais novo em cima)"));
		Button refresh = Ui.Pill("Atualizar", () => _log.Text = YtMusic.App.App.Text());
		refresh.HorizontalAlignment = HorizontalAlignment.Right;
		head.Children.Add(refresh);
		logCard.Children.Add(head);
		_log.Foreground = Ui.Brush("TextSecondaryBrush");
		_log.Text = YtMusic.App.App.Text();
		logCard.Children.Add(_log);
		page.Children.Add(Ui.Card(logCard, padding: 16));

		TextBlock note = Ui.Text("Não é afiliado ao YouTube nem ao Google", "LabelSm", "TextMutedBrush");
		note.HorizontalAlignment = HorizontalAlignment.Center;
		page.Children.Add(note);

		var layout = new Grid();
		layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		var bar = new StackPanel { Orientation = Orientation.Horizontal, Padding = new Thickness(8, 4, 8, 4), Spacing = 4 };
		bar.Children.Add(Ui.IconButton(Ui.Back, () => MainPage.Current.Pop()));
		TextBlock title = Ui.Text("Configurações", "HeadlineMd");
		title.VerticalAlignment = VerticalAlignment.Center;
		bar.Children.Add(title);
		layout.Children.Add(bar);
		var scroll = new ScrollViewer { Content = page };
		Grid.SetRow(scroll, 1);
		layout.Children.Add(scroll);
		Content = layout;
	}

	private static Border Row(string glyph, string title, string subtitle)
	{
		var grid = new Grid { ColumnSpacing = 16 };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		grid.Children.Add(new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Background = Ui.Brush("RaisedBrush"), Child = Ui.Icon(glyph, 20, "AccentLightBrush") });
		var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
		text.Children.Add(Ui.Text(title, "Title"));
		TextBlock sub = Ui.Text(subtitle, "BodySm");
		sub.TextWrapping = TextWrapping.Wrap;
		text.Children.Add(sub);
		Grid.SetColumn(text, 1);
		grid.Children.Add(text);
		return Ui.Card(grid, padding: 16);
	}
}
