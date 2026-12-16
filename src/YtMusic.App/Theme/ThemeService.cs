using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using YtMusic.App.Platform.Lighting;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Playback;
using YtMusic.Core.Localization;

namespace YtMusic.App.Theme;

/// <summary>A ready-made colour theme: the main colour and the one it fades into.</summary>
internal sealed record AccentTheme(string Id, string Name, Color Primary, Color Secondary);

/// <summary>
/// The app's colours (Settings › Aparência): the accent (a ready theme, the current cover's colours, or any colour)
/// and the background (obsidian, tinted with the accent, or pure black).
///
/// Before the window is built it rewrites the colour resources, so every screen starts in the chosen colours. After
/// that a change repaints the shared brushes (buttons, sliders, highlights, backgrounds) right away; the few colours
/// written inside a single screen catch up the next time Audial opens.
/// </summary>
internal sealed class ThemeService
{
	public const string CoverId = "capa";

	public const string Obsidian = "obsidiana";

	public const string Tinted = "tingido";

	public const string Black = "preto";

	public static readonly IReadOnlyList<AccentTheme> Themes = new AccentTheme[]
	{
		new AccentTheme("audial", "Audial", Hex("F43F5E"), Hex("8B5CF6")),
		new AccentTheme("oceano", L.T("Oceano"), Hex("0EA5E9"), Hex("6366F1")),
		new AccentTheme("aurora", "Aurora", Hex("10B981"), Hex("06B6D4")),
		new AccentTheme("por-do-sol", L.T("Pôr do sol"), Hex("F97316"), Hex("EF4444")),
		new AccentTheme("ametista", L.T("Ametista"), Hex("A855F7"), Hex("EC4899")),
		new AccentTheme("ouro", L.T("Ouro"), Hex("F59E0B"), Hex("F43F5E")),
		new AccentTheme("neon", "Neon", Hex("22D3EE"), Hex("D946EF")),
		new AccentTheme("gelo", L.T("Gelo"), Hex("7DD3FC"), Hex("A5B4FC"))
	};

	private static readonly Color White = Color.FromArgb(255, 255, 255, 255);

	private static readonly Color Black0 = Color.FromArgb(255, 0, 0, 0);

	private readonly AppSettings _settings;

	private readonly PlaybackCoordinator _playback;

	private readonly DispatcherQueue _ui;

	private int _coverRequest;

	public ThemeService(AppSettings settings, PlaybackCoordinator playback)
	{
		_settings = settings;
		_playback = playback;
		_ui = DispatcherQueue.GetForCurrentThread();
		_playback.CurrentTrackChanged += OnTrackChanged;
	}

	/// <summary>Raised on the UI thread after the colours change.</summary>
	public event EventHandler? Changed;

	public string AccentId => string.IsNullOrWhiteSpace(_settings.AccentTheme) ? "audial" : _settings.AccentTheme;

	public string BackgroundId => string.IsNullOrWhiteSpace(_settings.BackgroundStyle) ? Obsidian : _settings.BackgroundStyle;

	/// <summary>The colours in use right now (for the cover theme, the current cover's).</summary>
	public (Color Primary, Color Secondary) Current { get; private set; } = (Hex("F43F5E"), Hex("8B5CF6"));

	/// <summary>Applies the saved choice. Call once before the main window is built, on the UI thread.</summary>
	public void ApplySaved()
	{
		Apply(Resolve(AccentId), BackgroundId, startup: true);
		if (AccentId == CoverId)
		{
			FollowCover();
		}
	}

	/// <summary>Picks an accent: a theme id, <see cref="CoverId"/> or a colour as "#RRGGBB".</summary>
	public void SetAccent(string id)
	{
		_settings.AccentTheme = id;
		Apply(Resolve(id), BackgroundId, startup: false);
		if (id == CoverId)
		{
			FollowCover();
		}
	}

	public void SetBackground(string id)
	{
		_settings.BackgroundStyle = id;
		Apply(Current, id, startup: false);
	}

