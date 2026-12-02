using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform;

/// <summary>
/// "Adicionar à playlist" everywhere a song appears: the right-click menu of a track, the ⋯ buttons, the
/// Tocando agora page and "Salvar fila como playlist". Also the small dialogs that name, rename and delete
/// Audial's own playlists.
/// </summary>
public static class PlaylistMenu
{
	private static ILocalPlaylists Store => App.GetService<ILocalPlaylists>();

	/// <summary>The menu of one track: queue, playlists, plus whatever the page adds (e.g. "Remover desta playlist").</summary>
	public static void ShowForTrack(FrameworkElement anchor, Track track, Point? at = null, Action<MenuFlyout>? extra = null)
	{
		MenuFlyout menu = new MenuFlyout();
		MenuFlyoutItem enqueue = new MenuFlyoutItem
		{
			Text = L.T("Adicionar à fila"),
			Icon = new FontIcon { Glyph = "" }
		};
		enqueue.Click += delegate
		{
			App.GetService<PlaybackCoordinator>().Enqueue(track);
			Notify(anchor, L.T("Adicionada à fila"));
		};
		menu.Items.Add(enqueue);
		if (App.GetService<Recommendations.Recommender>().CanMix(track))
		{
			MenuFlyoutItem mix = new MenuFlyoutItem
			{
				Text = L.T("Mix desta música"),
				Icon = new FontIcon { Glyph = "" }
			};
			mix.Click += async delegate
			{
				await PlaySongMixAsync(anchor, track);
			};
			menu.Items.Add(mix);
		}
		MenuFlyoutSubItem add = new MenuFlyoutSubItem
		{
			Text = L.T("Adicionar à playlist"),
			Icon = new FontIcon { Glyph = "" }
		};
		FillAddItems(add.Items, anchor, new Track[1] { track });
		menu.Items.Add(add);
		extra?.Invoke(menu);
		Show(menu, anchor, at);
	}

	private static bool _mixing;

	/// <summary>"Mix desta música": the song plays (or goes on playing) followed by ~25 songs of its style and mood.</summary>
	public static async Task PlaySongMixAsync(FrameworkElement anchor, Track track)
	{
		if (_mixing)
		{
			return;
		}
		_mixing = true;
		try
		{
			Notify(anchor, L.T("Montando o mix…"));
			IReadOnlyList<Track> mix = await App.GetService<Recommendations.Recommender>().SongMixAsync(track, 25, System.Threading.CancellationToken.None);
			if (mix.Count == 0)
			{
				Notify(anchor, L.T("Não deu pra montar o mix agora"));
				return;
			}
			await App.GetService<PlaybackCoordinator>().PlayMixAsync(track, mix, new PlaySource(PlaySourceKind.Mix, track.Title, "audial:song-mix:" + track.Id));
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose($"Mix desta música falhou: {ex.GetType().Name} {ex.Message}");
			Notify(anchor, L.T("Não deu pra montar o mix agora"));
		}
		finally
		{
			_mixing = false;
		}
	}

	/// <summary>A flat menu that adds these tracks to a playlist (used by buttons that are already about adding).</summary>
	public static void ShowAddMenu(FrameworkElement anchor, IReadOnlyList<Track> tracks)
	{
		MenuFlyout menu = new MenuFlyout();
		FillAddItems(menu.Items, anchor, tracks);
		Show(menu, anchor, null);
	}

	/// <summary>Opens the track menu where the user right-clicked (or pressed the menu key / Shift+F10).</summary>
	public static void OnContextRequested(UIElement sender, ContextRequestedEventArgs args, Track track, Action<MenuFlyout>? extra = null)
	{
		if (sender is FrameworkElement anchor)
		{
			args.Handled = true;
			ShowForTrack(anchor, track, args.TryGetPosition(sender, out Point p) ? p : null, extra);
		}
	}

	private static void Show(MenuFlyout menu, FrameworkElement anchor, Point? at)
	{
		if (at.HasValue)
		{
			menu.ShowAt(anchor, new FlyoutShowOptions { Position = at.Value });
		}
		else
		{
			menu.ShowAt(anchor);
		}
	}

