using Microsoft.UI.Xaml.Controls.Primitives;
using YtMusic.Core.Abstractions;
using YtMusic.Linux.Platform;

namespace YtMusic.Linux;

/// <summary>
/// Gaveta "Som e efeitos" do Stitch (à direita). Com o motor próprio (padrão) tudo vale: equalizador, som espacial,
/// Automix e volume igual, os mesmos do Windows. No plano B (LibVLC direto) só o equalizador.
/// </summary>
public sealed partial class SoundPanel : UserControl
{
	private readonly ISound _player = App.Services.GetRequiredService<ISound>();
	private readonly AppSettings _settings = App.Services.GetRequiredService<AppSettings>();
	private readonly ISettingsStore _store = App.Services.GetRequiredService<ISettingsStore>();
	private readonly StackPanel _presets = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
	private readonly List<Slider> _bands = new();
	private readonly ToggleSwitch _eqOn = new() { OnContent = "", OffContent = "", MinWidth = 0 };
	private readonly StackPanel _outputs = new() { Spacing = 6 };
	private bool _applying;

	public SoundPanel()
	{
		Width = 400;
		var root = new StackPanel { Spacing = 20, Padding = new Thickness(24) };

		var head = new Grid();
		var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
		title.Children.Add(Ui.Icon("", 20, "AccentBrush"));
		title.Children.Add(Ui.Text("Som e efeitos", "Section"));
		head.Children.Add(title);
		var close = new Button { Style = (Style)Application.Current.Resources["PlainButton"], Background = Ui.Brush("RaisedBrush"), HorizontalAlignment = HorizontalAlignment.Right, Content = Ui.Icon("", 14) };
		close.Click += (_, _) => MainPage.Current.ToggleSound(false);
		head.Children.Add(close);
		root.Children.Add(head);

		root.Children.Add(Equalizer());
		root.Children.Add(Processing());
		root.Children.Add(Outputs());

		Content = new Border
		{
			Background = Ui.Brush("SurfaceBrush"),
			BorderBrush = Ui.Brush("StrokeBrush"),
			BorderThickness = new Thickness(1, 0, 0, 0),
			Child = new ScrollViewer { Content = root },
		};
		Loaded += (_, _) => RefreshOutputs();
	}

	private static Border Section(string caps, UIElement? badge, params UIElement[] children)
	{
		var panel = new StackPanel { Spacing = 14 };
		var head = new Grid();
		head.Children.Add(Ui.Text(caps, "Caps"));
		if (badge is FrameworkElement b)
		{
			b.HorizontalAlignment = HorizontalAlignment.Right;
			b.VerticalAlignment = VerticalAlignment.Center;
			head.Children.Add(b);
		}
		panel.Children.Add(head);
		foreach (UIElement child in children)
		{
			panel.Children.Add(child);
		}
		return new Border
		{
			Background = Ui.Brush("RaisedBrush"),
			BorderBrush = Ui.Brush("StrokeBrush"),
			BorderThickness = new Thickness(1),
			CornerRadius = new CornerRadius(20),
			Padding = new Thickness(20),
			Child = panel,
		};
	}

