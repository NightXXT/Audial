using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WinRT;
using YtMusic.App.Platform;
using YtMusic.App.Platform.Recommendations;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;
using YtMusic.Services.Settings;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;
public sealed partial class HomePage : Page, IReloadablePage
{














	private readonly ShellViewModel _shell;

	private readonly ListeningHistory _history;

	private CancellationTokenSource? _load;

	private readonly TaskCompletionSource _initialLoad = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);











	public Task InitialLoadCompleted => _initialLoad.Task;

	public ObservableCollection<HomeCard> Recent { get; } = new ObservableCollection<HomeCard>();

	/// <summary>O banner "Continuar ouvindo": a primeira de Recent (vazio sem histórico, e o banner some).</summary>
	public ObservableCollection<HomeCard> Hero { get; } = new ObservableCollection<HomeCard>();

	/// <summary>O player, para o cartão "Ouvindo agora".</summary>
	public YtMusic.Presentation.ViewModels.PlayerViewModel Player => _shell.Player;

	/// <summary>"Domingo · 20h18", ao lado da saudação.</summary>
	public string Today
	{
		get
		{
			DateTime now = DateTime.Now;
			string day = now.ToString("dddd", System.Globalization.CultureInfo.CurrentUICulture);
			if (day.Length > 0)
			{
				day = char.ToUpper(day[0]) + day.Substring(1);
			}
			return day + " · " + now.ToString("HH'h'mm");
		}
	}

	public string RecommendationCaptionUpper => RecommendationCaption.ToUpperInvariant();


	public ObservableCollection<HomeCard> Featured { get; } = new ObservableCollection<HomeCard>();


	public ObservableCollection<HomeCard> Quick { get; } = new ObservableCollection<HomeCard>();

	/// <summary>Descobertas da semana and the Mixes do dia, made on this PC.</summary>
	public ObservableCollection<HomeCard> ForYou { get; } = new ObservableCollection<HomeCard>();


	public string Greeting
	{
		get
		{
			int hour = DateTime.Now.Hour;
			if (hour >= 5 && hour < 12)
			{
				return L.T("Bom dia");
			}
			return (hour >= 12 && hour < 18) ? L.T("Boa tarde") : L.T("Boa noite");
		}
	}


	public ObservableCollection<HomeCard> Albums { get; } = new ObservableCollection<HomeCard>();


	public string RecommendationCaption
	{
		get
		{
			if (!_shell.IsDemo)
			{
				if (!_shell.IsPublicMusic)
				{
					return L.T("Feito para você");
				}
				return L.T("Em alta agora");
			}
			return L.T("Demonstração com dados fictícios");
		}
	}

	public HomePage()
	{
		_shell = App.GetService<ShellViewModel>();
		_history = App.GetService<ListeningHistory>();
		InitializeComponent();
		Recent.CollectionChanged += delegate
		{
			HomeCard? first = Recent.FirstOrDefault();
			if (Hero.FirstOrDefault() != first)
			{
				Hero.Clear();
				if (first != null)
				{
					Hero.Add(first);
				}
			}
		};
	}

	private void OnNowPlayingCard(object sender, RoutedEventArgs e)
	{
		if (_shell.Player.HasTrack)
		{
			base.Frame.Navigate(typeof(NowPlayingPage));
		}
	}

	protected override async void OnNavigatedTo(NavigationEventArgs e)
	{
		try
		{
			await ReloadAsync();
		}
		finally
		{
			if (_initialLoad.TrySetResult())
			{
				App.Diagnose("Home loaded");
			}
		}
	}

	protected override void OnNavigatedFrom(NavigationEventArgs e)
	{
		_load?.Cancel();
	}

	public async Task ReloadAsync()
	{
		_load?.Cancel();
		_load = new CancellationTokenSource();
		CancellationToken ct = _load.Token;
		Recent.Clear();
		Featured.Clear();
		Quick.Clear();
		Albums.Clear();
		ForYou.Clear();
		_upgrading.Clear();
		LoadMessage.Text = "";
		LoadMessage.Visibility = Visibility.Collapsed;
		if (_shell.IsDemo)
		{
			LoadReferenceDemo();
			return;
		}
		foreach (Track item in _history.Items.Take(6))
		{
			Recent.Add(new HomeCard(item.Id, item.Title, item.Artist, L.T("Ouvido neste computador"), item.ArtworkUrl, item));
		}
		EmptyHistory.Visibility = ((Recent.Count != 0) ? Visibility.Collapsed : Visibility.Visible);
		if (!App.GetService<AppSettings>().GenresAsked)
		{
			ShowGenreCard();
		}
		ShowForYou();
		_ = RefreshForYouAsync(ct);
		Busy.IsActive = true;
		Busy.Visibility = Visibility.Visible;
		try
		{
			ILibraryProvider library = App.GetService<ILibraryProvider>();
			List<PlaylistSummary> source = await LoadPoolAsync(library, ct);
			// a different selection every time the home opens: the pool is the first two pages of recommendations,
			// shuffled, so the same handful of mixes doesn't sit on top forever
			// "Paradas" (big) and "Em alta" (small): the world and Brazil charts and the person's styles (HomeGenres), no longer
			// the region's editorial home
			bool styles = App.GetService<AppSettings>().FavoriteGenres.Count > 0;
			TrendingTitle.Text = styles ? L.T("Em alta nos seus estilos") : L.T("Em alta agora");
			if (library is IMusicLibraryProvider)
			{
				(List<PlaylistSummary> charts, List<PlaylistSummary> picks) = await HomeGenres.TrendingAsync(App.GetService<AppSettings>().FavoriteGenres, ct);
				foreach (PlaylistSummary item2 in charts)
				{
					Featured.Add(new HomeCard(item2.Id, item2.Title, L.T("Parada"), L.T("Parada"), KnownCovers.TryGetValue(item2.Id, out string? known) ? known : UiHelpers.MixCoverUrl(item2.Id)));
				}
				foreach (PlaylistSummary item2 in picks.Take(12))
				{
					Quick.Add(new HomeCard(item2.Id, item2.Title, L.T("Em alta"), styles ? L.T("Do seu estilo") : L.T("Playlist em alta"), KnownCovers.TryGetValue(item2.Id, out string? known) ? known : UiHelpers.MixCoverUrl(item2.Id)));
				}
			}
			else
			{
				foreach (PlaylistSummary item2 in Shuffle(source.Where((PlaylistSummary x) => !x.Id.StartsWith("MP"))).Take(12))
				{
					AddMix(new HomeCard(item2.Id, item2.Title, L.T("Em alta"), L.T("Playlist em alta"), KnownCovers.TryGetValue(item2.Id, out string? known) ? known : UiHelpers.MixCoverUrl(item2.Id)));
				}
			}
			List<PlaylistSummary> albums = source.Where((PlaylistSummary x) => x.Id.StartsWith("MP")).ToList();
			if (albums.Count < 8)
			{
				string query = AlbumQueries[Random.Shared.Next(AlbumQueries.Length)];
				albums.AddRange((await library.SearchAsync(query, SearchKind.Albums, ct)).Playlists.Where((PlaylistSummary a) => albums.All((PlaylistSummary b) => b.Id != a.Id)));
			}
			PlaylistSummary[] array2 = Shuffle(albums).Take(8).ToArray();
			foreach (PlaylistSummary playlistSummary in array2)
			{
				Albums.Add(new HomeCard(playlistSummary.Id, playlistSummary.Title, L.T("Em alta"), L.T("Álbum"), playlistSummary.ArtworkUrl));
			}
			if (Featured.Count == 0 && Albums.Count == 0)
			{
				LoadMessage.Text = L.T("Nenhuma recomendação disponível agora. Explore a busca para escolher uma música.");
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex2) when (!(ex2 is OutOfMemoryException))
		{
			if (!ct.IsCancellationRequested)
			{
				LoadMessage.Text = L.T("Não foi possível carregar as recomendações. Tente novamente pela busca.");
			}
		}
		finally
		{
			if (!ct.IsCancellationRequested)
			{
				Busy.IsActive = false;
				Busy.Visibility = Visibility.Collapsed;
				LoadMessage.Visibility = ((LoadMessage.Text.Length <= 0) ? Visibility.Collapsed : Visibility.Visible);
			}
		}
	}

	/// <summary>When the recommendations have few albums, one of these searches (picked at random) fills the shelf.</summary>
	private static readonly string[] AlbumQueries = new string[8]
	{
		L.T("álbuns populares"), L.T("lançamentos da semana"), L.T("álbuns brasileiros em alta"), L.T("pop internacional álbum"),
		L.T("rap nacional álbum"), L.T("rock álbum clássico"), L.T("eletrônica álbum"), L.T("sertanejo álbum")
	};

	/// <summary>The first page of recommendations and, when there is one, the second: a bigger pool to pick from.</summary>
	private static async Task<List<PlaylistSummary>> LoadPoolAsync(ILibraryProvider library, CancellationToken ct)
	{
		if (!(library is IMusicLibraryProvider music))
		{
			return (await library.GetPlaylistsAsync(null, ct)).Items.ToList();
		}
		Page<PlaylistSummary> first = await music.GetHomeAsync(null, ct);
		List<PlaylistSummary> pool = first.Items.ToList();
		if (!string.IsNullOrEmpty(first.NextPageToken))
		{
			try
			{
				foreach (PlaylistSummary item in (await music.GetHomeAsync(first.NextPageToken, ct)).Items)
				{
					if (pool.All((PlaylistSummary p) => p.Id != item.Id))
					{
						pool.Add(item);
					}
				}
			}
			catch (Exception ex) when (!(ex is OperationCanceledException) && !(ex is OutOfMemoryException))
			{
				// the second page is a bonus: the first one is enough
			}
		}
		return pool;
	}

	private static List<T> Shuffle<T>(IEnumerable<T> items)
	{
		List<T> list = items.ToList();
		for (int i = list.Count - 1; i > 0; i--)
		{
			int j = Random.Shared.Next(i + 1);
			(list[i], list[j]) = (list[j], list[i]);
		}
		return list;
	}

	// the mosaic of each catalogue mix seen in this run of the app, so coming back to the Home shows it at once
	private static readonly Dictionary<string, string> KnownCovers = new Dictionary<string, string>();

	// the songs of at most two mixes are fetched at a time
	private static readonly SemaphoreSlim MixGate = new SemaphoreSlim(2, 2);

	// mixes whose mosaic is being made in this load of the page
	private readonly HashSet<string> _upgrading = new HashSet<string>();

	/// <summary>A mix card came on screen: it shows Audial's cover until the mosaic of its albums is ready.</summary>
	private void OnMixPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
	{
		if (sender.ItemsSourceView?.GetAt(args.Index) is HomeCard card)
		{
			UpgradeCover(card);
		}
	}

	private async void UpgradeCover(HomeCard card)
	{
		if (_shell.IsDemo || card.Artwork == null || !card.Artwork.StartsWith("audial-cover://", StringComparison.Ordinal) || !_upgrading.Add(card.Id))
		{
			return;
		}
		CancellationToken ct = _load?.Token ?? CancellationToken.None;
		try
		{
			IReadOnlyList<Track> tracks;
			bool generated = card.Id.StartsWith("audial:", StringComparison.Ordinal);
			if (generated)
			{
				tracks = App.GetService<Recommender>().Get(card.Id) ?? Array.Empty<Track>();
			}
			else
			{
				await MixGate.WaitAsync(ct);
				try
				{
					tracks = (await App.GetService<ILibraryProvider>().GetPlaylistTracksAsync(card.Id, null, ct)).Items;
				}
				finally
				{
					MixGate.Release();
				}
			}
			string? cover = await MosaicCovers.GetAsync(card.Id, MosaicCovers.Pick(tracks));
			if (cover == null || ct.IsCancellationRequested)
			{
				return;
			}
			if (!generated)
			{
				KnownCovers[card.Id] = cover;
			}
			foreach (ObservableCollection<HomeCard> list in new[] { Featured, Quick, ForYou })
			{
				int index = list.IndexOf(card);
				if (index >= 0)
				{
					list[index] = new HomeCard(card.Id, card.Title, card.Subtitle, card.Detail, cover, card.Track);
				}
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("Mix cover failed: " + ex.GetType().Name);
		}
	}

	private void OnEditGenres(object sender, RoutedEventArgs e)
	{
		if (GenreCard.Visibility == Visibility.Visible)
		{
			GenreCard.Visibility = Visibility.Collapsed;
		}
		else
		{
			ShowGenreCard();
		}
	}

	/// <summary>"O que você curte?": a chip per style; "Pronto" keeps the picks and reloads "Em alta" with them.</summary>
	private void ShowGenreCard()
	{
		AppSettings settings = App.GetService<AppSettings>();
		StackPanel panel = new StackPanel { Spacing = 14 };
		TextBlock title = new TextBlock { Text = L.T("O que você curte?"), FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
		TextBlock hint = new TextBlock { Text = L.T("Escolha alguns estilos. O \"Em alta\" passa a mostrar a parada mundial e playlists desses estilos. Dá para mudar quando quiser em \"Seus estilos\"."), TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["Brush.TextSecondary"], FontSize = 13 };
		VariableSizedWrapGrid chips = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemHeight = 40, ItemWidth = 172 };
		List<(ToggleButton Button, string Id)> picks = new List<(ToggleButton, string)>();
		foreach (HomeGenres.Genre genre in HomeGenres.All)
		{
			ToggleButton chip = new ToggleButton
			{
				Content = L.T(genre.Label),
				IsChecked = settings.FavoriteGenres.Contains(genre.Id),
				HorizontalAlignment = HorizontalAlignment.Stretch,
				Margin = new Thickness(0, 0, 8, 8),
				CornerRadius = new CornerRadius(18)
			};
			picks.Add((chip, genre.Id));
			chips.Children.Add(chip);
		}
		Button done = new Button { Content = L.T("Pronto"), Style = (Style)Application.Current.Resources["Button.Accent"] };
		Button later = new Button { Content = L.T("Agora não"), Style = (Style)Application.Current.Resources["Button.Glass"] };
		done.Click += async delegate
		{
			settings.FavoriteGenres = picks.Where(p => p.Button.IsChecked == true).Select(p => p.Id).ToList();
			settings.GenresAsked = true;
			App.GetService<ISettingsStore>().Save(settings);
			GenreCard.Visibility = Visibility.Collapsed;
			App.Diagnose("Estilos: " + string.Join(", ", settings.FavoriteGenres));
			await ReloadAsync();
		};
		later.Click += delegate
		{
			settings.GenresAsked = true;
			App.GetService<ISettingsStore>().Save(settings);
			GenreCard.Visibility = Visibility.Collapsed;
		};
		StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
		buttons.Children.Add(done);
		buttons.Children.Add(later);
		panel.Children.Add(title);
		panel.Children.Add(hint);
		panel.Children.Add(chips);
		panel.Children.Add(buttons);
		GenreCard.Child = panel;
		GenreCard.Visibility = Visibility.Visible;
	}

	private void AddMix(HomeCard card)
	{
		(Featured.Count < 3 ? Featured : Quick).Add(card);
	}

	private static string Art(int n)
	{
		return $"ms-appx:///Assets/Design/ref-{n:00}.png";
	}

	private void LoadReferenceDemo()
	{
		string[] array = new string[6] { "Midnight Horizon", "Lo-Fi Beats for Coding", "Echoes in the Rain", "Deep Focus Alpha Waves", "Synthwave Odyssey", "Acoustic Sunset" };
		string[] array2 = new string[6] { "Solaris Drift", "Cyber Chill", "Aethelgard", "NeuroSound", "Neon Retrowave", "Clara Mendes" };
		for (int i = 0; i < 6; i++)
		{
			Track track = new Track($"demo-ref-{i}", array[i], array2[i], null, TimeSpan.FromSeconds(225.0), Art(i + 1), IsDemo: true);
			Recent.Add(new HomeCard(track.Id, track.Title, track.Artist, L.T("Demonstração"), track.ArtworkUrl, track));
		}
		string[] array3 = new string[5] { L.T("Meu Supermix"), L.T("Mix de Descobertas"), L.T("Mix de Energia"), L.T("Mix Acústico"), "Nostalgia 2010s" };
		string[] array4 = new string[5] { L.T("Solaris Drift, Cyber Chill, Clara Mendes e mais"), L.T("Faixas inéditas para descobrir"), L.T("Synthwave, Electro e Basslines intensos"), L.T("Sessões desplugadas, folk e timbres orgânicos"), L.T("Os maiores sucessos que marcaram uma década") };
		for (int j = 0; j < 5; j++)
		{
			AddMix(new HomeCard($"demo-mix-{j}", array3[j], array4[j], L.T("Demonstração"), Art(j + 7)));
		}
		string[] array5 = new string[4] { "Chroma Dreams", "Atmospheres & Glass", "Urban Solitude", "Veloce" };
		string[] array6 = new string[4] { "Kaelen Brooks", "The Ambient Collective", "Sarah Jenkins", "Hyperdrive" };
		for (int k = 0; k < 4; k++)
		{
			Albums.Add(new HomeCard($"demo-album-{k}", array5[k], array6[k], L.T("Álbum de demonstração"), Art(k + 12)));
		}
	}

	private async void OnMixPlayClick(object sender, RoutedEventArgs e)
	{
		if (!(UiHelpers.ItemOf(sender) is HomeCard tag))
		{
			return;
		}
		if (_shell.IsDemo)
		{
			_shell.StatusMessage = L.T("Este mix faz parte da demonstração visual e não contém áudio.");
			return;
		}
		try
		{
			IReadOnlyList<Track> items = tag.Id.StartsWith("audial:", StringComparison.Ordinal) ? (App.GetService<Recommender>().Get(tag.Id) ?? Array.Empty<Track>()) : (await App.GetService<ILibraryProvider>().GetPlaylistTracksAsync(tag.Id, null, CancellationToken.None)).Items;
			if (items.Count == 0)
			{
				_shell.StatusMessage = L.T("Este mix não tem faixas disponíveis.");
				return;
			}
			await App.GetService<PlaybackCoordinator>().PlayQueueAsync(items, 0, new PlaySource(PlaySourceKind.Mix, tag.Title, tag.Id));
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			_shell.StatusMessage = L.T("Não foi possível tocar este mix. Abra o mix e escolha uma faixa.");
		}
	}

	private async void OnCardClick(object sender, RoutedEventArgs e)
	{
		if (UiHelpers.ItemOf(sender) is HomeCard dataContext)
		{
			if ((object)dataContext.Track != null)
			{
				await PlayRecentAsync(dataContext);
			}
			else if (_shell.IsDemo)
			{
				base.Frame.Navigate(typeof(LibraryPage));
			}
			else
			{
				base.Frame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Playlist, dataContext.Id, dataContext.Title));
			}
		}
	}

	private async void OnPlayRecentClick(object sender, RoutedEventArgs e)
	{
		if (UiHelpers.ItemOf(sender) is HomeCard dataContext)
		{
			await PlayRecentAsync(dataContext);
		}
	}

	private void OnRecentMoreClick(object sender, RoutedEventArgs e)
	{
		FrameworkElement button = sender as FrameworkElement;
		if ((object)button == null || !(UiHelpers.ItemOf(button) is HomeCard homeCard))
		{
			return;
		}
		Track track = homeCard.Track;
		if ((object)track != null)
		{
			MenuFlyout menuFlyout = new MenuFlyout();
			MenuFlyoutItem menuFlyoutItem = new MenuFlyoutItem
			{
				Text = L.T("Tocar agora"),
				Icon = new FontIcon
				{
					Glyph = "\ue768"
				}
			};
			menuFlyoutItem.Click += async delegate
			{
				await PlayRecentAsync(homeCard);
			};
			menuFlyout.Items.Add(menuFlyoutItem);
			MenuFlyoutItem menuFlyoutItem2 = new MenuFlyoutItem
			{
				Text = L.T("Adicionar à fila"),
				Icon = new FontIcon
				{
					Glyph = "\ue710"
				},
				IsEnabled = !track.IsDemo
			};
			menuFlyoutItem2.Click += delegate
			{
				App.GetService<PlaybackCoordinator>().Enqueue(track);
			};
			menuFlyout.Items.Add(menuFlyoutItem2);
			MenuFlyoutItem menuFlyoutItem3 = new MenuFlyoutItem
			{
				Text = L.T("Abrir artista"),
				Icon = new FontIcon
				{
					Glyph = "\ue8d4"
				}
			};
			menuFlyoutItem3.Click += delegate
			{
				((App)Application.Current).OpenSearch(track.Artist);
			};
			menuFlyout.Items.Add(menuFlyoutItem3);
			menuFlyout.ShowAt(button);
		}
	}

	private async Task PlayRecentAsync(HomeCard card)
	{
		Track track = card.Track;
		if ((object)track == null)
		{
			return;
		}
		if (track.IsDemo)
		{
			_shell.StatusMessage = L.T("Esta é uma faixa de demonstração visual e não contém áudio. Conecte o catálogo para reproduzir músicas.");
			return;
		}
		Track[] array = (from item in Recent.Where(delegate(HomeCard item)
			{
				Track track2 = item.Track;
				return (object)track2 != null && !track2.IsDemo;
			})
			select item.Track).ToArray();
		int num = Array.IndexOf(array, track);
		if (num < 0)
		{
			array = new Track[1] { track };
			num = 0;
		}
		try
		{
			await App.GetService<PlaybackCoordinator>().PlayPickedAsync(array, num, new PlaySource(PlaySourceKind.Recent, L.T("Tocadas recentemente")));
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			_shell.StatusMessage = L.T("Não foi possível iniciar esta faixa. Tente novamente ou escolha outra música.");
		}
	}

	private void OnMoodClick(object sender, RoutedEventArgs e)
	{
		if (sender is FrameworkElement { Tag: string { Length: >0 } tag })
		{
			base.Frame.Navigate(typeof(SearchPage), tag);
		}
	}

	private void OnAllRecent(object sender, RoutedEventArgs e)
	{
		if (_shell.IsDemo)
		{
			return;
		}
		Recent.Clear();
		foreach (Track item in _history.Items)
		{
			Recent.Add(new HomeCard(item.Id, item.Title, item.Artist, L.T("Ouvido neste computador"), item.ArtworkUrl, item));
		}
	}

	/// <summary>Shows the discoveries and the mixes already saved for this week and day.</summary>
	private void ShowForYou()
	{
		Recommender recommender = App.GetService<Recommender>();
		ForYou.Clear();
		GeneratedList? discover = recommender.Discoveries;
		if (discover != null)
		{
			ForYou.Add(new HomeCard(discover.Id, discover.Title, discover.Subtitle, L.T("NOVA TODA SEGUNDA"), MosaicCovers.Ready(discover.Id, MosaicCovers.Pick(recommender.Get(discover.Id))) ?? UiHelpers.MixCoverUrl("descobertas-" + discover.Id)));
		}
		foreach (GeneratedList mix in recommender.DailyMixes)
		{
			ForYou.Add(new HomeCard(mix.Id, mix.Title, mix.Subtitle, L.T("MIX DO DIA"), MosaicCovers.Ready(mix.Id, MosaicCovers.Pick(recommender.Get(mix.Id))) ?? UiHelpers.MixCoverUrl(mix.Id)));
		}
		ForYouSection.Visibility = ForYou.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
	}

	/// <summary>Makes this week's discoveries and today's mixes when they are missing (in the background).</summary>
	private async Task RefreshForYouAsync(CancellationToken ct)
	{
		try
		{
			if (await App.GetService<Recommender>().RefreshAsync(ct) && !ct.IsCancellationRequested)
			{
				ShowForYou();
			}
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("For you failed: " + ex.GetType().Name);
		}
	}

	private void OnAllMixes(object sender, RoutedEventArgs e)
	{
		base.Frame.Navigate(typeof(LibraryPage), "recommendations");
	}






}
