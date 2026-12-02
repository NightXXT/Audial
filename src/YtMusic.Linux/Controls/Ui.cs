using Microsoft.UI.Xaml.Media.Imaging;
using YtMusic.Core.Models;

namespace YtMusic.Linux;

/// <summary>Pedacinhos repetidos das telas: capa, tempo, pincéis do tema, ícones.</summary>
internal static class Ui
{
	public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

	public static ImageSource? Art(string? url)
	{
		return string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? null : new BitmapImage(uri);
	}

	public static string Time(TimeSpan? t)
	{
		if (t is not TimeSpan v || v <= TimeSpan.Zero)
		{
			return "–:––";
		}
		return v.TotalHours >= 1 ? v.ToString(@"h\:mm\:ss") : v.ToString(@"m\:ss");
	}

	public static FontIcon Icon(string glyph, double size = 18, string brush = "TextSecondaryBrush")
	{
		return new FontIcon
		{
			Glyph = glyph,
			FontSize = size,
			FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
			Foreground = Brush(brush),
		};
	}

	public static TextBlock Text(string text, string style)
	{
		return new TextBlock { Text = text, Style = (Style)Application.Current.Resources[style] };
	}

	/// <summary>Capa arredondada com fundo e ícone de nota enquanto a imagem não chega.</summary>
	public static Border Cover(string? url, double size, double radius)
	{
		var grid = new Grid();
		grid.Children.Add(Icon("", size * 0.32, "TextMutedBrush"));
		ImageSource? art = Art(url);
		if (art != null)
		{
			grid.Children.Add(new Image { Source = art, Stretch = Stretch.UniformToFill });
		}
		return new Border
		{
			Width = size,
			Height = size,
			CornerRadius = new CornerRadius(radius),
			Background = Brush("SelectedBrush"),
			Child = grid,
		};
	}

	/// <summary>
	/// Bloco cinza do "carregando" do Stitch. Parado: a animação sem fim de Opacity (Storyboard Forever) travou o
	/// desenho da janela no Uno Skia nos testes.
	/// </summary>
	public static Border Bone(double width, double height, double radius = 10)
	{
		return new Border { Width = width, Height = height, CornerRadius = new CornerRadius(radius), Background = Brush("SelectedBrush"), HorizontalAlignment = HorizontalAlignment.Left };
	}

