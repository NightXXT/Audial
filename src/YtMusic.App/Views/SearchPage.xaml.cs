using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WinRT;
using Windows.System;
using YtMusic.App.Controls;
using YtMusic.App.Platform;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Localization;
using YtMusic.Core.Models;
using YtMusic.Presentation.ViewModels;

namespace YtMusic.App.Views;
public sealed partial class SearchPage : Page, IReloadablePage
{






















	public SearchViewModel ViewModel { get; }

	/// <summary>"Em alta esta semana": as mais tocadas no mundo (Top 100 das paradas), enquanto a busca está vazia.</summary>
	public ObservableCollection<TrendRow> Trends { get; } = new ObservableCollection<TrendRow>();

	/// <summary>Embaixo, as mais tocadas do Brasil.</summary>
	public ObservableCollection<TrendRow> BrazilTrends { get; } = new ObservableCollection<TrendRow>();

	// uma busca nas paradas a cada 6 horas, para a sessão toda
	private static IReadOnlyList<Track>? _trendCache;
	private static IReadOnlyList<Track>? _brazilCache;
	private static DateTime _trendAt;

	public SearchPage()
	{
		ViewModel = App.GetService<SearchViewModel>();
		InitializeComponent();
		SearchSuggestionsPopup.Attach(QueryBox, text =>
		{
			ViewModel.Query = text;
			ViewModel.SearchCommand.Execute(null);
		});
		UpdatePills("All");
		ViewModel.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName is "State" or "Query")
			{
				ShowTrendsIfIdle();
			}
			if (e.PropertyName is "State" or "RestPending")
			{
				AskRestIfAtEnd();
			}
			if (e.PropertyName == "HasNotice")
			{
				if (ViewModel.HasNotice)
				{
					_noticeTimer.Start();
				}
				else
				{
					_noticeTimer.Stop();
				}
			}
		};
		Loaded += async (_, _) =>
		{
			ShowTrendsIfIdle();
			await LoadTrendsAsync();
		};
		_noticeTimer.Tick += (_, _) =>
		{
			ViewModel.RefreshNotice();
			if (ViewModel.CanRetry)
			{
				_noticeTimer.Stop();
			}
		};
		Unloaded += (_, _) => _noticeTimer.Stop();
		AllScroll.SizeChanged += (_, _) => AskRestIfAtEnd();
	}

	/// <summary>Counts the wait of a refused search down on screen.</summary>
	private readonly DispatcherTimer _noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.0) };

	private int SongsColumn(bool besideBest)
	{
		return besideBest ? 1 : 0;
	}

	private int SongsSpan(bool besideBest)
	{
		return besideBest ? 1 : 2;
	}

	private void OnAllViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
	{
		AskRestIfAtEnd();
	}

	/// <summary>Playlists and artists cost two more requests to YouTube: only when the end of the songs is on screen.</summary>
	private void AskRestIfAtEnd()
	{
		if (!ViewModel.RestPending)
		{
			return;
		}
		// after the new songs were measured, or the empty page would always look like its own end
		DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
		{
			if (ViewModel.RestPending && ViewModel.ShowAll && ViewModel.IsContent && AllScroll.ActualHeight > 0)
			{
				AllScroll.UpdateLayout();
				if (AllScroll.VerticalOffset >= AllScroll.ScrollableHeight - 60)
				{
					await ViewModel.LoadRestAsync();
				}
			}
		});
	}

	private void ShowTrendsIfIdle()
	{
		bool idle = ViewModel.State == ViewState.Empty && string.IsNullOrWhiteSpace(ViewModel.Query) && Trends.Count > 0;
		TrendPanel.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
		StateBox.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
	}

	private async Task LoadTrendsAsync()
	{
		try
		{
			if (_trendCache == null || DateTime.UtcNow - _trendAt > TimeSpan.FromHours(6))
			{
				var library = App.GetService<YtMusic.Core.Abstractions.ILibraryProvider>();
				if (App.GetService<ShellViewModel>().IsDemo || library is not YtMusic.Core.Abstractions.IMusicLibraryProvider)
				{
					Track[] demo = (await library.SearchAsync("a", SearchKind.Tracks, System.Threading.CancellationToken.None)).Tracks.ToArray();
					_trendCache = demo.Take(8).ToArray();
					_brazilCache = demo.Skip(8).Take(8).ToArray();
					TrendWhere.Text = L.T("DEMONSTRAÇÃO");
				}
				else
				{
					var world = TopOfChartAsync(library, "ZZ");
					var brazil = TopOfChartAsync(library, "BR");
					await Task.WhenAll(world, brazil);
					_trendCache = world.Result;
					_brazilCache = brazil.Result;
				}
				_trendAt = DateTime.UtcNow;
			}
			Fill(Trends, _trendCache);
			Fill(BrazilTrends, _brazilCache);
			BrazilHeader.Visibility = BrazilTrends.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
			_ = FindTrendCoversAsync(Trends, _trendCache);
			_ = FindTrendCoversAsync(BrazilTrends, _brazilCache);
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("Em alta na busca: " + ex.Message);
		}
		ShowTrendsIfIdle();
	}

	private readonly CancellationTokenSource _left = new CancellationTokenSource();

	/// <summary>As paradas são clipes, que não têm capa de álbum: ela entra quando é achada, com a página aberta.</summary>
	private async Task FindTrendCoversAsync(ObservableCollection<TrendRow> rows, IReadOnlyList<Track>? tracks)
	{
		if (!(tracks is Track[] list) || !(App.GetService<ILibraryProvider>() is ICoverFinder finder))
		{
			return;
		}
		try
		{
			await foreach ((string id, string cover) in finder.FindCoversAsync(list.ToArray(), list.Length, _left.Token))
			{
				int at = Array.FindIndex(list, (Track t) => t.Id == id);
				list[at] = list[at] with { ArtworkUrl = cover };
				if (at < rows.Count)
				{
					rows[at] = new TrendRow(rows[at].Rank, list[at], list);
				}
			}
		}
		catch (OperationCanceledException)
		{
		}
	}

	protected override void OnNavigatedFrom(NavigationEventArgs e)
	{
		_left.Cancel();
		base.OnNavigatedFrom(e);
	}

	/// <summary>As 8 primeiras do Top 100 de um país ("ZZ" é o mundo).</summary>
	private static async Task<IReadOnlyList<Track>> TopOfChartAsync(YtMusic.Core.Abstractions.ILibraryProvider library, string country)
	{
		try
		{
			var music = App.GetService<YtMusic.Services.Library.YouTubeMusicLibraryProvider>();
			IReadOnlyList<PlaylistSummary> charts = await music.GetChartsAsync(country, System.Threading.CancellationToken.None);
			PlaylistSummary? top = charts.FirstOrDefault(p => p.Title.Contains("Top 100", StringComparison.OrdinalIgnoreCase)) ?? charts.FirstOrDefault();
			return top == null ? Array.Empty<Track>() : (await library.GetPlaylistTracksAsync(top.Id, null, System.Threading.CancellationToken.None)).Items.Take(8).ToArray();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose($"Em alta ({country}): " + ex.Message);
			return Array.Empty<Track>();
		}
	}

	private static void Fill(ObservableCollection<TrendRow> rows, IReadOnlyList<Track>? tracks)
	{
		rows.Clear();
		int n = 1;
		foreach (Track t in tracks ?? Array.Empty<Track>())
		{
			rows.Add(new TrendRow(n++.ToString("00"), t, tracks!));
		}
	}

	private async void OnTrendClick(object sender, RoutedEventArgs e)
	{
		if (UiHelpers.ItemOf(sender) is TrendRow row)
		{
			int index = row.List.ToList().FindIndex(t => t.Id == row.Track.Id);
			await App.GetService<YtMusic.Core.Playback.PlaybackCoordinator>().PlayPickedAsync(row.List, Math.Max(0, index));
		}
	}

	private void OnTrendContext(UIElement sender, ContextRequestedEventArgs args)
	{
		if (UiHelpers.ItemOf(sender) is TrendRow row)
		{
			PlaylistMenu.OnContextRequested(sender, args, row.Track);
		}
	}

	public Task ReloadAsync()
	{
		return ViewModel.ReloadAsync();
	}

	protected override async void OnNavigatedTo(NavigationEventArgs e)
	{
		base.OnNavigatedTo(e);
		if (e.Parameter is string text && !string.IsNullOrWhiteSpace(text))
		{
			ViewModel.Query = text;
			await ViewModel.SearchCommand.ExecuteAsync(null);
		}
	}

	private void OnQueryKeyDown(object sender, KeyRoutedEventArgs e)
	{
		if (e.Key == VirtualKey.Enter)
		{
			ViewModel.SearchCommand.Execute(null);
		}
	}

	private void OnPillClick(object sender, RoutedEventArgs e)
	{
		if (!(sender is Button { Tag: string tag }))
		{
			return;
		}
		if (tag == "All")
		{
			ViewModel.SelectAll();
		}
		else if (Enum.TryParse<SearchKind>(tag, out var result))
		{
			ViewModel.SelectKind(result);
		}
		UpdatePills(tag);
	}

	private void UpdatePills(string tag)
	{
		foreach (Button item in Pills.Children.OfType<Button>())
		{
			bool flag = item.Tag as string == tag;
			item.Background = (Brush)Application.Current.Resources[flag ? "Brush.PlayGradient" : "Brush.QuietGlass"];
			item.Foreground = (Brush)Application.Current.Resources[flag ? "Brush.AccentText" : "Brush.TextSecondary"];
		}
	}

	private void OnBestClick(object sender, RoutedEventArgs e)
	{
		PlaylistSummary best = ViewModel.Best;
		if ((object)best != null)
		{
			OpenPlaylist(best);
		}
	}

	private void OnPlaylistCardClick(object sender, RoutedEventArgs e)
	{
		if (UiHelpers.ItemOf(sender) is PlaylistSummary dataContext)
		{
			OpenPlaylist(dataContext);
		}
	}

	private void OnTrackContext(UIElement sender, ContextRequestedEventArgs args)
	{
		if (UiHelpers.ItemOf(sender) is Track track)
		{
			PlaylistMenu.OnContextRequested(sender, args, track);
		}
	}

	private void OnMoreClick(object sender, RoutedEventArgs e)
	{
		if (UiHelpers.ItemOf(sender) is Track track)
		{
			PlaylistMenu.ShowForTrack((FrameworkElement)sender, track);
		}
	}

	private void OnTopTrackClick(object sender, RoutedEventArgs e)
	{
		if (UiHelpers.ItemOf(sender) is Track dataContext)
		{
			ViewModel.PlayTrackCommand.Execute(dataContext);
		}
	}

	private void OpenPlaylist(PlaylistSummary playlist)
	{
		base.Frame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Playlist, playlist.Id, playlist.Title));
	}

	private void OnChannelCardClick(object sender, RoutedEventArgs e)
	{
		if (UiHelpers.ItemOf(sender) is ChannelSummary dataContext)
		{
			base.Frame.Navigate(typeof(ArtistPage), dataContext);
		}
	}

	private void OnChannelClick(object sender, ItemClickEventArgs e)
	{
		if (e.ClickedItem is ChannelSummary parameter)
		{
			base.Frame.Navigate(typeof(ArtistPage), parameter);
		}
	}

	private void OnTrackClick(object sender, ItemClickEventArgs e)
	{
		if (e.ClickedItem is Track parameter)
		{
			ViewModel.PlayTrackCommand.Execute(parameter);
		}
	}

	private void OnEnqueueClick(object sender, RoutedEventArgs e)
	{
		if (UiHelpers.ItemOf(sender) is Track dataContext)
		{
			ViewModel.EnqueueCommand.Execute(dataContext);
		}
	}

	private void OnPlaylistClick(object sender, ItemClickEventArgs e)
	{
		if (e.ClickedItem is PlaylistSummary playlistSummary)
		{
			base.Frame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Playlist, playlistSummary.Id, playlistSummary.Title));
		}
	}






}
