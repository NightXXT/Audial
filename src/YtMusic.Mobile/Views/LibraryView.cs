using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Mobile.Controls;
using YtMusic.Mobile.Platform;
using YtMusic.Services.Settings;

namespace YtMusic.Mobile.Views;

/// <summary>
/// Biblioteca do Stitch: chips (Playlists, Álbuns, Artistas, Curtidas), "Ordenar" e grade/lista. Tudo fica no aparelho:
/// Curtidas (coração), playlists criadas no Audial, e álbuns/artistas tirados do que foi curtido e ouvido.
/// </summary>
public sealed class LibraryView : UserControl, IShownView
{
	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();

	private readonly Likes _likes = App.Services.GetRequiredService<Likes>();

	private readonly LocalPlaylistStore _playlists = App.Services.GetRequiredService<LocalPlaylistStore>();

	private readonly ListeningHistory _history = App.Services.GetRequiredService<ListeningHistory>();

	private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(16, 0, 16, 0) };

	private readonly StackPanel _body = new() { Spacing = 4, Padding = new Thickness(16, 0, 16, 24) };

	private readonly TextBlock _sortLabel = Ui.Text("", "LabelMd");

	private readonly FontIcon _viewIcon = Ui.Icon(Ui.GridView, 18);

	private string _tab = "playlists";

	private bool _recentFirst = true;

	private bool _grid;

	public LibraryView()
	{
		var chipsScroll = new ScrollViewer
		{
			Content = _chips,
			HorizontalScrollMode = ScrollMode.Enabled,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
			VerticalScrollMode = ScrollMode.Disabled,
			VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
		};

		var tools = new Grid { Padding = new Thickness(8, 8, 8, 8) };
		tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		var sort = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(8, 0, 8, 0) };
		sort.Children.Add(Ui.Icon(Ui.Sort, 16, "TextSecondaryBrush"));
		sort.Children.Add(_sortLabel);
		Button sortButton = Ui.Tap(sort, () =>
		{
			_recentFirst = !_recentFirst;
			Render();
		});
		sortButton.HorizontalAlignment = HorizontalAlignment.Left;
		sortButton.MinHeight = 48;
		tools.Children.Add(sortButton);
		Button view = Ui.IconButton(Ui.GridView, () =>
		{
			_grid = !_grid;
			Render();
		});
		view.Content = _viewIcon;
		Grid.SetColumn(view, 1);
		tools.Children.Add(view);

		var layout = new Grid();
		layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		layout.Children.Add(Ui.Header("Biblioteca"));
		Grid.SetRow(chipsScroll, 1);
		layout.Children.Add(chipsScroll);
		Grid.SetRow(tools, 2);
		layout.Children.Add(tools);
		var scroll = new ScrollViewer { Content = _body };
		Grid.SetRow(scroll, 3);
		layout.Children.Add(scroll);
		Content = layout;

		_likes.Changed += () => MainPage.Current?.OnUi(Render);
		_playlists.Changed += (_, _) => MainPage.Current?.OnUi(Render);
		Render();
	}

	public void OnShown() => Render();

	private record Item(string Title, string Subtitle, string? Artwork, Action Open, Action? More = null);

	private void Render()
	{
		RenderBody();
		Motion.Stagger(_body);
	}

	private void RenderBody()
	{
		_chips.Children.Clear();
		foreach ((string key, string name) in new[] { ("playlists", "Playlists"), ("albums", "Álbuns"), ("artists", "Artistas"), ("liked", "Curtidas") })
		{
			_chips.Children.Add(Ui.Pill(name, () =>
			{
				_tab = key;
				Render();
			}, _tab == key));
		}
		_sortLabel.Text = _recentFirst ? "Ordenar: Recentes" : "Ordenar: A–Z";
		_viewIcon.Glyph = _grid ? Ui.ListView : Ui.GridView;
		_body.Children.Clear();

		List<Item> items = _tab switch
		{
			"liked" => _likes.Items.Select((t, i) => new Item(t.Title, t.Artist, t.ArtworkUrl, () => _ = _playback.PlayQueueAsync(_likes.Items.ToList(), i), () => MainPage.Current.ShowTrackMenu(t))).ToList(),
			"albums" => Known().Where(t => !string.IsNullOrWhiteSpace(t.Album)).GroupBy(t => (t.Album!, t.Artist))
				.Select(g => new Item(g.Key.Item1, $"Álbum • {g.Key.Artist}", g.First().ArtworkUrl, () => MainPage.Current.SearchFor($"{g.Key.Item1} {g.Key.Artist}"))).ToList(),
			"artists" => Known().GroupBy(t => t.Artist.Split(',')[0].Trim())
				.Select(g => new Item(g.Key, $"Artista • {Ui.Songs(g.Count())} ouvidas", g.First().ArtworkUrl, () => MainPage.Current.SearchFor(g.Key))).ToList(),
			_ => Playlists(),
		};
		if (!_recentFirst)
		{
			items = items.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
		}

		if (items.Count == 0)
		{
			_body.Children.Add(_tab switch
			{
				"liked" => Ui.Notice(Ui.Heart, "Suas músicas curtidas aparecem aqui",
					"Toque no coração em qualquer música para salvar na sua coleção sem precisar criar conta.", "Explorar músicas", () => MainPage.Current.SelectTab(1)),
				"playlists" => Ui.Notice(Ui.Library, "Nenhuma playlist ainda",
					"No menu ⋮ de uma música, escolha \"Adicionar à playlist\" para criar a primeira.", "Explorar músicas", () => MainPage.Current.SelectTab(1)),
				_ => Ui.Notice(Ui.Library, "Nada por aqui ainda", "Os álbuns e artistas que você ouvir e curtir aparecem aqui.", "Explorar músicas", () => MainPage.Current.SelectTab(1)),
			});
			return;
		}

		if (_grid)
		{
			var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
			grid.ColumnDefinitions.Add(new ColumnDefinition());
			grid.ColumnDefinitions.Add(new ColumnDefinition());
			for (int i = 0; i < items.Count; i++)
			{
				if (i % 2 == 0)
				{
					grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
				}
				Item item = items[i];
				var panel = new StackPanel { Spacing = 8 };
				var cover = new Grid();
				cover.Children.Add(new Border { Background = Ui.Brush("RaisedBrush"), CornerRadius = new CornerRadius(14) });
				Border art = Ui.Cover(item.Artwork, 160, 14);
				art.Width = double.NaN;
				art.Height = double.NaN;
				cover.Children.Add(art);
				cover.SizeChanged += (s, e) => ((Grid)s).Height = e.NewSize.Width;
				panel.Children.Add(cover);
				panel.Children.Add(Ui.Text(item.Title, "Title"));
				panel.Children.Add(Ui.Text(item.Subtitle, "BodySm"));
				Button button = Ui.Tap(panel, item.Open);
				Grid.SetRow(button, i / 2);
				Grid.SetColumn(button, i % 2);
				grid.Children.Add(button);
			}
			_body.Children.Add(grid);
			return;
		}
		foreach (Item item in items)
		{
			_body.Children.Add(Ui.TrackRow(new Track(item.Title, item.Title, item.Subtitle, null, null, item.Artwork), item.Open, item.More));
		}
	}

	/// <summary>Músicas que o aparelho conhece: curtidas e histórico, sem repetir.</summary>
	private IEnumerable<Track> Known() => _likes.Items.Concat(_history.Items).GroupBy(t => t.Id).Select(g => g.First());

	private List<Item> Playlists()
	{
		var items = new List<Item>();
		if (_likes.Items.Count > 0)
		{
			items.Add(new Item("Músicas curtidas", "Playlist • " + Ui.Songs(_likes.Items.Count), _likes.Items[0].ArtworkUrl,
				() => MainPage.Current.Push(new PlaylistView(new PlaylistSummary("liked", "Músicas curtidas", _likes.Items.Count, _likes.Items[0].ArtworkUrl), tracks: _likes.Items))));
		}
		IEnumerable<LocalPlaylist> mine = _recentFirst ? _playlists.All.OrderByDescending(p => p.Updated) : _playlists.All;
		foreach (LocalPlaylist playlist in mine)
		{
			LocalPlaylist p = playlist;
			items.Add(new Item(p.Title, "Playlist • " + Ui.Songs(p.Tracks.Count), p.ArtworkUrl,
				() => MainPage.Current.Push(new PlaylistView(new PlaylistSummary(p.Id, p.Title, p.Tracks.Count, p.ArtworkUrl), tracks: p.Tracks)),
				() => MainPage.Current.OpenFull(new PlaylistMenu(p))));
		}
		return items;
	}
}
