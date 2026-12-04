using YtMusic.App.Platform.Audio;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Mobile.Controls;
using YtMusic.Mobile.Platform;
using YtMusic.Services.Library;

namespace YtMusic.Mobile.Views;

/// <summary>
/// Tocando agora do Stitch (tela cheia): "⌄" para fechar, capa grande com brilho, título/artista e coração,
/// progresso que dá para arrastar, controles grandes e as pílulas Letra, Fila e Ouvir junto com o selo de qualidade.
/// Letra e Fila aparecem no lugar da capa.
/// </summary>
public sealed class NowPlayingView : UserControl, IClosingView
{
	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();

	private readonly LrcLibClient _lyrics = App.Services.GetRequiredService<LrcLibClient>();

	private readonly StreamResolver _streams = App.Services.GetRequiredService<StreamResolver>();

	private readonly Likes _likes = App.Services.GetRequiredService<Likes>();

	private readonly Grid _stage = new();

	private readonly TextBlock _from = Ui.Text("", "LabelMd");

	private readonly TextBlock _title = Ui.Text("", "Headline");

	private readonly TextBlock _artist = Ui.Text("", "Title", "TextSecondaryBrush");

	private readonly FontIcon _heart = Ui.Icon(Ui.Heart, 24, "TextSecondaryBrush");

	private readonly WaveBar _bar = new();

	private Button? _play;

	private Border? _cover;

	// a forma do botão de tocar fica numa Border (o fundo do Button não arredonda direito quando não é quadrado)
	private readonly Border _playShape = new() { Width = 96, Height = 72, CornerRadius = new CornerRadius(28), Background = Ui.Brush("AccentDarkBrush") };

	private bool _wasPlaying = true;

	private Button? _shuffle;

	private Button? _repeat;

	private readonly TextBlock _elapsed = Ui.Text("0:00", "Mono");

	private readonly TextBlock _total = Ui.Text("0:00", "Mono");

	private readonly FontIcon _playIcon = Ui.Icon(Ui.Pause, 28, "WhiteBrush");

	private readonly FontIcon _shuffleIcon = Ui.Icon(Ui.Shuffle, 20);

	private readonly FontIcon _repeatIcon = Ui.Icon(Ui.Repeat, 20);

	private readonly TextBlock _badge = Ui.Text("", "Mono");