	private static void FillAddItems(IList<MenuFlyoutItemBase> items, FrameworkElement anchor, IReadOnlyList<Track> tracks)
	{
		MenuFlyoutItem create = new MenuFlyoutItem
		{
			Text = L.T("Nova playlist…"),
			Icon = new FontIcon { Glyph = "" }
		};
		create.Click += async delegate
		{
			await CreateAsync(anchor, tracks);
		};
		items.Add(create);
		IReadOnlyList<LocalPlaylist> all = Store.All;
		if (all.Count > 0)
		{
			items.Add(new MenuFlyoutSeparator());
		}
		foreach (LocalPlaylist playlist in all.Take(20))
		{
			HashSet<string> have = playlist.Tracks.Select((Track t) => t.Id).ToHashSet();
			bool already = tracks.Count > 0 && tracks.All((Track t) => have.Contains(t.Id));
			MenuFlyoutItem item = new MenuFlyoutItem
			{
				Text = playlist.Title,
				Icon = new FontIcon { Glyph = already ? "" : "" }
			};
			string id = playlist.Id, title = playlist.Title;
			item.Click += delegate
			{
				if (tracks.Any((Track t) => t.IsDemo))
				{
					Notify(anchor, L.T("Músicas de demonstração não entram em playlists"));
					return;
				}
				int added = Store.Add(id, tracks);
				Notify(anchor, (added == 0) ? (L.T("Já está em “") + title + "”") : ((added == 1) ? ("Adicionada a “" + title + "”") : L.F("{0} músicas adicionadas a “{1}”", added, title)));
			};
			items.Add(item);
		}
	}

	/// <summary>Asks for a name and creates a playlist with these tracks (none for an empty one). Null if cancelled.</summary>
	public static async Task<LocalPlaylist?> CreateAsync(FrameworkElement anchor, IReadOnlyList<Track> tracks)
	{
		if (tracks.Any((Track t) => t.IsDemo))
		{
			Notify(anchor, L.T("Músicas de demonstração não entram em playlists"));
			return null;
		}
		string? name = await AskNameAsync(anchor.XamlRoot, L.T("Nova playlist"), "", L.T("Criar"));
		if (name == null)
		{
			return null;
		}
		LocalPlaylist playlist = Store.Create(name, tracks);
		Notify(anchor, (tracks.Count == 0) ? (L.T("Playlist “") + playlist.Title + L.T("” criada")) : ((tracks.Count == 1) ? ("Adicionada a “" + playlist.Title + "”") : L.F("“{0}” criada com {1} músicas", playlist.Title, playlist.Tracks.Count)));
		return playlist;
	}

	public static async Task<string?> AskNameAsync(XamlRoot root, string heading, string initial, string primary)
	{
		TextBox box = new TextBox
		{
			Text = initial,
			PlaceholderText = L.T("Nome da playlist"),
			MaxLength = 80,
			MinWidth = 320
		};
		ContentDialog dialog = new ContentDialog
		{
			XamlRoot = root,
			RequestedTheme = ElementTheme.Dark,
			Title = heading,
			Content = box,
			PrimaryButtonText = primary,
			CloseButtonText = L.T("Cancelar"),
			DefaultButton = ContentDialogButton.Primary
		};
		dialog.Opened += delegate
		{
			box.Focus(FocusState.Programmatic);
			box.SelectAll();
		};
		box.KeyDown += delegate(object _, KeyRoutedEventArgs e)
		{
			if (e.Key == Windows.System.VirtualKey.Enter)
			{
				e.Handled = true;
				dialog.Hide();
				box.Tag = "ok";
			}
		};
		ContentDialogResult result;
		try
		{
			result = await dialog.ShowAsync();
		}
		catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException)
		{
			return null; // another dialog is already open
		}
		if (result != ContentDialogResult.Primary && !"ok".Equals(box.Tag))
		{
			return null;
		}
		string name = box.Text.Trim();
		return (name.Length == 0) ? ((initial.Length > 0) ? initial : L.T("Nova playlist")) : name;
	}

	public static async Task<bool> ConfirmAsync(XamlRoot root, string heading, string body, string primary)
	{
		ContentDialog dialog = new ContentDialog
		{
			XamlRoot = root,
			RequestedTheme = ElementTheme.Dark,
			Title = heading,
			Content = body,
			PrimaryButtonText = primary,
			CloseButtonText = L.T("Cancelar"),
			DefaultButton = ContentDialogButton.Close
		};
		try
		{
			return await dialog.ShowAsync() == ContentDialogResult.Primary;
		}
		catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException)
		{
			return false;
		}
	}

	/// <summary>A short note next to what was clicked, gone after a moment.</summary>
	public static void Notify(FrameworkElement anchor, string text)
	{
		if (anchor.XamlRoot == null)
		{
			return;
		}
		Flyout note = new Flyout
		{
			Content = new TextBlock { Text = text, FontSize = 13 },
			Placement = FlyoutPlacementMode.Top,
			ShowMode = FlyoutShowMode.Transient
		};
		note.ShowAt(anchor);
		DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.8) };
		timer.Tick += delegate
		{
			timer.Stop();
			note.Hide();
		};
		timer.Start();
	}
}
