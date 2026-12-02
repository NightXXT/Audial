using System.ComponentModel;
using Microsoft.UI.Xaml.Navigation;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;

namespace YtMusic.Linux.Views;

/// <summary>Tela Buscar do Stitch: filtros, Melhor resultado + Músicas, Álbuns e playlists relacionados.</summary>
public sealed partial class SearchPage : Page
{
	private static SearchViewModel? _vm;
	private readonly PlaybackCoordinator _playback;
	private string _chip = "all";

	public SearchPage()
	{
		InitializeComponent();
		_playback = App.Services.GetRequiredService<PlaybackCoordinator>();
		// a busca sobrevive à troca de tela (volta com os mesmos resultados)
		_vm ??= App.Services.GetRequiredService<SearchViewModel>();
		_vm.PropertyChanged += OnVmChanged;
		_playback.CurrentTrackChanged += OnTrackChanged;
		Unloaded += (_, _) =>
		{
			_vm.PropertyChanged -= OnVmChanged;
			_playback.CurrentTrackChanged -= OnTrackChanged;
		};
		_chip = _vm.ShowAll ? "all" : _vm.Kind.ToString();
		Render();
	}

	protected override async void OnNavigatedTo(NavigationEventArgs e)
	{
		base.OnNavigatedTo(e);
		if (e.Parameter is string query && query != "search" && _vm != null)
		{
			_vm.Query = query;
			_vm.SelectAll();
			_chip = "all";
			await _vm.SearchCommand.ExecuteAsync(null);
		}
	}

