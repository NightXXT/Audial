using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Mobile.Controls;
using YtMusic.Services.Library;
using YtMusic.Services.Settings;

namespace YtMusic.Mobile.Views;

/// <summary>
/// Início do Stitch: saudação com Configurações, "Continuar ouvindo", "Tocadas recentemente" (histórico do aparelho),
/// "Mix do dia" (rádio da última música, com mosaico de capas) e "Feito pra você" (página inicial do catálogo).
/// </summary>
public sealed class HomeView : UserControl, IShownView
{
	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();

	private readonly YouTubeMusicLibraryProvider _music = App.Services.GetRequiredService<YouTubeMusicLibraryProvider>();

	private readonly ListeningHistory _history = App.Services.GetRequiredService<ListeningHistory>();

	private readonly StackPanel _mine = new() { Spacing = 28 };

	private readonly StackPanel _forYou = new() { Spacing = 12 };

	private readonly TextBlock _hello = Ui.Text("", "Headline");

	private IReadOnlyList<PlaylistSummary>? _home;

	private bool _mixLoading;

	public HomeView()
	{
		var header = Ui.Header("", Ui.IconButton(Ui.Settings, () => MainPage.Current.Push(new SettingsView())));
		header.Children.RemoveAt(0);
		_hello.VerticalAlignment = VerticalAlignment.Center;
		header.Children.Insert(0, _hello);
		var page = new StackPanel { Spacing = 28, Padding = new Thickness(16, 0, 16, 24) };
		page.Children.Add(_mine);
		page.Children.Add(_forYou);
		var layout = new Grid();
		layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		layout.Children.Add(header);
		var scroll = new ScrollViewer { Content = page };
		Grid.SetRow(scroll, 1);
		layout.Children.Add(scroll);
		Content = layout;
		_playback.CurrentTrackChanged += (_, _) => MainPage.Current?.OnUi(ShowMine);
		OnShown();
	}

	public void OnShown()
	{
		int hour = DateTime.Now.Hour;
		_hello.Text = hour < 5 ? "Boa madrugada" : hour < 12 ? "Bom dia" : hour < 18 ? "Boa tarde" : "Boa noite";
		ShowMine();
		if (_home == null)
		{
			_ = LoadHomeAsync();
		}
	}

	private void ShowMine()
	{
		_mine.Children.Clear();
		IReadOnlyList<Track> recent = _history.Items;
		Track? last = _playback.CurrentTrack ?? recent.FirstOrDefault();
		if (last == null)
		{
			_mine.Children.Add(Ui.Card(Ui.Notice(Ui.Headphones, "Sua música, no bolso",
				"Busque qualquer música, álbum ou artista e já sai tocando.", "Buscar música", () => MainPage.Current.SelectTab(1)), "SurfaceBrush", 0));
			return;
		}
		_mine.Children.Add(Section("Continuar ouvindo", ContinueCard(last)));
		if (recent.Count > 0)
		{
			List<Track> list = recent.Take(12).ToList();
			_mine.Children.Add(Section("Tocadas recentemente", Ui.Row(list.Select((track, index) =>
				(UIElement)Ui.SquareCard(track.Title, track.Artist, track.ArtworkUrl, () => _ = _playback.PlayQueueAsync(list, index))))));
		}
		if (recent.Count >= 2)
		{
			_mine.Children.Add(Section("Mix do dia", MixCard(recent)));
		}
	}

	private UIElement ContinueCard(Track track)
	{
		bool current = _playback.CurrentTrack != null;
		var grid = new Grid { ColumnSpacing = 12 };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.Children.Add(Ui.Cover(track.ArtworkUrl, 64, 12));
		var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
		text.Children.Add(Ui.Text(track.Title, "Title"));
		text.Children.Add(Ui.Text(current ? $"{track.Artist} • tocando agora" : track.Artist, "BodySm"));
		Grid.SetColumn(text, 1);
		grid.Children.Add(text);
		Button play = Ui.PlayButton(() =>
		{
			if (current)
			{
				MainPage.Current.OpenNowPlaying();
			}
			else
			{
				_ = _playback.PlayQueueAsync(_history.Items.ToList(), 0);
			}
		}, 48, current ? Ui.Forward : Ui.Play);
		Grid.SetColumn(play, 2);
		grid.Children.Add(play);
		return GlowCard(grid, "SurfaceBrush");
	}

