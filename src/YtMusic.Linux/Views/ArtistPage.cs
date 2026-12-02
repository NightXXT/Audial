using Microsoft.UI.Xaml.Navigation;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Services.Library;

namespace YtMusic.Linux.Views;

/// <summary>
/// Artista no estilo do Stitch: faixa grande com foto e halo, nome enorme, ouvintes, Tocar/Aleatório, Populares e Álbuns.
/// Usa só o catálogo público (busca de músicas e álbuns pelo nome + a página do artista para números e biografia).
/// </summary>
public sealed partial class ArtistPage : Page
{
	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();
	private readonly YouTubeMusicLibraryProvider _music = App.Services.GetRequiredService<YouTubeMusicLibraryProvider>();
	private readonly CancellationTokenSource _work = new();
	private List<Track> _popular = new();

	public ArtistPage()
	{
		Unloaded += (_, _) => _work.Cancel();
	}

	protected override async void OnNavigatedTo(NavigationEventArgs e)
	{
		base.OnNavigatedTo(e);
		if (e.Parameter is not ChannelSummary artist)
		{
			return;
		}
		var page = new StackPanel { Padding = new Thickness(32, 28, 32, 32), Spacing = 32 };
		var numbers = Ui.Text("", "Body");
		var about = new TextBlock { Style = (Style)Application.Current.Resources["Body"], TextWrapping = TextWrapping.Wrap, MaxLines = 3, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
		page.Children.Add(Hero(artist, numbers, about));
		var popular = new StackPanel { Spacing = 8 };
		popular.Children.Add(Ui.Text("Populares", "Section"));
		popular.Children.Add(Ui.Text("Carregando…", "Body"));
		page.Children.Add(popular);
		var albums = new StackPanel();
		page.Children.Add(albums);
		Content = new ScrollViewer { Content = page };

		try
		{
			Task<SearchResults> tracksTask = _music.SearchAsync(artist.Title, SearchKind.Tracks, _work.Token);
			Task<SearchResults> albumsTask = _music.SearchAsync(artist.Title, SearchKind.Albums, _work.Token);
			Task<ArtistInfo?> infoTask = _music.GetArtistInfoAsync(artist.Id, artist.Title, _work.Token);
			SearchResults tracks = await tracksTask;
			_popular = tracks.Tracks.Where(t => t.Artist.Contains(artist.Title, StringComparison.CurrentCultureIgnoreCase)).Take(10).ToList();
			if (_popular.Count == 0)
			{
				_popular = tracks.Tracks.Take(10).ToList();
			}
			popular.Children.RemoveAt(1);
			for (int i = 0; i < _popular.Count; i++)
			{
				int index = i;
				popular.Children.Add(Ui.RowButton(Ui.TrackRow(_popular[i], i + 1, _popular[i].Id == _playback.CurrentTrack?.Id), () => _playback.PlayQueueAsync(_popular, index)));
			}
			SearchResults found = await albumsTask;
			if (found.Playlists.Count > 0)
			{
				albums.Children.Add(Ui.CardGrid("Álbuns", null, found.Playlists.Select(p =>
					Ui.Card(p.Title, "Álbum", p.ArtworkUrl, false, () => MainPage.Current.Navigate("playlist", new PlaylistView(p, "Álbum"))))));
			}
			ArtistInfo? info = await infoTask;
			if (info != null)
			{
				numbers.Text = string.Join("  •  ", new[] { info.MonthlyListeners, info.Subscribers }.Where(s => !string.IsNullOrWhiteSpace(s)));
				about.Text = info.Description ?? "";
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose($"Artista {artist.Title}: {ex.Message}");
			if (popular.Children.Count > 1 && popular.Children[1] is TextBlock wait)
			{
				wait.Text = "Não deu para carregar o artista agora.";
			}
		}
	}

	private UIElement Hero(ChannelSummary artist, TextBlock numbers, TextBlock about)
	{
		var glow = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x4D, 0xF4, 0x3F, 0x5E), Offset = 0 });
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x33, 0x8B, 0x5C, 0xF6), Offset = 0.5 });
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x14, 0x16, 0x1D), Offset = 1 });
		var hero = new Grid { Background = glow, CornerRadius = new CornerRadius(28), Padding = new Thickness(36), ColumnSpacing = 36 };
		hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		hero.Children.Add(Ui.Cover(artist.ArtworkUrl, 220, 110));
		var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 10 };
		TextBlock kind = Ui.Text("ARTISTA", "Caps");
		kind.Foreground = Ui.Brush("AccentLightBrush");
		info.Children.Add(kind);
		TextBlock name = Ui.Text(artist.Title, "Display");
		name.FontSize = 56;
		name.TextTrimming = TextTrimming.CharacterEllipsis;
		info.Children.Add(name);
		info.Children.Add(numbers);
		info.Children.Add(about);
		var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 8, 0, 0) };
		var play = new Button { Style = (Style)Application.Current.Resources["PrimaryPill"], Content = "Tocar", Padding = new Thickness(26, 10, 26, 10) };
		play.Click += async (_, _) =>
		{
			if (_popular.Count > 0)
			{
				_playback.Shuffle = false;
				await _playback.PlayQueueAsync(_popular, 0);
			}
		};
		var shuffle = new Button { Style = (Style)Application.Current.Resources["SecondaryPill"], Content = "Aleatório", Padding = new Thickness(22, 10, 22, 10) };
		shuffle.Click += async (_, _) =>
		{
			if (_popular.Count > 0)
			{
				_playback.Shuffle = true;
				await _playback.PlayQueueAsync(_popular, Random.Shared.Next(_popular.Count));
			}
		};
		buttons.Children.Add(play);
		buttons.Children.Add(shuffle);
		info.Children.Add(buttons);
		Grid.SetColumn(info, 1);
		hero.Children.Add(info);
		return hero;
	}
}
