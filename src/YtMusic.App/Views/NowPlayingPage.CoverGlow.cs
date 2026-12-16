using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using YtMusic.App.Platform.Lighting;
using YtMusic.App.Theme;
using YtMusic.Core.Abstractions;

namespace YtMusic.App.Views;

/// <summary>
/// The glow behind "Tocando agora" takes the colours of the cover. On a song change it does not jump: the old colours
/// melt into the new ones in a little over a second, and the glow swells a bit halfway, like a light being turned up
/// for the new song, then settles. Covers without colour (or from the PC, which are never read here) keep the app's
/// accent. A colour change is not motion, so it also fades with "Reduzir animações"; only the swell is left out there.
/// </summary>
public sealed partial class NowPlayingPage
{
	private const double GlowSeconds = 1.2;

	// alpha of each stop at rest, the same as the theme's AccentGlow / SecondaryFaint / SecondaryClear
	private const byte StartAlpha = 0x3D, MiddleAlpha = 0x10;

	private Color _glowFromStart, _glowFromMiddle, _glowFromEnd, _glowToStart, _glowToMiddle, _glowToEnd;

	private readonly Stopwatch _glowClock = new Stopwatch();

	private bool _glowRunning;

	private bool _glowSwell;

	private int _glowRequest;

	private string? _glowFor;

	/// <summary>Reads the cover's colours and starts the change (nothing when the cover is the same).</summary>
	private async Task FollowCoverGlowAsync(bool animate)
	{
		string? url = ViewModel.CurrentTrack?.ArtworkUrl;
		if (url == _glowFor && _glowFor != null)
		{
			return;
		}
		_glowFor = url;
		int request = ++_glowRequest;
		Color primary, secondary;
		Palette palette = await ArtworkPalette.GetAsync(url);
		if (request != _glowRequest)
		{
			return;
		}
		if (palette == Palette.Brand)
		{
			// no colour to follow: the app's own accent, as before
			(primary, secondary) = App.GetService<ThemeService>().Current;
		}
		else
		{
			primary = ThemeService.Readable(palette.Primary);
			secondary = ThemeService.Readable(palette.Secondary);
		}
		Color toStart = WithAlpha(primary, StartAlpha), toMiddle = WithAlpha(secondary, MiddleAlpha), toEnd = WithAlpha(secondary, 0);
		if (!animate)
		{
			StopGlow();
			GlowStart.Color = toStart;
			GlowMiddle.Color = toMiddle;
			GlowEnd.Color = toEnd;
			return;
		}
		// from wherever the glow is now (also in the middle of a change, when songs are skipped quickly)
		_glowFromStart = GlowStart.Color;
		_glowFromMiddle = GlowMiddle.Color;
		_glowFromEnd = GlowEnd.Color;
		_glowToStart = toStart;
		_glowToMiddle = toMiddle;
		_glowToEnd = toEnd;
		_glowSwell = !App.GetService<AppSettings>().ReduceMotion;
		_glowClock.Restart();
		if (!_glowRunning)
		{
			_glowRunning = true;
			CompositionTarget.Rendering += OnGlowFrame;
		}
	}

	private void OnGlowFrame(object? sender, object e)
	{
		double t = Math.Min(1, _glowClock.Elapsed.TotalSeconds / GlowSeconds);
		// ease in and out: slow start, quick middle, soft landing
		double k = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
		// the swell: up to 70% more light halfway, back to rest at the end
		double swell = _glowSwell ? 1 + 0.7 * Math.Sin(Math.PI * t) : 1;
		GlowStart.Color = Scale(Lerp(_glowFromStart, _glowToStart, k), swell);
		GlowMiddle.Color = Scale(Lerp(_glowFromMiddle, _glowToMiddle, k), swell);
		GlowEnd.Color = Lerp(_glowFromEnd, _glowToEnd, k);
		if (t >= 1)
		{
			StopGlow();
		}
	}

	private void StopGlow()
	{
		if (_glowRunning)
		{
			_glowRunning = false;
			CompositionTarget.Rendering -= OnGlowFrame;
		}
	}

	private static Color Lerp(Color a, Color b, double k) => Color.FromArgb(
		(byte)Math.Round(a.A + (b.A - a.A) * k),
		(byte)Math.Round(a.R + (b.R - a.R) * k),
		(byte)Math.Round(a.G + (b.G - a.G) * k),
		(byte)Math.Round(a.B + (b.B - a.B) * k));

	private static Color Scale(Color c, double alpha) => Color.FromArgb((byte)Math.Min(255, Math.Round(c.A * alpha)), c.R, c.G, c.B);

	private static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
}
