using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;

/// <summary>"Músicas do PC" in the settings: the folders the local songs come from, to add or take out.</summary>
public sealed partial class SettingsPage
{
	private bool _computerQueued;

	/// <summary>How many folder rows the card shows (for --local-music-test).</summary>
	internal int ComputerFolderRows => ComputerFolderList.Children.Count;

	/// <summary>Scrolls the "Músicas do PC" card into view (for the --local-music-test print).</summary>
	internal void ShowComputerCard() => ComputerCard.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.1 });

	private void InitComputerFolders()
	{
		ILocalMusicLibrary library = App.GetService<ILocalMusicLibrary>();
		// the library reports from its own threads (and many times while a folder is read): one refresh at a time
		EventHandler onChanged = delegate
		{
			if (_computerQueued)
			{
				return;
			}
			_computerQueued = true;
			DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, delegate
			{
				_computerQueued = false;
				ShowComputerFolders();
			});
		};
		Loaded += delegate
		{
			library.Changed += onChanged;
			ShowComputerFolders();
		};
		Unloaded += delegate
		{
			library.Changed -= onChanged;
		};
	}

	private void ShowComputerFolders()
	{
		ILocalMusicLibrary library = App.GetService<ILocalMusicLibrary>();
		ComputerFolderList.Children.Clear();
		foreach (string folder in library.Folders)
		{
			string path = folder;
			Grid row = new Grid { ColumnSpacing = 10.0 };
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
			row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			FontIcon icon = new FontIcon { Glyph = "", FontSize = 16.0, VerticalAlignment = VerticalAlignment.Center };
			TextBlock text = new TextBlock { Text = path, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
			ToolTipService.SetToolTip(text, path);
			Grid.SetColumn(text, 1);
			Button remove = new Button
			{
				Content = L.T("Tirar"),
				Style = (Style)Application.Current.Resources["Button.Glass"]
			};
			ToolTipService.SetToolTip(remove, L.T("Clique para tirar esta pasta (os arquivos continuam no PC)"));
			AutomationProperties.SetName(remove, L.T("Tirar a pasta ") + path);
			remove.Click += delegate
			{
				library.RemoveFolder(path);
			};
			Grid.SetColumn(remove, 2);
			row.Children.Add(icon);
			row.Children.Add(text);
			row.Children.Add(remove);
			ComputerFolderList.Children.Add(row);
		}
		ComputerFoldersHint.Text = library.Folders.Count == 0
			? L.T("Nenhuma pasta escolhida. Adicione uma pasta com músicas.")
			: library.UsesDefaultFolders
				? L.T("Você ainda não escolheu pastas, então o Audial usa a pasta Música do Windows.")
				: library.IsScanning ? L.T("Lendo as pastas…") : L.F("{0} músicas nestas pastas.", library.Tracks.Count);
	}

	private async void OnAddComputerFolder(object sender, RoutedEventArgs e)
	{
		string? folder = await TrackListPage.PickFolderAsync();
		if (folder != null)
		{
			App.GetService<ILocalMusicLibrary>().AddFolder(folder);
		}
	}

	private void OnOpenComputerMusic(object sender, RoutedEventArgs e)
	{
		((App)Application.Current).NavigateTo("pc");
	}
}
