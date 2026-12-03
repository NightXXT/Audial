using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;

namespace YtMusic.Mobile;

public sealed partial class MainPage : Page
{
	private readonly SearchViewModel _search = App.Services.GetRequiredService<SearchViewModel>();

	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();

	public MainPage()
	{
		InitializeComponent();
		Results.ItemsSource = _search.Tracks;
		_playback.CurrentTrackChanged += (_, _) => ShowCurrent();
		_playback.Player.StateChanged += (_, state) => PlayPauseIcon.Symbol = state is PlayerState.Playing or PlayerState.Loading ? Symbol.Pause : Symbol.Play;
		_playback.Player.PositionChanged += (_, _) =>
		{
			double total = _playback.Player.Duration.TotalSeconds;
			NowProgress.Value = total > 0 ? _playback.Player.Position.TotalSeconds / total : 0;
		};
		_playback.PlaybackError += (_, message) => Message.Text = message;
		ShowCurrent();
	}

	private void ShowCurrent()
	{
		Track? track = _playback.CurrentTrack;
		NowTitle.Text = track?.Title ?? "Nada tocando";
		NowArtist.Text = track?.Artist ?? "";
		NowArt.Source = track?.ArtworkUrl is string url ? new BitmapImage(new Uri(url)) : null;
	}

	private async Task SearchAsync()
	{
		string query = QueryBox.Text.Trim();
		if (query.Length == 0)
		{
			return;
		}
		_search.Query = query;
		_search.SelectKind(SearchKind.Tracks);
		Busy.IsActive = true;
		Message.Visibility = Visibility.Collapsed;
		try
		{
			await _search.SearchCommand.ExecuteAsync(null);
		}
		finally
		{
			Busy.IsActive = false;
		}
		if (_search.Tracks.Count == 0)
		{
			Message.Text = string.IsNullOrEmpty(_search.StateMessage) ? "Nada encontrado." : _search.StateMessage;
			Message.Visibility = Visibility.Visible;
		}
	}

	private void OnQueryKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == Windows.System.VirtualKey.Enter)
		{
			_ = SearchAsync();
		}
	}

	private void OnSearchClick(object sender, RoutedEventArgs e) => _ = SearchAsync();

	private void OnTrackClick(object sender, ItemClickEventArgs e)
	{
		if (e.ClickedItem is Track track)
		{
			_ = _search.PlayTrackCommand.ExecuteAsync(track);
		}
	}

	private void OnPlayPauseClick(object sender, RoutedEventArgs e) => _ = _playback.TogglePlayPauseAsync();

	private void OnNextClick(object sender, RoutedEventArgs e) => _ = _playback.NextAsync();
}
