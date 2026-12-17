using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;
using YtMusic.Presentation.ViewModels;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform;

public static class UiHelpers
{
	/// <summary>
	/// Finds the data item behind a control inside a list. ItemsRepeater runs compiled x:Bind
	/// templates without setting DataContext, so the item is read from the repeater by position.
	/// </summary>
	public static object? ItemOf(object sender)
	{
		DependencyObject? element = sender as DependencyObject;
		while (element != null)
		{
			DependencyObject parent = VisualTreeHelper.GetParent(element);
			if (parent is ItemsRepeater itemsRepeater && element is UIElement element2)
			{
				int elementIndex = itemsRepeater.GetElementIndex(element2);
				return (elementIndex >= 0) ? itemsRepeater.ItemsSourceView.GetAt(elementIndex) : null;
			}
			element = parent;
		}
		return (sender as FrameworkElement)?.DataContext;
	}

	/// <summary>
	/// Makes a progress bar seek. The Slider marks the pointer and arrow-key events it uses as handled, so handlers set in
	/// XAML never ran and the player never heard about the drag; these listen to handled events too. While the bar is
	/// held it stops following the player, and the jump happens once, when it is let go.
	/// </summary>
	public static void AttachSeek(Slider slider, PlayerViewModel player)
	{
		bool holding = false;
		async void Commit()
		{
			if (!holding)
			{
				return;
			}
			holding = false;
			await player.SeekToAsync(slider.Value);
		}
		void Hold()
		{
			holding = true;
			player.BeginSeeking();
		}
		static bool IsSeekKey(VirtualKey key)
		{
			return key == VirtualKey.Left || key == VirtualKey.Right || key == VirtualKey.Up || key == VirtualKey.Down
				|| key == VirtualKey.PageUp || key == VirtualKey.PageDown || key == VirtualKey.Home || key == VirtualKey.End;
		}
		slider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(delegate
		{
			Hold();
		}), handledEventsToo: true);
		slider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(delegate
		{
			Commit();
		}), handledEventsToo: true);
		slider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(delegate
		{
			Commit();
		}), handledEventsToo: true);
		slider.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(delegate(object _, KeyRoutedEventArgs e)
		{
			if (IsSeekKey(e.Key))
			{
				Hold();
			}
		}), handledEventsToo: true);
		slider.AddHandler(UIElement.KeyUpEvent, new KeyEventHandler(delegate(object _, KeyRoutedEventArgs e)
		{
			if (IsSeekKey(e.Key))
			{
				Commit();
			}
		}), handledEventsToo: true);
	}

	private const string MixCoverPrefix = "audial-cover://mix/";

	/// <summary>
	/// The mixes on the Home page use Audial's own art: the catalogue's playlist covers carry other people's photos and
	/// text. Bound through <see cref="Image"/> like any cover.
	/// </summary>
	public static string MixCoverUrl(string id)
	{
		return MixCoverPrefix + Uri.EscapeDataString(id);
	}

	// test hook for --memory-test: AUDIAL_TEST_NO_ARTWORK=1 (with AUDIAL_DIAGNOSTICS) shows no covers, to tell their memory apart
	private static readonly bool NoArtworkTest = Environment.GetEnvironmentVariable("AUDIAL_TEST_NO_ARTWORK") == "1" && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS"));

	// and AUDIAL_TEST_ARTWORK_SIZE=<px> decodes every cover at one size, as before the sizes per box
	private static readonly int? ArtworkSizeTest = int.TryParse(Environment.GetEnvironmentVariable("AUDIAL_TEST_ARTWORK_SIZE"), out int s) && s > 0 && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIAL_DIAGNOSTICS")) ? s : null;

	public static ImageSource? Image(string? url)
	{
		return ImageAt(url, 560);
	}

	/// <summary>
	/// Artwork decoded for a box of <paramref name="size"/> logical pixels. Every decoded cover stays in the app's memory
	/// while its page is open: at 560 px a 40 px row thumbnail cost 1.2 MB instead of 16 KB.
	/// </summary>
	public static ImageSource? ImageAt(string? url, int size)
	{
		if (NoArtworkTest)
		{
			return null;
		}
		size = ArtworkSizeTest ?? size;
		if (url != null && url.StartsWith(MixCoverPrefix, StringComparison.Ordinal))
		{
			return GeneratedCover(url, mix: true);
		}
		if (!Uri.TryCreate(url, UriKind.Absolute, out Uri result) || (!(result.Scheme == Uri.UriSchemeHttps) && !(result.Scheme == "ms-appx")
			// a local file only when it is a mosaic Audial made, inside the covers folder
			&& !MosaicCovers.IsCacheFile(result)
			// or a cover taken out of a file's tags for "Músicas do PC"
			&& !IsLocalCover(result)))
		{
			return null;
		}
		if (YtMusic.Core.Models.ArtworkHosts.IsVideoFrame(url))
		{
			return GeneratedCover(result.AbsolutePath, mix: false);
		}
		// decoded at display size, not the file's (album art comes up to 1200 px: 5.7 MB each in memory at full size)
		return new BitmapImage(result) { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = size };
	}

	/// <summary>A cover the local library saved (a .jpg or .png directly inside local-covers), nothing else on the disk.</summary>
	public static bool IsLocalCover(Uri uri)
	{
		if (!uri.IsFile || uri.IsUnc)
		{
			return false;
		}
		try
		{
			string folder = System.IO.Path.GetFullPath(YtMusic.Services.Library.LocalMusicLibrary.CoversDirectory).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
			string path = System.IO.Path.GetFullPath(uri.LocalPath);
			return path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
				&& path.IndexOf(System.IO.Path.DirectorySeparatorChar, folder.Length) < 0
				&& (path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
		}
		catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is System.IO.PathTooLongException)
		{
			return false;
		}
	}

	/// <summary>
	/// The cover of a playlist or mix made of <paramref name="tracks"/>: the 2x2 mosaic of its album covers when it is
	/// saved, otherwise the first album cover until the mosaic is ready (the image then switches to it); Audial's own
	/// cover when no song has album art, and nothing for an empty list.
	/// </summary>
	public static ImageSource? ListCover(string? id, System.Collections.Generic.IReadOnlyList<YtMusic.Core.Models.Track>? tracks, int size)
	{
		if (NoArtworkTest || tracks == null || tracks.Count == 0)
		{
			return null;
		}
		System.Collections.Generic.IReadOnlyList<string> urls = MosaicCovers.Pick(tracks);
		if (urls.Count == 0)
		{
			return GeneratedCover(MixCoverUrl(id ?? ""), mix: true);
		}
		string? ready = MosaicCovers.Ready(id ?? "", urls);
		if (ready != null)
		{
			return ImageAt(ready, size);
		}
		BitmapImage image = new BitmapImage(new Uri(urls[0])) { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = ArtworkSizeTest ?? size };
		SwapWhenReady(image, id ?? "", urls);
		return image;
	}

	private static async void SwapWhenReady(BitmapImage image, string id, System.Collections.Generic.IReadOnlyList<string> urls)
	{
		// started on the UI thread, so the image is changed back on it
		string? file = await MosaicCovers.GetAsync(id, urls);
		if (file != null && Uri.TryCreate(file, UriKind.Absolute, out Uri? uri))
		{
			image.UriSource = uri;
		}
	}

	// rose, pink and violet pairs of the brand: each track always gets the same one
	private static readonly (string A, string B)[] CoverColors = new (string, string)[]
	{
		("#F43F5E", "#8B5CF6"), ("#F751A1", "#6D28D9"), ("#E11D48", "#F751A1"), ("#8B5CF6", "#EC4899"),
		("#FB7185", "#7C3AED"), ("#BE185D", "#A78BFA"), ("#F43F5E", "#F59E0B"), ("#6366F1", "#F43F5E")
	};

	private static readonly System.Collections.Generic.Dictionary<(int, bool), SvgImageSource> Covers = new System.Collections.Generic.Dictionary<(int, bool), SvgImageSource>();

	/// <summary>
	/// Audial's own cover for a track that only has a video frame (a gradient with a note), so lists and the player
	/// never show a video's picture or the text a channel put on it.
	/// </summary>
	private static ImageSource GeneratedCover(string key, bool mix)
	{
		int index = (int)((uint)StableHash(key) % (uint)CoverColors.Length);
		if (Covers.TryGetValue((index, mix), out SvgImageSource? cached))
		{
			return cached;
		}
		(string a, string b) = CoverColors[index];
		string svg = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 300 300' width='300' height='300'>"
			+ "<defs><linearGradient id='g' x1='0' y1='0' x2='1' y2='1'><stop offset='0' stop-color='" + a + "'/><stop offset='1' stop-color='" + b + "'/></linearGradient>"
			+ "<radialGradient id='l' cx='0.3' cy='0.25' r='0.8'><stop offset='0' stop-color='#ffffff' stop-opacity='0.28'/><stop offset='1' stop-color='#ffffff' stop-opacity='0'/></radialGradient></defs>"
			+ "<rect width='300' height='300' fill='url(#g)'/><rect width='300' height='300' fill='url(#l)'/>"
			+ (mix
				// a mix: sound rings spreading from a corner, no note (the card writes the mix's name over it)
				? "<g fill='none' stroke='#ffffff' stroke-opacity='0.22' stroke-width='10'><circle cx='250' cy='250' r='70'/><circle cx='250' cy='250' r='130'/><circle cx='250' cy='250' r='190'/><circle cx='250' cy='250' r='250'/></g>"
				: "<g fill='#ffffff' fill-opacity='0.9'><path d='M182 78v104.5a26 26 0 1 1-14-23V108l-58 14v76.5a26 26 0 1 1-14-23V100z'/></g>")
			+ "</svg>";
		SvgImageSource source = new SvgImageSource();
		Windows.Storage.Streams.InMemoryRandomAccessStream stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
		byte[] bytes = System.Text.Encoding.UTF8.GetBytes(svg);
		// the .NET wrapper is not disposed: that would close the stream the image still has to read
		System.IO.Stream writer = System.IO.WindowsRuntimeStreamExtensions.AsStreamForWrite(stream);
		writer.Write(bytes, 0, bytes.Length);
		writer.Flush();
		stream.Seek(0);
		_ = source.SetSourceAsync(stream);
		Covers[(index, mix)] = source;
		return source;
	}

	private static int StableHash(string text)
	{
		unchecked
		{
			int h = (int)2166136261;
			foreach (char c in text)
			{
				h = (h ^ c) * 16777619;
			}
			return h;
		}
	}

	public static string Duration(TimeSpan? t)
	{
		if (t.HasValue)
		{
			if (!(t.Value.TotalHours >= 1.0))
			{
				return t.Value.ToString("m\\:ss");
			}
			return t.Value.ToString("h\\:mm\\:ss");
		}
		return "";
	}

	public static string Count(int? n)
	{
		if (n.HasValue)
		{
			if (n.GetValueOrDefault() != 1)
			{
				return $"{n} itens";
			}
			return "1 item";
		}
		return "";
	}

	public static string Songs(int n)
	{
		return (n == 1) ? L.T("1 música") : L.F("{0} músicas", n);
	}

	/// <summary>"32 músicas", or "32 músicas · Spotify" for a playlist that follows one elsewhere.</summary>
	public static string PlaylistCaption(int count, YtMusic.Core.Models.PlaylistLink? link)
	{
		return link == null ? Songs(count) : Songs(count) + " · " + (link.Kind == YtMusic.Core.Models.PlaylistLinkKind.Spotify ? "Spotify" : "YouTube");
	}

	public static string PlayGlyph(bool isPlaying)
	{
		if (!isPlaying)
		{
			return "\ue768";
		}
		return "\ue769";
	}

	public static Visibility Not(bool value)
	{
		if (!value)
		{
			return Visibility.Visible;
		}
		return Visibility.Collapsed;
	}

	public static Visibility Visible(bool value)
	{
		if (!value)
		{
			return Visibility.Collapsed;
		}
		return Visibility.Visible;
	}
}
