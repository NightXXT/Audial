using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Mobile.Platform;
using YtMusic.Presentation.ViewModels;

namespace YtMusic.Mobile;

public sealed partial class MainPage : Page
{
	private readonly SearchViewModel _search = App.Services.GetRequiredService<SearchViewModel>();

	private readonly PlaybackCoordinator _playback = App.Services.GetRequiredService<PlaybackCoordinator>();

	private readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();

	public MainPage()
	{
		InitializeComponent();
		Results.ItemsSource = _search.Tracks;
		// os eventos do player podem chegar de outra thread: a tela só muda na dela
		_playback.CurrentTrackChanged += (_, _) => OnUi(ShowCurrent);
		_playback.Player.StateChanged += (_, state) => OnUi(() => PlayPauseIcon.Symbol = state is PlayerState.Playing or PlayerState.Loading ? Symbol.Pause : Symbol.Play);
		_playback.Player.PositionChanged += (_, _) => OnUi(() =>
		{
			double total = _playback.Player.Duration.TotalSeconds;
			NowProgress.Value = total > 0 ? _playback.Player.Position.TotalSeconds / total : 0;
		});
		_playback.PlaybackError += (_, message) => OnUi(() => ShowError(message));
		_playback.Player.Failed += (_, failure) => OnUi(() => ShowError(failure.Message));
		SystemBars.Changed += () => OnUi(ApplyInsets);
		YtMusic.App.App.Changed += () => OnUi(() =>
		{
			if (LogPanel.Visibility == Visibility.Visible)
			{
				LogText.Text = YtMusic.App.App.Text();
			}
		});
		ApplyInsets();
		ShowCurrent();
	}

	private void OnUi(Action action)
	{
		if (_ui.HasThreadAccess)
		{
			action();
		}
		else
		{
			_ui.TryEnqueue(() => action());
		}
	}

	private void ApplyInsets() => Root.Padding = SystemBars.Insets;

	private void ShowError(string message)
	{
		YtMusic.App.App.Diagnose("Erro ao tocar: " + message);
		ErrorText.Text = "Não deu para tocar: " + message;
		ErrorBar.Visibility = Visibility.Visible;
	}

	private void OnErrorTapped(object sender, TappedRoutedEventArgs e) => ErrorBar.Visibility = Visibility.Collapsed;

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
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose("Busca falhou: " + ex);
		}
		finally
		{
			Busy.IsActive = false;
		}
		YtMusic.App.App.Diagnose($"Busca \"{query}\": {_search.Tracks.Count} músicas ({_search.State})");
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

	private async void OnTrackClick(object sender, ItemClickEventArgs e)
	{
		if (e.ClickedItem is not Track track)
		{
			return;
		}
		ErrorBar.Visibility = Visibility.Collapsed;
		YtMusic.App.App.Diagnose($"Tocar {track.Id} ({track.Title})");
		try
		{
			await _search.PlayTrackCommand.ExecuteAsync(track);
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose("Tocar falhou: " + ex);
			ShowError(ex.Message);
		}
	}

	private void OnPlayPauseClick(object sender, RoutedEventArgs e) => _ = _playback.TogglePlayPauseAsync();

	private void OnNextClick(object sender, RoutedEventArgs e) => _ = _playback.NextAsync();

	private void OnLogClick(object sender, RoutedEventArgs e)
	{
		bool show = LogPanel.Visibility != Visibility.Visible;
		LogText.Text = show ? YtMusic.App.App.Text() : "";
		LogPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
	}
}
