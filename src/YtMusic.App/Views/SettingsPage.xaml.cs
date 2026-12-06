using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using YtMusic.Services.Beta;
using Windows.ApplicationModel.DataTransfer;
using YtMusic.App.Platform;
using YtMusic.App.Platform.Lighting;
using YtMusic.App.Theme;
using YtMusic.Core.Abstractions;
using YtMusic.Presentation.ViewModels;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;
public sealed partial class SettingsPage : Page
{
	private readonly Slider[] _bands = new Slider[10];

	private readonly TextBlock[] _bandValues = new TextBlock[10];

	private bool _updatingBands;

	// a drag with the neighbours following: the bars as they were when this bar was first touched
	private int _dragIndex = -1;
	private double[] _dragBase = new double[10];
	private bool _settingBands;

	public SettingsViewModel ViewModel { get; }

	public ShellViewModel Shell { get; }

	public SettingsPage()
	{
		ViewModel = App.GetService<SettingsViewModel>();
		Shell = App.GetService<ShellViewModel>();
		InitializeComponent();
		VersionText.Text = L.F("Versão {0}. O Audial procura novidades ao abrir.", App.GetService<UpdateService>().CurrentVersion);
		OverlayUrl.Text = App.GetService<LiveOverlayService>().Url;
		RequestsOverlayUrl.Text = App.GetService<LiveOverlayService>().RequestsUrl;
		VisualizerUrl.Text = App.GetService<LiveOverlayService>().VisualizerUrl;
		LivesExtras.Visibility = LivesBuild.On ? Visibility.Visible : Visibility.Collapsed;
		// the overlay link carries the theme, so it follows the combo box
		System.ComponentModel.PropertyChangedEventHandler themeChanged = (_, e) =>
		{
			if (e.PropertyName == "LiveOverlayThemeIndex")
			{
				OverlayUrl.Text = App.GetService<LiveOverlayService>().Url;
			}
		};
		ViewModel.PropertyChanged += themeChanged;
		Unloaded += delegate
		{
			ViewModel.PropertyChanged -= themeChanged;
		};
		// "Agora na live": the TikFinity / Streamer.bot connection and the last chat requests with what happened to each
		Microsoft.UI.Xaml.DispatcherTimer liveTimer = new Microsoft.UI.Xaml.DispatcherTimer { Interval = System.TimeSpan.FromSeconds(2.0) };
		liveTimer.Tick += delegate
		{
			UpdateLiveStatus();
		};
		Loaded += delegate
		{
			UpdateLiveStatus();
			liveTimer.Start();
		};
		Unloaded += delegate
		{
			liveTimer.Stop();
		};
		BuildEqualizer();
		LightingService lights = App.GetService<LightingService>();
		EventHandler onDevices = delegate
		{
			DispatcherQueue.TryEnqueue(UpdateLightsStatus);
		};
		PropertyChangedEventHandler onSettings = delegate(object? _, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(SettingsViewModel.EqualizerBands))
			{
				if (!_settingBands)
				{
					_dragIndex = -1; // a preset or "Zerar": the next drag starts from the new bars
				}
				RefreshBands();
			}
			if (e.PropertyName == nameof(SettingsViewModel.EqualizerEnabled))
			{
				DrawEqualizerCurve();
			}
			if (e.PropertyName == nameof(SettingsViewModel.LightsEnabled))
			{
				UpdateLightsStatus();
			}
		};
		EventHandler onBeta = delegate
		{
			DispatcherQueue.TryEnqueue(UpdateBeta);
		};
		lights.DevicesChanged += onDevices;
		ViewModel.PropertyChanged += onSettings;
		App.Beta.Changed += onBeta;
		base.Unloaded += delegate
		{
			lights.DevicesChanged -= onDevices;
			ViewModel.PropertyChanged -= onSettings;
			App.Beta.Changed -= onBeta;
		};
		UpdateLightsStatus();
		UpdateBeta();
		// BuildProfile(); perfil fora desde o lançamento
		BuildAppearance();
		InitGames();
		InitComputerFolders();
	}

	// ---------- Aparência: cor de destaque e fundo ----------

	private void BuildAppearance()
	{
		ThemeService theme = App.GetService<ThemeService>();
		AccentSwatches.Children.Clear();
		foreach (AccentTheme t in ThemeService.Themes)
		{
			AccentSwatches.Children.Add(Swatch(t.Name, Gradient(t.Primary, t.Secondary), theme.AccentId == t.Id, null, () => ChooseAccent(t.Id)));
		}
		// the cover: a picture icon over the current cover colours
		(Color a, Color b) = theme.AccentId == ThemeService.CoverId ? theme.Current : (ThemeService.Hex("F59E0B"), ThemeService.Hex("0EA5E9"));
		AccentSwatches.Children.Add(Swatch(L.T("Da capa (muda a cada música)"), Gradient(a, b), theme.AccentId == ThemeService.CoverId, "\uE8B9", () => ChooseAccent(ThemeService.CoverId)));
		// any colour
		bool custom = theme.AccentId.StartsWith('#');
		Button pick = Swatch(L.T("Escolher outra cor"), custom ? Gradient(theme.Current.Primary, theme.Current.Secondary) : new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255)), custom, "\uE710", null);
		ColorPicker picker = new ColorPicker
		{
			Color = theme.Current.Primary,
			IsAlphaEnabled = false,
			IsMoreButtonVisible = false,
			IsColorSliderVisible = true,
			IsColorChannelTextInputVisible = false,
			IsHexInputVisible = true
		};
		Button use = new Button { Content = L.T("Usar esta cor"), Style = (Style)Application.Current.Resources["Button.Accent"], HorizontalAlignment = HorizontalAlignment.Right };
		Flyout flyout = new Flyout { Content = new StackPanel { Spacing = 10, Children = { picker, use } } };
		use.Click += delegate
		{
			flyout.Hide();
			ChooseAccent(ThemeService.ToHex(picker.Color));
		};
		pick.Flyout = flyout;
		AccentSwatches.Children.Add(pick);
		AccentHint.Text = theme.AccentId == ThemeService.CoverId
			? L.T("A cor acompanha a capa da música que está tocando.")
			: custom ? L.T("Cor escolhida: ") + theme.AccentId.ToUpperInvariant() + "." : L.T("Tema ") + NameOf(theme.AccentId) + L.T(". Vale para botões, barras, destaques e a luz do player.");

		BackgroundChoices.Children.Clear();
		foreach ((string id, string label) in new (string, string)[3] { (ThemeService.Obsidian, L.T("Obsidiana")), (ThemeService.Tinted, L.T("Tingido")), (ThemeService.Black, L.T("Preto")) })
		{
			bool selected = theme.BackgroundId == id;
			Button button = new Button
			{
				Content = label,
				Style = (Style)Application.Current.Resources[selected ? "Button.Accent" : "Button.Glass"]
			};
			AutomationProperties.SetName(button, L.T("Fundo ") + label + (selected ? L.T(", selecionado") : ""));
			button.Click += delegate
			{
				theme.SetBackground(id);
				ViewModel.Save();
				BuildAppearance();
			};
			BackgroundChoices.Children.Add(button);
		}
	}

	private void ChooseAccent(string id)
	{
		App.GetService<ThemeService>().SetAccent(id);
		ViewModel.Save();
		BuildAppearance();
	}

	private static string NameOf(string id)
	{
		foreach (AccentTheme t in ThemeService.Themes)
		{
			if (t.Id == id)
			{
				return t.Name;
			}
		}
		return id;
	}

	private static LinearGradientBrush Gradient(Color a, Color b)
	{
		return new LinearGradientBrush
		{
			StartPoint = new Windows.Foundation.Point(0, 0),
			EndPoint = new Windows.Foundation.Point(1, 1),
			GradientStops = { new GradientStop { Color = a, Offset = 0 }, new GradientStop { Color = b, Offset = 1 } }
		};
	}

	/// <summary>A round colour button; the chosen one gets a white ring.</summary>
	private static Button Swatch(string name, Brush fill, bool selected, string? glyph, Action? onClick)
	{
		Button button = new Button
		{
			Width = 36,
			Height = 36,
			MinWidth = 36,
			MinHeight = 36,
			Padding = new Thickness(0),
			CornerRadius = new CornerRadius(18),
			Background = fill,
			BorderBrush = new SolidColorBrush(selected ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(0x24, 255, 255, 255)),
			BorderThickness = new Thickness(selected ? 2.5 : 1),
			HorizontalContentAlignment = HorizontalAlignment.Center,
			VerticalContentAlignment = VerticalAlignment.Center
		};
		button.Resources["ButtonBackgroundPointerOver"] = fill;
		button.Resources["ButtonBackgroundPressed"] = fill;
		button.Resources["ButtonBorderBrushPointerOver"] = new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255));
		if (glyph != null)
		{
			button.Content = new FontIcon { Glyph = glyph, FontSize = 14, Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)) };
		}
		ToolTipService.SetToolTip(button, name);
		AutomationProperties.SetName(button, name + (selected ? L.T(", selecionado") : ""));
		if (onClick != null)
		{
			button.Click += delegate
			{
				onClick();
			};
		}
		return button;
	}

	// ---------- Beta fechado ----------

	private void UpdateBeta()
	{
		BetaAccessService beta = App.Beta;
		BetaState state = beta.Current;
		BetaLicenseInfo? license = state.License;
		BetaBadge.Visibility = license != null ? Visibility.Visible : Visibility.Collapsed;
		if (license != null)
		{
			bool supporter = license.IsSupporter;
			BetaBadgeText.Text = supporter ? "APOIADOR" : "BETA";
			BetaBadge.Background = new SolidColorBrush(supporter ? Color.FromArgb(0x33, 0x8B, 0x5C, 0xF6) : Color.FromArgb(0x2A, 0xFB, 0x71, 0x85));
			BetaBadgeText.Foreground = new SolidColorBrush(supporter ? Color.FromArgb(0xFF, 0xC4, 0xB5, 0xFD) : Color.FromArgb(0xFF, 0xFD, 0xA4, 0xAF));
		}
		BetaSummary.Text = state.Access == BetaAccess.Revoked && beta.LastMessage != null ? "Beta · " + beta.LastMessage : state.Summary;
		BetaCode.Text = beta.Code != null ? L.T("Convite ") + beta.Code : "";
		BetaCode.Visibility = beta.Code != null ? Visibility.Visible : Visibility.Collapsed;
		BetaCheckButton.Visibility = beta.Code != null ? Visibility.Visible : Visibility.Collapsed;
		BetaActivate.Visibility = state.IsValid ? Visibility.Collapsed : Visibility.Visible;
	}

	private void ShowBetaMessage(string text, bool error)
	{
		BetaMessage.Text = text;
		BetaMessage.Foreground = (Brush)Application.Current.Resources[error ? "Brush.Rose" : "Brush.TextSecondary"];
		BetaMessage.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
	}

	private async void OnBetaCheck(object sender, RoutedEventArgs e)
	{
		BetaCheckButton.IsEnabled = false;
		ShowBetaMessage("Conferindo…", error: false);
		BetaResult result = await App.Beta.RefreshAsync();
		BetaCheckButton.IsEnabled = true;
		ShowBetaMessage(result.Ok ? L.T("Convite conferido agora.") : result.Message, !result.Ok);
		UpdateBeta();
	}

	private async void OnBetaActivate(object sender, RoutedEventArgs e)
	{
		ShowBetaMessage("Ativando…", error: false);
		BetaResult result = await App.Beta.ActivateAsync(BetaCodeBox.Text);
		ShowBetaMessage(result.Ok ? L.T("Convite ativado neste computador.") : result.Message, !result.Ok);
		if (result.Ok)
		{
			BetaCodeBox.Text = "";
		}
		UpdateBeta();
	}

	/// <summary>Ten vertical sliders, 31 Hz to 16 kHz, with the gain above and the frequency below.</summary>
	private void BuildEqualizer()
	{
		double[] gains = ViewModel.EqualizerBands;
		for (int i = 0; i < 10; i++)
		{
			EqualizerBands.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = new GridLength(1, GridUnitType.Star)
			});
			int index = i;
			var value = new TextBlock
			{
				Text = Format(gains[i]),
				Style = (Style)Application.Current.Resources["Text.Time"],
				FontSize = 11,
				HorizontalAlignment = HorizontalAlignment.Center
			};
			var slider = new Slider
			{
				Orientation = Orientation.Vertical,
				Minimum = -12,
				Maximum = 12,
				StepFrequency = 0.5,
				SmallChange = 0.5,
				LargeChange = 3,
				Height = 130,
				Value = gains[i],
				HorizontalAlignment = HorizontalAlignment.Center,
				IsThumbToolTipEnabled = false,
				TickPlacement = TickPlacement.None
			};
			AutomationProperties.SetName(slider, L.F("Equalizador {0} Hz", SoundOptions.BandLabels[i]));
			slider.ValueChanged += delegate(object _, RangeBaseValueChangedEventArgs e)
			{
				value.Text = Format(e.NewValue);
				if (!_updatingBands)
				{
					MoveBand(index, e.NewValue);
				}
			};
			var label = new TextBlock
			{
				Text = SoundOptions.BandLabels[i],
				Style = (Style)Application.Current.Resources["Text.Time"],
				FontSize = 11,
				HorizontalAlignment = HorizontalAlignment.Center
			};
			var column = new StackPanel
			{
				Spacing = 4,
				HorizontalAlignment = HorizontalAlignment.Center
			};
			column.Children.Add(value);
			column.Children.Add(slider);
			column.Children.Add(label);
			Grid.SetColumn(column, i);
			EqualizerBands.Children.Add(column);
			_bands[i] = slider;
			_bandValues[i] = value;
		}
	}

	/// <summary>One bar moved by hand: alone, or with its neighbours following (less the further they are).</summary>
	private void MoveBand(int index, double db)
	{
		double[] weights = ViewModel.EqualizerLinkWeights;
		if (weights.Length == 0)
		{
			_dragIndex = -1;
			ViewModel.SetBand(index, db);
			return;
		}
		if (_dragIndex != index)
		{
			// the bars before this one moved (the model still has this bar's old value)
			_dragBase = ViewModel.EqualizerBands;
			_dragIndex = index;
		}
		double delta = db - _dragBase[index];
		double[] gains = (double[])_dragBase.Clone();
		gains[index] = db;
		for (int d = 1; d <= weights.Length; d++)
		{
			foreach (int j in new[] { index - d, index + d })
			{
				if (j >= 0 && j < 10)
				{
					gains[j] = Math.Clamp(_dragBase[j] + delta * weights[d - 1], -12, 12);
				}
			}
		}
		_settingBands = true;
		try
		{
			ViewModel.SetBands(gains);
		}
		finally
		{
			_settingBands = false;
		}
	}

	/// <summary>Test hook (--shots, isolated data folder only): Rock, then the 500 Hz bar dragged up with its
	/// neighbours following, and the equaliser scrolled into view.</summary>
	internal void PrepareEqualizerShot()
	{
		ViewModel.EqualizerLinkIndex = 1;
		ViewModel.EqualizerPresetIndex = SoundOptions.PresetIndex("rock");
		_bands[4].Value = 6;
		App.Diagnose("EQ SHOT bands " + string.Join(" ", ViewModel.EqualizerBands.Select(Format)));
		EqualizerCurve.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.3, AnimationDesired = false });
	}

	private void OnEqualizerCurveSize(object sender, SizeChangedEventArgs e)
	{
		DrawEqualizerCurve();
	}

	private static readonly double[] CurveFrequencies = Enumerable.Range(0, 97).Select(k => 20 * Math.Pow(1000, k / 96.0)).ToArray();

	/// <summary>The curve the ten bars make together, 20 Hz to 20 kHz, ±12 dB, over a 0 dB line and the band marks.</summary>
	private void DrawEqualizerCurve()
	{
		double w = EqualizerCurve.ActualWidth, h = EqualizerCurve.ActualHeight;
		EqualizerCurve.Children.Clear();
		if (w < 20 || h < 20)
		{
			return;
		}
		const double range = 12;
		double X(double f) => 34 + (w - 42) * Math.Log(f / 20) / Math.Log(1000);
		double Y(double db) => h / 2 - Math.Clamp(db, -range, range) / range * (h / 2 - 6);
		Brush grid = (Brush)Application.Current.Resources["Brush.Border"];
		Brush muted = (Brush)Application.Current.Resources["Brush.TextMuted"];
		EqualizerCurve.Children.Add(new Microsoft.UI.Xaml.Shapes.Line { X1 = 34, X2 = w - 8, Y1 = Y(0), Y2 = Y(0), Stroke = muted, StrokeThickness = 1, Opacity = 0.55, StrokeDashArray = new DoubleCollection { 3, 3 } });
		foreach ((double level, string text) in new[] { (12.0, "+12"), (0.0, "0"), (-12.0, "-12") })
		{
			var mark = new TextBlock { Text = text, FontSize = 10, Foreground = muted, Width = 24, TextAlignment = TextAlignment.Right };
			Canvas.SetLeft(mark, 4);
			Canvas.SetTop(mark, Math.Clamp(Y(level) - 7, 0, h - 14));
			EqualizerCurve.Children.Add(mark);
		}
		foreach (double f in Platform.Audio.Dsp.Equalizer.Frequencies)
		{
			EqualizerCurve.Children.Add(new Microsoft.UI.Xaml.Shapes.Line { X1 = X(f), X2 = X(f), Y1 = 6, Y2 = h - 6, Stroke = grid, StrokeThickness = 1, Opacity = 0.5 });
		}
		double[] db = Platform.Audio.Dsp.Equalizer.CurveDb(ViewModel.EqualizerBands, CurveFrequencies);
		var points = new PointCollection();
		var fill = new PointCollection { new Windows.Foundation.Point(X(CurveFrequencies[0]), Y(0)) };
		for (int k = 0; k < CurveFrequencies.Length; k++)
		{
			var p = new Windows.Foundation.Point(X(CurveFrequencies[k]), Y(db[k]));
			points.Add(p);
			fill.Add(p);
		}
		fill.Add(new Windows.Foundation.Point(X(CurveFrequencies[^1]), Y(0)));
		Brush rose = (Brush)Application.Current.Resources["Brush.Rose"];
		double opacity = ViewModel.EqualizerEnabled ? 1 : 0.35;
		EqualizerCurve.Children.Add(new Microsoft.UI.Xaml.Shapes.Polygon { Points = fill, Fill = rose, Opacity = 0.14 * opacity });
		EqualizerCurve.Children.Add(new Microsoft.UI.Xaml.Shapes.Polyline { Points = points, Stroke = rose, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, Opacity = opacity });
	}

	private void RefreshBands()
	{
		double[] gains = ViewModel.EqualizerBands;
		_updatingBands = true;
		try
		{
			for (int i = 0; i < 10; i++)
			{
				if (_bands[i].Value != gains[i])
				{
					_bands[i].Value = gains[i];
				}
				_bandValues[i].Text = Format(gains[i]);
			}
		}
		finally
		{
			_updatingBands = false;
		}
		DrawEqualizerCurve();
	}

	private static string Format(double db)
	{
		return db == 0 ? "0" : db.ToString("+0.#;-0.#", CultureInfo.GetCultureInfo("pt-BR"));
	}

	private void UpdateLightsStatus()
	{
		LightingService lights = App.GetService<LightingService>();
		string status;
		if (!lights.Supported)
		{
			status = L.T("Funciona com o áudio do Audial (fora do modo demonstração).");
		}
		else if (!ViewModel.LightsEnabled)
		{
			status = L.T("Desligada.");
		}
		else if (lights.DeviceCount == 0)
		{
			status = L.T("Nenhum aparelho encontrado. O Audial acende teclados, mouses, headsets e fitas de LED pela Iluminação dinâmica do Windows (Configurações › Personalização › Iluminação dinâmica), pelo Razer Synapse, pelo SteelSeries GG ou pelo OpenRGB (grátis, em openrgb.org: serve para HyperX antigos e novos, Corsair, Logitech, ASUS, MSI e outros; ligue o SDK Server nele). Deixe o programa da marca aberto.");
		}
		else
		{
			status = L.T("Ligada por: ") + lights.Summary + ".";
			if (lights.ForegroundOnly)
			{
				status += L.T(" Pela Iluminação dinâmica, o Windows só deixa o Audial controlar as luzes enquanto a janela dele está em primeiro plano.");
			}
		}
		LightsStatus.Text = status + L.T(" As cores vêm da capa e as luzes pulsam na batida.");
	}

	private async void OnForgetTaste(object sender, RoutedEventArgs e)
	{
		ContentDialog dialog = new ContentDialog
		{
			XamlRoot = XamlRoot,
			Title = L.T("Apagar o que o Audial aprendeu?"),
			Content = L.T("O perfil de gosto, as Descobertas da semana e os Mixes do dia deste computador serão apagados. O histórico de Tocadas recentemente e as suas playlists continuam."),
			PrimaryButtonText = L.T("Apagar"),
			CloseButtonText = L.T("Cancelar"),
			DefaultButton = ContentDialogButton.Close
		};
		if (await dialog.ShowAsync() != ContentDialogResult.Primary)
		{
			return;
		}
		App.GetService<Platform.Recommendations.Recommender>().Forget();
		ForgetTasteStatus.Text = L.T("Pronto. O Audial começa a aprender de novo a partir da próxima música.");
		ForgetTasteStatus.Visibility = Visibility.Visible;
	}

	/// <summary>Test hook (--shots): scrolls the hearing section into view.</summary>
	internal void ShowHearingForShot()
	{
		HearingSection.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.2, AnimationDesired = false });
	}

	private void OnHearingTest(object sender, RoutedEventArgs e)
	{
		Frame.Navigate(typeof(HearingTestPage));
	}

	private void OnHearingResult(object sender, RoutedEventArgs e)
	{
		if (ViewModel.HearingLeft is double[] l && ViewModel.HearingRight is double[] r)
		{
			Frame.Navigate(typeof(HearingTestPage));
			(Frame.Content as HearingTestPage)?.ShowResult(l, r, fresh: false);
		}
	}

	private void OnResetEqualizer(object sender, RoutedEventArgs e)
	{
		ViewModel.ResetEqualizer();
	}

	// ---------- Correção do fone (AutoEQ list, downloaded on first search) ----------

	private IReadOnlyList<YtMusic.App.Platform.Audio.HeadphoneEntry> _headphoneResults = Array.Empty<YtMusic.App.Platform.Audio.HeadphoneEntry>();

	private async void OnHeadphoneTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
	{
		if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
		{
			return;
		}
		string query = sender.Text;
		if (query.Trim().Length < 2)
		{
			sender.ItemsSource = null;
			return;
		}
		try
		{
			var index = await YtMusic.App.Platform.Audio.AutoEqCatalog.GetIndexAsync();
			if (sender.Text != query)
			{
				return;
			}
			var found = YtMusic.App.Platform.Audio.AutoEqCatalog.Search(index, query);
			_headphoneResults = found;
			sender.ItemsSource = found.Count > 0 ? found.Select(f => f.Display).ToList() : new List<string> { L.T("Nenhum fone encontrado") };
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			sender.ItemsSource = new List<string> { L.T("Sem conexão para baixar a lista de fones") };
		}
	}

	private void OnHeadphoneChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
	{
		PickHeadphone(sender, _headphoneResults.FirstOrDefault(e => e.Display == args.SelectedItem as string));
	}

	private void OnHeadphoneQuery(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
	{
		PickHeadphone(sender, args.ChosenSuggestion is string chosen ? _headphoneResults.FirstOrDefault(e => e.Display == chosen) : _headphoneResults.FirstOrDefault());
	}

	private void PickHeadphone(AutoSuggestBox box, YtMusic.App.Platform.Audio.HeadphoneEntry? entry)
	{
		if (entry == null)
		{
			return;
		}
		ViewModel.SetHeadphone(entry.Display, entry.Path);
		box.Text = "";
		box.ItemsSource = null;
	}

	private void OnCopyOverlay(object sender, RoutedEventArgs e)
	{
		DataPackage dataPackage = new DataPackage();
		dataPackage.SetText(OverlayUrl.Text);
		Clipboard.SetContent(dataPackage);
	}

	private void OnCopyVisualizer(object sender, RoutedEventArgs e)
	{
		DataPackage dataPackage = new DataPackage();
		dataPackage.SetText(VisualizerUrl.Text);
		Clipboard.SetContent(dataPackage);
	}

	private void OnCopyRequestsOverlay(object sender, RoutedEventArgs e)
	{
		DataPackage dataPackage = new DataPackage();
		dataPackage.SetText(RequestsOverlayUrl.Text);
		Clipboard.SetContent(dataPackage);
	}

	private async void OnResetOverlay(object sender, RoutedEventArgs e)
	{
		ResetOverlayButton.IsEnabled = false;
		try
		{
			OverlayUrl.Text = await App.GetService<LiveOverlayService>().ResetLinkAsync();
			RequestsOverlayUrl.Text = App.GetService<LiveOverlayService>().RequestsUrl;
			VisualizerUrl.Text = App.GetService<LiveOverlayService>().VisualizerUrl;
		}
		finally
		{
			ResetOverlayButton.IsEnabled = true;
		}
	}

	private async void OnSwitchAccount(object sender, RoutedEventArgs e)
	{
		await ((App)Application.Current).SwitchAccountAsync();
	}

	private async void OnCheckUpdates(object sender, RoutedEventArgs e)
	{
		UpdateButton.IsEnabled = false;
		VersionText.Text = L.T("Procurando atualizações…");
		VersionText.Text = await ((App)Application.Current).CheckForUpdatesAsync();
		UpdateButton.IsEnabled = true;
	}

	private void UpdateLiveStatus()
	{
		IReadOnlyList<string> recent = SongRequests.Recent;
		string alerts = (ViewModel.LiveAlertsEnabled || ViewModel.SongRequestsEnabled) && ViewModel.LiveOverlayEnabled
			? LiveAlertsSource.Status
			: L.T("Alertas e pedidos desligados (precisam do overlay ligado).");
		LiveStatusText.Text = alerts + "\n" + (recent.Count == 0 ? L.T("Nenhum pedido de música ainda.") : L.T("Últimos pedidos:\n") + string.Join("\n", recent));
	}
}