	private UIElement Equalizer()
	{
		foreach (SoundOptions.EqualizerPreset preset in SoundOptions.Presets)
		{
			var chip = new Button { Style = (Style)Application.Current.Resources["Chip"], Content = preset.Name, Tag = preset.Id, Margin = new Thickness(0, 0, 0, 8) };
			chip.Click += (_, _) => ApplyPreset(preset);
			_presets.Children.Add(chip);
		}
		var chips = new ScrollViewer { Content = _presets, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Disabled };

		var bands = new Grid { ColumnSpacing = 2, Height = 190 };
		IReadOnlyList<float> freqs = _player.EqualizerBands;
		for (int i = 0; i < 10; i++)
		{
			bands.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			var slider = new Slider
			{
				Orientation = Orientation.Vertical,
				Minimum = -12,
				Maximum = 12,
				StepFrequency = 0.5,
				Height = 150,
				HorizontalAlignment = HorizontalAlignment.Center,
				Value = i < _settings.EqualizerBands.Length ? _settings.EqualizerBands[i] : 0,
			};
			slider.ValueChanged += OnBand;
			_bands.Add(slider);
			var column = new StackPanel { Spacing = 6 };
			column.Children.Add(slider);
			float hz = i < freqs.Count ? freqs[i] : 0;
			TextBlock label = Ui.Text(hz >= 1000 ? $"{hz / 1000:0.#}k" : $"{hz:0}", "Small");
			label.FontSize = 11;
			label.HorizontalAlignment = HorizontalAlignment.Center;
			column.Children.Add(label);
			Grid.SetColumn(column, i);
			bands.Children.Add(column);
		}

		_eqOn.IsOn = _settings.EqualizerEnabled;
		_eqOn.Toggled += (_, _) =>
		{
			_settings.EqualizerEnabled = _eqOn.IsOn;
			Apply();
		};
		ShowPreset();
		return Section("EQUALIZADOR (10 BANDAS)", _eqOn, chips, bands);
	}

	private void ApplyPreset(SoundOptions.EqualizerPreset preset)
	{
		_applying = true;
		for (int i = 0; i < _bands.Count; i++)
		{
			_bands[i].Value = preset.Gains[i];
		}
		_applying = false;
		_settings.EqualizerPreset = preset.Id;
		_settings.EqualizerBands = preset.Gains.ToArray();
		_settings.EqualizerEnabled = true;
		_eqOn.IsOn = true;
		Apply();
	}

	private void OnBand(object sender, RangeBaseValueChangedEventArgs e)
	{
		if (_applying)
		{
			return;
		}
		_settings.EqualizerBands = _bands.Select(b => b.Value).ToArray();
		_settings.EqualizerPreset = "custom";
		_settings.EqualizerEnabled = true;
		_eqOn.IsOn = true;
		Apply();
	}

	private void Apply()
	{
		_player.ApplySoundSettings();
		_store.Save(_settings);
		ShowPreset();
	}

	private void ShowPreset()
	{
		foreach (Button chip in _presets.Children.OfType<Button>())
		{
			bool on = _settings.EqualizerEnabled && (string)chip.Tag == _settings.EqualizerPreset;
			chip.Background = Ui.Brush(on ? "AccentBrush" : "SelectedBrush");
			chip.Foreground = on ? new SolidColorBrush(Microsoft.UI.Colors.White) : Ui.Brush("TextPrimaryBrush");
		}
	}

	/// <summary>Modos do som espacial (os mesmos ids do Windows).</summary>
	private static readonly (string Id, string Name)[] SpatialModes =
	{
		("headphones", "Fone"),
		("wide", "Amplo"),
		("room", "Sala"),
	};

	private readonly StackPanel _spatialModes = new() { Orientation = Orientation.Horizontal, Spacing = 8 };

	private UIElement Processing()
	{
		var rows = new StackPanel { Spacing = 14 };
		bool own = _player.OwnEngine;
		ToggleSwitch spatial = Row(rows, "Som espacial", "Palco sonoro no fone", _settings.SpatialMode != "off", own, on =>
		{
			_settings.SpatialMode = on ? (_settings.SpatialMode == "off" ? "headphones" : _settings.SpatialMode) : "off";
			ShowSpatial();
		});
		foreach ((string id, string name) in SpatialModes)
		{
			var chip = new Button { Style = (Style)Application.Current.Resources["Chip"], Content = name, Tag = id, IsEnabled = own };
			chip.Click += (_, _) =>
			{
				_settings.SpatialMode = id;
				spatial.IsOn = true;
				ShowSpatial();
				Apply();
			};
			_spatialModes.Children.Add(chip);
		}
		rows.Children.Add(_spatialModes);
		ShowSpatial();
		Row(rows, "Automix", "Transição no tempo da batida entre as faixas", _settings.AutomixEnabled, own, on => _settings.AutomixEnabled = on);
		Row(rows, "Volume igual entre as músicas", "Todas por volta de −14 LUFS", _settings.NormalizeVolume, own, on => _settings.NormalizeVolume = on);
		if (!own)
		{
			TextBlock note = Ui.Text("Desligados no modo LibVLC direto (AUDIAL_PLAYER=vlc).", "Small");
			note.TextWrapping = TextWrapping.Wrap;
			note.Foreground = Ui.Brush("AccentLightBrush");
			rows.Children.Add(note);
		}
		return Section("PROCESSAMENTO DE ÁUDIO", null, rows);
	}