	private readonly StackPanel _pills = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };

	private readonly List<TextBlock> _lineBlocks = new();

	private readonly ScrollViewer _lyricsScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };

	private string _mode = "cover";

	private IReadOnlyList<LyricLine>? _lines;

	private CancellationTokenSource? _lyricsWork;

	private int _currentLine = -1;

	private double? _dragFraction;

	private readonly EventHandler _onTrack;

	private readonly EventHandler<PlayerState> _onState;

	private readonly EventHandler _onPosition;

	private readonly EventHandler _onModes;

	private readonly EventHandler _onQueue;

	public NowPlayingView()
	{
		var root = new Grid { Background = Ui.Brush("CanvasBrush"), Padding = new Thickness(24, 0, 24, 16) };
		root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

		// topo: ⌄, "TOCANDO DA FILA" + de onde veio, ⋮
		var head = new Grid { Margin = new Thickness(-16, 4, -16, 0) };
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		head.Children.Add(Ui.IconButton(Ui.ChevronDown, () => MainPage.Current.CloseFull(), 22));
		var middle = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		TextBlock caps = Ui.Text("Tocando da fila", "LabelSm");
		caps.HorizontalAlignment = HorizontalAlignment.Center;
		middle.Children.Add(caps);
		_from.HorizontalAlignment = HorizontalAlignment.Center;
		middle.Children.Add(_from);
		Grid.SetColumn(middle, 1);
		head.Children.Add(middle);
		Button more = Ui.IconButton(Ui.More, () =>
		{
			if (_playback.CurrentTrack is Track track)
			{
				MainPage.Current.ShowTrackMenu(track);
			}
		}, 20);
		Grid.SetColumn(more, 2);
		head.Children.Add(more);
		root.Children.Add(head);

		Grid.SetRow(_stage, 1);
		_stage.Margin = new Thickness(0, 12, 0, 12);
		root.Children.Add(_stage);

		Grid.SetRow(BuildControls(), 2);
		root.Children.Add((UIElement)_controls!);
		Content = root;

		_onTrack = (_, _) => MainPage.Current.OnUi(ShowTrack);
		_onState = (_, state) => MainPage.Current.OnUi(() => ShowState(state));
		_onPosition = (_, _) => MainPage.Current.OnUi(ShowPosition);
		_onModes = (_, _) => MainPage.Current.OnUi(ShowModes);
		_onQueue = (_, _) => MainPage.Current.OnUi(() =>
		{
			if (_mode == "queue")
			{
				ShowStage();
			}
		});
		_playback.CurrentTrackChanged += _onTrack;
		_playback.Player.StateChanged += _onState;
		_playback.Player.PositionChanged += _onPosition;
		_playback.ModesChanged += _onModes;
		_playback.Queue.Changed += _onQueue;
		_likes.Changed += ShowHeart;

		ShowTrack();
		ShowState(_playback.Player.State);
		ShowModes();
	}

	private FrameworkElement? _controls;

	public void OnClosed()
	{
		_playback.CurrentTrackChanged -= _onTrack;
		_playback.Player.StateChanged -= _onState;
		_playback.Player.PositionChanged -= _onPosition;
		_playback.ModesChanged -= _onModes;
		_playback.Queue.Changed -= _onQueue;
		_likes.Changed -= ShowHeart;
		_lyricsWork?.Cancel();
	}

	private FrameworkElement BuildControls()
	{
		var panel = new StackPanel { Spacing = 16 };

		// título, artista e coração
		var titleRow = new Grid { ColumnSpacing = 12 };
		titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		var names = new StackPanel { Spacing = 4 };
		names.Children.Add(_title);
		names.Children.Add(_artist);
		titleRow.Children.Add(names);
		Button like = Ui.IconButton(Ui.Heart, () =>
		{
			if (_playback.CurrentTrack is Track track)
			{
				_likes.Toggle(track);
				Motion.Pop(_heart, _likes.Contains(track) ? 1.4 : 1.15);
			}
		});
		like.Content = _heart;
		Grid.SetColumn(like, 1);
		titleRow.Children.Add(like);
		panel.Children.Add(titleRow);

		// progresso (tocar ou arrastar para mudar a posição)
		var progress = new StackPanel { Spacing = 4 };
		_bar.SizeChanged += (_, _) => ShowPosition();
		_bar.PointerPressed += (_, e) =>
		{
			_bar.CapturePointer(e.Pointer);
			_dragFraction = Fraction(e.GetCurrentPoint(_bar).Position.X);
			ShowPosition();
		};
		_bar.PointerMoved += (_, e) =>
		{
			if (_dragFraction != null)
			{
				_dragFraction = Fraction(e.GetCurrentPoint(_bar).Position.X);
				ShowPosition();
			}
		};
		_bar.PointerReleased += (_, e) =>
		{
			if (_dragFraction is double fraction)
			{
				_dragFraction = null;
				_bar.ReleasePointerCapture(e.Pointer);
				_ = _playback.SeekAsync(TimeSpan.FromSeconds(_playback.Player.Duration.TotalSeconds * fraction));
			}
		};
		_bar.PointerCaptureLost += (_, _) => _dragFraction = null;
		progress.Children.Add(_bar);
		var times = new Grid();
		times.Children.Add(_elapsed);
		_total.HorizontalAlignment = HorizontalAlignment.Right;
		times.Children.Add(_total);
		progress.Children.Add(times);
		panel.Children.Add(progress);

		// aleatório, anterior, tocar/pausar (o maior, rosa), próxima, repetir
		var transport = new Grid();
		// a coluna do meio tem a largura do botão de tocar (senão ele é cortado e perde os cantos)
		for (int i = 0; i < 5; i++)
		{
			transport.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 2 ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
		}
		transport.ColumnSpacing = 4;
		Button shuffle = Ui.IconButton(Ui.Shuffle, () => _playback.Shuffle = !_playback.Shuffle);
		shuffle.Content = _shuffleIcon;
		Button previous = Ui.IconButton(Ui.Previous, () => _ = _playback.PreviousAsync(), 28);
		// tocar/pausar largo: quadrado arredondado tocando, redondo na pausa (muda de forma como no Android)
		Button play = Ui.IconButton(Ui.Pause, () => _ = _playback.TogglePlayPauseAsync(), 28, "WhiteBrush", 72);
		play.Width = 96;
		play.CornerRadius = new CornerRadius(0);
		play.Height = 72;
		_playShape.Child = _playIcon;
		play.Content = _playShape;
		_play = play;
		_shuffle = shuffle;
		Button next = Ui.IconButton(Ui.Next, () => _ = _playback.NextAsync(), 28);
		Button repeat = Ui.IconButton(Ui.Repeat, () => _playback.Repeat = _playback.Repeat switch
		{
			RepeatMode.Off => RepeatMode.All,
			RepeatMode.All => RepeatMode.One,
			_ => RepeatMode.Off,
		});
		repeat.Content = _repeatIcon;
		_repeat = repeat;
		Button[] buttons = { shuffle, previous, play, next, repeat };
		for (int i = 0; i < buttons.Length; i++)
		{
			buttons[i].HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : i == 4 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
			Grid.SetColumn(buttons[i], i);
			transport.Children.Add(buttons[i]);
		}
		panel.Children.Add(transport);

		// Letra, Fila, Ouvir junto e o selo de qualidade
		panel.Children.Add(_pills);
		_badge.HorizontalAlignment = HorizontalAlignment.Center;
		panel.Children.Add(_badge);
		_controls = panel;
		return panel;
	}

	private double Fraction(double x) => _bar.ActualWidth > 0 ? Math.Clamp(x / _bar.ActualWidth, 0, 1) : 0;

	private void RenderPills()
	{
		_pills.Children.Clear();
		_pills.Children.Add(Ui.Pill("Letra", () => SetMode(_mode == "lyrics" ? "cover" : "lyrics"), _mode == "lyrics", Ui.Microphone));
		_pills.Children.Add(Ui.Pill("Fila", () => SetMode(_mode == "queue" ? "cover" : "queue"), _mode == "queue", Ui.Queue));
		foreach (Button pill in _pills.Children.OfType<Button>())
		{
			pill.Padding = new Thickness(12, 0, 12, 0);
		}
	}

	public void ShowMode(string mode) => SetMode(mode);

	private void SetMode(string mode)
	{
		_mode = mode;
		ShowStage();
		Motion.FadeThrough(_stage);
	}

	private void ShowTrack()
	{
		Track? track = _playback.CurrentTrack;
		if (track == null)
		{
			MainPage.Current.CloseFull();
			return;
		}
		_title.Text = track.Title;
		_artist.Text = track.Artist;
		_from.Text = _playback.Source is PlaySource source ? Capitalize(source.Phrase) : "Sua fila";
		ShowHeart();
		_lines = null;
		ShowStage();
		ShowPosition();
		_ = LoadLyricsAsync(track);
	}

	private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

	private void ShowHeart()
	{
		bool liked = _likes.Contains(_playback.CurrentTrack);
		_heart.Glyph = liked ? Ui.HeartFilled : Ui.Heart;
		_heart.Foreground = Ui.Brush(liked ? "AccentLightBrush" : "TextSecondaryBrush");
	}

	private void ShowState(PlayerState state)
	{
		bool playing = state is PlayerState.Playing or PlayerState.Loading;
		_playIcon.Glyph = playing ? Ui.Pause : Ui.Play;
		_bar.Playing = state == PlayerState.Playing;
		if (_play != null && playing != _wasPlaying)
		{
			// tocando: cantos bem arredondados; pausado: pílula. A capa encolhe na pausa e volta com mola.
			Border shape = _playShape;
			Motion.Tween(playing ? 36 : 28, playing ? 28 : 36, 500, r => shape.CornerRadius = new CornerRadius(Math.Clamp(r, 0, 36)));
			if (_cover != null)
			{
				Motion.ScaleTo(_cover, playing ? 1 : 0.86, 550, 0.5);
			}
		}
		else if (_play != null)
		{
			_playShape.CornerRadius = new CornerRadius(playing ? 28 : 36);
		}
		_wasPlaying = playing;
	}

	private void ShowModes()
	{
		_repeatIcon.Glyph = _playback.Repeat == RepeatMode.One ? Ui.RepeatOne : Ui.Repeat;
		if (_shuffle != null && _repeat != null)
		{
			Ui.Toggled(_shuffle, _shuffleIcon, _playback.Shuffle);
			Ui.Toggled(_repeat, _repeatIcon, _playback.Repeat != RepeatMode.Off);
		}
	}

	private void ShowStage()
	{
		RenderPills();
		_stage.Children.Clear();
		_cover = null;
		_lineBlocks.Clear();
		_currentLine = -1;
		Track? track = _playback.CurrentTrack;
		if (track == null)
		{
			return;
		}
		if (_mode == "lyrics")
		{
			ShowLyrics();
			return;
		}
		if (_mode == "queue")
		{
			ShowQueue();
			return;
		}
		// capa quadrada com brilho, do maior tamanho que couber
		var glow = new Border { Background = Ui.Glow(), IsHitTestVisible = false, Margin = new Thickness(-48) };
		_stage.Children.Add(glow);
		Border cover = Ui.Cover(track.ArtworkUrl, 300, 32);
		cover.HorizontalAlignment = HorizontalAlignment.Center;
		cover.VerticalAlignment = VerticalAlignment.Center;
		_stage.Children.Add(cover);
		// capa nova entra crescendo; pausada, fica menor
		_cover = cover;
		bool playingNow = _playback.Player.State is PlayerState.Playing or PlayerState.Loading;
		CompositeTransform t = Motion.Transform(cover);
		t.ScaleX = t.ScaleY = 0.8;
		Motion.ScaleTo(cover, playingNow ? 1 : 0.86, 600, 0.5);
		Motion.FadeIn(cover, 300);
		_stage.SizeChanged -= FitCover;
		_stage.SizeChanged += FitCover;
		FitCover(null, null);
	}

	private void FitCover(object? sender, SizeChangedEventArgs? e)
	{
		if (_mode != "cover" || _stage.Children.Count < 2 || _stage.Children[1] is not Border cover)
		{
			return;
		}
		double side = Math.Min(Math.Min(_stage.ActualWidth, _stage.ActualHeight), 360);
		if (side > 0)
		{
			cover.Width = side;
			cover.Height = side;
		}
	}

	private async Task LoadLyricsAsync(Track track)
	{
		_lyricsWork?.Cancel();
		var work = _lyricsWork = new CancellationTokenSource();
		try
		{
			double? length = _playback.Player.Duration.TotalSeconds > 0 ? _playback.Player.Duration.TotalSeconds : track.Duration?.TotalSeconds;
			Lyrics? lyrics = await Task.Run(() => _lyrics.GetLyricsAsync(track, work.Token, length));
			if (work.IsCancellationRequested)
			{
				return;
			}
			_lines = lyrics?.Lines is { Count: > 0 } lines
				? lines
				: lyrics?.Text is string text && text.Length > 0 ? text.Split('\n').Select(l => new LyricLine(-1, l.Trim())).ToList() : Array.Empty<LyricLine>();
		}
		catch (OperationCanceledException)
		{
			return;
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose("Letra: " + ex.Message);
			_lines = Array.Empty<LyricLine>();
		}
		if (_mode == "lyrics")
		{
			ShowStage();
		}
	}

	private void ShowLyrics()
	{
		var panel = new StackPanel { Spacing = 14, Padding = new Thickness(0, 8, 0, 160) };
		_lyricsScroll.Content = panel;
		_stage.Children.Add(_lyricsScroll);
		if (_lines == null)
		{
			panel.Children.Add(Ui.Text("Procurando a letra…", "Body"));
			return;
		}
		if (_lines.Count == 0)
		{
			panel.Children.Add(Ui.Text("Não achamos a letra desta música.", "Body"));
			return;
		}
		bool synced = _lines[0].Seconds >= 0;
		foreach (LyricLine line in _lines)
		{
			var block = new TextBlock
			{
				Text = line.Text.Length == 0 ? "♪" : line.Text,
				FontSize = synced ? 24 : 18,
				FontWeight = Microsoft.UI.Text.FontWeights.Bold,
				TextWrapping = TextWrapping.Wrap,
				Foreground = Ui.Brush(synced ? "TextMutedBrush" : "TextSecondaryBrush"),
			};
			if (synced)
			{
				double seconds = line.Seconds;
				block.Tapped += (_, _) => _ = _playback.SeekAsync(TimeSpan.FromSeconds(seconds));
			}
			_lineBlocks.Add(block);
			panel.Children.Add(block);
		}
		panel.Children.Add(Ui.Text("Letra: LRCLIB", "LabelSm", "TextMutedBrush"));
		HighlightLyric();
	}

	private void ShowQueue()
	{
		var panel = new StackPanel { Spacing = 4 };
		IReadOnlyList<Track> items = _playback.Queue.Items;
		int current = _playback.Queue.CurrentIndex;
		var head = new Grid { Margin = new Thickness(0, 0, 0, 8) };
		head.Children.Add(Ui.Section("A seguir"));
		Button clear = Ui.Pill("Limpar fila", () =>
		{
			for (int i = _playback.Queue.Items.Count - 1; i > _playback.Queue.CurrentIndex; i--)
			{
				_ = _playback.RemoveAsync(i);
			}
		});
		clear.HorizontalAlignment = HorizontalAlignment.Right;
		head.Children.Add(clear);
		panel.Children.Add(head);
		if (current >= 0 && current < items.Count)
		{
			panel.Children.Add(Ui.TrackRow(items[current], () => SetMode("cover"), null, true));
		}
		if (current + 1 >= items.Count)
		{
			panel.Children.Add(Ui.Text("Nada na fila depois desta música.", "Body"));
		}
		for (int i = current + 1; i < items.Count; i++)
		{
			int index = i;
			panel.Children.Add(Ui.TrackRow(items[i], () => _ = _playback.PlayIndexAsync(index), () => _ = _playback.RemoveAsync(index)));
		}
		// o "⋮" da fila tira a música (ícone de fechar no lugar dos três pontos)
		foreach (Button row in panel.Children.OfType<Button>().Skip(current >= 0 ? 1 : 0))
		{
			if (row.Content is Grid grid && grid.Children.OfType<Button>().LastOrDefault() is Button remove)
			{
				remove.Content = Ui.Icon(Ui.Close, 16, "TextSecondaryBrush");
			}
		}
		_stage.Children.Add(new ScrollViewer { Content = panel });
	}

	private void ShowPosition()
	{
		double total = _playback.Player.Duration.TotalSeconds;
		double fraction = _dragFraction ?? (total > 0 ? Math.Clamp(_playback.Player.Position.TotalSeconds / total, 0, 1) : 0);
		_bar.Fraction = fraction;
		_elapsed.Text = Ui.Time(TimeSpan.FromSeconds(total * fraction));
		_total.Text = Ui.Time(_playback.Player.Duration);
		if (_playback.CurrentTrack is Track track && _streams.FormatOf(track.Id) is string format)
		{
			_badge.Text = format.Replace(" · ", " ");
		}
		else
		{
			_badge.Text = "";
		}
		HighlightLyric();
	}

	/// <summary>Linha atual em branco e grande; as outras apagadas; a atual fica perto do topo.</summary>
	private void HighlightLyric()
	{
		if (_mode != "lyrics" || _lines == null || _lines.Count == 0 || _lines[0].Seconds < 0 || _lineBlocks.Count != _lines.Count)
		{
			return;
		}
		double now = _playback.Player.Position.TotalSeconds + 0.2;
		int index = -1;
		for (int i = 0; i < _lines.Count && _lines[i].Seconds <= now; i++)
		{
			index = i;
		}
		if (index == _currentLine)
		{
			return;
		}
		if (_currentLine >= 0 && _currentLine < _lineBlocks.Count)
		{
			_lineBlocks[_currentLine].Foreground = Ui.Brush("TextMutedBrush");
		}
		_currentLine = index;
		if (index < 0)
		{
			return;
		}
		TextBlock block = _lineBlocks[index];
		block.Foreground = Ui.Brush("TextPrimaryBrush");
		var point = block.TransformToVisual((UIElement)_lyricsScroll.Content).TransformPoint(new Windows.Foundation.Point(0, 0));
		_lyricsScroll.ChangeView(null, Math.Max(0, point.Y - _lyricsScroll.ActualHeight * 0.3), null);
	}
}
