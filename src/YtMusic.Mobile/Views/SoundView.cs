using YtMusic.Core.Abstractions;
using YtMusic.Mobile.Controls;
using YtMusic.Mobile.Platform;

namespace YtMusic.Mobile.Views;

/// <summary>
/// Som e efeitos: o equalizador de 10 bandas e o som espacial do Windows (as mesmas predefinições, os mesmos modos e o
/// mesmo processamento, veja <see cref="SoundChain"/>). Cada mudança vale na hora, sem parar a música.
/// </summary>
public sealed class SoundView : UserControl
{
	private readonly Slider[] _bands = new Slider[10];

	private readonly StackPanel _presets = new() { Orientation = Orientation.Horizontal, Spacing = 8 };

	private readonly StackPanel _modes = new() { Spacing = 4 };

	private readonly Slider _intensity = new() { Minimum = 0, Maximum = 100, StepFrequency = 5 };

	private readonly TextBlock _intensityLabel = Ui.Text("", "LabelMd", "TextSecondaryBrush");

	private Border? _eqSwitch;

	private bool _loading;

	public SoundView()
	{
		var page = new StackPanel { Spacing = 20, Padding = new Thickness(16, 0, 16, 24) };
		page.Children.Add(EqualizerCard());
		page.Children.Add(SpatialCard());
		TextBlock note = Ui.Text("Se o seu celular tem Dolby Atmos ou outro efeito de som do sistema, ele continua valendo junto com o do Audial. Deixe o equalizador do sistema neutro para o grave não ficar reforçado duas vezes.", "BodySm", "TextMutedBrush");
		note.TextWrapping = TextWrapping.Wrap;
		page.Children.Add(note);

		var layout = new Grid();
		layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		var bar = new StackPanel { Orientation = Orientation.Horizontal, Padding = new Thickness(8, 4, 8, 4), Spacing = 4 };
		bar.Children.Add(Ui.IconButton(Ui.Back, () => MainPage.Current.Pop()));
		TextBlock title = Ui.Text("Som e efeitos", "HeadlineMd");
		title.VerticalAlignment = VerticalAlignment.Center;
		bar.Children.Add(title);
		layout.Children.Add(bar);
		var scroll = new ScrollViewer { Content = page };
		Grid.SetRow(scroll, 1);
		layout.Children.Add(scroll);
		Content = layout;
		Show();
	}

	private UIElement EqualizerCard()
	{
		var card = new StackPanel { Spacing = 16 };
		var head = new Grid();
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		var text = new StackPanel { Spacing = 2 };
		text.Children.Add(Ui.Text("Equalizador", "Title"));
		text.Children.Add(Ui.Text("10 bandas, como no Audial do PC", "BodySm"));
		head.Children.Add(text);
		_eqSwitch = new Border();
		Button toggle = Ui.Tap(_eqSwitch, () => Update(s => s with { EqualizerEnabled = !s.EqualizerEnabled }));
		toggle.HorizontalAlignment = HorizontalAlignment.Right;
		Grid.SetColumn(toggle, 1);
		head.Children.Add(toggle);
		card.Children.Add(head);

		card.Children.Add(new ScrollViewer
		{
			Content = _presets,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
			HorizontalScrollMode = ScrollMode.Enabled,
			VerticalScrollMode = ScrollMode.Disabled,
			VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
		});

		var sliders = new Grid { ColumnSpacing = 2 };
		for (int i = 0; i < 10; i++)
		{
			sliders.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			int band = i;
			var slider = new Slider
			{
				Orientation = Orientation.Vertical,
				Minimum = -12,
				Maximum = 12,
				StepFrequency = 0.5,
				Height = 170,
				HorizontalAlignment = HorizontalAlignment.Center,
			};
			slider.ValueChanged += (_, e) =>
			{
				if (_loading)
				{
					return;
				}
				Update(s =>
				{
					double[] bands = (double[])s.Bands.Clone();
					bands[band] = e.NewValue;
					// mexer numa barra liga o equalizador e vira "Personalizado"
					return s with { EqualizerEnabled = true, Preset = SoundOptions.CustomPreset, Bands = bands };
				}, redrawSliders: false);
			};
			Tint(slider);
			_bands[i] = slider;
			var column = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
			column.Children.Add(slider);
			TextBlock label = Ui.Text(SoundOptions.BandLabels[i], "LabelSm", "TextSecondaryBrush");
			label.HorizontalAlignment = HorizontalAlignment.Center;
			column.Children.Add(label);
			Grid.SetColumn(column, i);
			sliders.Children.Add(column);
		}
		card.Children.Add(sliders);
		TextBlock range = Ui.Text("De -12 a +12 dB. O Audial segura os picos sozinho, então dá para subir o grave sem distorcer.", "BodySm", "TextMutedBrush");
		range.TextWrapping = TextWrapping.Wrap;
		card.Children.Add(range);
		return Ui.Card(card, padding: 16);
	}

