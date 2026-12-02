using System;
using System.Collections.Generic;
using System.Linq;
using YtMusic.Core.Localization;

namespace YtMusic.Core.Abstractions;

/// <summary>The choices offered in "Som e efeitos": equaliser presets, spatial modes and Automix lengths.</summary>
public static class SoundOptions
{
	public sealed record Choice(string Id, string Name);

	public sealed record EqualizerPreset(string Id, string Name, double[] Gains);

	public const string CustomPreset = "custom";

	/// <summary>Band centres, for the labels under the sliders.</summary>
	public static readonly string[] BandLabels = { "31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };

	/// <summary>
	/// The presets: the same ten bands and the same kind of style list a classic desktop player offered, with
	/// curves of Audial's own (gentle, up to about +7 dB, so the headroom never has to take much back).
	/// </summary>
	public static readonly IReadOnlyList<EqualizerPreset> Presets = new EqualizerPreset[]
	{
		new EqualizerPreset("flat", L.T("Plano"), new double[10]),
		new EqualizerPreset("bass", L.T("Grave forte"), new double[] { 6, 5.5, 4.5, 2.5, 0.5, 0, 0, 0, 0, 0 }),
		new EqualizerPreset("treble", L.T("Mais agudos"), new double[] { 0, 0, 0, 0, 0, 0.5, 2, 3.5, 5, 6 }),
		new EqualizerPreset("vocal", "Vocal", new double[] { -2, -2, -1, 1, 3, 4, 3.5, 2, 0.5, 0 }),
		new EqualizerPreset("speech", L.T("Fala e podcast"), new double[] { -6, -4.5, -2, 0.5, 2, 3, 3, 2, 0, -2 }),
		new EqualizerPreset("night", L.T("Volume baixo"), new double[] { 5, 4, 2.5, 1, 0, 0, 0.5, 1.5, 2.5, 3 }),
		new EqualizerPreset("acoustic", L.T("Acústico"), new double[] { 2.5, 2, 1.5, 0.5, 1, 1, 2, 2.5, 2, 1 }),
		new EqualizerPreset("oldies", L.T("Anos 60 e 70"), new double[] { -2, -1, 1, 2.5, 3, 2.5, 1, -0.5, -1.5, -2.5 }),
		new EqualizerPreset("blues", "Blues", new double[] { 2, 2.5, 1.5, 1, -0.5, 0, 1, 1.5, 1, 0 }),
		new EqualizerPreset("classical", L.T("Clássico"), new double[] { 3, 2, 1, 0.5, 0, 0, -1, -0.5, 1.5, 2.5 }),
		new EqualizerPreset("country", "Country", new double[] { 1, 1, 0.5, 0, 0.5, 1.5, 2.5, 2, 2, 1.5 }),
		new EqualizerPreset("dance", L.T("Dança"), new double[] { 5.5, 4.5, 1.5, 0, -0.5, 1, 2, 2.5, 2.5, 2 }),
		new EqualizerPreset("electronic", L.T("Eletrônica"), new double[] { 5, 4.5, 2.5, 0, -1.5, 0, 1, 2.5, 3.5, 4 }),
		new EqualizerPreset("funk", "Funk", new double[] { 7, 6, 3, 0, -1, 0, 1.5, 1.5, 2, 2 }),
		new EqualizerPreset("grunge", "Grunge", new double[] { 3, 2.5, 1, 1, -1, -1.5, 1.5, 3, 2, 0.5 }),
		new EqualizerPreset("jazz", "Jazz", new double[] { 2.5, 2, 1, 1.5, -1, -1, 0, 1, 2, 2.5 }),
		new EqualizerPreset("metal", "Metal", new double[] { 4, 3.5, 1.5, -1, -2.5, 0, 2, 3.5, 3, 2.5 }),
		new EqualizerPreset("newage", "New Age", new double[] { 2, 1.5, 0.5, 0, 0, 0.5, 1, 2, 3, 3.5 }),
		new EqualizerPreset("opera", L.T("Ópera"), new double[] { -1, -0.5, 0, 1, 2.5, 3, 2.5, 1.5, 0.5, 0 }),
		new EqualizerPreset("pop", "Pop", new double[] { -1, 1, 2.5, 3, 2, 0, -0.5, -0.5, 1, 1.5 }),
		new EqualizerPreset("rap", L.T("Rap e hip-hop"), new double[] { 6, 5, 3, 1, -1, -0.5, 1, 0, 1.5, 2.5 }),
		new EqualizerPreset("reggae", "Reggae", new double[] { 4, 4, 2, 0, -2, -1, 0.5, 1.5, 2, 1 }),
		new EqualizerPreset("rock", "Rock", new double[] { 4.5, 3.5, 2, 0, -1.5, -1, 1, 2.5, 3.5, 4 }),
		new EqualizerPreset("sertanejo", "Sertanejo", new double[] { 1.5, 1.5, 1, 0.5, 0.5, 1.5, 2.5, 2.5, 1.5, 1 }),
		new EqualizerPreset("swing", "Swing", new double[] { 1, 0.5, 0, 1, 2, 2, 1, 0.5, 0, -0.5 }),
		new EqualizerPreset(CustomPreset, L.T("Personalizado"), new double[10]),
	};

	/// <summary>How the other bars follow when one is dragged: alone, the two neighbours on each side, or a wide curve.</summary>
	public static readonly IReadOnlyList<Choice> EqualizerLinks = new Choice[]
	{
		new Choice("free", L.T("Cada barra sozinha")),
		new Choice("tight", L.T("Puxa as vizinhas")),
		new Choice("loose", L.T("Puxa em curva larga")),
	};

	/// <summary>How much of a drag reaches the bars 1, 2, 3… away from the dragged one.</summary>
	public static double[] LinkWeights(string? id) => id switch
	{
		"tight" => new[] { 0.55, 0.2 },
		"loose" => new[] { 0.75, 0.5, 0.3, 0.15 },
		_ => Array.Empty<double>(),
	};

	public static readonly IReadOnlyList<Choice> SpatialModes = new Choice[]
	{
		new Choice("off", L.T("Desligado")),
		new Choice("wide", L.T("Palco amplo")),
		new Choice("room", L.T("Sala")),
		new Choice("headphones", L.T("3D para fone de ouvido")),
		new Choice("voice-headphones", L.T("Voz colada (fone)")),
		new Choice("voice-speakers", L.T("Voz colada (caixas de som)")),
	};

	public static readonly IReadOnlyList<Choice> AutomixLengths = new Choice[]
	{
		new Choice("auto", L.T("Automática")),
		new Choice("short", L.T("Curta (4 s)")),
		new Choice("medium", L.T("Média (8 s)")),
		new Choice("long", L.T("Longa (12 s)")),
	};

	public static int IndexOf(IReadOnlyList<Choice> choices, string? id)
	{
		for (int i = 0; i < choices.Count; i++)
		{
			if (choices[i].Id == id)
			{
				return i;
			}
		}
		return 0;
	}

	public static int PresetIndex(string? id)
	{
		for (int i = 0; i < Presets.Count; i++)
		{
			if (Presets[i].Id == id)
			{
				return i;
			}
		}
		return 0;
	}

	/// <summary>Ten gains, whatever was stored (older or hand-edited settings files).</summary>
	public static double[] NormalizeBands(double[]? bands)
	{
		double[] result = new double[10];
		if (bands != null)
		{
			for (int i = 0; i < Math.Min(10, bands.Length); i++)
			{
				result[i] = double.IsFinite(bands[i]) ? Math.Clamp(bands[i], -12, 12) : 0;
			}
		}
		return result;
	}

	public static bool IsFlat(double[]? bands)
	{
		return bands == null || bands.All(b => Math.Abs(b) < 0.05);
	}
}
