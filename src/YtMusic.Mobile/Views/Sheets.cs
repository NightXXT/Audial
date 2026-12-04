using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Mobile.Controls;
using YtMusic.Mobile.Platform;
using YtMusic.Services.Settings;

namespace YtMusic.Mobile.Views;

/// <summary>Folha que sobe de baixo, com o fundo escurecido (tocar fora fecha).</summary>
public abstract class Sheet : UserControl
{
	protected readonly StackPanel Items = new() { Spacing = 2 };

	private readonly Border _dim;

	private readonly Border _panel;

	protected Sheet()
	{
		var root = new Grid();
		var dim = _dim = new Border { Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x99, 0, 0, 0)) };
		dim.Tapped += (_, _) => Close();
		root.Children.Add(dim);
		var panel = _panel = new Border
		{
			VerticalAlignment = VerticalAlignment.Bottom,
			Background = Ui.Brush("ContainerLowBrush"),
			CornerRadius = new CornerRadius(28, 28, 0, 0),
			Padding = new Thickness(8, 8, 8, 16),
		};
		var stack = new StackPanel { Spacing = 8 };
		stack.Children.Add(new Border { Width = 32, Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Brush("TextSecondaryBrush"), Opacity = 0.4, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) });
		stack.Children.Add(Items);
		panel.Child = new ScrollViewer { Content = stack, MaxHeight = 640 };
		root.Children.Add(panel);
		Content = root;
	}

	protected void Close() => MainPage.Current.CloseFull();

	/// <summary>Fundo escurece e a folha sobe com desaceleração enfática.</summary>
	public void AnimateIn()
	{
		Motion.FadeIn(_dim, 300);
		Motion.EnterFromBottom(_panel, 420);
	}

	public void AnimateOut(Action done)
	{
		Motion.FadeOut(_dim, () => { }, 220);
		Motion.ExitToBottom(_panel, 500, done);
	}

	protected void Option(string glyph, string text, Action onTap, string brush = "TextPrimaryBrush")
	{
		var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Padding = new Thickness(16, 0, 16, 0) };
		row.Children.Add(Ui.Icon(glyph, 20, brush == "TextPrimaryBrush" ? "TextSecondaryBrush" : brush));
		row.Children.Add(Ui.Text(text, "Title", brush));
		Button button = Ui.Tap(row, onTap);
		button.MinHeight = 52;
		button.CornerRadius = new CornerRadius(16);
		Items.Children.Add(button);
	}

	protected void Heading(Track? track, string title, string subtitle, string? artwork)
	{
		var head = new Grid { ColumnSpacing = 12, Padding = new Thickness(12, 0, 12, 12) };
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		head.Children.Add(Ui.Cover(artwork, 56, 16));
		var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
		text.Children.Add(Ui.Text(title, "Title"));
		text.Children.Add(Ui.Text(subtitle, "BodySm"));
		Grid.SetColumn(text, 1);
		head.Children.Add(text);
		Items.Children.Add(head);
		Items.Children.Add(new Border { Height = 1, Background = Ui.Brush("StrokeBrush"), Margin = new Thickness(0, 0, 0, 4) });
	}
}

/// <summary>Menu "⋮" de uma música.</summary>
public sealed class TrackMenu : Sheet
{
	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();

	private readonly Likes _likes = App.Services.GetRequiredService<Likes>();

	private readonly LocalPlaylistStore _playlists = App.Services.GetRequiredService<LocalPlaylistStore>();

	private readonly Track _track;

	public TrackMenu(Track track)
	{
		_track = track;
		ShowMain();
	}

	private void ShowMain()
	{
		Items.Children.Clear();
		Heading(_track, _track.Title, _track.Artist, _track.ArtworkUrl);
		Option(Ui.Play, "Tocar a seguir", () =>
		{
			if (_playback.CurrentTrack == null)
			{
				_ = _playback.PlayQueueAsync(new List<Track> { _track }, 0);
			}
			else
			{
				_playback.Queue.Insert(_playback.Queue.CurrentIndex + 1, _track);
			}
			Close();
		});
		Option(Ui.Queue, "Adicionar à fila", () =>
		{
			if (_playback.CurrentTrack == null)
			{
				_ = _playback.PlayQueueAsync(new List<Track> { _track }, 0);
			}
			else
			{
				_playback.Enqueue(_track);
			}
			Close();
		});
		bool liked = _likes.Contains(_track);
		Option(liked ? Ui.HeartFilled : Ui.Heart, liked ? "Tirar das curtidas" : "Curtir", () =>
		{
			_likes.Toggle(_track);
			Close();
		}, liked ? "AccentLightBrush" : "TextPrimaryBrush");
		Option(Ui.Add, "Adicionar à playlist", ShowPlaylists);
		Option(Ui.People, "Ir para o artista", () => MainPage.Current.SearchFor(_track.Artist.Split(',')[0].Trim()));
		if (!string.IsNullOrWhiteSpace(_track.Album))
		{
			Option(Ui.Library, "Ir para o álbum", () => MainPage.Current.SearchFor($"{_track.Album} {_track.Artist}"));
		}
		if (!_track.IsLocal)
		{
			Option(Ui.Forward, "Compartilhar", () =>
			{
				Close();
#if __ANDROID__
				Platforms.Android.Share.Text($"{_track.Title} – {_track.Artist}", $"https://music.youtube.com/watch?v={_track.Id}");
#endif
			});
		}
	}

	private void ShowPlaylists()
	{
		Items.Children.Clear();
		Heading(_track, "Adicionar à playlist", _track.Title, _track.ArtworkUrl);
		var name = new TextBox { PlaceholderText = "Nome da nova playlist", MinHeight = 48, CornerRadius = new CornerRadius(24), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(8, 0, 8, 0) };
		var create = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 0, 8, 8) };
		create.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		create.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		create.Children.Add(name);
		Button ok = Ui.Pill("Criar", () =>
		{
			string title = name.Text.Trim();
			if (title.Length == 0)
			{
				return;
			}
			_playlists.Create(title, new[] { _track });
			Close();
		}, true);
		Grid.SetColumn(ok, 1);
		create.Children.Add(ok);
		Items.Children.Add(create);
		foreach (LocalPlaylist playlist in _playlists.All.OrderByDescending(p => p.Updated))
		{
			LocalPlaylist p = playlist;
			bool has = p.Tracks.Any(t => t.Id == _track.Id);
			Option(has ? Ui.HeartFilled : Ui.Library, has ? $"{p.Title} (já está)" : p.Title, () =>
			{
				if (!has)
				{
					_playlists.Add(p.Id, new[] { _track });
				}
				Close();
			});
		}
	}
}

/// <summary>Menu "⋮" de uma playlist do aparelho.</summary>
public sealed class PlaylistMenu : Sheet
{
	public PlaylistMenu(LocalPlaylist playlist)
	{
		var store = App.Services.GetRequiredService<LocalPlaylistStore>();
		var playback = App.Services.GetRequiredService<PlaybackCoordinator>();
		Heading(null, playlist.Title, Ui.Songs(playlist.Tracks.Count), playlist.ArtworkUrl);
		Option(Ui.Play, "Tocar", () =>
		{
			if (playlist.Tracks.Count > 0)
			{
				_ = playback.PlayQueueAsync(playlist.Tracks.ToList(), 0);
			}
			Close();
		});
		Option(Ui.Delete, "Apagar playlist", () =>
		{
			store.Delete(playlist.Id);
			Close();
		}, "AccentLightBrush");
	}
}