	private UIElement SpatialCard()
	{
		var card = new StackPanel { Spacing = 12 };
		var text = new StackPanel { Spacing = 2 };
		text.Children.Add(Ui.Text("Som espacial", "Title"));
		TextBlock sub = Ui.Text("O mesmo do PC. A Voz colada (fone) põe o cantor dentro da cabeça e o grave apertando o ouvido.", "BodySm");
		sub.TextWrapping = TextWrapping.Wrap;
		text.Children.Add(sub);
		card.Children.Add(text);
		card.Children.Add(_modes);
		var intensityHead = new Grid();
		intensityHead.Children.Add(Ui.Text("Intensidade", "LabelMd"));
		_intensityLabel.HorizontalAlignment = HorizontalAlignment.Right;
		intensityHead.Children.Add(_intensityLabel);
		card.Children.Add(intensityHead);
		_intensity.ValueChanged += (_, e) =>
		{
			_intensityLabel.Text = $"{e.NewValue:0}%";
			if (!_loading)
			{
				Update(s => s with { Intensity = e.NewValue }, redrawSliders: false);
			}
		};
		Tint(_intensity);
		card.Children.Add(_intensity);
		return Ui.Card(card, padding: 16);
	}

	private void Update(Func<SoundSettings, SoundSettings> change, bool redrawSliders = true)
	{
		SoundSettings before = Sound.Current;
		SoundSettings after = change(before);
		Sound.Set(after);
		// arrastando uma barra, só redesenha o resto quando algo visível mudou (senão a barra engasga)
		if (redrawSliders || before.Preset != after.Preset || before.EqualizerEnabled != after.EqualizerEnabled || before.Spatial != after.Spatial)
		{
			Show(redrawSliders);
		}
	}

	private void Show(bool redrawSliders = true)
	{
		SoundSettings s = Sound.Current;
		_loading = true;
		try
		{
			if (_eqSwitch != null)
			{
				_eqSwitch.Child = Switch(s.EqualizerEnabled);
			}
			_presets.Children.Clear();
			foreach (SoundOptions.EqualizerPreset preset in SoundOptions.Presets)
			{
				if (preset.Id == SoundOptions.CustomPreset && s.Preset != SoundOptions.CustomPreset)
				{
					continue; // "Personalizado" só aparece quando é o que está valendo
				}
				SoundOptions.EqualizerPreset p = preset;
				_presets.Children.Add(Ui.Pill(p.Name, () => Update(x => x with { EqualizerEnabled = true, Preset = p.Id, Bands = p.Id == SoundOptions.CustomPreset ? x.Bands : (double[])p.Gains.Clone() }),
					selected: s.EqualizerEnabled && p.Id == s.Preset));
			}
			if (redrawSliders)
			{
				for (int i = 0; i < 10; i++)
				{
					_bands[i].Value = s.Bands[i];
				}
			}
			foreach (Slider slider in _bands)
			{
				slider.Opacity = s.EqualizerEnabled ? 1 : 0.45;
			}
			_modes.Children.Clear();
			foreach (SoundOptions.Choice choice in SoundOptions.SpatialModes)
			{
				SoundOptions.Choice c = choice;
				_modes.Children.Add(ModeRow(c.Name, c.Id == s.Spatial, () => Update(x => x with { Spatial = c.Id })));
			}
			_intensity.Value = s.Intensity;
			_intensityLabel.Text = $"{s.Intensity:0}%";
			_intensity.IsEnabled = s.Spatial != "off";
		}
		finally
		{
			_loading = false;
		}
	}

	private static Button ModeRow(string name, bool selected, Action onTap)
	{
		var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(12, 10, 12, 10) };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		var ring = new Border
		{
			Width = 22,
			Height = 22,
			CornerRadius = new CornerRadius(11),
			BorderThickness = new Thickness(2),
			BorderBrush = Ui.Brush(selected ? "AccentBrush" : "TextMutedBrush"),
			VerticalAlignment = VerticalAlignment.Center,
			Child = selected ? new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = Ui.Brush("AccentBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null,
		};
		grid.Children.Add(ring);
		TextBlock label = Ui.Text(name, "Body");
		label.VerticalAlignment = VerticalAlignment.Center;
		Grid.SetColumn(label, 1);
		grid.Children.Add(label);
		var box = new Border { CornerRadius = new CornerRadius(16), Background = Ui.Brush(selected ? "SecondaryContainerBrush" : "TransparentBrush"), Child = grid };
		return Ui.Tap(box, onTap);
	}

	/// <summary>Barras na cor do app (o padrão do controle é o azul do Windows).</summary>
	private static void Tint(Slider slider)
	{
		Brush accent = Ui.Brush("AccentBrush");
		Brush track = Ui.Brush("SelectedBrush");
		slider.Foreground = accent;
		foreach (string key in new[] { "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed", "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed" })
		{
			slider.Resources[key] = accent;
		}
		foreach (string key in new[] { "SliderTrackFill", "SliderTrackFillPointerOver", "SliderTrackFillPressed" })
		{
			slider.Resources[key] = track;
		}
	}

	/// <summary>Interruptor do Material 3 (o mesmo desenho das Configurações).</summary>
	private static Border Switch(bool on)
	{
		var thumb = new Border
		{
			Width = on ? 24 : 16,
			Height = on ? 24 : 16,
			CornerRadius = new CornerRadius(on ? 12 : 8),
			Background = Ui.Brush(on ? "WhiteBrush" : "TextMutedBrush"),
			HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(on ? 0 : 6, 0, on ? 2 : 0, 0),
		};
		return new Border
		{
			Width = 52,
			Height = 32,
			CornerRadius = new CornerRadius(16),
			BorderThickness = new Thickness(2),
			Background = Ui.Brush(on ? "AccentBrush" : "SelectedBrush"),
			BorderBrush = Ui.Brush(on ? "AccentBrush" : "TextMutedBrush"),
			Child = thumb,
			VerticalAlignment = VerticalAlignment.Center,
		};
	}
}
