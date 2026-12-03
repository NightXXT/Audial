using Microsoft.UI.Xaml.Media.Imaging;
using YtMusic.Core.Models;

namespace YtMusic.Mobile.Controls;

/// <summary>Peças do Stitch (celular) montadas em código: textos, ícones, capas, botões, linhas de música e cartões.</summary>
public static class Ui
{
	// glifos do SymbolThemeFontFamily (os mesmos códigos do Segoe Fluent/MDL2)
	public const string Home = "";
	public const string Search = "";
	public const string Library = "";
	public const string Settings = "";
	public const string Play = "";
	public const string Pause = "";
	public const string Next = "";
	public const string Previous = "";
	public const string Shuffle = "";
	public const string Repeat = "";
	public const string RepeatOne = "";
	public const string Heart = "";
	public const string HeartFilled = "";
	public const string More = "";
	public const string ChevronDown = "";
	public const string Back = "";
	public const string Microphone = "";
	public const string Queue = "";
	public const string People = "";
	public const string Sort = "";
	public const string GridView = "";
	public const string ListView = "";
	public const string Close = "";
	public const string Headphones = "";
	public const string Forward = "";
	public const string Note = "";
	public const string Add = "";
	public const string Delete = "";

	public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

	public static TextBlock Text(string text, string style, string? brush = null)
	{
		var block = new TextBlock { Text = text, Style = (Style)Application.Current.Resources[style] };
		if (brush != null)
		{
			block.Foreground = Brush(brush);
		}
		return block;
	}

	/// <summary>Rótulo de seção: MAIÚSCULAS pequenas e espaçadas.</summary>
	public static TextBlock Section(string text) => Text(text.ToUpperInvariant(), "Section");

	public static FontIcon Icon(string glyph, double size = 20, string brush = "TextPrimaryBrush")
	{
		return new FontIcon
		{
			Glyph = glyph,
			FontSize = size,
			FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
			Foreground = Brush(brush),
		};
	}

	public static string Time(TimeSpan? t)
	{
		if (t is not TimeSpan v || v <= TimeSpan.Zero)
		{
			return "0:00";
		}
		return v.TotalHours >= 1 ? v.ToString(@"h\:mm\:ss") : v.ToString(@"m\:ss");
	}

	public static ImageSource? Art(string? url)
	{
		if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
		{
			return null;
		}
		return new BitmapImage(uri);
	}

	/// <summary>Capa arredondada com fundo e nota enquanto a imagem não chega.</summary>
	public static Border Cover(string? url, double size, double radius)
	{
		var grid = new Grid();
		grid.Children.Add(Icon(Note, size * 0.3, "TextMutedBrush"));
		if (Art(url) is ImageSource art)
		{
			grid.Children.Add(new Image { Source = art, Stretch = Stretch.UniformToFill });
		}
		return new Border
		{
			Width = size,
			Height = size,
			CornerRadius = new CornerRadius(radius),
			Background = Brush("RaisedBrush"),
			BorderBrush = Brush("StrokeBrush"),
			BorderThickness = new Thickness(1),
			Child = grid,
		};
	}

	/// <summary>Mosaico 2×2 de capas (Mix do dia).</summary>
	public static Border Mosaic(IReadOnlyList<string?> urls, double size)
	{
		var grid = new Grid { RowSpacing = 2, ColumnSpacing = 2 };
		grid.RowDefinitions.Add(new RowDefinition());
		grid.RowDefinitions.Add(new RowDefinition());
		grid.ColumnDefinitions.Add(new ColumnDefinition());
		grid.ColumnDefinitions.Add(new ColumnDefinition());
		for (int i = 0; i < 4; i++)
		{
			var cell = new Border { Background = Brush("SelectedBrush") };
			if (i < urls.Count && Art(urls[i]) is ImageSource art)
			{
				cell.Child = new Image { Source = art, Stretch = Stretch.UniformToFill };
			}
			Grid.SetRow(cell, i / 2);
			Grid.SetColumn(cell, i % 2);
			grid.Children.Add(cell);
		}
		return new Border
		{
			Width = size,
			Height = size,
			CornerRadius = new CornerRadius(12),
			BorderBrush = Brush("StrokeBrush"),
			BorderThickness = new Thickness(1),
			Child = grid,
		};
	}

	/// <summary>Qualquer coisa tocável (sem moldura; apaga um pouco ao tocar).</summary>
	public static Button Tap(UIElement content, Action onTap)
	{
		var button = new Button
		{
			Style = (Style)Application.Current.Resources["PlainButton"],
			Content = content,
			HorizontalAlignment = HorizontalAlignment.Stretch,
		};
		button.Click += (_, _) => onTap();
		return button;
	}

	/// <summary>Botão redondo de ícone com 48 px (alvo do polegar).</summary>
	public static Button IconButton(string glyph, Action onTap, double size = 20, string brush = "TextPrimaryBrush", double box = 48)
	{
		var button = new Button
		{
			Style = (Style)Application.Current.Resources["PlainButton"],
			Width = box,
			Height = box,
			CornerRadius = new CornerRadius(box / 2),
			HorizontalContentAlignment = HorizontalAlignment.Center,
			Content = Icon(glyph, size, brush),
		};
		button.Click += (_, _) => onTap();
		return button;
	}

