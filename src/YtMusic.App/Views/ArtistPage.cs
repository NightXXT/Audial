using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.Foundation;
using Windows.UI;
using YtMusic.App.Platform;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;
using YtMusic.Services.Settings;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;

public sealed partial class ArtistPage : Page
{
	private readonly PlayerViewModel _player = App.GetService<PlayerViewModel>();

	/// <summary>"Tocando do artista …": the artist on this page, to come back to it from the player.</summary>
	private PlaySource ArtistSource() => new PlaySource(PlaySourceKind.Artist, (_channel?.Title ?? _player.Artist ?? "").Replace(" - Topic", ""), _channel?.Id);

	private readonly ListeningHistory _history = App.GetService<ListeningHistory>();

	private readonly ShellViewModel _shell = App.GetService<ShellViewModel>();

	private readonly StackPanel _root = new StackPanel
	{
		Spacing = 48.0,
		Padding = new Thickness(32.0, 24.0, 32.0, 48.0)
	};

	private readonly StackPanel _tracks = new StackPanel
	{
		Spacing = 4.0
	};

	private readonly StackPanel _albums = new StackPanel
	{
		Orientation = Orientation.Horizontal,
		Spacing = 24.0
	};

	private readonly TextBlock _artist = Hero(Label(L.T("Explore artistas"), 64.0));

	private readonly TextBlock _trackCount = Label(L.T("Seu histórico recente"), 12.0, "Brush.TextSecondary");

	private readonly Image _avatar = new Image
	{
		Stretch = Stretch.UniformToFill
	};

	private readonly ILibraryProvider _library = App.GetService<ILibraryProvider>();

	private IReadOnlyList<Track> _artistTracks = Array.Empty<Track>();

	private ChannelSummary? _channel;

	// ---- "Sobre o artista": biography and numbers from the artist's page on YouTube Music ----

	private readonly TextBlock _bio = Label(L.T("Carregando…"), 13.5, "Brush.TextSecondary");

	private readonly TextBlock _bioStats = Label("", 12.0, "Brush.TextSecondary");

	private readonly HyperlinkButton _bioMore = new HyperlinkButton { Content = L.T("Ler mais"), Padding = new Thickness(0.0), FontSize = 12.0, Visibility = Visibility.Collapsed };

	private readonly HyperlinkButton _bioSource = new HyperlinkButton { Padding = new Thickness(0.0), FontSize = 11.0, Visibility = Visibility.Collapsed };

	private CancellationTokenSource? _aboutLoad;

	private const int BioLines = 7;

	public ArtistPage()
	{
		InitializeComponent();
		base.Content = new ScrollViewer
		{
			VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
			Content = _root
		};
		Build();
		base.Unloaded += delegate
		{
			_player.PropertyChanged -= OnPlayerChanged;
		};
	}

	protected override async void OnNavigatedTo(NavigationEventArgs e)
	{
		base.OnNavigatedTo(e);
		_channel = e.Parameter as ChannelSummary;
		if ((object)_channel == null)
		{
			_player.PropertyChanged += OnPlayerChanged;
		}
		await RefreshAsync();
	}

