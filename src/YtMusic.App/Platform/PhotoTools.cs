using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace YtMusic.App.Platform;

/// <summary>
/// The profile photo: picked by the person, cropped to a square in the middle, shrunk to 128x128 and saved as a small JPEG
/// (about 10 KB, never more than 14 KB) before anything leaves the PC. The encoder writes no EXIF or GPS, and the server
/// strips any metadata segment again.
/// </summary>
internal static class PhotoTools
{
	public const int Side = 128;

	private const int MaxBytes = 14 * 1024;

	public static async Task<StorageFile?> PickAsync()
	{
		FileOpenPicker picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.PicturesLibrary };
		foreach (string ext in new[] { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif" })
		{
			picker.FileTypeFilter.Add(ext);
		}
		WinRT.Interop.InitializeWithWindow.Initialize(picker, ((App)Microsoft.UI.Xaml.Application.Current).MainWindowHandle);
		return await picker.PickSingleFileAsync();
	}

	/// <summary>The 128x128 JPEG of a picture, or null when it can't be read as an image.</summary>
	public static async Task<byte[]?> MakeAvatarAsync(byte[] original)
	{
		try
		{
			using InMemoryRandomAccessStream input = new InMemoryRandomAccessStream();
			await input.WriteAsync(original.AsBuffer());
			input.Seek(0);
			BitmapDecoder decoder = await BitmapDecoder.CreateAsync(input);
			uint w = decoder.OrientedPixelWidth;
			uint h = decoder.OrientedPixelHeight;
			if (w < 16 || h < 16)
			{
				return null;
			}
			// scale so the short side is 128, then keep the 128x128 square in the middle
			double scale = (double)Side / Math.Min(w, h);
			uint sw = Math.Max(Side, (uint)Math.Round(w * scale));
			uint sh = Math.Max(Side, (uint)Math.Round(h * scale));
			BitmapTransform transform = new BitmapTransform
			{
				ScaledWidth = sw,
				ScaledHeight = sh,
				InterpolationMode = BitmapInterpolationMode.Fant,
				Bounds = new BitmapBounds { X = (sw - Side) / 2, Y = (sh - Side) / 2, Width = Side, Height = Side }
			};
			PixelDataProvider pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
			byte[] bgra = pixels.DetachPixelData();
			foreach (double quality in new[] { 0.85, 0.75, 0.65, 0.5, 0.35 })
			{
				byte[] jpeg = await EncodeAsync(bgra, quality);
				if (jpeg.Length <= MaxBytes)
				{
					return jpeg;
				}
			}
			return null;
		}
		catch (Exception ex) when (ex is ArgumentException || ex is COMException || ex is InvalidOperationException || ex is IOException)
		{
			return null;
		}
	}

	private static async Task<byte[]> EncodeAsync(byte[] bgra, double quality)
	{
		using InMemoryRandomAccessStream output = new InMemoryRandomAccessStream();
		BitmapPropertySet options = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(quality, Windows.Foundation.PropertyType.Single) };
		BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, options);
		encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, Side, Side, 96, 96, bgra);
		await encoder.FlushAsync();
		byte[] data = new byte[output.Size];
		output.Seek(0);
		await output.ReadAsync(data.AsBuffer(), (uint)data.Length, InputStreamOptions.None);
		return data;
	}

	/// <summary>A brush with the photo, for the round avatar.</summary>
	public static async Task<ImageBrush?> BrushAsync(byte[] jpeg)
	{
		try
		{
			using InMemoryRandomAccessStream stream = new InMemoryRandomAccessStream();
			await stream.WriteAsync(jpeg.AsBuffer());
			stream.Seek(0);
			BitmapImage image = new BitmapImage { DecodePixelWidth = Side };
			await image.SetSourceAsync(stream);
			return new ImageBrush { ImageSource = image, Stretch = Stretch.UniformToFill };
		}
		catch (Exception ex) when (ex is ArgumentException || ex is COMException)
		{
			return null;
		}
	}
}