	/// <summary>Botão redondo rosa (tocar).</summary>
	public static Button PlayButton(Action onTap, double box = 48, string glyph = Play)
	{
		var button = IconButton(glyph, onTap, box * 0.4, "WhiteBrush", box);
		button.Background = Brush("AccentDarkBrush");
		return button;
	}

	/// <summary>Pílula (chip ou botão de texto). Selecionada: rosa; senão: superfície elevada com borda.</summary>
	public static Button Pill(string text, Action onTap, bool selected = false, string? glyph = null)
	{
		var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
		if (glyph != null)
		{
			content.Children.Add(Icon(glyph, 16, "AccentLightBrush"));
		}
		content.Children.Add(Text(text, "LabelMd", selected ? "WhiteBrush" : "TextPrimaryBrush"));
		var button = new Button
		{
			Style = (Style)Application.Current.Resources["PlainButton"],
			MinHeight = 44,
			Padding = new Thickness(16, 0, 16, 0),
			CornerRadius = new CornerRadius(22),
			Background = Brush(selected ? "AccentDarkBrush" : "RaisedBrush"),
			BorderBrush = Brush("StrokeBrush"),
			BorderThickness = new Thickness(selected ? 0 : 1),
			Content = content,
			HorizontalAlignment = HorizontalAlignment.Left,
		};
		button.Click += (_, _) => onTap();
		return button;
	}

	/// <summary>Botão largo rosa (Começar a ouvir).</summary>
	public static Button WidePrimary(string text, Action onTap, string? glyph = null)
	{
		var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
		content.Children.Add(Text(text, "Title", "WhiteBrush"));
		if (glyph != null)
		{
			content.Children.Add(Icon(glyph, 18, "WhiteBrush"));
		}
		var button = new Button
		{
			Style = (Style)Application.Current.Resources["PlainButton"],
			Height = 56,
			CornerRadius = new CornerRadius(28),
			Background = Brush("AccentDarkBrush"),
			HorizontalAlignment = HorizontalAlignment.Stretch,
			HorizontalContentAlignment = HorizontalAlignment.Center,
			Content = content,
		};
		button.Click += (_, _) => onTap();
		return button;
	}

	/// <summary>Cartão: superfície, borda clara e cantos de 20 px.</summary>
	public static Border Card(UIElement child, string background = "SurfaceBrush", double padding = 12)
	{
		return new Border
		{
			Background = Brush(background),
			BorderBrush = Brush("StrokeBrush"),
			BorderThickness = new Thickness(1),
			CornerRadius = new CornerRadius(20),
			Padding = new Thickness(padding),
			Child = child,
		};
	}