	private async void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == "Artist")
		{
			await RefreshAsync();
		}
	}

	private void Build()
	{
		Border border = new Border
		{
			CornerRadius = new CornerRadius(24.0),
			Padding = new Thickness(40.0, 40.0, 40.0, 40.0),
			MinHeight = 380.0,
			BorderThickness = new Thickness(1.0),
			BorderBrush = Brush("Brush.Border")
		};
		border.Background = new LinearGradientBrush
		{
			StartPoint = new Point(0f, 0f),
			EndPoint = new Point(1f, 1f),
			GradientStops = 
			{
				new GradientStop
				{
					Color = Tone("Color.AccentSoft"),
					Offset = 0.0
				},
				new GradientStop
				{
					Color = Tone("Color.SecondaryFaint"),
					Offset = 0.55
				},
				new GradientStop
				{
					Color = Tone("Color.Surface"),
					Offset = 1.0
				}
			}
		};
		Grid grid = new Grid
		{
			ColumnSpacing = 40.0,
			VerticalAlignment = VerticalAlignment.Bottom
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(200.0)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid.Children.Add(new Grid
		{
			Width = 200.0,
			Height = 200.0,
			CornerRadius = new CornerRadius(100.0),
			Background = Brush("Brush.SurfaceRaised"),
			VerticalAlignment = VerticalAlignment.Bottom,
			Children =
			{
				(UIElement)new FontIcon
				{
					Glyph = "",
					FontSize = 56.0,
					Foreground = Brush("Brush.Rose")
				},
				(UIElement)_avatar
			}
		});
		StackPanel stackPanel = new StackPanel
		{
			Spacing = 12.0,
			VerticalAlignment = VerticalAlignment.Bottom
		};
		StackPanel stackPanel2 = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8.0
		};
		stackPanel2.Children.Add(new Border
		{
			CornerRadius = new CornerRadius(14.0),
			Padding = new Thickness(12.0, 4.0, 12.0, 4.0),
			Background = Brush("Brush.Selected"),
			Child = Caps(Label(L.T("PERFIL DO ARTISTA"), 12.0, "Brush.Rose"))
		});
		stackPanel2.Children.Add(Caps(Label(L.T("•  Catálogo e histórico local"), 12.0, "Brush.TextSecondary")));
		stackPanel2.Children[1].SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		stackPanel.Children.Add(stackPanel2);
		stackPanel.Children.Add(_artist);
		stackPanel.Children.Add(Label(L.T("Músicas e álbuns disponíveis no catálogo conectado"), 16.0, "Brush.TextSecondary"));
		stackPanel.Children.Add(_trackCount);
		StackPanel stackPanel3 = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 12.0,
			Margin = new Thickness(0.0, 16.0, 0.0, 0.0)
		};
		Button button = Pill(Button(L.T("▶  Reproduzir"), "Button.Accent"), primary: true);
		button.Click += async delegate
		{
			await PlayArtistAsync(shuffle: false);
		};
		stackPanel3.Children.Add(button);
		Button button2 = Pill(Button(L.T("⤨  Embaralhar"), "Button.Glass"));
		button2.Click += async delegate
		{
			await PlayArtistAsync(shuffle: true);
		};
		stackPanel3.Children.Add(button2);
		Button button3 = Pill(Button(L.T("Ouvir junto"), "Button.Glass"));
		button3.Click += delegate
		{
			((App)Application.Current).NavigateTo("together");
		};
		stackPanel3.Children.Add(button3);
		Button button4 = Pill(Button(L.T("Buscar artista"), "Button.Glass"));
		button4.Click += delegate
		{
			((App)Application.Current).OpenSearch(_artist.Text);
		};
		stackPanel3.Children.Add(button4);
		stackPanel.Children.Add(stackPanel3);
		Grid.SetColumn(stackPanel, 1);
		grid.Children.Add(stackPanel);
		border.Child = grid;
		_root.Children.Add(border);
		Grid grid2 = new Grid
		{
			ColumnSpacing = 32.0
		};
		grid2.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(2.0, GridUnitType.Star)
		});
		grid2.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		StackPanel stackPanel4 = new StackPanel
		{
			Spacing = 10.0
		};
		Grid grid3 = new Grid();
		grid3.Children.Add(Section(Label(L.T("Músicas populares"), 24.0)));
		grid3.Children.Add(Caps(Label(L.T("DO SEU CATÁLOGO"), 11.0, "Brush.Rose")));
		if (grid3.Children.Count > 1 && grid3.Children[1] is FrameworkElement frameworkElement)
		{
			frameworkElement.HorizontalAlignment = HorizontalAlignment.Right;
		}
		stackPanel4.Children.Add(grid3);
		stackPanel4.Children.Add(_tracks);
		grid2.Children.Add(stackPanel4);
		StackPanel stackPanel5 = new StackPanel
		{
			Spacing = 12.0
		};
		stackPanel5.Children.Add(BuildAbout());
		Border border3 = Card();
		StackPanel stackPanel6 = new StackPanel
		{
			Spacing = 12.0
		};
		stackPanel6.Children.Add(Caps(Label(L.T("OUVIR JUNTO"), 11.0, "Brush.Rose")));
		stackPanel6.Children.Add(Section(Label(L.T("Compartilhe a sessão"), 20.0)));
		stackPanel6.Children.Add(Label(L.T("Convide alguém para acompanhar a música com você."), 13.0, "Brush.TextSecondary"));
		Button button5 = Pill(Button(L.T("♬  Abrir Ouvir junto"), "Button.Accent"), primary: true);
		button5.Click += delegate
		{
			((App)Application.Current).NavigateTo("together");
		};
		stackPanel6.Children.Add(button5);
		border3.Child = stackPanel6;
		stackPanel5.Children.Add(border3);
		Grid.SetColumn(stackPanel5, 1);
		grid2.Children.Add(stackPanel5);
		_root.Children.Add(grid2);
		_root.Children.Add(new StackPanel
		{
			Spacing = 12.0,
			Children =
			{
				(UIElement)Section(Label(L.T("Discografia"), 24.0)),
				(UIElement)new ScrollViewer
				{
					HorizontalScrollMode = ScrollMode.Auto,
					HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
					VerticalScrollMode = ScrollMode.Disabled,
					VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
					Content = _albums
				}
			}
		});
	}

	private async Task RefreshAsync()
	{
		if (_shell.IsDemo && (object)_channel == null)
		{
			_artist.Text = "Solaris Drift";
			_avatar.Source = UiHelpers.Image(Art(1));
			_artistTracks = new Track[5]
			{
				new Track("demo-artist-1", "Midnight Horizon", "Solaris Drift", "Lumina", TimeSpan.FromMinutes(3.75), Art(1), IsDemo: true),
				new Track("demo-artist-2", "Echoes of Tomorrow", "Solaris Drift", "Echoes", TimeSpan.FromMinutes(4.2), Art(2), IsDemo: true),
				new Track("demo-artist-3", "Neon Drizzle", "Solaris Drift", "Neon Drizzle EP", TimeSpan.FromMinutes(3.3), Art(3), IsDemo: true),
				new Track("demo-artist-4", "Chroma Dreams", "Solaris Drift", "Chroma Dreams", TimeSpan.FromMinutes(5.0), Art(4), IsDemo: true),
				new Track("demo-artist-5", "Hyperdrive Pulsar", "Solaris Drift", "Hyperdrive", TimeSpan.FromMinutes(3.9), Art(5), IsDemo: true)
			};
			_trackCount.Text = L.T("Músicas populares · demonstração visual");
			_tracks.Children.Clear();
			for (int i = 0; i < _artistTracks.Count; i++)
			{
				AddTrack(_artistTracks[i], i + 1);
			}
			_albums.Children.Clear();
			AddAlbumTile("Chroma Dreams", Art(12), "demo-album-1");
			AddAlbumTile("Atmospheres & Glass", Art(13), "demo-album-2");
			AddAlbumTile("Urban Solitude", Art(14), "demo-album-3");
			AddAlbumTile("Veloce", Art(15), "demo-album-4");
			return;
		}
		string artist = _channel?.Title.Replace(" - Topic", "") ?? _player.Artist;
		// the artist of a file on this PC: the page lists that artist's files and asks nothing online (the tag stays here)
		bool localOnly = (object)_channel == null && _player.CurrentTrack?.IsLocal == true;
		if (string.IsNullOrWhiteSpace(artist))
		{
			Track? last = _history.Items.FirstOrDefault();
			artist = last?.Artist ?? L.T("Explore artistas");
			localOnly = (object)_channel == null && last?.IsLocal == true;
		}
		_artist.Text = artist;
		if (localOnly)
		{
			ShowLocalArtist(artist);
			return;
		}
		Task<(ArtistInfo? Info, bool Answered)> about = LoadAboutAsync(_channel?.Id, artist);
		_avatar.Source = UiHelpers.Image(_channel?.ArtworkUrl ?? _player.ArtworkUrl);
		_tracks.Children.Clear();
		_albums.Children.Clear();
		List<Track> matches = _history.Items.Where((Track t) => string.Equals(t.Artist, artist, StringComparison.OrdinalIgnoreCase)).DistinctBy((Track t) => t.Id).ToList();
		Track current = _player.CurrentTrack;
		if ((object)current != null && string.Equals(current.Artist, artist, StringComparison.OrdinalIgnoreCase) && matches.All((Track t) => t.Id != current.Id))
		{
			matches.Insert(0, current);
		}
		// the artist's page brings their songs and albums; the search is only for who has no page there
		(ArtistInfo? info, bool answered) = await about;
		if (_artist.Text != artist)
		{
			return;
		}
		bool search = answered && (info == null || info.Top.Count == 0);
		try
		{
			IEnumerable<Track> theirs = info?.Top ?? System.Array.Empty<Track>();
			if (search)
			{
				theirs = (await _library.SearchAsync(artist, SearchKind.Tracks, CancellationToken.None)).Tracks.Where((Track t) => t.Artist.Contains(artist, StringComparison.OrdinalIgnoreCase));
			}
			else if (info?.TopPlaylistId is string rest)
			{
				theirs = theirs.Concat((await _library.GetPlaylistTracksAsync(rest, null, CancellationToken.None)).Items);
			}
			AddNew(theirs);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			AddNew(info?.Top ?? System.Array.Empty<Track>());
		}
		void AddNew(IEnumerable<Track> theirs)
		{
			foreach (Track track in theirs)
			{
				if (matches.All((Track existing) => existing.Id != track.Id))
				{
					matches.Add(track);
				}
			}
		}
		if (_artist.Text != artist)
		{
			return;
		}
		_artistTracks = matches.Take(20).ToArray();
		_trackCount.Text = ((_artistTracks.Count == 0) ? L.T("Nenhuma faixa encontrada no histórico ou catálogo conectado") : L.F("{0} faixas disponíveis para ouvir", _artistTracks.Count));
		if (_artistTracks.Count == 0)
		{
			_tracks.Children.Add(Label(L.T("Nenhuma faixa encontrada. Use a busca para explorar este artista."), 13.0, "Brush.TextSecondary"));
		}
		else
		{
			for (int j = 0; j < _artistTracks.Count; j++)
			{
				AddTrack(_artistTracks[j], j + 1);
			}
		}
		try
		{
			IReadOnlyList<PlaylistSummary> albums = info?.Albums ?? System.Array.Empty<PlaylistSummary>();
			if (search && albums.Count == 0)
			{
				albums = (await _library.SearchAsync(artist, SearchKind.Albums, CancellationToken.None)).Playlists;
			}
			foreach (PlaylistSummary item in albums.Take(5))
			{
				AddAlbumTile(item.Title, item.ArtworkUrl, item.Id);
			}
		}
		catch (Exception ex2) when (!(ex2 is OutOfMemoryException))
		{
		}
		App.Diagnose($"Artist page: {_artistTracks.Count} songs, {_albums.Children.Count} albums{(search ? ", searched for" : "")}");
		if (_albums.Children.Count == 0)
		{
			_albums.Children.Add(Label(L.T("Os álbuns aparecerão quando estiverem disponíveis no catálogo."), 13.0, "Brush.TextSecondary"));
		}
	}

	/// <summary>An artist from "Músicas do PC": their files, nothing looked up online.</summary>
	private void ShowLocalArtist(string artist)
	{
		_aboutLoad?.Cancel();
		_bio.Text = L.T("Artista das músicas do seu PC. Biografia e álbuns online não são buscados para arquivos locais: as informações deles ficam só no seu computador.");
		_bio.MaxLines = BioLines;
		_bioMore.Visibility = Visibility.Collapsed;
		_bioStats.Text = "";
		_bioSource.Visibility = Visibility.Collapsed;
		_avatar.Source = UiHelpers.Image(_player.ArtworkUrl);
		_tracks.Children.Clear();
		_albums.Children.Clear();
		_artistTracks = App.GetService<ILocalMusicLibrary>().Tracks.Where((Track t) => t.Artist.Contains(artist, StringComparison.OrdinalIgnoreCase)).Take(50).ToArray();
		_trackCount.Text = (_artistTracks.Count == 1) ? L.T("1 música no seu PC") : L.F("{0} músicas no seu PC", _artistTracks.Count);
		for (int j = 0; j < _artistTracks.Count; j++)
		{
			AddTrack(_artistTracks[j], j + 1);
		}
		_albums.Children.Add(Label(L.T("Os álbuns deste artista estão em Músicas do PC."), 13.0, "Brush.TextSecondary"));
	}

	private void AddAlbumTile(string title, string? artwork, string id)
	{
		string id2 = id;
		string title2 = title;
		Button button = new Button
		{
			Width = 220.0,
			Padding = new Thickness(12.0),
			CornerRadius = new CornerRadius(16.0),
			Background = Brush("Brush.Surface"),
			BorderThickness = new Thickness(0.0),
			HorizontalContentAlignment = HorizontalAlignment.Stretch,
			Tag = id2
		};
		StackPanel stackPanel = new StackPanel
		{
			Spacing = 10.0
		};
		stackPanel.Children.Add(new Border
		{
			Width = 196.0,
			Height = 196.0,
			CornerRadius = new CornerRadius(12.0),
			Background = Brush("Brush.SurfaceRaised"),
			Child = new Image
			{
				Source = UiHelpers.ImageAt(artwork, 200),
				Stretch = Stretch.UniformToFill
			}
		});
		stackPanel.Children.Add(Label(title2, 13.0));
		button.Content = stackPanel;
		button.Click += delegate
		{
			if (id2.StartsWith("demo-", StringComparison.Ordinal))
			{
				_shell.StatusMessage = L.T("Este álbum faz parte da demonstração visual e não tem áudio.");
			}
			else
			{
				base.Frame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Playlist, id2, title2));
			}
		};
		_albums.Children.Add(button);
	}

	private static string Art(int number)
	{
		return $"ms-appx:///Assets/Design/ref-{number:00}.png";
	}

	private void AddTrack(Track track, int number)
	{
		Track track2 = track;
		Button button = new Button
		{
			HorizontalAlignment = HorizontalAlignment.Stretch,
			HorizontalContentAlignment = HorizontalAlignment.Stretch,
			Padding = new Thickness(16.0, 8.0, 16.0, 8.0),
			Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
			BorderThickness = new Thickness(0.0),
			CornerRadius = new CornerRadius(12.0),
			Tag = track2
		};
		Grid grid = new Grid
		{
			ColumnSpacing = 12.0
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(30.0)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(52.0)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		TextBlock textBlock = Label(number.ToString(), 13.0, "Brush.TextSecondary");
		textBlock.VerticalAlignment = VerticalAlignment.Center;
		grid.Children.Add(textBlock);
		Image image = new Image
		{
			Width = 48.0,
			Height = 48.0,
			Stretch = Stretch.UniformToFill,
			Source = UiHelpers.ImageAt(track2.ArtworkUrl, 64)
		};
		Grid.SetColumn(image, 1);
		grid.Children.Add(image);
		StackPanel stackPanel = new StackPanel
		{
			VerticalAlignment = VerticalAlignment.Center,
			Spacing = 3.0
		};
		stackPanel.Children.Add(Label(track2.Title));
		stackPanel.Children.Add(Label(track2.Artist, 12.0, "Brush.TextSecondary"));
		Grid.SetColumn(stackPanel, 2);
		grid.Children.Add(stackPanel);
		FontIcon fontIcon = new FontIcon
		{
			Glyph = "\ue768",
			Foreground = Brush("Brush.Rose"),
			VerticalAlignment = VerticalAlignment.Center
		};
		Grid.SetColumn(fontIcon, 3);
		grid.Children.Add(fontIcon);
		button.Content = grid;
		button.Click += async delegate
		{
			if (track2.IsDemo)
			{
				_shell.StatusMessage = L.T("Esta música faz parte da demonstração visual e não contém áudio.");
			}
			else
			{
				await App.GetService<PlaybackCoordinator>().PlayPickedAsync(_artistTracks, Array.IndexOf(_artistTracks.ToArray(), track2), ArtistSource());
			}
		};
		_tracks.Children.Add(button);
	}

	private async Task PlayArtistAsync(bool shuffle)
	{
		if (_artistTracks.Count == 0)
		{
			((App)Application.Current).OpenSearch(_artist.Text);
			return;
		}
		if (_artistTracks.Any((Track track) => track.IsDemo))
		{
			_shell.StatusMessage = L.T("Este perfil faz parte da demonstração visual e não contém áudio.");
			return;
		}
		List<Track> list = _artistTracks.ToList();
		if (shuffle)
		{
			list = list.OrderBy((Track _) => Random.Shared.Next()).ToList();
		}
		await App.GetService<PlaybackCoordinator>().PlayQueueAsync(list, 0, ArtistSource());
	}

	private UIElement BuildAbout()
	{
		StackPanel panel = new StackPanel { Spacing = 8.0 };
		panel.Children.Add(Label(L.T("✦  SOBRE O ARTISTA"), 12.0, "Brush.Rose"));
		_bio.MaxLines = BioLines;
		_bio.TextTrimming = TextTrimming.CharacterEllipsis;
		_bio.LineHeight = 20.0;
		_bio.IsTextSelectionEnabled = true;
		panel.Children.Add(_bio);
		_bioMore.Click += delegate
		{
			bool open = _bio.MaxLines == 0;
			_bio.MaxLines = open ? BioLines : 0;
			_bioMore.Content = open ? L.T("Ler mais") : L.T("Mostrar menos");
		};
		panel.Children.Add(_bioMore);
		_bioStats.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
		panel.Children.Add(_bioStats);
		panel.Children.Add(_bioSource);
		Border card = Card();
		card.Child = panel;
		return card;
	}

	/// <summary>Biography, subscribers and monthly listeners from the artist's page on YouTube Music. Returns that page,
	/// for the songs and albums; Answered is false when YouTube didn't answer.</summary>
	private async Task<(ArtistInfo? Info, bool Answered)> LoadAboutAsync(string? channelId, string artist)
	{
		_aboutLoad?.Cancel();
		CancellationTokenSource cts = new CancellationTokenSource();
		_aboutLoad = cts;
		_bio.Text = L.T("Carregando…");
		_bio.MaxLines = BioLines;
		_bioMore.Visibility = Visibility.Collapsed;
		_bioMore.Content = L.T("Ler mais");
		_bioStats.Text = "";
		_bioSource.Visibility = Visibility.Collapsed;
		if (_shell.IsDemo)
		{
			_bio.Text = L.T("Solaris Drift é um projeto de música eletrônica ambiente criado para a demonstração do Audial. Os textos e números desta página são fictícios.");
			_bioStats.Text = L.T("1,2 mi inscritos · 3,4 mi ouvintes mensais");
			return (null, false);
		}
		ArtistInfo? info = null;
		bool answered = true;
		try
		{
			info = await App.GetService<YtMusic.Services.Library.YouTubeMusicLibraryProvider>().GetArtistInfoAsync(channelId, artist, cts.Token);
		}
		catch (OperationCanceledException)
		{
			return (null, false);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("Artist info failed: " + ex.Message);
			answered = false;
		}
		if (cts.IsCancellationRequested)
		{
			return (null, false);
		}
		_bio.Text = info?.Description ?? L.T("O YouTube Music ainda não tem uma biografia para este artista.");
		_bioMore.Visibility = (info?.Description?.Length ?? 0) > 320 ? Visibility.Visible : Visibility.Collapsed;
		List<string> stats = new List<string>();
		if (!string.IsNullOrWhiteSpace(info?.Subscribers))
		{
			stats.Add(info!.Subscribers!.Contains("inscrit", StringComparison.OrdinalIgnoreCase) ? info.Subscribers! : info.Subscribers + " inscritos");
		}
		if (!string.IsNullOrWhiteSpace(info?.MonthlyListeners))
		{
			stats.Add(info!.MonthlyListeners!);
		}
		_bioStats.Text = string.Join("  ·  ", stats);
		_bioStats.Visibility = stats.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		if (info?.SourceUrl != null && Uri.TryCreate(info.SourceUrl, UriKind.Absolute, out Uri? source) && source.Scheme == Uri.UriSchemeHttps)
		{
			_bioSource.Content = L.F("Texto: {0} ({1})", info.SourceName, info.SourceLicense);
			_bioSource.NavigateUri = source;
			_bioSource.Visibility = Visibility.Visible;
		}
		return (info, answered);
	}

	private static Border Card()
	{
		return new Border
		{
			CornerRadius = new CornerRadius(24.0),
			BorderThickness = new Thickness(1.0),
			BorderBrush = Brush("Brush.Border"),
			Background = Brush("Brush.Surface"),
			Padding = new Thickness(24.0)
		};
	}

	// ---- Stitch "Artista" type and shapes (appearance only) ----
	private static Color Tone(string key)
	{
		return Application.Current.Resources.TryGetValue(key, out object v) && v is Color c ? c : Color.FromArgb(0, 0, 0, 0);
	}

	private static TextBlock Hero(TextBlock t)
	{
		t.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
		t.CharacterSpacing = -30;
		t.LineHeight = 72.0;
		return t;
	}

	private static TextBlock Section(TextBlock t)
	{
		t.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
		t.CharacterSpacing = -10;
		return t;
	}

	private static TextBlock Caps(TextBlock t)
	{
		t.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
		t.CharacterSpacing = 60;
		return t;
	}

	internal static Button Pill(Button b, bool primary = false)
	{
		b.Height = 52.0;
		b.Padding = new Thickness(28.0, 0.0, 28.0, 0.0);
		b.CornerRadius = new CornerRadius(26.0);
		b.FontSize = 16.0;
		b.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
		if (primary)
		{
			b.Background = Brush("Brush.PlayGradient");
		}
		return b;
	}

	internal static Brush Brush(string key)
	{
		return (Brush)Application.Current.Resources[key];
	}

	internal static TextBlock Label(string text, double size = 14.0, string color = "Brush.TextPrimary")
	{
		return new TextBlock
		{
			Text = text,
			FontSize = size,
			Foreground = Brush(color),
			TextWrapping = TextWrapping.Wrap
		};
	}

	internal static Button Button(string text, string style)
	{
		return new Button
		{
			Content = text,
			Style = (Style)Application.Current.Resources[style]
		};
	}
}
