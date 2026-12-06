using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WinRT;
using YtMusic.App.Controls;
using YtMusic.App.Platform;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Presentation.ViewModels;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;
public sealed partial class TrackListPage : Page, IReloadablePage
{










	// what the hero cover was made from, so it is not made again for every song added while the list loads
	private string? _heroKey;

	private TrackListRequest _request = new TrackListRequest(TrackListKind.Liked, null, L.T("Músicas curtidas"));

	private StackPanel? _queueTracks;

	private TextBlock? _queueCurrent;





	public TrackListViewModel ViewModel { get; }

	public TrackListPage()
	{
		ViewModel = App.GetService<TrackListViewModel>();
		InitializeComponent();
		ViewModel.Tracks.CollectionChanged += delegate
		{
			UpdateHero();
		};
	}

	private void UpdateHero()
	{
		int count = ViewModel.Tracks.Count;
		TrackCount.Text = (count == 1) ? L.T("1 faixa") : L.F("{0} faixas", count);
		ReorderHint.Visibility = (_request.Kind == TrackListKind.Local && count > 1) ? Visibility.Visible : Visibility.Collapsed;
		if (count > 0)
		{
			// albums and the liked songs keep the first song's cover; a playlist or mix shows the mosaic of its albums
			bool mosaic = _request.Kind == TrackListKind.Local
				|| (_request.Kind == TrackListKind.Playlist && _request.PlaylistId != null && !_request.PlaylistId.StartsWith("MP", StringComparison.Ordinal));
			string key = mosaic ? "m|" + string.Join("|", MosaicCovers.Pick(ViewModel.Tracks)) : "t|" + ViewModel.Tracks[0].ArtworkUrl;
			if (key != _heroKey)
			{
				_heroKey = key;
				HeroImage.Source = mosaic ? UiHelpers.ListCover(_request.PlaylistId, ViewModel.Tracks, 200) : UiHelpers.ImageAt(ViewModel.Tracks[0].ArtworkUrl, 200);
			}
		}
	}

