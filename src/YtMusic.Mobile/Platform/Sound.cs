using System.Globalization;
using YtMusic.App.Platform.Audio.Dsp;
using YtMusic.Core.Abstractions;
using YtMusic.Services;

namespace YtMusic.Mobile.Platform;

/// <summary>Os ajustes de som do celular: equalizador de 10 bandas e som espacial, os mesmos do Windows.</summary>
public sealed record SoundSettings(bool EqualizerEnabled, string Preset, double[] Bands, string Spatial, double Intensity)
{
	public static readonly SoundSettings Default = new(false, "flat", new double[10], "off", 60);
}

/// <summary>
/// Guarda os ajustes num arquivo de texto simples (chave=valor) na pasta do app e avisa quando mudam.
/// Texto e não JSON: o build de lançamento do Android corta a reflexão que o serializador usaria.
/// </summary>
public static class Sound
{
	private static readonly object Gate = new();

	private static string FilePath => Path.Combine(AppPaths.DataDirectory, "som.txt");

	public static SoundSettings Current { get; private set; } = Load();

	/// <summary>Disparado na thread de quem mudou (o processador lê <see cref="Current"/> na thread do áudio).</summary>
	public static event Action? Changed;

	public static void Set(SoundSettings settings)
	{
		lock (Gate)
		{
			Current = settings with { Bands = SoundOptions.NormalizeBands(settings.Bands), Intensity = Math.Clamp(settings.Intensity, 0, 100) };
			try
			{
				Directory.CreateDirectory(AppPaths.DataDirectory);
				var c = CultureInfo.InvariantCulture;
				File.WriteAllLines(FilePath, new[]
				{
					"eq=" + (Current.EqualizerEnabled ? "1" : "0"),
					"preset=" + Current.Preset,
					"bands=" + string.Join(";", Current.Bands.Select(b => b.ToString("0.##", c))),
					"spatial=" + Current.Spatial,
					"intensity=" + Current.Intensity.ToString("0.##", c),
				});
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
			}
		}
		Changed?.Invoke();
	}

	private static SoundSettings Load()
	{
		try
		{
			if (!File.Exists(FilePath))
			{
				return SoundSettings.Default;
			}
			var c = CultureInfo.InvariantCulture;
			var map = File.ReadAllLines(FilePath)
				.Select(line => line.Split('=', 2))
				.Where(p => p.Length == 2)
				.ToDictionary(p => p[0].Trim(), p => p[1].Trim());
			string Get(string key, string fallback) => map.TryGetValue(key, out string? v) ? v : fallback;
			double[] bands = Get("bands", "").Split(';', StringSplitOptions.RemoveEmptyEntries)
				.Select(v => double.TryParse(v, NumberStyles.Float, c, out double d) ? d : 0).ToArray();
			return new SoundSettings(
				Get("eq", "0") == "1",
				Get("preset", "flat"),
				SoundOptions.NormalizeBands(bands),
				Get("spatial", "off"),
				double.TryParse(Get("intensity", "60"), NumberStyles.Float, c, out double i) ? Math.Clamp(i, 0, 100) : 60);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			return SoundSettings.Default;
		}
	}

	internal static SpatialMode Mode(string? id) => id switch
	{
		"wide" => SpatialMode.Wide,
		"room" => SpatialMode.Room,
		"headphones" => SpatialMode.Headphones,
		"voice-headphones" => SpatialMode.VoiceHeadphones,
		"voice-speakers" => SpatialMode.VoiceSpeakers,
		_ => SpatialMode.Off,
	};
}

/// <summary>
/// A cadeia de som do Windows, na mesma ordem do AudioEngine: equalizador, som espacial e limitador.
/// (A correção do fone e o teste de audição do Windows ainda não vieram para o celular.)
/// Trabalha em float estéreo intercalado, como no Windows.
/// </summary>
internal sealed class SoundChain
{
	private readonly Equalizer _equalizer;

	private readonly Spatializer _spatializer;

	private readonly Limiter _limiter;

	private volatile bool _dirty = true;

	public SoundChain(int rate)
	{
		Rate = rate;
		_equalizer = new Equalizer(rate);
		_spatializer = new Spatializer(rate);
		_limiter = new Limiter(rate);
		Sound.Changed += MarkDirty;
	}

	public int Rate { get; }

	private void MarkDirty() => _dirty = true;

	/// <summary>Solta o aviso de mudança (quando o processador troca de taxa ou é desmontado).</summary>
	public void Detach() => Sound.Changed -= MarkDirty;

	public void Process(float[] buffer, int frames)
	{
		if (_dirty)
		{
			_dirty = false;
			SoundSettings s = Sound.Current;
			_equalizer.SetGains(s.EqualizerEnabled ? s.Bands : null);
			_spatializer.Set(Sound.Mode(s.Spatial), s.Intensity / 100);
		}
		_equalizer.Process(buffer, 0, frames);
		_spatializer.Process(buffer, 0, frames);
		_limiter.Process(buffer, 0, frames);
	}
}