	private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is "State" or "StateMessage" or "IsLoading")
		{
			Render();
		}
	}

	private void OnTrackChanged(object? sender, EventArgs e) => Render();

	private async void OnChip(object sender, RoutedEventArgs e)
	{
		_chip = (string)((Button)sender).Tag;
		if (_chip == "all")
		{
			_vm!.SelectAll();
		}
		else
		{
			_vm!.SelectKind(Enum.Parse<SearchKind>(_chip));
		}
		Render();
		await Task.CompletedTask;
	}

	private void Render()
	{
		SearchViewModel vm = _vm!;
		foreach (Button chip in Chips.Children.OfType<Button>())
		{
			bool on = (string)chip.Tag == _chip;
			chip.Background = Ui.Brush(on ? "AccentBrush" : "RaisedBrush");
			chip.Foreground = on ? new SolidColorBrush(Microsoft.UI.Colors.White) : Ui.Brush("TextSecondaryBrush");
		}
		ResultsFor.Text = string.IsNullOrWhiteSpace(vm.Query) ? "" : $"Resultados para “{vm.Query.Trim()}”";

		bool content = vm.State == ViewState.Content;
		// carregando = blocos cinza no lugar dos resultados (como no Stitch), não uma rodinha
		StatePanel.Visibility = content || vm.IsLoading ? Visibility.Collapsed : Visibility.Visible;
		Loading.IsActive = false;
		Loading.Visibility = Visibility.Collapsed;
		StateIcon.Visibility = vm.IsLoading ? Visibility.Collapsed : Visibility.Visible;
		StateIcon.Glyph = vm.State == ViewState.Error ? "" : "";
		StateText.Text = vm.IsLoading ? "Buscando…" : vm.StateMessage;

		Results.Children.Clear();
		if (vm.IsLoading)
		{
			Results.Children.Add(Ui.Skeleton());
			return;
		}
		if (!content)
		{
			return;
		}
		if (vm.ShowAll)
		{
			RenderAll(vm);
		}
		else if (vm.ShowTracks)
		{
			Results.Children.Add(TrackList("Músicas", vm.Tracks.ToList(), int.MaxValue));
		}
		else if (vm.ShowChannels)
		{
			Results.Children.Add(Ui.CardGrid("Artistas", $"{vm.Channels.Count} RESULTADOS", vm.Channels.Select(ArtistCard)));
		}
		else
		{
			string kind = vm.Kind == SearchKind.Albums ? "Álbum" : "Playlist";
			Results.Children.Add(Ui.CardGrid(vm.Kind == SearchKind.Albums ? "Álbuns" : "Playlists", $"{vm.Playlists.Count} RESULTADOS",
				vm.Playlists.Select(p => PlaylistCard(p, kind))));
		}
	}

	private static Button PlaylistCard(PlaylistSummary p, string kind)
	{
		return Ui.Card(p.Title, p.ItemCount is int n ? $"{n} músicas" : kind, p.ArtworkUrl, false,
			() => MainPage.Current.Navigate("playlist", new PlaylistView(p, kind)));
	}

	private static Button ArtistCard(ChannelSummary c)
	{
		return Ui.Card(c.Title, "Artista", c.ArtworkUrl, true, () => MainPage.Current.Navigate("artist", c));
	}

	private void RenderAll(SearchViewModel vm)
	{
		List<Track> top = (vm.HasTopTracks ? vm.TopTracks : vm.Tracks).ToList();
		var columns = new Grid { ColumnSpacing = 32 };
		columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MaxWidth = 520 });
		columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });

		var best = new StackPanel { Spacing = 16 };
		best.Children.Add(Ui.Text("Melhor resultado", "Section"));
		best.Children.Add(BestCard(vm, top));
		columns.Children.Add(best);

		FrameworkElement list = TrackList("Músicas", top, 5);
		Grid.SetColumn(list, 1);
		columns.Children.Add(list);
		Results.Children.Add(columns);

		var related = vm.Channels.Select(ArtistCard).Concat(vm.Playlists.Select(p => PlaylistCard(p, "Álbum ou playlist"))).ToList();
		if (related.Count > 0)
		{
			Results.Children.Add(Ui.CardGrid("Artistas, álbuns e playlists", $"{related.Count} RESULTADOS", related));
		}
	}

	private FrameworkElement BestCard(SearchViewModel vm, List<Track> top)
	{
		string title = vm.Best?.Title ?? top.FirstOrDefault()?.Artist ?? "";
		string? art = vm.Best?.ArtworkUrl ?? top.FirstOrDefault()?.ArtworkUrl;
		string kind = vm.Best != null ? "Álbum" : "Artista";
		string detail = vm.Best?.ItemCount is int n ? $"{n} músicas" : vm.Best != null ? "" : $"{top.Count} músicas";

		var card = new Grid
		{
			Background = Ui.Brush("RaisedBrush"),
			BorderBrush = Ui.Brush("StrokeBrush"),
			BorderThickness = new Thickness(1),
			CornerRadius = new CornerRadius(24),
			Padding = new Thickness(28),
			RowSpacing = 20,
		};
		card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		// halo rosa/roxo atrás da capa
		var glow = new Microsoft.UI.Xaml.Shapes.Ellipse
		{
			Width = 300,
			Height = 300,
			Fill = Ui.Brush("GlowBrush"),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Margin = new Thickness(-90, -90, 0, 0),
			IsHitTestVisible = false,
		};
		Grid.SetRowSpan(glow, 2);
		card.Children.Add(glow);
		var cover = Ui.Cover(art, 160, 16);
		cover.HorizontalAlignment = HorizontalAlignment.Left;
		card.Children.Add(cover);

		var bottom = new Grid { ColumnSpacing = 16 };
		bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		var names = new StackPanel { Spacing = 6 };
		var meta = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
		meta.Children.Add(Rounded.Pill(new Border
		{
			Background = Ui.Brush("SelectedBrush"),
			CornerRadius = new CornerRadius(999),
			Padding = new Thickness(10, 3, 10, 3),
			Child = new TextBlock { Text = kind, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Ui.Brush("TextPrimaryBrush") },
		}));
		TextBlock detailText = Ui.Text(detail, "Body");
		detailText.VerticalAlignment = VerticalAlignment.Center;
		meta.Children.Add(detailText);
		names.Children.Add(meta);
		TextBlock big = Ui.Text(title, "Display");
		big.TextTrimming = TextTrimming.CharacterEllipsis;
		names.Children.Add(big);
		bottom.Children.Add(names);
		var play = new Button
		{
			Style = (Style)Application.Current.Resources["PrimaryPill"],
			Width = 60,
			Height = 60,
			Padding = new Thickness(0),
			VerticalAlignment = VerticalAlignment.Bottom,
			Content = Ui.Icon("", 22, "TextPrimaryBrush"),
		};
		((FontIcon)play.Content).Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
		play.Click += async (_, _) =>
		{
			if (top.Count > 0)
			{
				await _playback.PlayQueueAsync(top, 0);
			}
		};
		Grid.SetColumn(play, 1);
		bottom.Children.Add(play);
		Grid.SetRow(bottom, 1);
		card.Children.Add(bottom);
		return card;
	}

	private FrameworkElement TrackList(string header, List<Track> tracks, int max)
	{
		var panel = new StackPanel { Spacing = 10 };
		var head = new Grid();
		head.Children.Add(Ui.Text(header, "Section"));
		if (tracks.Count > max)
		{
			var all = new Button { Style = (Style)Application.Current.Resources["PlainButton"], Content = "Ver tudo", HorizontalAlignment = HorizontalAlignment.Right, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Ui.Brush("TextPrimaryBrush") };
			all.Click += (_, _) =>
			{
				_chip = "Tracks";
				_vm!.SelectKind(SearchKind.Tracks);
				Render();
			};
			head.Children.Add(all);
		}
		panel.Children.Add(head);
		string? playing = _playback.CurrentTrack?.Id;
		for (int i = 0; i < Math.Min(max, tracks.Count); i++)
		{
			Track track = tracks[i];
			int index = i;
			var row = new Button
			{
				Style = (Style)Application.Current.Resources["PlainButton"],
				Padding = new Thickness(0),
				CornerRadius = new CornerRadius(8),
				HorizontalAlignment = HorizontalAlignment.Stretch,
				HorizontalContentAlignment = HorizontalAlignment.Stretch,
				Content = Ui.TrackRow(track, i + 1, track.Id == playing),
			};
			row.Click += async (_, _) => await _playback.PlayQueueAsync(tracks, index);
			panel.Children.Add(row);
		}
		return panel;
	}
}
