using Microsoft.UI.Dispatching;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Mobile.Controls;
using YtMusic.Mobile.Platform;
using YtMusic.Mobile.Views;
using YtMusic.Services;

namespace YtMusic.Mobile;

/// <summary>
/// A casca do Stitch (celular): abas Início, Buscar e Biblioteca embaixo, mini player logo acima delas,
/// telas empilhadas por cima das abas (playlist, configurações) e telas cheias (Tocando agora, menu da música,
/// boas-vindas). O botão Voltar do Android fecha a de cima.
/// </summary>
public sealed partial class MainPage : Page
{
	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();

	private readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();

	private readonly Grid _root = new() { Background = Ui.Brush("CanvasBrush") };

	private readonly Grid _body = new();

	private readonly Grid _full = new();

	private readonly FrameworkElement[] _tabs;

	private readonly StackPanel[] _tabButtons = new StackPanel[3];

	private readonly Border[] _tabPills = new Border[3];

	private readonly List<FrameworkElement> _stack = new();

	private readonly List<FrameworkElement> _fullStack = new();

	private readonly Border _errorBar = new() { Visibility = Visibility.Collapsed, Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(12, 0, 12, 8), CornerRadius = new CornerRadius(16) };

	private readonly TextBlock _errorText = Ui.Text("", "BodySm", "OnErrorBrush");

	// mini player
	private readonly Grid _mini = new() { Height = 68, Margin = new Thickness(12, 0, 12, 8) };

	private readonly Border _miniArt = new();

	private readonly TextBlock _miniTitle = Ui.Text("", "LabelMd");

	private readonly TextBlock _miniArtist = Ui.Text("", "BodySm");

	private readonly FontIcon _miniPlay = Ui.Icon(Ui.Play, 20, "WhiteBrush");

	private readonly Border _miniFill = new() { Height = 2, HorizontalAlignment = HorizontalAlignment.Left, Background = Ui.Brush("ProgressBrush") };

	private int _tab;

	public MainPage()
	{
		Current = this;
		Background = Ui.Brush("CanvasBrush");
		_tabs = new FrameworkElement[] { new HomeView(), new SearchView(), new LibraryView() };
		foreach (FrameworkElement tab in _tabs)
		{
			_body.Children.Add(tab);
		}

		_root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		_root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		_root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		_root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		_root.Children.Add(_body);

		_errorBar.Background = Ui.Brush("ErrorBarBrush");
		_errorText.TextWrapping = TextWrapping.Wrap;
		_errorText.TextTrimming = TextTrimming.None;
		_errorBar.Child = _errorText;
		_errorBar.Tapped += (_, _) => _errorBar.Visibility = Visibility.Collapsed;
		Grid.SetRow(_errorBar, 1);
		_root.Children.Add(_errorBar);

		BuildMiniPlayer();
		Grid.SetRow(_mini, 2);
		_root.Children.Add(_mini);

		FrameworkElement bar = BuildTabBar();
		Grid.SetRow(bar, 3);
		_root.Children.Add(bar);

		Grid.SetRowSpan(_full, 4);
		_root.Children.Add(_full);

		Content = _root;

		_playback.CurrentTrackChanged += (_, _) => OnUi(ShowCurrent);
		_playback.Player.StateChanged += (_, state) => OnUi(() => _miniPlay.Glyph = state is PlayerState.Playing or PlayerState.Loading ? Ui.Pause : Ui.Play);
		_playback.Player.PositionChanged += (_, _) => OnUi(ShowProgress);
		_playback.PlaybackError += (_, message) => OnUi(() => ShowError(message));
		_playback.Player.Failed += (_, failure) => OnUi(() => ShowError(failure.Message));
		SystemBars.Changed += () => OnUi(() => _root.Padding = SystemBars.Insets);
		_root.Padding = SystemBars.Insets;
		Windows.UI.Core.SystemNavigationManager.GetForCurrentView().BackRequested += (_, e) => e.Handled = Back();

		SelectTab(0);
		ShowCurrent();
		if (!File.Exists(WelcomeSeenPath))
		{
			OpenFull(new WelcomeView());
		}
	}

	public static MainPage Current { get; private set; } = null!;

	/// <summary>A tela cheia de cima (null se nenhuma).</summary>
	public FrameworkElement? TopFull => _fullStack.Count > 0 ? _fullStack[^1] : null;

	private static string WelcomeSeenPath => Path.Combine(AppPaths.DataDirectory, "welcome-seen");

	public static void MarkWelcomeSeen()
	{
		try
		{
			Directory.CreateDirectory(AppPaths.DataDirectory);
			File.WriteAllText(WelcomeSeenPath, DateTime.UtcNow.ToString("o"));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			YtMusic.App.App.Diagnose("Boas-vindas: " + ex.Message);
		}
	}