	private (Color, Color) Resolve(string id)
	{
		foreach (AccentTheme theme in Themes)
		{
			if (theme.Id == id)
			{
				return (theme.Primary, theme.Secondary);
			}
		}
		if (id.StartsWith('#') && id.Length == 7 && uint.TryParse(id.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
		{
			Color c = Hex(id.Substring(1));
			return (c, Rotate(c, 40));
		}
		// the cover theme starts from the current colours until the cover is read
		return id == CoverId ? Current : (Themes[0].Primary, Themes[0].Secondary);
	}

	private void OnTrackChanged(object? sender, EventArgs e)
	{
		if (AccentId == CoverId)
		{
			_ui.TryEnqueue(FollowCover);
		}
	}

	private async void FollowCover()
	{
		int request = ++_coverRequest;
		Palette palette = await ArtworkPalette.GetAsync(_playback.CurrentTrack?.ArtworkUrl);
		if (request != _coverRequest || AccentId != CoverId)
		{
			return;
		}
		FadeTo((Readable(palette.Primary), Readable(palette.Secondary)));
	}

	// ---------- the fade between two covers' colours ----------

	private const double FadeSeconds = 1.2;

	private (Color Primary, Color Secondary) _fadeFrom, _fadeTo;

	private readonly System.Diagnostics.Stopwatch _fadeClock = new System.Diagnostics.Stopwatch();

	private bool _fading;

	/// <summary>
	/// The cover theme on a song change: the shared brushes (buttons, sliders, highlights, the tinted background) melt
	/// from the old colours into the new ones in a little over a second instead of jumping. A colour change is not
	/// motion, so it also runs with "Reduzir animações". Only the brushes move frame by frame; the colour keys and
	/// <see cref="Changed"/> are written once, at the end.
	/// </summary>
	private void FadeTo((Color Primary, Color Secondary) target)
	{
		_fadeFrom = _fading ? Blend(_fadeFrom, _fadeTo, Eased(_fadeClock.Elapsed.TotalSeconds / FadeSeconds)) : Current;
		_fadeTo = target;
		_fadeClock.Restart();
		if (!_fading)
		{
			_fading = true;
			Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnFadeFrame;
		}
	}

	private void OnFadeFrame(object? sender, object e)
	{
		double t = Math.Min(1, _fadeClock.Elapsed.TotalSeconds / FadeSeconds);
		if (t >= 1 || AccentId != CoverId)
		{
			_fading = false;
			Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnFadeFrame;
			if (AccentId == CoverId)
			{
				Apply(_fadeTo, BackgroundId, startup: false);
			}
			return;
		}
		(Color a, Color s) = Blend(_fadeFrom, _fadeTo, Eased(t));
		PaintBrushes(a, s, BackgroundId);
	}

	private static double Eased(double t)
	{
		t = Math.Clamp(t, 0, 1);
		return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
	}

	private static (Color, Color) Blend((Color Primary, Color Secondary) from, (Color Primary, Color Secondary) to, double k)
	{
		return (Mix(from.Primary, to.Primary, k), Mix(from.Secondary, to.Secondary, k));
	}

	private void Apply((Color Primary, Color Secondary) accent, string background, bool startup)
	{
		Color a = accent.Primary;
		Color s = accent.Secondary;
		Current = (a, s);
		Color light = Mix(a, White, 0.28);
		Color dark = Mix(a, Black0, 0.18);
		Color warm = Mix(a, s, 0.22);
		Color darkWarm = Mix(dark, s, 0.22);
		ResourceDictionary r = Application.Current.Resources;

		// colour keys: read by every screen built from now on
		r["Color.Accent"] = a;
		r["Color.AccentSecondary"] = s;
		r["Color.AccentLight"] = light;
		r["Color.AccentDark"] = dark;
		r["Color.AccentWarm"] = warm;
		r["Color.AccentGlow"] = WithAlpha(a, 0x3D);
		r["Color.AccentFaint"] = WithAlpha(a, 0x00);
		r["Color.AccentSoft"] = WithAlpha(a, 0x33);
		r["Color.SecondaryGlow"] = WithAlpha(s, 0x33);
		r["Color.SecondaryFaint"] = WithAlpha(s, 0x10);
		r["Color.SecondaryClear"] = WithAlpha(s, 0x00);
		r["Color.WarmGlow"] = WithAlpha(warm, 0x14);
		r["Color.WarmClear"] = WithAlpha(warm, 0x00);
		if (startup)
		{
			// the system controls (toggles, focus rings, checkboxes) only read these when they are created
			r["SystemAccentColor"] = a;
			r["SystemAccentColorLight1"] = Mix(a, White, 0.15);
			r["SystemAccentColorLight2"] = light;
			r["SystemAccentColorLight3"] = Mix(a, White, 0.42);
			r["SystemAccentColorDark1"] = dark;
			r["SystemAccentColorDark2"] = Mix(a, Black0, 0.35);
			r["SystemAccentColorDark3"] = Mix(a, Black0, 0.5);
		}

		(Color bg, Color surface, Color raised, Color selected) = PaintBrushes(a, s, background);
		r["Color.Background"] = bg;
		r["Color.Surface"] = surface;
		r["Color.SurfaceRaised"] = raised;
		r["Color.Selected"] = selected;

		if (!startup)
		{
			Changed?.Invoke(this, EventArgs.Empty);
		}
	}

	/// <summary>Repaints the shared brushes in place (what is on screen changes now); returns the background colours.</summary>
	private static (Color Bg, Color Surface, Color Raised, Color Selected) PaintBrushes(Color a, Color s, string background)
	{
		Color light = Mix(a, White, 0.28);
		Color dark = Mix(a, Black0, 0.18);
		Color warm = Mix(a, s, 0.22);
		Color darkWarm = Mix(dark, s, 0.22);
		// shared brushes: repainted in place, so what is on screen changes now
		Paint("Brush.Accent", a);
		Paint("Brush.AccentSecondary", s);
		Paint("Brush.Rose", light);
		Paint("Brush.AccentSoft", WithAlpha(a, 0x33));
		Paint("NavigationViewSelectionIndicatorForeground", a);
		Paint("SliderTrackValueFill", a);
		Paint("SliderTrackValueFillPointerOver", light);
		Paint("SliderTrackValueFillPressed", dark);
		Paint("SliderThumbBorderBrush", WithAlpha(a, 0x33));
		Paint("SliderThumbBorderBrushPointerOver", WithAlpha(a, 0x66));
		Paint("SliderThumbBorderBrushPressed", WithAlpha(a, 0x99));
		Gradient("Brush.PlayGradient", a, warm);
		Gradient("Brush.PlayGradientHover", light, Mix(warm, White, 0.2));
		Gradient("Brush.PlayGradientPressed", dark, darkWarm);
		Gradient("Brush.AccentGradient", a, s);


		// background
		Color bg = Hex("0D0E12", 0xF2), surface = Hex("14161D", 0xD9), raised = Hex("1E2029", 0xE6), glass = Hex("14161D", 0xCC), selected = Hex("2A2D3A");
		if (background == Tinted)
		{
			bg = WithAlpha(Mix(bg, a, 0.07), 0xF2);
			surface = WithAlpha(Mix(Hex("14161D"), a, 0.07), 0xD9);
			raised = WithAlpha(Mix(Hex("1E2029"), a, 0.09), 0xE6);
			glass = WithAlpha(Mix(Hex("14161D"), a, 0.07), 0xCC);
			selected = Mix(selected, a, 0.14);
		}
		else if (background == Black)
		{
			bg = Hex("000000");
			surface = Hex("0A0A0C");
			raised = Hex("141418");
			glass = Hex("050506", 0xE6);
			selected = Hex("1F2027");
		}
		Paint("Brush.Background", bg);
		Paint("Brush.Surface", surface);
		Paint("Brush.SurfaceRaised", raised);
		Paint("Brush.Glass", glass);
		Paint("Brush.Selected", selected);
		return (bg, surface, raised, selected);
	}

	private static void Paint(string key, Color color)
	{
		if (Application.Current.Resources.TryGetValue(key, out object value) && value is SolidColorBrush brush)
		{
			brush.Color = color;
		}
	}

	private static void Gradient(string key, Color from, Color to)
	{
		if (Application.Current.Resources.TryGetValue(key, out object value) && value is LinearGradientBrush brush && brush.GradientStops.Count >= 2)
		{
			brush.GradientStops[0].Color = from;
			brush.GradientStops[brush.GradientStops.Count - 1].Color = to;
		}
	}

	/// <summary>Covers can be almost black or washed out; keep the hue but make it vivid and bright enough to read.</summary>
	public static Color Readable(Color c)
	{
		(double h, double s, double l) = ToHsl(c);
		return FromHsl(h, Math.Max(s, 0.55), Math.Clamp(l, 0.52, 0.66));
	}

	/// <summary>The same colour with its hue turned by <paramref name="degrees"/>, for the second colour of a custom pick.</summary>
	private static Color Rotate(Color c, double degrees)
	{
		(double h, double s, double l) = ToHsl(c);
		return FromHsl((h + degrees / 360.0) % 1.0, s, l);
	}

	public static Color Hex(string rgb, byte alpha = 0xFF)
	{
		uint v = uint.Parse(rgb, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
		return Color.FromArgb(alpha, (byte)(v >> 16), (byte)(v >> 8), (byte)v);
	}

	public static string ToHex(Color c)
	{
		return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
	}

	private static Color WithAlpha(Color c, byte alpha)
	{
		return Color.FromArgb(alpha, c.R, c.G, c.B);
	}

	private static Color Mix(Color a, Color b, double t)
	{
		return Color.FromArgb(a.A, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
	}

	private static (double H, double S, double L) ToHsl(Color c)
	{
		double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
		double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
		double l = (max + min) / 2, h = 0, s = 0;
		if (max != min)
		{
			double d = max - min;
			s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
			h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
			h /= 6;
		}
		return (h, s, l);
	}

	private static Color FromHsl(double h, double s, double l)
	{
		double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
		double channel(double t)
		{
			t = (t % 1 + 1) % 1;
			return t < 1 / 6.0 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2 / 3.0 ? p + (q - p) * (2 / 3.0 - t) * 6 : p;
		}
		return Color.FromArgb(255, (byte)Math.Round(channel(h + 1 / 3.0) * 255), (byte)Math.Round(channel(h) * 255), (byte)Math.Round(channel(h - 1 / 3.0) * 255));
	}
}