	/// <summary>Brilho rosa/roxo atrás de uma capa (nunca chapado).</summary>
	public static Brush Glow(double strength = 1)
	{
		var glow = new RadialGradientBrush();
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb((byte)(0x57 * strength), 0xF4, 0x3F, 0x5E), Offset = 0 });
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb((byte)(0x38 * strength), 0x8B, 0x5C, 0xF6), Offset = 0.45 });
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0, 0x0D, 0x0E, 0x12), Offset = 0.72 });
		return glow;
	}

	/// <summary>Brilho rosa/roxo saindo do canto de cima à esquerda, sem mudar o tamanho de quem o contém.</summary>
	public static Canvas CornerGlow(double size = 180)
	{
		var canvas = new Canvas { IsHitTestVisible = false };
		var glow = new Border { Width = size, Height = size, Background = Glow(0.8) };
		Canvas.SetLeft(glow, -size / 3);
		Canvas.SetTop(glow, -size / 3);
		canvas.Children.Add(glow);
		return canvas;
	}

	/// <summary>"1 música", "12 músicas".</summary>
	public static string Songs(int count) => count == 1 ? "1 música" : $"{count} músicas";

	/// <summary>Linha de música: capa 48, título/artista • duração e o "⋮" (opcional).</summary>
	public static Button TrackRow(Track track, Action onTap, Action? onMore = null, bool current = false)
	{
		var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(8, 4, 0, 4), MinHeight = 56 };
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		row.Children.Add(Cover(track.ArtworkUrl, 48, 8));
		var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
		info.Children.Add(Text(track.Title, "Title", current ? "AccentLightBrush" : null));
		string sub = track.Duration is TimeSpan d && d > TimeSpan.Zero ? $"{track.Artist} • {Time(d)}" : track.Artist;
		info.Children.Add(Text(sub, "BodySm"));
		Grid.SetColumn(info, 1);
		row.Children.Add(info);
		if (onMore != null)
		{
			Button more = IconButton(More, onMore, 18, "TextSecondaryBrush");
			Grid.SetColumn(more, 2);
			row.Children.Add(more);
		}
		Button button = Tap(row, onTap);
		button.CornerRadius = new CornerRadius(16);
		if (current)
		{
			button.Background = Brush("SurfaceBrush");
		}
		return button;
	}

	/// <summary>Cartão quadrado de 144 px para as fileiras horizontais.</summary>
	public static Button SquareCard(string title, string subtitle, string? artwork, Action onTap)
	{
		var panel = new StackPanel { Spacing = 8, Width = 128 };
		panel.Children.Add(Cover(artwork, 128, 14));
		var text = new StackPanel { Padding = new Thickness(4, 0, 4, 4) };
		text.Children.Add(Text(title, "Title"));
		text.Children.Add(Text(subtitle, "BodySm"));
		panel.Children.Add(text);
		Button button = Tap(Card(panel, padding: 8), onTap);
		button.HorizontalAlignment = HorizontalAlignment.Left;
		return button;
	}

	/// <summary>Fileira com rolagem horizontal.</summary>
	public static ScrollViewer Row(IEnumerable<UIElement> items)
	{
		var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Padding = new Thickness(16, 0, 16, 4) };
		foreach (UIElement item in items)
		{
			panel.Children.Add(item);
		}
		return new ScrollViewer
		{
			Content = panel,
			HorizontalScrollMode = ScrollMode.Enabled,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
			VerticalScrollMode = ScrollMode.Disabled,
			VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
			Margin = new Thickness(-16, 0, -16, 0),
		};
	}

	/// <summary>Bloco cinza de "carregando".</summary>
	public static Border Bone(double width, double height, double radius = 8)
	{
		var bone = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(radius), Background = Brush("RaisedBrush"), HorizontalAlignment = HorizontalAlignment.Left };
		bone.Loaded += (_, _) => Pulse(bone);
		return bone;
	}

	public static StackPanel SkeletonRows(int rows)
	{
		var panel = new StackPanel { Spacing = 12 };
		for (int i = 0; i < rows; i++)
		{
			var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Padding = new Thickness(8, 4, 8, 4) };
			row.Children.Add(Bone(48, 48, 8));
			var text = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
			text.Children.Add(Bone(160 - (i % 3) * 24, 14));
			text.Children.Add(Bone(100, 12));
			row.Children.Add(text);
			panel.Children.Add(row);
		}
		return panel;
	}

	private static void Pulse(UIElement element)
	{
		var animation = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimationUsingKeyFrames
		{
			RepeatBehavior = Microsoft.UI.Xaml.Media.Animation.RepeatBehavior.Forever,
		};
		animation.KeyFrames.Add(new Microsoft.UI.Xaml.Media.Animation.LinearDoubleKeyFrame { Value = 1, KeyTime = TimeSpan.Zero });
		animation.KeyFrames.Add(new Microsoft.UI.Xaml.Media.Animation.LinearDoubleKeyFrame { Value = 0.45, KeyTime = TimeSpan.FromMilliseconds(800) });
		animation.KeyFrames.Add(new Microsoft.UI.Xaml.Media.Animation.LinearDoubleKeyFrame { Value = 1, KeyTime = TimeSpan.FromMilliseconds(1600) });
		var board = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
		Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(animation, element);
		Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(animation, "Opacity");
		board.Children.Add(animation);
		board.Begin();
	}

	/// <summary>Aviso no meio da tela (vazio, sem internet…), com botão opcional.</summary>
	public static StackPanel Notice(string glyph, string title, string body, string? action = null, Action? onAction = null)
	{
		var panel = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(24, 40, 24, 24) };
		var circle = new Border
		{
			Width = 72,
			Height = 72,
			CornerRadius = new CornerRadius(36),
			Background = Brush("RaisedBrush"),
			HorizontalAlignment = HorizontalAlignment.Center,
			Child = Icon(glyph, 28, "AccentLightBrush"),
		};
		panel.Children.Add(circle);
		TextBlock head = Text(title, "Title");
		head.HorizontalAlignment = HorizontalAlignment.Center;
		head.TextWrapping = TextWrapping.Wrap;
		head.TextAlignment = TextAlignment.Center;
		panel.Children.Add(head);
		TextBlock text = Text(body, "Body");
		text.TextAlignment = TextAlignment.Center;
		panel.Children.Add(text);
		if (action != null && onAction != null)
		{
			Button button = Pill(action, onAction);
			button.HorizontalAlignment = HorizontalAlignment.Center;
			panel.Children.Add(button);
		}
		return panel;
	}

	/// <summary>Cabeçalho de aba: título grande e, à direita, um botão opcional.</summary>
	public static Grid Header(string title, UIElement? trailing = null)
	{
		var grid = new Grid { Padding = new Thickness(16, 8, 8, 12) };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		TextBlock head = Text(title, "Headline");
		head.VerticalAlignment = VerticalAlignment.Center;
		grid.Children.Add(head);
		if (trailing != null)
		{
			Grid.SetColumn((FrameworkElement)trailing, 1);
			grid.Children.Add(trailing);
		}
		return grid;
	}
}
