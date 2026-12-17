using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.Foundation;
using YtMusic.App.Platform;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;

/// <summary>Audial's own playlists (saved on this PC): create, open, rename, delete, save the queue as one.</summary>
public sealed partial class PlaylistsPage : Page
{
	private readonly ILocalPlaylists _store;

	private readonly PlaybackCoordinator _playback;

	public PlaylistsPage()
	{
		_store = App.GetService<ILocalPlaylists>();
		_playback = App.GetService<PlaybackCoordinator>();
		InitializeComponent();
		base.Loaded += delegate
		{
			_store.Changed += OnStoreChanged;
			Refresh();
		};
		base.Unloaded += delegate
		{
			_store.Changed -= OnStoreChanged;
		};
	}

	protected override void OnNavigatedTo(NavigationEventArgs e)
	{
		Refresh();
	}

	private void OnStoreChanged(object? sender, EventArgs e)
	{
		DispatcherQueue.TryEnqueue(Refresh);
	}

	private void Refresh()
	{
		LocalPlaylist[] all = _store.All.ToArray();
		PlaylistGrid.ItemsSource = all;
		EmptyState.Visibility = (all.Length == 0) ? Visibility.Visible : Visibility.Collapsed;
		SaveQueueButton.IsEnabled = _playback.Queue.Items.Any((Track t) => !t.IsDemo);
	}

	private async void OnCreate(object sender, RoutedEventArgs e)
	{
		LocalPlaylist? playlist = await PlaylistMenu.CreateAsync((FrameworkElement)sender, Array.Empty<Track>());
		if ((object?)playlist != null)
		{
			Open(playlist);
		}
	}

	private async void OnSaveQueue(object sender, RoutedEventArgs e)
	{
		Track[] tracks = _playback.Queue.Items.Where((Track t) => !t.IsDemo).ToArray();
		if (tracks.Length > 0)
		{
			await PlaylistMenu.CreateAsync((FrameworkElement)sender, tracks);
		}
	}

	private async void OnFollow(object sender, RoutedEventArgs e)
	{
		LocalPlaylist? playlist = await FollowPlaylistDialog.ShowAsync(XamlRoot);
		if ((object?)playlist != null)
		{
			Open(playlist);
		}
	}

	private void OnImport(object sender, RoutedEventArgs e)
	{
		base.Frame.Navigate(typeof(SpotifyImportPage));
	}

	private void OnPlaylistClick(object sender, ItemClickEventArgs e)
	{
		if (e.ClickedItem is LocalPlaylist playlist)
		{
			Open(playlist);
		}
	}

	private void Open(LocalPlaylist playlist)
	{
		base.Frame.Navigate(typeof(TrackListPage), new TrackListRequest(TrackListKind.Local, playlist.Id, playlist.Title));
	}

	private void OnPlaylistContext(UIElement sender, ContextRequestedEventArgs args)
	{
		if (!(sender is FrameworkElement { DataContext: LocalPlaylist playlist } anchor))
		{
			return;
		}
		args.Handled = true;
		MenuFlyout menu = new MenuFlyout();
		MenuFlyoutItem play = new MenuFlyoutItem { Text = L.T("Tocar"), Icon = new FontIcon { Glyph = "" }, IsEnabled = playlist.Tracks.Count > 0 };
		play.Click += async delegate
		{
			await _playback.PlayQueueAsync(playlist.Tracks, 0, new PlaySource(PlaySourceKind.LocalPlaylist, playlist.Title, playlist.Id));
		};
		MenuFlyoutItem rename = new MenuFlyoutItem { Text = L.T("Renomear"), Icon = new FontIcon { Glyph = "" } };
		rename.Click += async delegate
		{
			await RenameAsync(XamlRoot, _store, playlist);
		};
		MenuFlyoutItem delete = new MenuFlyoutItem { Text = L.T("Apagar"), Icon = new FontIcon { Glyph = "" } };
		delete.Click += async delegate
		{
			await DeleteAsync(XamlRoot, _store, playlist);
		};
		menu.Items.Add(play);
		if (playlist.Link != null)
		{
			MenuFlyoutItem sync = new MenuFlyoutItem { Text = L.T("Atualizar agora"), Icon = new FontIcon { Glyph = "\uE72C" } };
			sync.Click += async delegate
			{
				await PlaylistFollowService.SyncAsync(playlist, retryMissing: true, null, System.Threading.CancellationToken.None);
			};
			MenuFlyoutItem unlink = new MenuFlyoutItem { Text = L.T("Parar de sincronizar"), Icon = new FontIcon { Glyph = "\uE71A" } };
			unlink.Click += delegate
			{
				_store.Unlink(playlist.Id);
			};
			menu.Items.Add(sync);
			menu.Items.Add(unlink);
		}
		menu.Items.Add(rename);
		menu.Items.Add(delete);
		if (args.TryGetPosition(sender, out Point p))
		{
			menu.ShowAt(anchor, new FlyoutShowOptions { Position = p });
		}
		else
		{
			menu.ShowAt(anchor);
		}
	}

	public static async System.Threading.Tasks.Task RenameAsync(XamlRoot root, ILocalPlaylists store, LocalPlaylist playlist)
	{
		string? name = await PlaylistMenu.AskNameAsync(root, L.T("Renomear playlist"), playlist.Title, L.T("Salvar"));
		if (name != null)
		{
			store.Rename(playlist.Id, name);
		}
	}

	public static async System.Threading.Tasks.Task<bool> DeleteAsync(XamlRoot root, ILocalPlaylists store, LocalPlaylist playlist)
	{
		string count = UiHelpers.Songs(playlist.Tracks.Count);
		if (!await PlaylistMenu.ConfirmAsync(root, L.T("Apagar “") + playlist.Title + "”?", L.F("A playlist ({0}) sai deste PC. As músicas continuam no YouTube Music.", count), L.T("Apagar")))
		{
			return false;
		}
		store.Delete(playlist.Id);
		return true;
	}
}
