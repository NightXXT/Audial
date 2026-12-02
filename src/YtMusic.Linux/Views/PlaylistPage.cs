using Microsoft.UI.Xaml.Navigation;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;

namespace YtMusic.Linux.Views;

/// <summary>O que abre uma playlist/álbum: o resumo da busca e como chamá-lo ("Álbum", "Playlist").</summary>
public sealed record PlaylistView(PlaylistSummary Summary, string Kind);

/// <summary>Playlist/Álbum do Stitch: cabeçalho com capa e brilho, Tocar/Aleatório, filtro e a tabela de faixas.</summary>
public sealed partial class PlaylistPage : Page
{
	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();
	private readonly ILibraryProvider _library = App.Services.GetRequiredService<ILibraryProvider>();
	private readonly StackPanel _rows = new() { Spacing = 2 };
	private readonly TextBlock _meta = new() { Style = (Style)Application.Current.Resources["Body"], VerticalAlignment = VerticalAlignment.Center };
	private readonly TextBox _filter = new() { PlaceholderText = "Filtrar nesta lista…", Width = 300, CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 7, 16, 0) };
	private List<Track> _tracks = new();
	private bool _loaded;
	private readonly CancellationTokenSource _work = new();

	public PlaylistPage()
	{
		_filter.TextChanged += (_, _) => RenderRows();
		_playback.CurrentTrackChanged += OnTrack;
		Unloaded += (_, _) =>
		{
			_playback.CurrentTrackChanged -= OnTrack;
			_work.Cancel();
		};
	}

	private void OnTrack(object? sender, EventArgs e) => RenderRows();

	protected override async void OnNavigatedTo(NavigationEventArgs e)
	{
		base.OnNavigatedTo(e);
		if (e.Parameter is not PlaylistView view)
		{
			return;
		}
		Content = Build(view);
		_rows.Children.Add(Ui.Skeleton(0, 5));
		try
		{
			var all = new List<Track>();
			string? token = null;
			do
			{
				Page<Track> page = await _library.GetPlaylistTracksAsync(view.Summary.Id, token, _work.Token);
				all.AddRange(page.Items);
				token = page.NextPageToken;
			}
			while (token != null && all.Count < 500);
			_tracks = all;
			_loaded = true;
			_meta.Text = $"{_tracks.Count} músicas  •  {Ui.Total(_tracks)}";
			RenderRows();
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose($"Playlist {view.Summary.Id}: {ex.Message}");
			_rows.Children.Clear();
			_rows.Children.Add(Ui.Text("Não deu para abrir esta lista agora. Confira a internet e tente de novo.", "Body"));
		}
	}

	private UIElement Build(PlaylistView view)
	{
		var page = new StackPanel { Padding = new Thickness(32, 28, 32, 32), Spacing = 28 };

		// cabeçalho: brilho rosa→roxo saindo do canto da capa
		var glow = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x55, 0xF4, 0x3F, 0x5E), Offset = 0 });
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x33, 0x8B, 0x5C, 0xF6), Offset = 0.45 });
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x1E, 0x20, 0x29), Offset = 0.9 });
		var header = new Grid { Background = glow, CornerRadius = new CornerRadius(28), Padding = new Thickness(30), ColumnSpacing = 32 };
		header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		header.Children.Add(Ui.Cover(view.Summary.ArtworkUrl, 240, 20));
		var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 10 };
		TextBlock kind = Ui.Text(view.Kind.ToUpperInvariant(), "Caps");
		kind.Foreground = Ui.Brush("AccentLightBrush");
		info.Children.Add(kind);
		TextBlock title = Ui.Text(view.Summary.Title, "Display");
		title.FontSize = 44;
		title.TextWrapping = TextWrapping.Wrap;
		title.MaxLines = 2;
		info.Children.Add(title);
		_meta.Text = view.Summary.ItemCount is int n ? $"{n} músicas" : "";
		info.Children.Add(_meta);
		Grid.SetColumn(info, 1);
		header.Children.Add(info);
		page.Children.Add(header);

		// ações
		var actions = new Grid { ColumnSpacing = 12 };
		actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
		buttons.Children.Add(Action("Tocar", "", "PrimaryPill", async () =>
		{
			_playback.Shuffle = false;
			await PlayAsync(0);
		}));
		buttons.Children.Add(Action("Aleatório", "", "SecondaryPill", async () =>
		{
			if (_tracks.Count == 0)
			{
				return;
			}
			_playback.Shuffle = true;
			await PlayAsync(Random.Shared.Next(_tracks.Count));
		}));
		actions.Children.Add(buttons);
		Grid.SetColumn(_filter, 1);
		actions.Children.Add(_filter);
		page.Children.Add(actions);

		// tabela
		var head = new Grid { Padding = new Thickness(12, 0, 12, 0), ColumnSpacing = 14 };
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		TextBlock hash = Ui.Text("#", "Caps");
		hash.TextAlignment = TextAlignment.Center;
		head.Children.Add(hash);
		TextBlock col = Ui.Text("TÍTULO", "Caps");
		col.Margin = new Thickness(58, 0, 0, 0);
		Grid.SetColumn(col, 1);
		head.Children.Add(col);
		FontIcon clock = Ui.Icon("", 14, "TextMutedBrush");
		clock.Margin = new Thickness(0, 0, 34, 0);
		Grid.SetColumn(clock, 2);
		head.Children.Add(clock);
		var table = new StackPanel { Spacing = 8 };
		table.Children.Add(head);
		table.Children.Add(_rows);
		page.Children.Add(table);
		return new ScrollViewer { Content = page };
	}

	private static Button Action(string text, string glyph, string style, Func<Task> click)
	{
		var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
		FontIcon icon = Ui.Icon(glyph, 14, "TextPrimaryBrush");
		if (style == "PrimaryPill")
		{
			icon.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
		}
		content.Children.Add(icon);
		content.Children.Add(new TextBlock { Text = text, FontSize = 15 });
		var button = new Button { Style = (Style)Application.Current.Resources[style], Content = content, Padding = new Thickness(22, 10, 22, 10) };
		button.Click += async (_, _) => await click();
		return button;
	}

	private Task PlayAsync(int index)
	{
		return _tracks.Count == 0 ? Task.CompletedTask : _playback.PlayQueueAsync(_tracks, index);
	}

	private void RenderRows()
	{
		if (!_loaded)
		{
			return;
		}
		if (_tracks.Count == 0)
		{
			_rows.Children.Clear();
			_rows.Children.Add(Ui.Text("Esta lista está vazia.", "Body"));
			return;
		}
		string filter = _filter.Text.Trim();
		string? playing = _playback.CurrentTrack?.Id;
		_rows.Children.Clear();
		for (int i = 0; i < _tracks.Count; i++)
		{
			Track track = _tracks[i];
			if (filter.Length > 0 && !(track.Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase) || track.Artist.Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
			{
				continue;
			}
			int index = i;
			_rows.Children.Add(Ui.RowButton(Ui.TrackRow(track, i + 1, track.Id == playing), () => PlayAsync(index)));
		}
		if (_rows.Children.Count == 0)
		{
			_rows.Children.Add(Ui.Text("Nenhuma faixa com esse nome.", "Body"));
		}
	}
}
