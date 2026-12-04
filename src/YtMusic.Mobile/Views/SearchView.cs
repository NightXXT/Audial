using System.ComponentModel;
using System.Text.Json;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Mobile.Controls;
using YtMusic.Presentation.ViewModels;
using YtMusic.Services;

namespace YtMusic.Mobile.Views;

/// <summary>
/// Buscar do Stitch: campo grande em pílula, chips (Tudo, Músicas, Álbuns, Artistas, Playlists), "Melhor resultado"
/// e a lista de músicas com "⋮". Antes de buscar: buscas recentes e gêneros.
/// </summary>
public sealed class SearchView : UserControl, IShownView
{
	private static readonly (string Name, string Query, string Brush, string Text)[] Genres =
	{
		("MPB & Pop", "MPB", "AccentDarkBrush", "WhiteBrush"),
		("Eletrônica", "música eletrônica", "VioletBrush", "OnTertiaryBrush"),
		("Lo-Fi & Foco", "lofi", "PrimaryContainerBrush", "OnPrimaryContainerBrush"),
		("Samba & Pagode", "pagode", "SecondaryContainerBrush", "OnSecondaryContainerBrush"),
		("Sertanejo", "sertanejo", "RaisedBrush", "TextPrimaryBrush"),
		("Funk", "funk", "SelectedBrush", "TextPrimaryBrush"),
	};

	private readonly SearchViewModel _vm = App.Services.GetRequiredService<SearchViewModel>();

	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();

	private readonly TextBox _box = new()
	{
		PlaceholderText = "Músicas, artistas, álbuns ou link",
		MinHeight = 56,
		Padding = new Thickness(52, 16, 48, 16),
		CornerRadius = new CornerRadius(28),
		BorderThickness = new Thickness(0),
		VerticalContentAlignment = VerticalAlignment.Center,
	};

