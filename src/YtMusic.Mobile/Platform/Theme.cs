using Windows.UI;
using YtMusic.Services;

namespace YtMusic.Mobile.Platform;

/// <summary>
/// Cores no jeito do Android (Material 3 Expressive, escuro). No Android 12 ou mais novo as cores vêm do papel de parede
/// (Material You); senão, ou com a opção desligada nas Configurações, ficam no rosa do Audial.
/// Os pincéis do App.xaml são os mesmos objetos usados pelas telas: trocar a cor deles atualiza tudo na hora.
/// </summary>
public sealed record Scheme(
	Color Primary, Color OnPrimary, Color PrimaryContainer, Color OnPrimaryContainer,
	Color SecondaryContainer, Color OnSecondaryContainer, Color Tertiary, Color OnTertiary,
	Color Surface, Color ContainerLow, Color Container, Color ContainerHigh, Color ContainerHighest,
	Color OnSurface, Color OnSurfaceVariant, Color Outline, Color OutlineVariant,
	Color ErrorContainer, Color OnErrorContainer)
{
	/// <summary>Esquema escuro gerado a partir do rosa do Audial (#F43F5E).</summary>
	public static readonly Scheme Audial = new(
		Hex("FFB2BB"), Hex("67001F"), Hex("8E0F35"), Hex("FFD9DC"),
		Hex("5C3F43"), Hex("FFD9DC"), Hex("D0BCFF"), Hex("381E72"),
		Hex("191113"), Hex("22191B"), Hex("261D1F"), Hex("31282A"), Hex("3D3234"),
		Hex("F0DEE0"), Hex("D6C2C4"), Hex("9F8C8E"), Hex("524345"),
		Hex("93000A"), Hex("FFDAD6"));

	public static Color Hex(string rgb) => Color.FromArgb(0xFF,
		Convert.ToByte(rgb[..2], 16), Convert.ToByte(rgb[2..4], 16), Convert.ToByte(rgb[4..6], 16));

	public static Color Alpha(Color color, double alpha) => Color.FromArgb((byte)Math.Clamp(alpha * 255, 0, 255), color.R, color.G, color.B);
}

public static class Theme
{
	public static Scheme Current { get; private set; } = Scheme.Audial;

	public static event Action? Changed;

	private static string OffPath => Path.Combine(AppPaths.DataDirectory, "wallpaper-colors-off");

	/// <summary>Usar as cores do papel de parede (se o aparelho tiver).</summary>
	public static bool UseWallpaper
	{
		get => !File.Exists(OffPath);
		set
		{
			try
			{
				Directory.CreateDirectory(AppPaths.DataDirectory);
				if (value)
				{
					File.Delete(OffPath);
				}
				else
				{
					File.WriteAllText(OffPath, "");
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				YtMusic.App.App.Diagnose("Tema: " + ex.Message);
			}
			Apply();
		}
	}

	/// <summary>O aparelho tem cores do papel de parede (Android 12 ou mais novo).</summary>
	public static bool WallpaperAvailable => System() != null;

	public static void Apply()
	{
		Current = (UseWallpaper ? System() : null) ?? Scheme.Audial;
		Scheme s = Current;
		Set("CanvasBrush", s.Surface);
		Set("SurfaceBrush", s.Container);
		Set("RaisedBrush", s.ContainerHigh);
		Set("SelectedBrush", s.ContainerHighest);
		Set("ContainerLowBrush", s.ContainerLow);
		Set("StrokeBrush", s.OutlineVariant);
		Set("TextPrimaryBrush", s.OnSurface);
		Set("TextSecondaryBrush", s.OnSurfaceVariant);
		Set("TextMutedBrush", s.Outline);
		Set("AccentBrush", s.Primary);
		Set("AccentLightBrush", s.Primary);
		Set("AccentDarkBrush", s.Primary);
		Set("WhiteBrush", s.OnPrimary);
		Set("PrimaryContainerBrush", s.PrimaryContainer);
		Set("OnPrimaryContainerBrush", s.OnPrimaryContainer);
		Set("SecondaryContainerBrush", s.SecondaryContainer);
		Set("OnSecondaryContainerBrush", s.OnSecondaryContainer);
		Set("VioletBrush", s.Tertiary);
		Set("OnTertiaryBrush", s.OnTertiary);
		Set("ErrorBarBrush", s.ErrorContainer);
		Set("OnErrorBrush", s.OnErrorContainer);
		if (Application.Current.Resources["ProgressBrush"] is LinearGradientBrush progress)
		{
			foreach (GradientStop stop in progress.GradientStops)
			{
				stop.Color = s.Primary;
			}
		}
		Application.Current.Resources["Accent"] = s.Primary;
		Application.Current.Resources["Violet"] = s.Tertiary;
		Changed?.Invoke();
	}

	private static void Set(string key, Color color)
	{
		if (Application.Current.Resources.TryGetValue(key, out object? value) && value is SolidColorBrush brush)
		{
			brush.Color = color;
		}
	}

	/// <summary>Esquema escuro do Material You (Android 14+ dá os papéis prontos; no 12 e 13, a partir da paleta).</summary>
	private static Scheme? System()
	{
#if __ANDROID__
		if (!OperatingSystem.IsAndroidVersionAtLeast(31))
		{
			return null;
		}
		try
		{
			var res = global::Android.App.Application.Context.Resources!;
			Color? Get(string name)
			{
				int id = res.GetIdentifier(name, "color", "android");
				if (id == 0)
				{
					return null;
				}
				int argb = res.GetColor(id, null);
				return Color.FromArgb(0xFF, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
			}
			Color P(string palette, int tone) => Get($"system_{palette}_{tone}") ?? Microsoft.UI.Colors.Gray;
			Color Role(string role, Color fallback) => Get($"system_{role}_dark") ?? fallback;
			if (Get("system_accent1_200") == null)
			{
				return null;
			}
			Color n900 = P("neutral1", 900), n800 = P("neutral1", 800);
			return new Scheme(
				Role("primary", P("accent1", 200)), Role("on_primary", P("accent1", 800)),
				Role("primary_container", P("accent1", 700)), Role("on_primary_container", P("accent1", 100)),
				Role("secondary_container", P("accent2", 700)), Role("on_secondary_container", P("accent2", 100)),
				Role("tertiary", P("accent3", 200)), Role("on_tertiary", P("accent3", 800)),
				Role("surface", Mix(n900, Microsoft.UI.Colors.Black, 0.35)), Role("surface_container_low", n900),
				Role("surface_container", Mix(n900, n800, 0.2)), Role("surface_container_high", Mix(n900, n800, 0.6)),
				Role("surface_container_highest", n800),
				Role("on_surface", P("neutral1", 100)), Role("on_surface_variant", P("neutral2", 200)),
				Role("outline", P("neutral2", 400)), Role("outline_variant", P("neutral2", 700)),
				Scheme.Hex("93000A"), Scheme.Hex("FFDAD6"));
		}
		catch (Exception ex)
		{
			YtMusic.App.App.Diagnose("Cores do papel de parede: " + ex.Message);
			return null;
		}
#else
		return null;
#endif
	}

	private static Color Mix(Color a, Color b, double t) => Color.FromArgb(0xFF,
		(byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