	private ToggleSwitch Row(StackPanel rows, string name, string detail, bool isOn, bool enabled, Action<bool> set)
	{
		var row = new Grid();
		var text = new StackPanel { Spacing = 2 };
		text.Children.Add(Ui.Text(name, "Title"));
		text.Children.Add(Ui.Text(detail, "Small"));
		row.Children.Add(text);
		var toggle = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, IsOn = isOn, IsEnabled = enabled, HorizontalAlignment = HorizontalAlignment.Right };
		toggle.Toggled += (_, _) =>
		{
			set(toggle.IsOn);
			Apply();
		};
		row.Children.Add(toggle);
		rows.Children.Add(row);
		return toggle;
	}

	private void ShowSpatial()
	{
		foreach (Button chip in _spatialModes.Children.OfType<Button>())
		{
			bool on = (string)chip.Tag == _settings.SpatialMode;
			chip.Background = Ui.Brush(on ? "AccentBrush" : "SelectedBrush");
			chip.Foreground = on ? new SolidColorBrush(Microsoft.UI.Colors.White) : Ui.Brush("TextPrimaryBrush");
		}
	}

	private UIElement Outputs()
	{
		TextBlock badge = Ui.Text(_player.OwnEngine ? "SDL2" : "LibVLC", "Small");
		badge.Foreground = Ui.Brush("VioletBrush");
		badge.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
		return Section("SAÍDA DE ÁUDIO", badge, _outputs);
	}

	private void RefreshOutputs()
	{
		_outputs.Children.Clear();
		IReadOnlyList<(string Id, string Name)> devices = _player.OutputDevices();
		if (devices.Count == 0)
		{
			_outputs.Children.Add(Ui.Text(Environment.GetEnvironmentVariable("AUDIAL_MUTE_OUTPUT") == "1"
				? "Saída muda (modo de teste)."
				: "A lista aparece quando uma música começa a tocar.", "Body"));
			return;
		}
		string? current = _player.OutputDevice;
		foreach ((string id, string name) in devices)
		{
			bool on = id == current || (current == null && devices[0].Id == id);
			var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(12, 10, 12, 10) };
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			row.Children.Add(Ui.Icon("", 18, on ? "AccentBrush" : "TextSecondaryBrush"));
			TextBlock label = Ui.Text(string.IsNullOrWhiteSpace(name) ? id : name, "Title");
			label.FontSize = 14;
			Grid.SetColumn(label, 1);
			row.Children.Add(label);
			if (on)
			{
				var dot = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 8, Height = 8, Fill = Ui.Brush("AccentBrush"), VerticalAlignment = VerticalAlignment.Center };
				Grid.SetColumn(dot, 2);
				row.Children.Add(dot);
				row.Background = Ui.Brush("SelectedBrush");
				row.CornerRadius = new CornerRadius(12);
			}
			string pick = id;
			_outputs.Children.Add(Ui.RowButton(row, () =>
			{
				_player.SetOutputDevice(pick);
				RefreshOutputs();
				return Task.CompletedTask;
			}, 12));
		}
	}
}
