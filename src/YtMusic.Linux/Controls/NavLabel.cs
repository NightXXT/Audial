namespace YtMusic.Linux;

/// <summary>Ícone + texto de um item da barra lateral; o ícone fica rosa no item ativo.</summary>
public sealed partial class NavLabel : StackPanel
{
	private readonly FontIcon _icon = new FontIcon { FontSize = 18 };
	private readonly TextBlock _text = new TextBlock { FontSize = 15, VerticalAlignment = VerticalAlignment.Center };

	public NavLabel()
	{
		Orientation = Orientation.Horizontal;
		Spacing = 14;
		_icon.FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"];
		Children.Add(_icon);
		Children.Add(_text);
		IsActive = false;
	}

	public string Glyph
	{
		get => _icon.Glyph;
		set => _icon.Glyph = value;
	}

	public string Text
	{
		get => _text.Text;
		set => _text.Text = value;
	}

	public bool IsActive
	{
		set
		{
			_icon.Foreground = (Brush)Application.Current.Resources[value ? "AccentBrush" : "TextSecondaryBrush"];
			_text.Foreground = (Brush)Application.Current.Resources["TextPrimaryBrush"];
			_text.FontWeight = value ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
		}
	}
}