	private UIElement MixCard(IReadOnlyList<Track> recent)
	{
		Track seed = recent[0];
		var grid = new Grid { ColumnSpacing = 16 };
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		grid.Children.Add(Ui.Mosaic(recent.Select(t => t.ArtworkUrl).Distinct().Take(4).ToList(), 96));
		var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
		text.Children.Add(Ui.Text("Mix do dia", "HeadlineMd"));
		string artists = string.Join(", ", recent.Select(t => t.Artist).Distinct().Take(3));
		TextBlock who = Ui.Text(artists + " e mais", "BodySm");
		who.TextWrapping = TextWrapping.Wrap;
		who.MaxLines = 2;
		text.Children.Add(who);
		text.Children.Add(Ui.Text("Parecidas com " + seed.Title, "LabelSm", "AccentLightBrush"));
		Grid.SetColumn(text, 1);
		grid.Children.Add(text);
		Button play = Ui.PlayButton(() => _ = PlayMixAsync(seed));
		Grid.SetColumn(play, 2);
		grid.Children.Add(play);
		return GlowCard(grid, "RaisedBrush", 16);
	}

	private async Task PlayMixAsync(Track seed)
	{
		if (_mixLoading)
		{
			return;
		}
		_mixLoading = true;
		try
		{
			IReadOnlyList<Track> mix = await Task.Run(() => _music.GetRadioAsync(seed.Id, CancellationToken.None));
			if (mix.Count == 0)
			{
				MainPage.Current.ShowError("Não achamos músicas parecidas agora.");
				return;
			}
			await _playback.PlayMixAsync(seed, mix);
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose("Mix do dia: " + ex);
			MainPage.Current.ShowError("Confira a internet e tente de novo.");
		}
		finally
		{
			_mixLoading = false;
		}
	}

	private async Task LoadHomeAsync()
	{
		_forYou.Children.Clear();
		_forYou.Children.Add(Ui.Section("Feito pra você"));
		var bones = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
		for (int i = 0; i < 3; i++)
		{
			bones.Children.Add(Ui.Bone(148, 200, 24));
		}
		_forYou.Children.Add(bones);
		try
		{
			_home = (await Task.Run(() => _music.GetHomeAsync(null, CancellationToken.None))).Items;
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose("Início: " + ex);
			_forYou.Children.Clear();
			_forYou.Children.Add(Ui.Card(Ui.Notice(Ui.Search, "Sem conexão", "Tente de novo quando a internet voltar.", "Tentar de novo", () => _ = LoadHomeAsync()), "SurfaceBrush", 0));
			return;
		}
		_forYou.Children.Clear();
		if (_home.Count == 0)
		{
			return;
		}
		_forYou.Children.Add(Ui.Section("Feito pra você"));
		ScrollViewer row = Ui.Row(_home.Take(12).Select(p => (UIElement)Ui.SquareCard(p.Title,
			p.ItemCount is int n ? Ui.Songs(n) : "Mix e playlists", p.ArtworkUrl, () => MainPage.Current.Push(new PlaylistView(p)))));
		_forYou.Children.Add(row);
		if (row.Content is Panel cards)
		{
			Motion.Stagger(cards, 6);
		}
	}

	private static StackPanel Section(string title, UIElement content)
	{
		var panel = new StackPanel { Spacing = 12 };
		panel.Children.Add(Ui.Section(title));
		panel.Children.Add(content);
		return panel;
	}

	/// <summary>Cartão com o brilho rosa/roxo saindo do canto da capa.</summary>
	private static UIElement GlowCard(UIElement content, string background, double padding = 12)
	{
		var layers = new Grid();
		layers.Children.Add(Ui.CornerGlow());
		layers.Children.Add(content);
		Border card = Ui.Card(layers, background, padding);
		return card;
	}
}