	/// <summary>Roda na thread da tela (os eventos do player podem vir de outra).</summary>
	public void OnUi(Action action)
	{
		if (_ui.HasThreadAccess)
		{
			action();
		}
		else
		{
			_ui.TryEnqueue(() => action());
		}
	}

	public void SelectTab(int index)
	{
		while (_stack.Count > 0)
		{
			Pop();
		}
		bool changed = _tab != index;
		_tab = index;
		for (int i = 0; i < _tabs.Length; i++)
		{
			bool on = i == index;
			_tabs[i].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
			// Material 3: pílula tonal atrás do ícone da aba ativa e rótulo mais forte
			_tabPills[i].Background = Ui.Brush(on ? "SecondaryContainerBrush" : "TransparentBrush");
			if (_tabPills[i].Child is FontIcon icon)
			{
				icon.Foreground = Ui.Brush(on ? "OnSecondaryContainerBrush" : "TextSecondaryBrush");
			}
			if (_tabButtons[i].Children[1] is TextBlock label)
			{
				label.Foreground = Ui.Brush(on ? "TextPrimaryBrush" : "TextSecondaryBrush");
				label.FontWeight = on ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
				label.FontFamily = on ? new FontFamily("ms-appx:///Uno.Fonts.Roboto/Fonts/Roboto.ttf") : (FontFamily)Application.Current.Resources["RobotoMedium"];
			}
		}
		if (changed)
		{
			// troca de aba: a tela aparece crescendo de leve e a pílula da aba ativa se abre a partir do ícone
			Motion.FadeThrough(_tabs[index]);
			Border pill = _tabPills[index];
			Motion.Tween(32, 64, 450, w => pill.Width = Math.Max(0, w));
		}
		if (_tabs[index] is IShownView shown)
		{
			shown.OnShown();
		}
	}

	/// <summary>Abre a aba Buscar já buscando (ex.: "Ir para o artista").</summary>
	public void SearchFor(string query)
	{
		CloseFull();
		SelectTab(1);
		((SearchView)_tabs[1]).Search(query);
	}

	/// <summary>Tela por cima das abas (as abas e o mini player continuam embaixo).</summary>
	public void Push(FrameworkElement view)
	{
		var host = new Grid { Background = Ui.Brush("CanvasBrush") };
		host.Children.Add(view);
		_stack.Add(host);
		_body.Children.Add(host);
		Motion.EnterFromRight(host);
	}

	public void Pop()
	{
		if (_stack.Count == 0)
		{
			return;
		}
		FrameworkElement top = _stack[^1];
		_stack.RemoveAt(_stack.Count - 1);
		top.IsHitTestVisible = false;
		Motion.ExitToRight(top, () => _body.Children.Remove(top));
	}

	/// <summary>Tela cheia, por cima de tudo (Tocando agora, menu da música, boas-vindas).</summary>
	public void OpenFull(FrameworkElement view)
	{
		_fullStack.Add(view);
		_full.Children.Add(view);
		if (view is Sheet sheet)
		{
			sheet.AnimateIn();
		}
		else if (view is WelcomeView)
		{
			Motion.FadeIn(view, 400);
		}
		else
		{
			Motion.EnterFromBottom(view, Math.Max(400, _root.ActualHeight));
		}
	}

	public void CloseFull()
	{
		if (_fullStack.Count == 0)
		{
			return;
		}
		FrameworkElement top = _fullStack[^1];
		_fullStack.RemoveAt(_fullStack.Count - 1);
		(top as IClosingView)?.OnClosed();
		top.IsHitTestVisible = false;
		Action remove = () => _full.Children.Remove(top);
		if (top is Sheet sheet)
		{
			sheet.AnimateOut(remove);
		}
		else if (top is WelcomeView)
		{
			Motion.FadeOut(top, remove, 300);
		}
		else
		{
			Motion.ExitToBottom(top, Math.Max(400, _root.ActualHeight), remove);
		}
	}

	public void OpenNowPlaying()
	{
		if (_playback.CurrentTrack != null && !_fullStack.Any(v => v is NowPlayingView))
		{
			OpenFull(new NowPlayingView());
		}
	}

	/// <summary>Menu "⋮" de uma música (folha que sobe de baixo).</summary>
	public void ShowTrackMenu(Track track) => OpenFull(new TrackMenu(track));

	/// <summary>Voltar do Android: fecha a tela de cima; nas abas, volta ao Início; no Início, deixa o sistema sair.</summary>
	private bool Back()
	{
		if (_fullStack.Count > 0)
		{
			if (_fullStack[^1] is WelcomeView)
			{
				return false;
			}
			CloseFull();
			return true;
		}
		if (_stack.Count > 0)
		{
			Pop();
			return true;
		}
		if (_tab != 0)
		{
			SelectTab(0);
			return true;
		}
		return false;
	}

