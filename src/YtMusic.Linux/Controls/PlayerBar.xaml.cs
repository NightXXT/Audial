using Microsoft.UI.Xaml.Controls.Primitives;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Linux.Platform;

namespace YtMusic.Linux;

/// <summary>Player fixo embaixo (96 px): capa/título, controles com progresso, qualidade, fila e volume.</summary>
public sealed partial class PlayerBar : UserControl
{
	private readonly PlaybackCoordinator _playback;
	private readonly ISound _player;
	private bool _updating;

	public PlayerBar()
	{
		InitializeComponent();
		_playback = App.Services.GetRequiredService<PlaybackCoordinator>();
		_player = App.Services.GetRequiredService<ISound>();
		_playback.CurrentTrackChanged += (_, _) => ShowTrack();
		_playback.ModesChanged += (_, _) => ShowModes();
		_player.StateChanged += (_, state) => PlayGlyph.Glyph = state is PlayerState.Playing or PlayerState.Loading ? "" : "";
		_player.PositionChanged += (_, _) => ShowPosition();
		Progress.ValueChanged += OnSeek;
		Volume.ValueChanged += (_, e) =>
		{
			_ = _playback.SetVolumeAsync(e.NewValue / 100.0);
			// o MPRIS lê o volume daqui
			App.Services.GetRequiredService<YtMusic.Core.Abstractions.AppSettings>().Volume = e.NewValue / 100.0;
			App.Services.GetRequiredService<MprisBridge>().Refresh();
		};
		ShowModes();
	}

	private void ShowTrack()
	{
		Track? track = _playback.CurrentTrack;
		Title.Text = track?.Title ?? "Pronto para tocar";
		Artist.Text = track?.Artist ?? "Audial para Linux";
		CoverHost.Child = track == null ? null : Ui.Cover(track.ArtworkUrl, 56, 12);
		QualityBadge.Visibility = Visibility.Collapsed;
	}

	private void ShowPosition()
	{
		_updating = true;
		double total = _player.Duration.TotalSeconds;
		Progress.Value = total > 0 ? Math.Clamp(_player.Position.TotalSeconds / total, 0, 1) : 0;
		_updating = false;
		Elapsed.Text = Ui.Time(_player.Position).Replace("–:––", "0:00");
		Total.Text = Ui.Time(_player.Duration).Replace("–:––", "0:00");
		if (_player.Format is string format)
		{
			Quality.Text = format.Replace(" · ", " ");
			QualityBadge.Visibility = Visibility.Visible;
		}
	}

	private void ShowModes()
	{
		ShuffleButton.Foreground = Ui.Brush(_playback.Shuffle ? "AccentBrush" : "TextSecondaryBrush");
		RepeatButton.Foreground = Ui.Brush(_playback.Repeat == RepeatMode.Off ? "TextSecondaryBrush" : "AccentBrush");
		RepeatGlyph.Glyph = _playback.Repeat == RepeatMode.One ? "" : "";
	}

	private void OnSeek(object sender, RangeBaseValueChangedEventArgs e)
	{
		if (!_updating && _player.Duration > TimeSpan.Zero)
		{
			_ = _playback.SeekAsync(TimeSpan.FromSeconds(e.NewValue * _player.Duration.TotalSeconds));
		}
	}

	private void OnPlayPause(object sender, RoutedEventArgs e) => _ = _playback.TogglePlayPauseAsync();

	private void OnNext(object sender, RoutedEventArgs e) => _ = _playback.NextAsync();

	private void OnPrevious(object sender, RoutedEventArgs e) => _ = _playback.PreviousAsync();

	private void OnShuffle(object sender, RoutedEventArgs e) => _playback.Shuffle = !_playback.Shuffle;

	private void OnRepeat(object sender, RoutedEventArgs e)
	{
		_playback.Repeat = _playback.Repeat switch
		{
			RepeatMode.Off => RepeatMode.All,
			RepeatMode.All => RepeatMode.One,
			_ => RepeatMode.Off,
		};
	}

	private void OnQueue(object sender, RoutedEventArgs e) => MainPage.Current.Navigate("queue");

	private void OnSound(object sender, RoutedEventArgs e) => MainPage.Current.ToggleSound();

	private void OnMini(object sender, RoutedEventArgs e) => MiniPlayer.Open();

	private void OnOpenNowPlaying(object sender, RoutedEventArgs e) => MainPage.Current.Navigate("nowplaying");
}
