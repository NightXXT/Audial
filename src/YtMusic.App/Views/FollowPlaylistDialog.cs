using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using YtMusic.App.Platform;
using YtMusic.Core.Localization;
using YtMusic.Core.Models;
using YtMusic.Services.Import;

namespace YtMusic.App.Views;

/// <summary>
/// "Trazer playlist": paste a Spotify or YouTube playlist link and it becomes an Audial playlist that keeps up with
/// the original. A link already copied is filled in by itself. The window stays open while the songs are found, with
/// the count going up, and opens the playlist when done.
/// </summary>
public static class FollowPlaylistDialog
{
	/// <summary>The playlist brought (or the one already followed from that link), or null when cancelled or failed.</summary>
	public static async Task<LocalPlaylist?> ShowAsync(XamlRoot root)
	{
		TextBox link = new TextBox
		{
			PlaceholderText = L.T("Cole aqui o link da playlist"),
			Width = 420
		};
		TextBlock hint = new TextBlock
		{
			Text = L.T("Funciona com playlists públicas do Spotify e do YouTube. Ela fica sincronizada: o que mudar lá aparece aqui sozinho."),
			TextWrapping = TextWrapping.Wrap,
			Opacity = 0.75,
			FontSize = 13,
			MaxWidth = 420
		};
		TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Visibility = Visibility.Collapsed };
		ProgressBar bar = new ProgressBar { Visibility = Visibility.Collapsed, Width = 420 };
		StackPanel body = new StackPanel { Spacing = 10 };
		body.Children.Add(hint);
		body.Children.Add(link);
		body.Children.Add(bar);
		body.Children.Add(status);
		ContentDialog dialog = new ContentDialog
		{
			XamlRoot = root,
			Title = L.T("Trazer playlist"),
			Content = body,
			PrimaryButtonText = L.T("Trazer"),
			CloseButtonText = L.T("Cancelar"),
			DefaultButton = ContentDialogButton.Primary,
			IsPrimaryButtonEnabled = false
		};
		link.TextChanged += delegate
		{
			dialog.IsPrimaryButtonEnabled = PlaylistLinks.Parse(link.Text) != null;
			status.Visibility = Visibility.Collapsed;
		};
		string? copied = await CopiedLinkAsync();
		if (copied != null)
		{
			link.Text = copied;
		}
		LocalPlaylist? brought = null;
		CancellationTokenSource cts = new CancellationTokenSource();
		bool working = false;
		dialog.PrimaryButtonClick += async delegate(ContentDialog sender, ContentDialogButtonClickEventArgs args)
		{
			args.Cancel = true; // stays open while it works
			PlaylistLinkInfo? source = PlaylistLinks.Parse(link.Text);
			if (source == null || working)
			{
				return;
			}
			working = true;
			link.IsEnabled = false;
			dialog.IsPrimaryButtonEnabled = false;
			bar.Visibility = Visibility.Visible;
			bar.IsIndeterminate = true;
			status.Visibility = Visibility.Visible;
			status.Text = source.Kind == PlaylistLinkKind.Spotify ? L.T("Lendo a playlist no Spotify…") : L.T("Lendo a playlist no YouTube…");
			Progress<ImportProgress> progress = new Progress<ImportProgress>((ImportProgress p) =>
			{
				if (p.Total <= 0)
				{
					return;
				}
				bar.IsIndeterminate = false;
				bar.Maximum = p.Total;
				bar.Value = p.Done;
				status.Text = source.Kind == PlaylistLinkKind.Spotify
					? L.F("Achando as músicas no YouTube Music: {0} de {1}", p.Done, p.Total)
					: L.F("{0} músicas lidas", p.Done);
			});
			try
			{
				brought = await PlaylistFollowService.FollowAsync(source, progress, cts.Token);
			}
			catch (OperationCanceledException)
			{
				return;
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
				App.Diagnose("Playlist follow failed: " + ex.GetType().Name);
				brought = null;
			}
			working = false;
			bar.Visibility = Visibility.Collapsed;
			if (brought == null)
			{
				link.IsEnabled = true;
				dialog.IsPrimaryButtonEnabled = true;
				status.Text = L.T("Não deu para ler essa playlist. Confira se ela é pública e se o link está certo.");
				return;
			}
			sender.Hide();
		};
		dialog.CloseButtonClick += delegate
		{
			cts.Cancel();
		};
		await dialog.ShowAsync();
		return brought;
	}

	/// <summary>A Spotify or YouTube playlist link on the clipboard, if there is one.</summary>
	private static async Task<string?> CopiedLinkAsync()
	{
		try
		{
			DataPackageView clip = Clipboard.GetContent();
			if (clip.Contains(StandardDataFormats.Text))
			{
				string text = await clip.GetTextAsync();
				return PlaylistLinks.Parse(text) != null ? text.Trim() : null;
			}
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
		return null;
	}

	/// <summary>The line under a followed playlist's title: where it comes from, when it last caught up, what's missing.</summary>
	public static string Describe(PlaylistLink link)
	{
		string from = link.Kind == PlaylistLinkKind.Spotify ? L.T("Sincronizada com o Spotify") : L.T("Sincronizada com o YouTube");
		string when = link.LastSync == null ? "" : " · " + L.F("atualizada {0}", When(link.LastSync.Value));
		string missing = link.Missing > 0 ? " · " + (link.Missing == 1 ? L.T("1 não encontrada") : L.F("{0} não encontradas", link.Missing)) : "";
		string cut = link.Kind == PlaylistLinkKind.Spotify && link.SourceTotal > SpotifyPlaylistPage.PageLimit
			? " · " + L.F("o Spotify só mostra as primeiras {0} de {1} sem login", SpotifyPlaylistPage.PageLimit, link.SourceTotal)
			: "";
		return from + when + missing + cut;
	}

	private static string When(DateTimeOffset at)
	{
		TimeSpan ago = DateTimeOffset.Now - at;
		if (ago < TimeSpan.FromMinutes(2))
		{
			return L.T("agora");
		}
		if (ago < TimeSpan.FromHours(1))
		{
			return L.F("há {0} min", (int)ago.TotalMinutes);
		}
		if (ago < TimeSpan.FromDays(1))
		{
			return L.F("há {0} h", (int)ago.TotalHours);
		}
		return L.F("em {0}", at.LocalDateTime.ToString("d"));
	}
}