	public void ShowError(string message)
	{
		YtMusic.App.App.Diagnose("Erro ao tocar: " + message);
		_errorText.Text = "Não deu para tocar esta música. " + message;
		if (_errorBar.Visibility != Visibility.Visible)
		{
			_errorBar.Visibility = Visibility.Visible;
			Motion.EnterFromBottom(_errorBar, 40);
		}
	}

	private void BuildMiniPlayer()
	{
		var card = new Grid
		{
			Background = Ui.Brush("RaisedBrush"),
			CornerRadius = new CornerRadius(24),
			Padding = new Thickness(10, 0, 8, 0),
			ColumnSpacing = 12,
		};
		card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		_miniArt.VerticalAlignment = VerticalAlignment.Center;
		card.Children.Add(_miniArt);
		var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
		text.Children.Add(_miniTitle);
		text.Children.Add(_miniArtist);
		Grid.SetColumn(text, 1);
		card.Children.Add(text);
		Button play = Ui.PlayButton(() => _ = _playback.TogglePlayPauseAsync(), 44);
		play.Content = _miniPlay;
		play.VerticalAlignment = VerticalAlignment.Center;
		Grid.SetColumn(play, 2);
		card.Children.Add(play);
		Button next = Ui.IconButton(Ui.Next, () => _ = _playback.NextAsync());
		Grid.SetColumn(next, 3);
		card.Children.Add(next);
		// progresso fininho na cor principal, na borda de baixo
		var track = new Grid { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 18, 0), CornerRadius = new CornerRadius(1.5), Background = Ui.Brush("SelectedBrush") };
		track.Children.Add(_miniFill);
		track.SizeChanged += (_, _) => ShowProgress();
		Grid.SetColumnSpan(track, 4);
		card.Children.Add(track);
		card.Margin = new Thickness(0);
		// tocar no cartão (fora dos botões) abre o Tocando agora
		card.Tapped += (_, e) =>
		{
			if (e.OriginalSource is DependencyObject source && IsInside(source, play, next))
			{
				return;
			}
			OpenNowPlaying();
		};
		_mini.Children.Add(card);
	}

	private static bool IsInside(DependencyObject source, params UIElement[] parents)
	{
		for (DependencyObject? node = source; node != null; node = VisualTreeHelper.GetParent(node))
		{
			if (parents.Contains(node))
			{
				return true;
			}
		}
		return false;
	}

	private FrameworkElement BuildTabBar()
	{
		// barra de navegação do Material 3: sem linha em cima, pílula atrás do ícone ativo
		var bar = new Grid
		{
			Height = 80,
			Background = Ui.Brush("SurfaceBrush"),
		};
		string[] names = { "Início", "Buscar", "Biblioteca" };
		string[] glyphs = { Ui.Home, Ui.Search, Ui.Library };
		for (int i = 0; i < 3; i++)
		{
			int index = i;
			bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			var item = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
			_tabPills[i] = new Border { Width = 64, Height = 32, CornerRadius = new CornerRadius(16), Child = Ui.Icon(glyphs[i], 22, "TextSecondaryBrush") };
			item.Children.Add(_tabPills[i]);
			TextBlock label = Ui.Text(names[i], "LabelMd", "TextSecondaryBrush");
			label.FontSize = 12;
			label.HorizontalAlignment = HorizontalAlignment.Center;
			item.Children.Add(label);
			_tabButtons[i] = item;
			Button button = Ui.Tap(item, () => SelectTab(index));
			button.VerticalAlignment = VerticalAlignment.Stretch;
			button.HorizontalContentAlignment = HorizontalAlignment.Center;
			Grid.SetColumn(button, i);
			bar.Children.Add(button);
		}
		return bar;
	}

	private void ShowCurrent()
	{
		Track? track = _playback.CurrentTrack;
		bool appearing = track != null && _mini.Visibility == Visibility.Collapsed;
		_mini.Visibility = track == null ? Visibility.Collapsed : Visibility.Visible;
		if (track == null)
		{
			return;
		}
		if (appearing)
		{
			Motion.EnterFromBottom(_mini, 80);
		}
		else
		{
			Motion.FadeIn(_miniArt, 300);
		}
		_errorBar.Visibility = Visibility.Collapsed;
		_miniTitle.Text = track.Title;
		_miniArtist.Text = track.Artist;
		_miniArt.Child = Ui.Cover(track.ArtworkUrl, 48, 14);
		ShowProgress();
	}

	private void ShowProgress()
	{
		double total = _playback.Player.Duration.TotalSeconds;
		double fraction = total > 0 ? Math.Clamp(_playback.Player.Position.TotalSeconds / total, 0, 1) : 0;
		if (_miniFill.Parent is FrameworkElement track)
		{
			_miniFill.Width = track.ActualWidth * fraction;
		}
	}
}

/// <summary>Aba que quer saber quando volta a aparecer (para atualizar o que mostra).</summary>
public interface IShownView
{
	void OnShown();
}

/// <summary>Tela cheia que solta o que assinou quando é fechada.</summary>
public interface IClosingView
{
	void OnClosed();
}
