using Microsoft.UI.Xaml.Navigation;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;

namespace YtMusic.Linux.Views;

/// <summary>
/// Músicas do PC (e Biblioteca, enquanto não há conta no Linux), no desenho do Stitch: indexação local, filtros
/// Todas as faixas / Álbuns locais / Pastas, e o cartão "Escolha uma pasta de músicas". Nada sai do computador.
/// </summary>
public sealed partial class ComputerPage : Page
{
	private readonly ILocalMusicLibrary _library = App.Services.GetRequiredService<ILocalMusicLibrary>();
	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();
	private readonly Microsoft.UI.Dispatching.DispatcherQueue _ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
	private readonly StackPanel _body = new() { Spacing = 24 };
	private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Spacing = 10 };
	private readonly TextBlock _count = new() { Style = (Style)Application.Current.Resources["Body"], VerticalAlignment = VerticalAlignment.Center };
	private readonly TextBlock _title = new() { Style = (Style)Application.Current.Resources["Display"] };
	private string _view = "albums";

	public ComputerPage()
	{
		_library.Changed += OnChanged;
		_playback.CurrentTrackChanged += OnChanged;
		Unloaded += (_, _) =>
		{
			_library.Changed -= OnChanged;
			_playback.CurrentTrackChanged -= OnChanged;
		};
		foreach ((string key, string text) in new[] { ("albums", "Álbuns locais"), ("tracks", "Todas as faixas"), ("folders", "Pastas") })
		{
			var chip = new Button { Style = (Style)Application.Current.Resources["Chip"], Content = text, Tag = key };
			chip.Click += (_, _) =>
			{
				_view = key;
				Render();
			};
			_chips.Children.Add(chip);
		}
		var page = new StackPanel { Padding = new Thickness(32, 28, 32, 32), Spacing = 20 };
		TextBlock caps = Ui.Text("INDEXAÇÃO LOCAL", "Caps");
		caps.Foreground = Ui.Brush("AccentLightBrush");
		page.Children.Add(caps);
		page.Children.Add(_title);
		var bar = new Grid();
		bar.Children.Add(_chips);
		_count.HorizontalAlignment = HorizontalAlignment.Right;
		bar.Children.Add(_count);
		page.Children.Add(bar);
		page.Children.Add(_body);
		Content = new ScrollViewer { Content = page };
	}

	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		base.OnNavigatedTo(e);
		_title.Text = e.Parameter as string == "library" ? "Biblioteca" : "Músicas do PC";
		Render();
	}

	private void OnChanged(object? sender, EventArgs e) => _ui.TryEnqueue(Render);

	private void Render()
	{
		foreach (Button chip in _chips.Children.OfType<Button>())
		{
			bool on = (string)chip.Tag == _view;
			chip.Background = Ui.Brush(on ? "AccentBrush" : "RaisedBrush");
			chip.Foreground = on ? new SolidColorBrush(Microsoft.UI.Colors.White) : Ui.Brush("TextSecondaryBrush");
		}
		IReadOnlyList<Track> tracks = _library.Tracks;
		_count.Text = _library.IsScanning ? "Lendo as pastas…" : $"{tracks.Count} faixas indexadas  •  {_library.Folders.Count} pastas";
		_body.Children.Clear();

		if (_view == "folders" || tracks.Count == 0)
		{
			foreach (string folder in _library.Folders)
			{
				_body.Children.Add(FolderRow(folder));
			}
			_body.Children.Add(AddFolderCard());
			return;
		}
		if (_view == "tracks")
		{
			var list = new StackPanel { Spacing = 2 };
			string? playing = _playback.CurrentTrack?.Id;
			for (int i = 0; i < tracks.Count && i < 2000; i++)
			{
				int index = i;
				list.Children.Add(Ui.RowButton(Ui.TrackRow(tracks[i], i + 1, tracks[i].Id == playing), () => _playback.PlayQueueAsync(tracks, index)));
			}
			_body.Children.Add(list);
			return;
		}
		// álbuns locais: as faixas agrupadas pelo álbum das etiquetas
		var albums = tracks.GroupBy(t => string.IsNullOrWhiteSpace(t.Album) ? "Sem álbum" : t.Album!).OrderBy(g => g.Key).ToList();
		_body.Children.Add(Ui.CardGrid("Álbuns", $"{albums.Count} ÁLBUNS", albums.Select(g =>
		{
			List<Track> items = g.ToList();
			string artist = items.Select(t => t.Artist).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)) ?? "";
			return Ui.Card(g.Key, $"{artist}  •  {items.Count} faixas", items.Select(t => t.ArtworkUrl).FirstOrDefault(a => a != null), false,
				() => _ = _playback.PlayQueueAsync(items, 0));
		})));
		_body.Children.Add(AddFolderCard());
	}

	private UIElement FolderRow(string folder)
	{
		var row = new Grid { Background = Ui.Brush("RaisedBrush"), CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 12, 12, 12), ColumnSpacing = 14 };
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		row.Children.Add(Ui.Icon("", 18, "AccentLightBrush"));
		TextBlock path = Ui.Text(folder, "Title");
		path.VerticalAlignment = VerticalAlignment.Center;
		Grid.SetColumn(path, 1);
		row.Children.Add(path);
		var remove = new Button { Style = (Style)Application.Current.Resources["SecondaryPill"], Content = "Remover", Padding = new Thickness(14, 6, 14, 6) };
		remove.Click += (_, _) => _library.RemoveFolder(folder);
		Grid.SetColumn(remove, 2);
		row.Children.Add(remove);
		return row;
	}

	/// <summary>"Escolha uma pasta de músicas": caminho digitado ou a pasta Música do usuário.</summary>
	private UIElement AddFolderCard()
	{
		var glow = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0) };
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x26, 0x8B, 0x5C, 0xF6), Offset = 0 });
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x1E, 0x20, 0x29), Offset = 0.6 });
		glow.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x26, 0xF4, 0x3F, 0x5E), Offset = 1 });
		var card = new Grid { Background = glow, BorderBrush = Ui.Brush("StrokeBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(24), Padding = new Thickness(32), ColumnSpacing = 24 };
		card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		card.Children.Add(new Border
		{
			Width = 64,
			Height = 64,
			CornerRadius = new CornerRadius(16),
			Background = Ui.Brush("SelectedBrush"),
			VerticalAlignment = VerticalAlignment.Top,
			Child = Ui.Icon("", 26, "AccentLightBrush"),
		});
		var text = new StackPanel { Spacing = 8 };
		TextBlock caps = Ui.Text("EXPANDIR BIBLIOTECA", "Caps");
		caps.Foreground = Ui.Brush("AccentLightBrush");
		text.Children.Add(caps);
		text.Children.Add(Ui.Text("Escolha uma pasta de músicas", "Section"));
		TextBlock body = Ui.Text("O Audial lê FLAC, MP3, Opus, OGG e M4A das pastas escolhidas e acompanha as mudanças. Os arquivos nunca saem do computador.", "Body");
		body.TextWrapping = TextWrapping.Wrap;
		text.Children.Add(body);
		var path = new TextBox { PlaceholderText = "/home/voce/Música", CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 7, 16, 0), MinWidth = 320 };
		var add = new Button { Style = (Style)Application.Current.Resources["PrimaryPill"], Content = "Adicionar pasta" };
		add.Click += (_, _) => AddFolder(path.Text);
		string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
		var mine = new Button { Style = (Style)Application.Current.Resources["SecondaryPill"], Content = "Usar a pasta Música" };
		mine.Click += (_, _) => AddFolder(music);
		mine.Visibility = string.IsNullOrEmpty(music) || _library.Folders.Contains(music) ? Visibility.Collapsed : Visibility.Visible;
		var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 8, 0, 0) };
		actions.Children.Add(path);
		actions.Children.Add(add);
		actions.Children.Add(mine);
		text.Children.Add(actions);
		Grid.SetColumn(text, 1);
		card.Children.Add(text);
		return card;
	}

	private void AddFolder(string path)
	{
		path = path.Trim();
		if (path.StartsWith('~'))
		{
			path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
		}
		if (path.Length > 0 && Directory.Exists(path))
		{
			_library.AddFolder(path);
			_view = "albums";
		}
	}
}
