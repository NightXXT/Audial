using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Linux.Platform;
using YtMusic.Services.Library;

namespace YtMusic.Linux.Views;

/// <summary>Tocando agora do Stitch: cartão com capa e halo, controles grandes, e a letra sincronizada ao lado.</summary>
public sealed partial class NowPlayingPage : Page
{
	private readonly PlaybackCoordinator _playback;
	private readonly ISound _player;
	private readonly LrcLibClient _lyrics;
	private CancellationTokenSource? _lyricsWork;
	private IReadOnlyList<LyricLine>? _lines;
	private readonly List<TextBlock> _lineBlocks = new();
	private int _currentLine = -1;
	private string _tab = "lyrics";

	public NowPlayingPage()
	{
		InitializeComponent();
		_playback = App.Services.GetRequiredService<PlaybackCoordinator>();
		_player = App.Services.GetRequiredService<ISound>();
		_lyrics = App.Services.GetRequiredService<LrcLibClient>();
		_playback.CurrentTrackChanged += OnTrack;
		_playback.ModesChanged += OnModes;
		_player.StateChanged += OnState;
		_player.PositionChanged += OnPosition;
		Unloaded += (_, _) =>
		{
			_playback.CurrentTrackChanged -= OnTrack;
			_playback.ModesChanged -= OnModes;
			_player.StateChanged -= OnState;
			_player.PositionChanged -= OnPosition;
			_lyricsWork?.Cancel();
		};
		Output.Text = _player.Name;
		ShowTrack();
		OnModes(null, EventArgs.Empty);
		OnState(null, _player.State);
		OnPosition(null, EventArgs.Empty);
	}

	private void OnTrack(object? sender, EventArgs e) => ShowTrack();

	private void ShowTrack()
	{
		Track? track = _playback.CurrentTrack;
		Title.Text = track?.Title ?? "Nada tocando";
		Artist.Text = track == null ? "Busque uma música para começar" : track.Album is string album && album.Length > 0 ? $"{track.Artist}  •  {album}" : track.Artist;
		CoverHost.Child = track == null ? null : Ui.Cover(track.ArtworkUrl, 300, 20);
		Badge.Visibility = Visibility.Collapsed;
		_lines = null;
		ShowTab();
		_ = LoadLyricsAsync(track);
	}

	private async Task LoadLyricsAsync(Track? track)
	{
		_lyricsWork?.Cancel();
		if (track == null)
		{
			return;
		}
		var work = _lyricsWork = new CancellationTokenSource();
		try
		{
			Lyrics? lyrics = await _lyrics.GetLyricsAsync(track, work.Token, _player.Duration.TotalSeconds > 0 ? _player.Duration.TotalSeconds : null);
			if (work.IsCancellationRequested)
			{
				return;
			}
			_lines = lyrics?.Lines is { Count: > 0 } lines
				? lines
				: lyrics?.Text is string text && text.Length > 0 ? text.Split('\n').Select(l => new LyricLine(-1, l.Trim())).ToList() : Array.Empty<LyricLine>();
		}
		catch (Exception) when (!work.IsCancellationRequested)
		{
			_lines = Array.Empty<LyricLine>();
		}
		catch (OperationCanceledException)
		{
			return;
		}
		ShowTab();
	}

	private void OnTab(object sender, RoutedEventArgs e)
	{
		_tab = (string)((Button)sender).Tag;
		ShowTab();
	}

	private void ShowTab()
	{
		foreach (Button tab in Tabs.Children.OfType<Button>())
		{
			bool on = (string)tab.Tag == _tab;
			tab.Background = Ui.Brush(on ? "AccentBrush" : "TransparentBrush");
			tab.Foreground = on ? new SolidColorBrush(Microsoft.UI.Colors.White) : Ui.Brush("TextPrimaryBrush");
		}
		Body.Children.Clear();
		_lineBlocks.Clear();
		_currentLine = -1;
		SyncedBadge.Visibility = Visibility.Collapsed;
		if (_tab == "queue")
		{
			ShowQueue();
			return;
		}
		if (_playback.CurrentTrack == null)
		{
			Body.Children.Add(Ui.Text("A letra aparece aqui quando uma música estiver tocando.", "Body"));
			return;
		}
		if (_lines == null)
		{
			Body.Children.Add(Ui.Text("Procurando a letra…", "Body"));
			return;
		}
		if (_lines.Count == 0)
		{
			Body.Children.Add(Ui.Text("Não achamos a letra desta música.", "Body"));
			return;
		}
		bool synced = _lines[0].Seconds >= 0;
		SyncedBadge.Visibility = synced ? Visibility.Visible : Visibility.Collapsed;
		foreach (LyricLine line in _lines)
		{
			var block = new TextBlock
			{
				Text = line.Text.Length == 0 ? "♪" : line.Text,
				FontSize = synced ? 26 : 20,
				FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
				TextWrapping = TextWrapping.Wrap,
				Foreground = Ui.Brush(synced ? "TextMutedBrush" : "TextSecondaryBrush"),
			};
			_lineBlocks.Add(block);
			Body.Children.Add(block);
		}
		OnPosition(null, EventArgs.Empty);
	}

