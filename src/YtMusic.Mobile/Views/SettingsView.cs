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
		page.Children.Add(Ui.Tap(Row(Ui.Note, "Som e efeitos", "Equalizador e som espacial, os mesmos do Audial do PC"), () => MainPage.Current.Push(new SoundView())));
		page.Children.Add(ColorsRow());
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

	/// <summary>Cores do papel de parede (Material You), com o interruptor do Material 3.</summary>
	private static UIElement ColorsRow()
	{
		bool available = Platform.Theme.WallpaperAvailable;
		Border card = Row(Ui.Settings, "Cores do papel de parede",
			available ? "O app usa as cores do seu papel de parede, como o resto do Android." : "Seu Android não tem cores do papel de parede; o app fica no rosa do Audial.");
		if (!available || card.Child is not Grid grid)
		{
			return card;
		}
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		var thumb = new Border { CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center };
		var track = new Border { Width = 52, Height = 32, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(2), Child = thumb, VerticalAlignment = VerticalAlignment.Center };
		void Show()
		{
			bool on = Platform.Theme.UseWallpaper;
			track.Background = Ui.Brush(on ? "AccentBrush" : "SelectedBrush");
			track.BorderBrush = Ui.Brush(on ? "AccentBrush" : "TextMutedBrush");
			thumb.Width = thumb.Height = on ? 24 : 16;
			thumb.CornerRadius = new CornerRadius(on ? 12 : 8);
			thumb.Background = Ui.Brush(on ? "WhiteBrush" : "TextMutedBrush");
			thumb.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
			thumb.Margin = new Thickness(on ? 0 : 6, 0, on ? 2 : 0, 0);
		}
		Show();
		Grid.SetColumn(track, 2);
		grid.Children.Add(track);
		Button tap = Ui.Tap(card, () =>
		{
			Platform.Theme.UseWallpaper = !Platform.Theme.UseWallpaper;
			Show();
		});
		return tap;
	}

	private static Border Row(string glyph, string title, string subtitle)
	{
		var grid = new Grid { ColumnSpacing = 16 };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		grid.Children.Add(new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(16), Background = Ui.Brush("PrimaryContainerBrush"), Child = Ui.Icon(glyph, 20, "OnPrimaryContainerBrush") });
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
