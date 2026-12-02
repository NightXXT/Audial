using Microsoft.UI.Windowing;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Linux.Platform;

namespace YtMusic.Linux;

/// <summary>
/// Mini player do Stitch: janela pequena (360×120) sempre no topo, com capa, "TOCANDO AGORA", título, anterior/tocar/próxima,
/// voltar para a janela grande, fechar, e o progresso fino embaixo. Fundo sólido, borda 8%.
/// </summary>
public sealed partial class MiniPlayer : UserControl
{
	private static Window? _window;
	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();
	private readonly ISound _player = App.Services.GetRequiredService<ISound>();
	private readonly Border _cover = new() { Width = 72, Height = 72, CornerRadius = new CornerRadius(12), Background = (Brush)Application.Current.Resources["SelectedBrush"] };
	private readonly TextBlock _title = new() { Style = (Style)Application.Current.Resources["Title"] };
	private readonly TextBlock _artist = new() { Style = (Style)Application.Current.Resources["Body"], FontSize = 13 };
	private readonly FontIcon _play = Ui.Icon("", 16, "TextPrimaryBrush");
	private readonly Border _fill = new() { HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Background = (Brush)Application.Current.Resources["ProgressBrush"] };

	public static Window? Window => _window;

	/// <summary>Abre (ou traz para frente) a janela do mini player.</summary>
	public static void Open()
	{
		if (_window != null)
		{
			_window.Activate();
			return;
		}
		var window = new Window { Title = "Audial · mini player", Content = new MiniPlayer() };
		try
		{
			window.AppWindow.Resize(new Windows.Graphics.SizeInt32(380, 132));
			App.SetIcon(window);
			if (window.AppWindow.Presenter is OverlappedPresenter presenter)
			{
				presenter.IsAlwaysOnTop = true;
				presenter.IsResizable = false;
				presenter.IsMaximizable = false;
			}
		}
		catch (Exception ex)
		{
			// nem todo compositor deixa (Wayland pode recusar o "sempre no topo")
			YtMusic.App.App.Diagnose("Mini player: " + ex.Message);
		}
		window.Closed += (_, _) => _window = null;
		_window = window;
		window.Activate();
	}

	public static void Close() => _window?.Close();

	public MiniPlayer()
	{
		_play.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
		var grid = new Grid { Padding = new Thickness(14, 12, 10, 12), ColumnSpacing = 14 };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.Children.Add(_cover);

		var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
		var caps = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
		caps.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 6, Height = 6, Fill = Ui.Brush("AccentBrush"), VerticalAlignment = VerticalAlignment.Center });
		TextBlock label = Ui.Text("TOCANDO AGORA", "Caps");
		label.FontSize = 10;
		label.Foreground = Ui.Brush("AccentLightBrush");
		caps.Children.Add(label);
		info.Children.Add(caps);
		info.Children.Add(_title);
		info.Children.Add(_artist);
		Grid.SetColumn(info, 1);
		grid.Children.Add(info);

		var side = new Grid { RowSpacing = 6 };
		side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		var windowButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 2 };
		windowButtons.Children.Add(Small("", "Voltar para a janela grande", () =>
		{
			App.MainWindow.Activate();
			Close();
		}));
		windowButtons.Children.Add(Small("", "Fechar o mini player", Close));
		side.Children.Add(windowButtons);
		var transport = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Bottom };
		transport.Children.Add(Small("", "Anterior", () => _ = _playback.PreviousAsync()));
		var play = new Button { Style = (Style)Application.Current.Resources["PrimaryPill"], Width = 40, Height = 40, Padding = new Thickness(0), Content = _play };
		play.Click += (_, _) => _ = _playback.TogglePlayPauseAsync();
		transport.Children.Add(play);
		transport.Children.Add(Small("", "Próxima", () => _ = _playback.NextAsync()));
		Grid.SetRow(transport, 1);
		side.Children.Add(transport);
		Grid.SetColumn(side, 2);
		grid.Children.Add(side);

		var root = new Grid { Background = Ui.Brush("SurfaceBrush"), BorderBrush = Ui.Brush("StrokeBrush"), BorderThickness = new Thickness(1) };
		root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3) });
		root.Children.Add(grid);
		var track = new Grid { Background = Ui.Brush("SelectedBrush") };
		track.Children.Add(_fill);
		Grid.SetRow(track, 1);
		root.Children.Add(track);
		Content = root;
		RequestedTheme = ElementTheme.Dark;

		_playback.CurrentTrackChanged += OnTrack;
		_player.StateChanged += OnState;
		_player.PositionChanged += OnPosition;
		Unloaded += (_, _) =>
		{
			_playback.CurrentTrackChanged -= OnTrack;
			_player.StateChanged -= OnState;
			_player.PositionChanged -= OnPosition;
		};
		OnTrack(null, EventArgs.Empty);
		OnState(null, _player.State);
	}

	private static Button Small(string glyph, string tip, Action click)
	{
		var button = new Button { Style = (Style)Application.Current.Resources["PlainButton"], Padding = new Thickness(7), Content = Ui.Icon(glyph, 13) };
		ToolTipService.SetToolTip(button, tip);
		button.Click += (_, _) => click();
		return button;
	}

	private void OnTrack(object? sender, EventArgs e)
	{
		Track? track = _playback.CurrentTrack;
		_title.Text = track?.Title ?? "Nada tocando";
		_artist.Text = track?.Artist ?? "Audial para Linux";
		_cover.Child = track == null ? Ui.Icon("", 22, "TextMutedBrush") : Ui.Cover(track.ArtworkUrl, 72, 12);
	}

	private void OnState(object? sender, PlayerState state)
	{
		_play.Glyph = state is PlayerState.Playing or PlayerState.Loading ? "" : "";
	}

	private void OnPosition(object? sender, EventArgs e)
	{
		if (_fill.Parent is FrameworkElement bar && bar.ActualWidth > 0 && _player.Duration > TimeSpan.Zero)
		{
			_fill.Width = bar.ActualWidth * Math.Clamp(_player.Position / _player.Duration, 0, 1);
		}
	}
}
