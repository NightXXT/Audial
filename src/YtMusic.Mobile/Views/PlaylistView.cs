using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Mobile.Controls;

namespace YtMusic.Mobile.Views;

/// <summary>
/// Playlist/Álbum: voltar, capa grande com brilho, nome, total de músicas e tempo, Tocar (rosa) e Aleatório, e as faixas.
/// Também mostra listas que já estão no aparelho (Curtidas, histórico): é só passar as músicas.
/// </summary>
public sealed class PlaylistView : UserControl
{
	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();

	private readonly ILibraryProvider _library = App.Services.GetRequiredService<ILibraryProvider>();

	private readonly StackPanel _rows = new() { Spacing = 4 };

	private readonly TextBlock _meta = Ui.Text("", "BodySm");

	private readonly bool _playNow;

	private List<Track> _tracks = new();

	private bool _entered;

	public PlaylistView(PlaylistSummary summary, bool playNow = false, IReadOnlyList<Track>? tracks = null, string kind = "Playlist")
	{
		_playNow = playNow;
		var page = new StackPanel { Spacing = 20, Padding = new Thickness(16, 0, 16, 24) };

		var top = new Grid { Height = 240 };
		top.Children.Add(new Border { Width = 320, Height = 320, Background = Ui.Glow(), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
		Border cover = Ui.Cover(summary.ArtworkUrl, 200, 20);
		cover.HorizontalAlignment = HorizontalAlignment.Center;
		cover.VerticalAlignment = VerticalAlignment.Center;
		top.Children.Add(cover);
		// a capa chega crescendo com mola
		Motion.Transform(cover).ScaleX = 0.85;
		Motion.Transform(cover).ScaleY = 0.85;
		cover.Loaded += (_, _) => Motion.ScaleTo(cover, 1, 600, 0.5);
		page.Children.Add(top);

		var info = new StackPanel { Spacing = 4 };
		info.Children.Add(Ui.Text(kind, "LabelMd", "AccentLightBrush"));
		TextBlock title = Ui.Text(summary.Title, "Headline");
		title.TextWrapping = TextWrapping.Wrap;
		title.MaxLines = 2;
		info.Children.Add(title);
		info.Children.Add(_meta);
		page.Children.Add(info);

		var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
		actions.Children.Add(Ui.PlayButton(() => _ = PlayAsync(0, false), 56));
		Button shuffle = Ui.Pill("Aleatório", () => _ = PlayAsync(0, true), glyph: Ui.Shuffle);
		shuffle.VerticalAlignment = VerticalAlignment.Center;
		actions.Children.Add(shuffle);
		page.Children.Add(actions);
		page.Children.Add(_rows);

		var layout = new Grid();
		layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
		var bar = new StackPanel { Orientation = Orientation.Horizontal, Padding = new Thickness(8, 4, 8, 4) };
		bar.Children.Add(Ui.IconButton(Ui.Back, () => MainPage.Current.Pop()));
		layout.Children.Add(bar);
		var scroll = new ScrollViewer { Content = page };
		Grid.SetRow(scroll, 1);
		layout.Children.Add(scroll);
		Content = layout;

		if (tracks != null)
		{
			_tracks = tracks.ToList();
			ShowRows();
		}
		else
		{
			_ = LoadAsync(summary);
		}
	}

	private async Task LoadAsync(PlaylistSummary summary)
	{
		_rows.Children.Add(Ui.SkeletonRows(6));
		try
		{
			_tracks = await Task.Run(async () =>
			{
				var all = new List<Track>();
				string? token = null;
				do
				{
					Page<Track> page = await _library.GetPlaylistTracksAsync(summary.Id, token, CancellationToken.None);
					all.AddRange(page.Items);
					token = page.NextPageToken;
				}
				while (token != null && all.Count < 500);
				return all;
			});
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose($"Playlist {summary.Id}: {ex}");
			_rows.Children.Clear();
			_rows.Children.Add(Ui.Notice(Ui.Library, "Não deu para abrir esta lista", "Confira a internet e tente de novo.", "Tentar de novo", () => _ = LoadAsync(summary)));
			return;
		}
		ShowRows();
		if (_playNow)
		{
			await PlayAsync(0, false);
		}
	}

	private void ShowRows()
	{
		TimeSpan total = TimeSpan.FromSeconds(_tracks.Sum(t => t.Duration?.TotalSeconds ?? 0));
		_meta.Text = total > TimeSpan.Zero ? $"{Ui.Songs(_tracks.Count)} • {Length(total)}" : Ui.Songs(_tracks.Count);
		_rows.Children.Clear();
		if (_tracks.Count == 0)
		{
			_rows.Children.Add(Ui.Notice(Ui.Note, "Lista vazia", "Não tem nenhuma música aqui ainda."));
			return;
		}
		string? playing = _playback.CurrentTrack?.Id;
		for (int i = 0; i < _tracks.Count; i++)
		{
			int index = i;
			Track track = _tracks[i];
			_rows.Children.Add(Ui.TrackRow(track, () => _ = PlayAsync(index, false), () => MainPage.Current.ShowTrackMenu(track), track.Id == playing));
		}
		if (!_entered)
		{
			_entered = true;
			Motion.Stagger(_rows);
		}
	}

	private static string Length(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}min" : $"{t.Minutes}min";

	private async Task PlayAsync(int index, bool shuffle)
	{
		if (_tracks.Count == 0)
		{
			return;
		}
		if (_playback.Shuffle != shuffle)
		{
			_playback.Shuffle = shuffle;
		}
		await _playback.PlayQueueAsync(_tracks, shuffle ? Random.Shared.Next(_tracks.Count) : index);
		ShowRows();
	}
}