	private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(16, 0, 16, 0) };

	private readonly ScrollViewer _chipsScroll = new();

	private readonly StackPanel _body = new() { Spacing = 24, Padding = new Thickness(16, 4, 16, 24) };

	private readonly string _recentPath = Path.Combine(AppPaths.DataDirectory, "recent-searches.json");

	private List<string> _recent = new();

	private string _chip = "all";

	private bool _searched;

	private bool _vmSearched;

	public SearchView()
	{
		try
		{
			if (File.Exists(_recentPath))
			{
				_recent = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_recentPath)) ?? new();
			}
		}
		catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
		{
		}
		_vm.PropertyChanged += OnVmChanged;

		var field = new Grid { Margin = new Thickness(16, 0, 16, 12) };
		_box.Background = Ui.Brush("RaisedBrush");
		_box.BorderBrush = Ui.Brush("StrokeBrush");
		_box.KeyDown += (_, e) =>
		{
			if (e.Key == Windows.System.VirtualKey.Enter)
			{
				Search(_box.Text);
			}
		};
		_box.TextChanged += (_, _) =>
		{
			if (_box.Text.Length == 0 && _searched)
			{
				_searched = false;
				Render();
			}
		};
		field.Children.Add(_box);
		FontIcon glass = Ui.Icon(Ui.Search, 18, "TextSecondaryBrush");
		glass.HorizontalAlignment = HorizontalAlignment.Left;
		glass.Margin = new Thickness(16, 0, 0, 0);
		glass.IsHitTestVisible = false;
		field.Children.Add(glass);
		Button clear = Ui.IconButton(Ui.Close, () =>
		{
			_box.Text = "";
			_box.Focus(FocusState.Programmatic);
		}, 16, "TextSecondaryBrush");
		clear.HorizontalAlignment = HorizontalAlignment.Right;
		field.Children.Add(clear);

		_chipsScroll.Content = _chips;
		_chipsScroll.HorizontalScrollMode = ScrollMode.Enabled;
		_chipsScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
		_chipsScroll.VerticalScrollMode = ScrollMode.Disabled;
		_chipsScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
		_chipsScroll.Margin = new Thickness(0, 0, 0, 8);

		var layout = new Grid();
		layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		layout.Children.Add(Ui.Header("Buscar"));
		Grid.SetRow(field, 1);
		layout.Children.Add(field);
		Grid.SetRow(_chipsScroll, 2);
		layout.Children.Add(_chipsScroll);
		var scroll = new ScrollViewer { Content = _body };
		Grid.SetRow(scroll, 3);
		layout.Children.Add(scroll);
		Content = layout;
		Render();
	}

	public void OnShown()
	{
	}

	public void Search(string text)
	{
		string query = text.Trim();
		if (query.Length == 0)
		{
			return;
		}
		_box.Text = query;
		_searched = true;
		_recent = new[] { query }.Concat(_recent.Where(q => !string.Equals(q, query, StringComparison.OrdinalIgnoreCase))).Take(8).ToList();
		SaveRecent();
		_vm.Query = query;
		Apply();
	}

	/// <summary>Aplica o chip escolhido e busca (o view model já busca de novo quando a seleção muda).</summary>
	private void Apply()
	{
		YtMusic.App.App.Diagnose($"Buscar \"{_vm.Query}\" ({_chip})");
		switch (_chip)
		{
			case "tracks":
				_vm.SelectKind(SearchKind.Tracks);
				break;
			case "albums":
				_vm.SelectKind(SearchKind.Albums);
				break;
			case "artists":
				_vm.SelectKind(SearchKind.Artists);
				break;
			case "playlists":
				_vm.SelectKind(SearchKind.Playlists);
				break;
			default:
				_vm.SelectAll();
				break;
		}
		// a seleção só busca de novo depois da primeira busca; a primeira vai pelo comando
		if (!_vmSearched)
		{
			_vmSearched = true;
			_ = _vm.SearchCommand.ExecuteAsync(null);
		}
	}

	private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(SearchViewModel.State) or nameof(SearchViewModel.Best))
		{
			MainPage.Current?.OnUi(Render);
		}
	}

	private void SaveRecent()
	{
		try
		{
			Directory.CreateDirectory(AppPaths.DataDirectory);
			File.WriteAllText(_recentPath, JsonSerializer.Serialize(_recent));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	private void Render()
	{
		RenderChips();
		_body.Children.Clear();
		if (!_searched)
		{
			RenderEmpty();
			return;
		}
		if (_vm.IsLoading)
		{
			_body.Children.Add(Ui.SkeletonRows(6));
			return;
		}
		if (_vm.State == ViewState.Error)
		{
			_body.Children.Add(Ui.Notice(Ui.Search, "Sem conexão", string.IsNullOrEmpty(_vm.StateMessage) ? "Tente de novo quando a internet voltar." : _vm.StateMessage,
				"Tentar de novo", Apply));
			return;
		}
		bool any = false;
		if (_vm.ShowAll || _chip == "all")
		{
			if (_vm.Best is PlaylistSummary best)
			{
				_body.Children.Add(Group("Melhor resultado", BestCard(best)));
				any = true;
			}
			IReadOnlyList<Track> tracks = _vm.Tracks.Count > 0 ? _vm.Tracks.ToList() : _vm.TopTracks.ToList();
			if (tracks.Count > 0)
			{
				_body.Children.Add(Group("Músicas", TrackList(tracks)));
				any = true;
			}
			if (_vm.Channels.Count > 0)
			{
				_body.Children.Add(Group("Artistas", Ui.Row(_vm.Channels.Take(10).Select(c => (UIElement)Ui.SquareCard(c.Title, "Artista", c.ArtworkUrl, () => Search(c.Title))))));
				any = true;
			}
			if (_vm.Playlists.Count > 1)
			{
				_body.Children.Add(Group("Álbuns e playlists", Ui.Row(_vm.Playlists.Skip(1).Take(10).Select(p => (UIElement)PlaylistCard(p)))));
				any = true;
			}
		}
		else if (_chip == "tracks" && _vm.Tracks.Count > 0)
		{
			_body.Children.Add(Group("Músicas", TrackList(_vm.Tracks.ToList())));
			any = true;
		}
		else if (_chip == "artists" && _vm.Channels.Count > 0)
		{
			var list = new StackPanel { Spacing = 4 };
			foreach (ChannelSummary channel in _vm.Channels)
			{
				list.Children.Add(Ui.TrackRow(new Track(channel.Id, channel.Title, "Artista", null, null, channel.ArtworkUrl), () => Search(channel.Title)));
			}
			_body.Children.Add(Group("Artistas", list));
			any = true;
		}
		else if (_chip is "albums" or "playlists" && _vm.Playlists.Count > 0)
		{
			var list = new StackPanel { Spacing = 4 };
			foreach (PlaylistSummary playlist in _vm.Playlists)
			{
				PlaylistSummary p = playlist;
				string sub = p.ItemCount is int n ? $"{(_chip == "albums" ? "Álbum" : "Playlist")} • " + Ui.Songs(n) : _chip == "albums" ? "Álbum" : "Playlist";
				list.Children.Add(Ui.TrackRow(new Track(p.Id, p.Title, sub, null, null, p.ArtworkUrl), () => MainPage.Current.Push(new PlaylistView(p))));
			}
			_body.Children.Add(Group(_chip == "albums" ? "Álbuns" : "Playlists", list));
			any = true;
		}
		if (!any)
		{
			_body.Children.Add(Ui.Notice(Ui.Search, "Nada encontrado", string.IsNullOrEmpty(_vm.StateMessage) ? "Tente outro nome ou confira a escrita." : _vm.StateMessage));
		}
		// resultados novos entram em cascata (redesenhos do mesmo resultado não repetem a animação)
		string shown = $"{_box.Text}|{_chip}|{_vm.Best?.Id}|{_vm.Tracks.Count}|{_vm.Playlists.Count}|{_vm.Channels.Count}";
		if (shown != _shown)
		{
			_shown = shown;
			Motion.Stagger(_body);
		}
	}

	private string? _shown;

	private void RenderChips()
	{
		_chipsScroll.Visibility = _searched ? Visibility.Visible : Visibility.Collapsed;
		_chips.Children.Clear();
		foreach ((string key, string name) in new[] { ("all", "Tudo"), ("tracks", "Músicas"), ("albums", "Álbuns"), ("artists", "Artistas"), ("playlists", "Playlists") })
		{
			_chips.Children.Add(Ui.Pill(name, () =>
			{
				if (_chip == key)
				{
					return;
				}
				_chip = key;
				Apply();
				Render();
			}, _chip == key));
		}
	}

	private void RenderEmpty()
	{
		if (_recent.Count > 0)
		{
			var wrap = new StackPanel { Spacing = 8 };
			foreach (string query in _recent)
			{
				string q = query;
				var chip = new Grid { ColumnSpacing = 4 };
				chip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
				chip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
				Button text = Ui.Tap(Ui.Text(q, "LabelMd"), () => Search(q));
				text.Padding = new Thickness(16, 0, 0, 0);
				chip.Children.Add(text);
				Button remove = Ui.IconButton(Ui.Close, () =>
				{
					_recent.Remove(q);
					SaveRecent();
					Render();
				}, 12, "TextSecondaryBrush", 40);
				Grid.SetColumn(remove, 1);
				chip.Children.Add(remove);
				wrap.Children.Add(new Border
				{
					Child = chip,
					MinHeight = 44,
					CornerRadius = new CornerRadius(22),
					Background = Ui.Brush("RaisedBrush"),
					BorderBrush = Ui.Brush("StrokeBrush"),
					BorderThickness = new Thickness(0),
					HorizontalAlignment = HorizontalAlignment.Left,
				});
			}
			_body.Children.Add(Group("Buscas recentes", wrap));
		}
		var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
		grid.ColumnDefinitions.Add(new ColumnDefinition());
		grid.ColumnDefinitions.Add(new ColumnDefinition());
		for (int i = 0; i < Genres.Length; i++)
		{
			(string name, string query, string brush, string text) = Genres[i];
			if (i % 2 == 0)
			{
				grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			}
			TextBlock label = Ui.Text(name, "Title", text);
			label.VerticalAlignment = VerticalAlignment.Bottom;
			var tile = new Border
			{
				Height = 96,
				Padding = new Thickness(16),
				CornerRadius = new CornerRadius(28),
				Background = Ui.Brush(brush),
				BorderBrush = Ui.Brush("StrokeBrush"),
				BorderThickness = new Thickness(0),
				Child = label,
			};
			Button button = Ui.Tap(tile, () => Search(query));
			Grid.SetRow(button, i / 2);
			Grid.SetColumn(button, i % 2);
			grid.Children.Add(button);
		}
		_body.Children.Add(Group("Explorar gêneros", grid));
	}

	private UIElement BestCard(PlaylistSummary best)
	{
		var grid = new Grid { ColumnSpacing = 12 };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.Children.Add(Ui.Cover(best.ArtworkUrl, 72, 14));
		var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
		text.Children.Add(Ui.Text(best.Title, "HeadlineMd"));
		text.Children.Add(Ui.Text(best.ItemCount is int n ? Ui.Songs(n) : "Álbum ou playlist", "BodySm"));
		Grid.SetColumn(text, 1);
		grid.Children.Add(text);
		Button play = Ui.PlayButton(() => MainPage.Current.Push(new PlaylistView(best, playNow: true)));
		Grid.SetColumn(play, 2);
		grid.Children.Add(play);
		var layers = new Grid();
		layers.Children.Add(Ui.CornerGlow());
		layers.Children.Add(grid);
		return Ui.Tap(Ui.Card(layers, padding: 16), () => MainPage.Current.Push(new PlaylistView(best)));
	}

	private static Button PlaylistCard(PlaylistSummary p) =>
		Ui.SquareCard(p.Title, p.ItemCount is int n ? Ui.Songs(n) : "Álbum ou playlist", p.ArtworkUrl, () => MainPage.Current.Push(new PlaylistView(p)));

	private StackPanel TrackList(IReadOnlyList<Track> tracks)
	{
		var list = new StackPanel { Spacing = 4 };
		for (int i = 0; i < tracks.Count; i++)
		{
			int index = i;
			Track track = tracks[i];
			list.Children.Add(Ui.TrackRow(track, () => _ = PlayAsync(tracks, index), () => MainPage.Current.ShowTrackMenu(track),
				_playback.CurrentTrack?.Id == track.Id));
		}
		return list;
	}

	private async Task PlayAsync(IReadOnlyList<Track> tracks, int index)
	{
		try
		{
			await _playback.PlayQueueAsync(tracks.ToList(), index, new PlaySource(PlaySourceKind.Search, _vm.Query));
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose("Tocar falhou: " + ex);
			MainPage.Current.ShowError(ex.Message);
		}
		Render();
	}

	private static StackPanel Group(string title, UIElement content)
	{
		var panel = new StackPanel { Spacing = 12 };
		panel.Children.Add(Ui.Section(title));
		panel.Children.Add(content);
		return panel;
	}
}