	private void AddQueueDrawer()
	{
		QueueViewModel queue;
		TextBlock count;
		if (base.Content is Grid grid)
		{
			queue = App.GetService<QueueViewModel>();
			grid.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = new GridLength(1.0, GridUnitType.Star)
			});
			grid.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = new GridLength(320.0)
			});
			FrameworkElement[] array = grid.Children.OfType<FrameworkElement>().ToArray();
			for (int i = 0; i < array.Length; i++)
			{
				Grid.SetColumn(array[i], 0);
			}
			StackPanel stackPanel = new StackPanel
			{
				Spacing = 12.0
			};
			Grid grid2 = new Grid();
			grid2.Children.Add(new TextBlock
			{
				Text = L.T("Fila de reprodução"),
				FontSize = 18.0,
				FontWeight = FontWeights.SemiBold
			});
			count = new TextBlock
			{
				HorizontalAlignment = HorizontalAlignment.Right,
				Foreground = (Brush)Application.Current.Resources["Brush.TextSecondary"],
				FontSize = 11.0
			};
			grid2.Children.Add(count);
			stackPanel.Children.Add(grid2);
			_queueCurrent = new TextBlock
			{
				TextWrapping = TextWrapping.Wrap,
				FontSize = 12.0,
				Foreground = (Brush)Application.Current.Resources["Brush.Rose"]
			};
			stackPanel.Children.Add(_queueCurrent);
			_queueTracks = new StackPanel
			{
				Spacing = 6.0
			};
			ScrollViewer item = new ScrollViewer
			{
				VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
				MaxHeight = 500.0,
				Content = _queueTracks
			};
			stackPanel.Children.Add(item);
			StackPanel stackPanel2 = new StackPanel
			{
				Orientation = Orientation.Horizontal,
				Spacing = 8.0
			};
			Button button = new Button
			{
				Content = L.T("Abrir fila"),
				Style = (Style)Application.Current.Resources["Button.Glass"],
				HorizontalAlignment = HorizontalAlignment.Stretch
			};
			button.Click += delegate
			{
				((App)Application.Current).NavigateTo("queue");
			};
			Button button2 = new Button
			{
				Content = L.T("Limpar"),
				Style = (Style)Application.Current.Resources["Button.Glass"]
			};
			button2.Click += async delegate
			{
				await queue.ClearCommand.ExecuteAsync(null);
			};
			stackPanel2.Children.Add(button);
			stackPanel2.Children.Add(button2);
			stackPanel.Children.Add(stackPanel2);
			Border border = new Border
			{
				Background = (Brush)Application.Current.Resources["Brush.Surface"],
				BorderBrush = (Brush)Application.Current.Resources["Brush.Border"],
				BorderThickness = new Thickness(1.0),
				CornerRadius = new CornerRadius(14.0),
				Padding = new Thickness(14.0),
				Child = stackPanel
			};
			Grid.SetColumn(border, 1);
			Grid.SetRow(border, 0);
			Grid.SetRowSpan(border, grid.RowDefinitions.Count);
			grid.Children.Add(border);
			queue.Items.CollectionChanged += delegate
			{
				RefreshQueue();
			};
			queue.PropertyChanged += delegate
			{
				RefreshQueue();
			};
			RefreshQueue();
		}
		void RefreshQueue()
		{
			_queueTracks.Children.Clear();
			count.Text = L.F("{0} faixas", queue.Items.Count);
			_queueCurrent.Text = (string.IsNullOrWhiteSpace(queue.CurrentTitle) ? L.T("Nenhuma faixa tocando") : (L.T("Tocando agora · ") + queue.CurrentTitle));
			foreach (Track track in queue.Items.Take(12))
			{
				Button button3 = new Button
				{
					Background = (Brush)Application.Current.Resources["Brush.Subtle"],
					BorderThickness = new Thickness(0.0),
					Padding = new Thickness(7.0),
					CornerRadius = new CornerRadius(9.0),
					HorizontalContentAlignment = HorizontalAlignment.Stretch
				};
				Grid grid3 = new Grid
				{
					ColumnSpacing = 9.0
				};
				grid3.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = new GridLength(42.0)
				});
				grid3.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				});
				grid3.Children.Add(new Image
				{
					Width = 42.0,
					Height = 42.0,
					Stretch = Stretch.UniformToFill,
					Source = UiHelpers.ImageAt(track.ArtworkUrl, 64)
				});
				StackPanel stackPanel3 = new StackPanel
				{
					VerticalAlignment = VerticalAlignment.Center,
					Spacing = 3.0
				};
				stackPanel3.Children.Add(new TextBlock
				{
					Text = track.Title,
					FontSize = 12.0,
					TextTrimming = TextTrimming.CharacterEllipsis
				});
				stackPanel3.Children.Add(new TextBlock
				{
					Text = track.Artist,
					FontSize = 10.0,
					Foreground = (Brush)Application.Current.Resources["Brush.TextSecondary"],
					TextTrimming = TextTrimming.CharacterEllipsis
				});
				Grid.SetColumn(stackPanel3, 1);
				grid3.Children.Add(stackPanel3);
				button3.Content = grid3;
				button3.Click += async delegate
				{
					await queue.PlayIndexCommand.ExecuteAsync(track);
				};
				_queueTracks.Children.Add(button3);
			}
		}
	}

	public Task ReloadAsync()
	{
		return ViewModel.LoadAsync(_request);
	}

	protected override async void OnNavigatedTo(NavigationEventArgs e)
	{
		if (e.Parameter is TrackListRequest request)
		{
			_request = request;
		}
		if (_request.Kind == TrackListKind.Computer)
		{
			ViewModel.Computer.Changed += OnComputerChanged;
		}
		ApplyKind();
		await ViewModel.LoadAsync(_request);
		ApplyKind();
	}

	protected override void OnNavigatedFrom(NavigationEventArgs e)
	{
		base.OnNavigatedFrom(e);
		ViewModel.Computer.Changed -= OnComputerChanged;
		ViewModel.Detach();
	}

	private void OnTrackClick(object sender, ItemClickEventArgs e)
	{
		if (e.ClickedItem is Track parameter)
		{
			ViewModel.PlayTrackCommand.Execute(parameter);
		}
	}

	// ---------- Audial's own playlists ----------

	private void ApplyKind()
	{
		bool local = _request.Kind == TrackListKind.Local;
		bool computer = _request.Kind == TrackListKind.Computer;
		KindLabel.Text = computer ? L.T("NO SEU PC") : local ? L.T("SUA PLAYLIST") : ((_request.Kind == TrackListKind.Liked) ? L.T("CURTIDAS") : L.T("PLAYLIST"));
		FolderPanel.Visibility = computer ? Visibility.Visible : Visibility.Collapsed;
		if (computer)
		{
			ShowFolders();
		}
		RenameButton.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
		DeleteButton.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
		SaveAllText.Text = local ? L.T("Copiar para outra playlist") : L.T("Salvar em playlist");
		// Dragging a row reorders the ObservableCollection; OnDragCompleted saves the new order.
		TrackList.CanDragItems = local;
		TrackList.CanReorderItems = local;
		TrackList.AllowDrop = local;
		ReorderHint.Visibility = (local && ViewModel.Tracks.Count > 1) ? Visibility.Visible : Visibility.Collapsed;
	}

	// ---------- Músicas do PC ----------

	private bool _computerQueued;

	// the library reports from its own threads (and many times while a big folder is read): one refresh at a time on the UI
	private void OnComputerChanged(object? sender, EventArgs e)
	{
		if (_computerQueued)
		{
			return;
		}
		_computerQueued = true;
		DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, delegate
		{
			_computerQueued = false;
			if (_request.Kind == TrackListKind.Computer)
			{
				ViewModel.ShowComputer();
				ShowFolders();
				_heroKey = null;
				UpdateHero();
			}
		});
	}

	private void ShowFolders()
	{
		ILocalMusicLibrary library = ViewModel.Computer;
		ScanRing.IsActive = library.IsScanning;
		RescanButton.IsEnabled = !library.IsScanning && library.Folders.Count > 0;
		// the picked folders: only the small "x" takes one out (clicking the name used to take it out too, by surprise)
		List<UIElement> chips = new List<UIElement>();
		foreach (string folder in library.Folders)
		{
			string path = folder;
			StackPanel content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6.0 };
			content.Children.Add(new FontIcon { Glyph = "", FontSize = 12.0, VerticalAlignment = VerticalAlignment.Center });
			TextBlock name = new TextBlock { Text = System.IO.Path.GetFileName(path) is { Length: > 0 } n ? n : path, FontSize = 12.0, VerticalAlignment = VerticalAlignment.Center };
			ToolTipService.SetToolTip(name, path);
			content.Children.Add(name);
			Button remove = new Button
			{
				Content = new FontIcon { Glyph = "", FontSize = 9.0 },
				Padding = new Thickness(5.0),
				MinWidth = 0.0,
				MinHeight = 0.0,
				Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
				BorderThickness = new Thickness(0.0),
				VerticalAlignment = VerticalAlignment.Center
			};
			ToolTipService.SetToolTip(remove, L.T("Tirar esta pasta (os arquivos continuam no PC)"));
			AutomationProperties.SetName(remove, L.T("Tirar a pasta ") + path);
			remove.Click += delegate
			{
				library.RemoveFolder(path);
			};
			content.Children.Add(remove);
			chips.Add(new Border
			{
				Child = content,
				Padding = new Thickness(10.0, 2.0, 4.0, 2.0),
				CornerRadius = new CornerRadius(14.0),
				Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Brush.AccentSoft"]
			});
		}
		FolderList.ItemsSource = chips;
		ShowFolderFilter();
		DefaultFoldersHint.Visibility = library.UsesDefaultFolders || library.Folders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		DefaultFoldersHint.Text = library.Folders.Count == 0
			? L.T("Nenhuma pasta escolhida. Adicione uma pasta com músicas.")
			: L.T("Você ainda não escolheu pastas, então o Audial usa a pasta Música do Windows.");
	}

	private bool _fillingFilter;

	/// <summary>How many places the folder selector offers besides "Todas as pastas" (for --local-music-test).</summary>
	internal int FolderFilterPlaces => ViewModel.ComputerFolders.Count;

	/// <summary>Picks a place in the folder selector by name, as a click would (for --local-music-test); null shows them all.</summary>
	internal void PickFolderFilter(string? name)
	{
		object? item = FolderFilter.Items.FirstOrDefault(i => i is ComboBoxItem { Tag: TrackListViewModel.ComputerFolder f } && f.Name == name);
		FolderFilter.SelectedItem = item ?? (FolderFilter.Items.Count > 0 ? FolderFilter.Items[0] : null);
	}

	// the folder selector: "Todas as pastas" or one folder at a time (each folder inside a picked one, and its loose files)
	private void ShowFolderFilter()
	{
		IReadOnlyList<TrackListViewModel.ComputerFolder> places = ViewModel.ComputerFolders;
		TrackListViewModel.ComputerFolder? selected = ViewModel.SelectedComputerFolder;
		FolderFilterPanel.Visibility = places.Count > 1 || selected != null ? Visibility.Visible : Visibility.Collapsed;
		KindLabel.Text = selected == null ? L.T("NO SEU PC") : L.T("NO SEU PC") + " · " + selected.Name.ToUpperInvariant();
		_fillingFilter = true;
		try
		{
			FolderFilter.Items.Clear();
			ComboBoxItem all = new ComboBoxItem { Content = L.F("Todas as pastas ({0})", ViewModel.ComputerTotal) };
			FolderFilter.Items.Add(all);
			ComboBoxItem? pick = null;
			foreach (TrackListViewModel.ComputerFolder place in places)
			{
				ComboBoxItem item = new ComboBoxItem
				{
					Content = place.DirectOnly && places.Count > 1
						? L.F("{0}: soltas na pasta ({1})", place.Name, place.Count)
						: $"{place.Name} ({place.Count})",
					Tag = place
				};
				ToolTipService.SetToolTip(item, place.Path);
				FolderFilter.Items.Add(item);
				if (place == selected)
				{
					pick = item;
				}
			}
			FolderFilter.SelectedItem = pick ?? all;
		}
		finally
		{
			_fillingFilter = false;
		}
	}

	private void OnFolderFilterChanged(object sender, SelectionChangedEventArgs e)
	{
		if (_fillingFilter || FolderFilter.SelectedItem is not ComboBoxItem item)
		{
			return;
		}
		ViewModel.SelectComputerFolder(item.Tag as TrackListViewModel.ComputerFolder);
		ShowFolderFilter();
		_heroKey = null;
		UpdateHero();
	}

	/// <summary>Windows' folder picker on the main window; null when the person cancels (or picks a folder with no path).</summary>
	public static async Task<string?> PickFolderAsync()
	{
		Windows.Storage.Pickers.FolderPicker picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.MusicLibrary };
		picker.FileTypeFilter.Add("*");
		WinRT.Interop.InitializeWithWindow.Initialize(picker, ((App)Application.Current).MainWindowHandle);
		Windows.Storage.StorageFolder? folder = await picker.PickSingleFolderAsync();
		return folder != null && !string.IsNullOrEmpty(folder.Path) ? folder.Path : null;
	}

	private async void OnAddFolder(object sender, RoutedEventArgs e)
	{
		string? folder = await PickFolderAsync();
		if (folder != null)
		{
			ViewModel.Computer.AddFolder(folder);
		}
	}

	private async void OnRescan(object sender, RoutedEventArgs e)
	{
		await ViewModel.Computer.RescanAsync();
	}

	private void OnDragCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
	{
		if (_request.Kind == TrackListKind.Local && _request.PlaylistId != null)
		{
			App.GetService<ILocalPlaylists>().Reorder(_request.PlaylistId, ViewModel.Tracks.Select((Track t) => t.Id).ToArray());
		}
	}

	private LocalPlaylist? CurrentLocal()
	{
		return (_request.Kind == TrackListKind.Local && _request.PlaylistId != null) ? App.GetService<ILocalPlaylists>().Get(_request.PlaylistId) : null;
	}

	private async void OnRename(object sender, RoutedEventArgs e)
	{
		LocalPlaylist? playlist = CurrentLocal();
		if ((object?)playlist != null)
		{
			await PlaylistsPage.RenameAsync(XamlRoot, App.GetService<ILocalPlaylists>(), playlist);
		}
	}

	private async void OnDelete(object sender, RoutedEventArgs e)
	{
		LocalPlaylist? playlist = CurrentLocal();
		if ((object?)playlist != null && await PlaylistsPage.DeleteAsync(XamlRoot, App.GetService<ILocalPlaylists>(), playlist))
		{
			if (base.Frame.CanGoBack)
			{
				base.Frame.GoBack();
			}
			else
			{
				((App)Application.Current).NavigateTo("playlists");
			}
		}
	}

	private void OnSaveAll(object sender, RoutedEventArgs e)
	{
		Track[] tracks = ViewModel.Tracks.ToArray();
		if (tracks.Length > 0)
		{
			PlaylistMenu.ShowAddMenu((FrameworkElement)sender, tracks);
		}
	}

	private void OnTrackContext(UIElement sender, ContextRequestedEventArgs args)
	{
		if (UiHelpers.ItemOf(sender) is Track track)
		{
			PlaylistMenu.OnContextRequested(sender, args, track, RemoveItem(track));
		}
	}

	private void OnMoreClick(object sender, RoutedEventArgs e)
	{
		if (UiHelpers.ItemOf(sender) is Track track)
		{
			PlaylistMenu.ShowForTrack((FrameworkElement)sender, track, null, RemoveItem(track));
		}
	}

	private Action<MenuFlyout>? RemoveItem(Track track)
	{
		string? id = (_request.Kind == TrackListKind.Local) ? _request.PlaylistId : null;
		if (id == null)
		{
			return null;
		}
		return delegate(MenuFlyout menu)
		{
			menu.Items.Add(new MenuFlyoutSeparator());
			MenuFlyoutItem remove = new MenuFlyoutItem { Text = L.T("Remover desta playlist"), Icon = new FontIcon { Glyph = "\uE74D" } };
			remove.Click += delegate
			{
				App.GetService<ILocalPlaylists>().Remove(id, track.Id);
			};
			menu.Items.Add(remove);
		};
	}

	private void OnEnqueueClick(object sender, RoutedEventArgs e)
	{
		if (UiHelpers.ItemOf(sender) is Track dataContext)
		{
			ViewModel.EnqueueCommand.Execute(dataContext);
		}
	}






}