	private void ShowQueue()
	{
		IReadOnlyList<Track> items = _playback.Queue.Items;
		int current = _playback.Queue.CurrentIndex;
		if (items.Count == 0)
		{
			Body.Children.Add(Ui.Text("A fila está vazia.", "Body"));
			return;
		}
		for (int i = Math.Max(0, current); i < items.Count; i++)
		{
			int index = i;
			var row = new Button
			{
				Style = (Style)Application.Current.Resources["PlainButton"],
				Padding = new Thickness(0),
				CornerRadius = new CornerRadius(8),
				HorizontalAlignment = HorizontalAlignment.Stretch,
				HorizontalContentAlignment = HorizontalAlignment.Stretch,
				Content = Ui.TrackRow(items[i], null, i == current),
			};
			row.Click += async (_, _) => await _playback.PlayIndexAsync(index);
			Body.Children.Add(row);
		}
		Body.Spacing = 4;
	}

	private void OnModes(object? sender, EventArgs e)
	{
		ShuffleButton.Foreground = Ui.Brush(_playback.Shuffle ? "AccentBrush" : "TextSecondaryBrush");
		RepeatButton.Foreground = Ui.Brush(_playback.Repeat == RepeatMode.Off ? "TextSecondaryBrush" : "AccentBrush");
		RepeatGlyph.Glyph = _playback.Repeat == RepeatMode.One ? "" : "";
	}

	private void OnState(object? sender, PlayerState state)
	{
		PlayGlyph.Glyph = state is PlayerState.Playing or PlayerState.Loading ? "" : "";
	}

	private void OnPosition(object? sender, EventArgs e)
	{
		double total = _player.Duration.TotalSeconds;
		double fraction = total > 0 ? Math.Clamp(_player.Position.TotalSeconds / total, 0, 1) : 0;
		if (Fill.Parent is FrameworkElement track && track.ActualWidth > 0)
		{
			Fill.Width = track.ActualWidth * fraction;
		}
		Elapsed.Text = Ui.Time(_player.Position).Replace("–:––", "0:00");
		Total.Text = Ui.Time(_player.Duration).Replace("–:––", "0:00");
		if (_player.Format is string format && _playback.CurrentTrack != null)
		{
			BadgeText.Text = format.Replace(" · ", " ");
			Badge.Visibility = Visibility.Visible;
		}
		HighlightLyric();
	}

	/// <summary>Linha atual em branco e grande; as outras apagadas; a atual fica perto do topo.</summary>
	private void HighlightLyric()
	{
		if (_tab != "lyrics" || _lines == null || _lines.Count == 0 || _lines[0].Seconds < 0 || _lineBlocks.Count != _lines.Count)
		{
			return;
		}
		double now = _player.Position.TotalSeconds + 0.2;
		int index = -1;
		for (int i = 0; i < _lines.Count && _lines[i].Seconds <= now; i++)
		{
			index = i;
		}
		if (index == _currentLine)
		{
			return;
		}
		if (_currentLine >= 0)
		{
			_lineBlocks[_currentLine].Foreground = Ui.Brush("TextMutedBrush");
			_lineBlocks[_currentLine].FontSize = 26;
		}
		_currentLine = index;
		if (index < 0)
		{
			return;
		}
		TextBlock block = _lineBlocks[index];
		block.Foreground = Ui.Brush("TextPrimaryBrush");
		block.FontSize = 32;
		var point = block.TransformToVisual(Body).TransformPoint(new Windows.Foundation.Point(0, 0));
		Scroller.ChangeView(null, Math.Max(0, point.Y - 120), null, false);
	}

	private void OnPlayPause(object sender, RoutedEventArgs e) => _ = _playback.TogglePlayPauseAsync();

	private void OnNext(object sender, RoutedEventArgs e) => _ = _playback.NextAsync();

	private void OnPrevious(object sender, RoutedEventArgs e) => _ = _playback.PreviousAsync();

	private void OnShuffle(object sender, RoutedEventArgs e) => _playback.Shuffle = !_playback.Shuffle;

	private void OnRepeat(object sender, RoutedEventArgs e)
	{
		_playback.Repeat = _playback.Repeat switch
		{
			RepeatMode.Off => RepeatMode.All,
			RepeatMode.All => RepeatMode.One,
			_ => RepeatMode.Off,
		};
	}
}
