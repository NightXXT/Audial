using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform;

/// <summary>
/// A list of suggestions under a search box while the person types (songs, artists), as YouTube Music completes them.
/// Arrows move through it, Enter or a click searches the suggestion, Esc closes it. The box itself stays a plain TextBox,
/// so its look and its own Enter key keep working as before.
/// </summary>
public static class SearchSuggestionsPopup
{
	private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(220.0);

	/// <param name="submit">Runs the search for the chosen text (the box already shows it).</param>
	public static void Attach(TextBox box, Action<string> submit)
	{
		ListView list = new ListView
		{
			SelectionMode = ListViewSelectionMode.Single,
			IsItemClickEnabled = true,
			MaxHeight = 320.0
		};
		// Stitch "Buscar": a titled panel with 16 px corners
		StackPanel content = new StackPanel { Spacing = 4.0 };
		content.Children.Add(new TextBlock
		{
			Text = L.T("SUGESTÕES DE BUSCA"),
			FontSize = 11.0,
			FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
			CharacterSpacing = 40,
			Margin = new Thickness(12.0, 8.0, 12.0, 4.0),
			Foreground = Resource("Brush.TextSecondary")
		});
		content.Children.Add(list);
		Border frame = new Border
		{
			Child = content,
			CornerRadius = new CornerRadius(16.0),
			BorderThickness = new Thickness(1.0),
			Padding = new Thickness(8.0),
			Background = Resource("Brush.SurfaceRaised"),
			BorderBrush = Resource("Brush.Border")
		};
		Popup popup = new Popup
		{
			Child = frame,
			IsLightDismissEnabled = false,
			ShouldConstrainToRootBounds = true
		};
		CancellationTokenSource? pending = null;
		bool choosing = false;

		void Close()
		{
			popup.IsOpen = false;
			list.SelectedIndex = -1;
		}
		void Choose(string text)
		{
			choosing = true;
			box.Text = text;
			box.SelectionStart = text.Length;
			choosing = false;
			pending?.Cancel();
			Close();
			submit(text);
		}
		void Open(IReadOnlyList<string> items)
		{
			if (items.Count == 0 || box.FocusState == FocusState.Unfocused || box.XamlRoot == null)
			{
				Close();
				return;
			}
			list.ItemsSource = items;
			list.SelectedIndex = -1;
			frame.Width = Math.Max(240.0, box.ActualWidth);
			popup.XamlRoot = box.XamlRoot;
			Windows.Foundation.Point at = box.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0.0, 0.0));
			popup.HorizontalOffset = at.X;
			popup.VerticalOffset = at.Y + box.ActualHeight + 4.0;
			popup.IsOpen = true;
		}

		box.TextChanged += async delegate
		{
			if (choosing)
			{
				return;
			}
			pending?.Cancel();
			string text = box.Text.Trim();
			if (text.Length < 2 || text.StartsWith("http", StringComparison.OrdinalIgnoreCase) || !(App.GetService<ILibraryProvider>() is ISearchSuggestions source))
			{
				Close();
				return;
			}
			CancellationTokenSource cts = pending = new CancellationTokenSource();
			try
			{
				await Task.Delay(Pause, cts.Token);
				IReadOnlyList<string> items = await source.GetSearchSuggestionsAsync(text, cts.Token);
				if (!cts.IsCancellationRequested)
				{
					Open(items);
				}
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
				// suggestions are a convenience: offline, slow or refused, the box just works without them
				if (!cts.IsCancellationRequested)
				{
					Close();
				}
			}
		};
		box.PreviewKeyDown += delegate(object _, KeyRoutedEventArgs e)
		{
			if (!popup.IsOpen || list.Items.Count == 0)
			{
				return;
			}
			switch (e.Key)
			{
			case VirtualKey.Down:
				list.SelectedIndex = Math.Min(list.SelectedIndex + 1, list.Items.Count - 1);
				list.ScrollIntoView(list.SelectedItem);
				e.Handled = true;
				break;
			case VirtualKey.Up:
				list.SelectedIndex = Math.Max(list.SelectedIndex - 1, -1);
				if (list.SelectedItem != null)
				{
					list.ScrollIntoView(list.SelectedItem);
				}
				e.Handled = true;
				break;
			case VirtualKey.Enter:
				if (list.SelectedItem is string chosen)
				{
					Choose(chosen);
					e.Handled = true;
				}
				else
				{
					// Enter on the typed text: the box's own handler searches it
					pending?.Cancel();
					Close();
				}
				break;
			case VirtualKey.Escape:
				Close();
				e.Handled = true;
				break;
			}
		};
		list.ItemClick += delegate(object _, ItemClickEventArgs e)
		{
			if (e.ClickedItem is string chosen)
			{
				Choose(chosen);
			}
		};
		box.LostFocus += delegate
		{
			// a click on the list moves the focus there first; give it a moment to land
			_ = box.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, delegate
			{
				if (!list.FocusState.Equals(FocusState.Unfocused) || IsInside(list))
				{
					return;
				}
				Close();
			});
		};
		box.Unloaded += delegate
		{
			pending?.Cancel();
			Close();
		};

		bool IsInside(DependencyObject root)
		{
			if (box.XamlRoot == null)
			{
				return false;
			}
			for (DependencyObject? d = FocusManager.GetFocusedElement(box.XamlRoot) as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d))
			{
				if (d == root)
				{
					return true;
				}
			}
			return false;
		}
	}

	private static Brush? Resource(string key)
	{
		return Application.Current.Resources.TryGetValue(key, out object value) ? value as Brush : null;
	}
}