	/// <summary>Esqueleto de carregando: uma fileira de cartões e algumas linhas de música.</summary>
	public static FrameworkElement Skeleton(int cards = 4, int rows = 4)
	{
		var panel = new StackPanel { Spacing = 20 };
		panel.Children.Add(Bone(220, 22));
		var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24 };
		for (int i = 0; i < cards; i++)
		{
			var card = new StackPanel { Spacing = 12, Padding = new Thickness(20) };
			card.Children.Add(Bone(170, 170, 16));
			card.Children.Add(Bone(130, 14));
			card.Children.Add(Bone(90, 12));
			row.Children.Add(new Border { Background = Brush("RaisedBrush"), CornerRadius = new CornerRadius(24), Child = card });
		}
		panel.Children.Add(row);
		for (int i = 0; i < rows; i++)
		{
			var line = new Grid { Background = Brush("RaisedBrush"), CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 12, 16, 12), ColumnSpacing = 16 };
			line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			line.Children.Add(Bone(44, 44, 8));
			var text = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
			text.Children.Add(Bone(260 - i * 20, 12));
			text.Children.Add(Bone(160 - i * 10, 10));
			Grid.SetColumn(text, 1);
			line.Children.Add(text);
			panel.Children.Add(line);
		}
		return panel;
	}

	/// <summary>Cartão de álbum/playlist/artista (Stitch: fundo elevado, cantos 24, capa 1:1 cantos 16).</summary>
	public static Button Card(string title, string detail, string? art, bool round, Action? open, double size = 190)
	{
		var card = new StackPanel { Spacing = 10, Width = size };
		card.Children.Add(Cover(art, size, round ? size / 2 : 16));
		TextBlock name = Text(title, "Title");
		name.Margin = new Thickness(0, 4, 0, 0);
		card.Children.Add(name);
		card.Children.Add(Text(detail, "Body"));
		var button = new Button
		{
			Style = (Style)Application.Current.Resources["PlainButton"],
			Background = Brush("RaisedBrush"),
			BorderBrush = Brush("StrokeBrush"),
			BorderThickness = new Thickness(1),
			CornerRadius = new CornerRadius(24),
			Padding = new Thickness(20),
			Margin = new Thickness(0, 0, 24, 24),
			VerticalAlignment = VerticalAlignment.Top,
			Content = card,
		};
		if (open != null)
		{
			button.Click += (_, _) => open();
		}
		return button;
	}

	/// <summary>Grade de cartões que quebra a linha sozinha.</summary>
	public static FrameworkElement CardGrid(string header, string? count, IEnumerable<Button> cards)
	{
		var panel = new StackPanel { Spacing = 16 };
		var head = new Grid();
		head.Children.Add(Text(header, "Section"));
		if (count != null)
		{
			TextBlock c = Text(count, "Caps");
			c.HorizontalAlignment = HorizontalAlignment.Right;
			c.VerticalAlignment = VerticalAlignment.Center;
			head.Children.Add(c);
		}
		panel.Children.Add(head);
		var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 256, ItemHeight = 334 };
		foreach (Button card in cards)
		{
			grid.Children.Add(card);
		}
		panel.Children.Add(grid);
		return panel;
	}

	/// <summary>Botão que envolve uma linha de música (clique = tocar).</summary>
	public static Button RowButton(UIElement content, Func<Task> click, double radius = 8)
	{
		var row = new Button
		{
			Style = (Style)Application.Current.Resources["PlainButton"],
			Padding = new Thickness(0),
			CornerRadius = new CornerRadius(radius),
			HorizontalAlignment = HorizontalAlignment.Stretch,
			HorizontalContentAlignment = HorizontalAlignment.Stretch,
			Content = content,
		};
		row.Click += async (_, _) => await click();
		return row;
	}

	public static string Total(IEnumerable<Track> tracks)
	{
		TimeSpan sum = tracks.Aggregate(TimeSpan.Zero, (s, t) => s + (t.Duration ?? TimeSpan.Zero));
		return sum.TotalHours >= 1 ? $"{(int)sum.TotalHours} h {sum.Minutes} min" : $"{Math.Max(1, (int)Math.Round(sum.TotalMinutes))} min";
	}

	/// <summary>Linha de música do Stitch: número, capa, título/artista, duração e "…".</summary>
	public static Grid TrackRow(Track track, int? number, bool playing, double coverSize = 44)
	{
		var row = new Grid { ColumnSpacing = 14, Padding = new Thickness(12, 6, 12, 6), MinHeight = 56 };
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		int column = 0;
		if (number != null)
		{
			var n = new TextBlock
			{
				Text = number.ToString(),
				Width = 22,
				TextAlignment = TextAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				Foreground = Brush(playing ? "AccentBrush" : "TextMutedBrush"),
			};
			row.Children.Add(n);
		}
		column = 1;
		Border cover = Cover(track.ArtworkUrl, coverSize, 8);
		Grid.SetColumn(cover, column);
		row.Children.Add(cover);
		var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
		TextBlock title = Text(track.Title, "Title");
		if (playing)
		{
			title.Foreground = Brush("AccentBrush");
		}
		names.Children.Add(title);
		names.Children.Add(Text(track.Artist, "Body"));
		Grid.SetColumn(names, 2);
		row.Children.Add(names);
		TextBlock time = Text(Time(track.Duration), "Small");
		time.VerticalAlignment = VerticalAlignment.Center;
		Grid.SetColumn(time, 3);
		row.Children.Add(time);
		FontIcon more = Icon("", 16, "TextSecondaryBrush");
		Grid.SetColumn(more, 4);
		row.Children.Add(more);
		if (playing)
		{
			row.Background = Brush("SelectedBrush");
			row.CornerRadius = new CornerRadius(8);
		}
		return row;
	}
}
