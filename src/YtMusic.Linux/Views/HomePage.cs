using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Services.Library;
using YtMusic.Services.Settings;

namespace YtMusic.Linux.Views;

/// <summary>
/// Início: saudação, faixa grande "Continuar ouvindo", "Feito pra você" (a página inicial pública do catálogo)
/// e "Tocadas recentemente" (o histórico deste computador).
/// </summary>
public sealed partial class HomePage : Page
{
	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();
	private readonly YouTubeMusicLibraryProvider _music = App.Services.GetRequiredService<YouTubeMusicLibraryProvider>();
	private readonly ListeningHistory _history = App.Services.GetRequiredService<ListeningHistory>();
	private readonly StackPanel _page = new() { Padding = new Thickness(32, 28, 32, 32), Spacing = 36 };
	private readonly StackPanel _hero = new();
	private readonly StackPanel _forYou = new();
	private readonly CancellationTokenSource _work = new();
	private static IReadOnlyList<PlaylistSummary>? _home;

	public HomePage()
	{
		int hour = DateTime.Now.Hour;
		string hello = hour < 5 ? "Boa madrugada" : hour < 12 ? "Bom dia" : hour < 18 ? "Boa tarde" : "Boa noite";
		var head = new StackPanel { Spacing = 6 };
		head.Children.Add(Ui.Text(hello, "Display"));
		head.Children.Add(Ui.Text("O que vai tocar agora?", "Body"));
		_page.Children.Add(head);
		_page.Children.Add(_hero);
		_page.Children.Add(_forYou);
		Content = new ScrollViewer { Content = _page };
		_playback.CurrentTrackChanged += OnTrack;
		Unloaded += (_, _) =>
		{
			_playback.CurrentTrackChanged -= OnTrack;
			_work.Cancel();
		};
		ShowHero();
		ShowRecent();
		_ = LoadHomeAsync();
	}

	private void OnTrack(object? sender, EventArgs e) => ShowHero();

	private void ShowHero()
	{
		_hero.Children.Clear();
		Track? track = _playback.CurrentTrack ?? _history.Items.FirstOrDefault();
		if (track == null)
		{
			return;
		}
		bool playing = _playback.CurrentTrack != null;
		var glow = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x4D, 0xF4, 0x3F, 0x5E), Offset = 0 });
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x29, 0x8B, 0x5C, 0xF6), Offset = 0.5 });
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x1E, 0x20, 0x29), Offset = 1 });
		var card = new Grid { Background = glow, CornerRadius = new CornerRadius(28), Padding = new Thickness(28), ColumnSpacing = 28 };
		card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		card.Children.Add(Ui.Cover(track.ArtworkUrl, 160, 18));
		var info = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
		TextBlock caps = Ui.Text(playing ? "TOCANDO AGORA" : "CONTINUAR OUVINDO", "Caps");
		caps.Foreground = Ui.Brush("AccentLightBrush");
		info.Children.Add(caps);
		TextBlock title = Ui.Text(track.Title, "Headline");
		title.FontSize = 34;
		title.TextTrimming = TextTrimming.CharacterEllipsis;
		info.Children.Add(title);
		info.Children.Add(Ui.Text(track.Artist, "Body"));
		var button = new Button { Style = (Style)Application.Current.Resources["PrimaryPill"], Content = playing ? "Abrir Tocando agora" : "Continuar", Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(24, 10, 24, 10) };
		button.Click += async (_, _) =>
		{
			if (playing)
			{
				MainPage.Current.Navigate("nowplaying");
			}
			else
			{
				await _playback.PlayQueueAsync(_history.Items.ToList(), 0);
			}
		};
		info.Children.Add(button);
		Grid.SetColumn(info, 1);
		card.Children.Add(info);
		_hero.Children.Add(card);
	}

	private void ShowRecent()
	{
		List<Track> recent = _history.Items.Take(12).ToList();
		if (recent.Count == 0)
		{
			return;
		}
		var list = new StackPanel { Spacing = 4 };
		list.Children.Add(Ui.Text("Tocadas recentemente", "Section"));
		for (int i = 0; i < Math.Min(6, recent.Count); i++)
		{
			int index = i;
			list.Children.Add(Ui.RowButton(Ui.TrackRow(recent[i], null, false), () => _playback.PlayQueueAsync(recent, index)));
		}
		_page.Children.Add(list);
	}

	private async Task LoadHomeAsync()
	{
		if (_home == null)
		{
			_forYou.Children.Add(Ui.Skeleton(4, 0));
			try
			{
				_home = (await _music.GetHomeAsync(null, _work.Token)).Items;
			}
			catch (OperationCanceledException)
			{
				return;
			}
			catch (Exception ex)
			{
				YtMusic.App.App.Diagnose("Início: " + ex.Message);
				_forYou.Children.Clear();
				_forYou.Children.Add(MainPage.OfflineHint());
				return;
			}
		}
		_forYou.Children.Clear();
		if (_home.Count > 0)
		{
			_forYou.Children.Add(Ui.CardGrid("Feito pra você", "PARA DESCOBRIR", _home.Take(12).Select(p =>
				Ui.Card(p.Title, p.ItemCount is int n ? $"{n} músicas" : "Mix e playlists", p.ArtworkUrl, false,
					() => MainPage.Current.Navigate("playlist", new PlaylistView(p, "Playlist"))))));
		}
	}
}
