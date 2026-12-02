using System;
using System.Linq;
using System.IO;
using NAudio.Wave;
using YtMusic.App.Platform.Audio.Dsp;

namespace YtMusic.App.Platform.Audio;

/// <summary>
/// Test hook: `--spatial-render &lt;in.wav&gt; &lt;out dir&gt;` runs a recording (48 kHz stereo float, as AUDIAL_RECORD
/// writes it) through the spatial modes offline, in blocks like the live engine, and writes one WAV per mode and
/// intensity, to compare by ear. No window, no sound out; the app exits when done.
/// </summary>
internal static class SpatialRender
{
	/// <summary>
	/// Test hook: `--hearing-render &lt;in.wav&gt; &lt;out dir&gt;`. Checks the hearing filter (the combined curve must land on
	/// each asked boost) for a few made-up results, logs it, and renders the recording through one of them
	/// (left ear: treble loss, right ear: more of it) to measure by band. No window, no sound out.
	/// </summary>
	public static void Hearing(string input, string outDir)
	{
		Directory.CreateDirectory(outDir);
		int[] f = YtMusic.Core.Audio.HearingProcedure.Frequencies;
		(string Name, double[] L, double[] R)[] cases =
		{
			("agudos", new double[] { 0, 0, 0, 0, 3, 6, 8, 8 }, new double[] { 0, 0, 0, 2, 5, 9, 10, 10 }),
			("entalhe-4k", new double[] { 0, 0, 0, 0, 2.5, 7.5, 2, 0 }, new double[] { 0, 0, 0, 0, 0, 7.5, 2, 0 }),
			("direito-geral", new double[] { 0, 0, 0, 0, 0, 0, 0, 0 }, new double[] { 2, 1.5, 1.2, 2.8, 2.5, 5, 4.5, 3.2 }),
		};
		foreach (var c in cases)
		{
			double worst = 0;
			string line = "";
			for (int i = 0; i < f.Length; i++)
			{
				double gotL = Dsp.HearingFilter.CurveDb(AudioEngine.SampleRate, c.L, f[i]);
				double gotR = Dsp.HearingFilter.CurveDb(AudioEngine.SampleRate, c.R, f[i]);
				worst = Math.Max(worst, Math.Max(Math.Abs(gotL - c.L[i]), Math.Abs(gotR - c.R[i])));
				line += $" {f[i]}:{gotL:0.0}/{gotR:0.0}";
			}
			App.Diagnose($"HEARING CURVE {c.Name} pior erro {worst:0.00} dB |{line}");
		}
		float[] all;
		using (WaveFileReader reader = new WaveFileReader(input))
		{
			ISampleProvider samples = reader.ToSampleProvider();
			all = new float[reader.SampleCount * reader.WaveFormat.Channels];
			Array.Resize(ref all, samples.Read(all, 0, all.Length));
		}
		Dsp.HearingFilter h = new Dsp.HearingFilter(AudioEngine.SampleRate);
		h.Set(cases[0].L, cases[0].R);
		float[] buf = (float[])all.Clone();
		for (int fr = 0; fr < buf.Length / 2; fr += 480)
		{
			h.Process(buf, fr * 2, Math.Min(480, buf.Length / 2 - fr));
		}
		string file = Path.Combine(outDir, "audicao-agudos.wav");
		using (WaveFileWriter w = new WaveFileWriter(file, WaveFormat.CreateIeeeFloatWaveFormat(AudioEngine.SampleRate, 2)))
		{
			w.WriteSamples(buf, 0, buf.Length);
		}
		App.Diagnose("HEARING RENDER " + file);
	}

	public static void Run(string input, string outDir)
	{
		Directory.CreateDirectory(outDir);
		float[] all;
		WaveFormat format;
		using (WaveFileReader reader = new WaveFileReader(input))
		{
			format = reader.WaveFormat;
			ISampleProvider samples = reader.ToSampleProvider();
			if (format.SampleRate != AudioEngine.SampleRate || format.Channels != 2)
			{
				throw new InvalidOperationException($"esperado {AudioEngine.SampleRate} Hz estéreo, veio {format.SampleRate} Hz com {format.Channels} canais");
			}
			all = new float[reader.SampleCount * format.Channels];
			int read = samples.Read(all, 0, all.Length);
			Array.Resize(ref all, read);
		}
		(SpatialMode Mode, string Name)[] modes = { (SpatialMode.Off, "original"), (SpatialMode.Wide, "amplo"), (SpatialMode.Room, "sala"), (SpatialMode.Headphones, "fone-classico"), (SpatialMode.VoiceHeadphones, "fone"), (SpatialMode.VoiceSpeakers, "caixas") };
		// the live switches: a mode or the intensity changes every 1.5 s, as when someone plays with the setting
		{
			Spatializer sp = new Spatializer(AudioEngine.SampleRate);
			float[] buf = (float[])all.Clone();
			const int block = 480;
			int step = 0;
			(SpatialMode Mode, double K)[] plan =
			{
				(SpatialMode.Off, 0.6), (SpatialMode.Wide, 0.6), (SpatialMode.Room, 0.6), (SpatialMode.Headphones, 0.6), (SpatialMode.VoiceHeadphones, 0.6),
				(SpatialMode.VoiceHeadphones, 1.0), (SpatialMode.VoiceHeadphones, 0.2), (SpatialMode.VoiceSpeakers, 0.6), (SpatialMode.Room, 1.0), (SpatialMode.Off, 1.0),
			};
			for (int f = 0; f < buf.Length / 2; f += block)
			{
				if (f % (AudioEngine.SampleRate * 3 / 2) < block)
				{
					var (m, k) = plan[step++ % plan.Length];
					sp.Set(m, k);
				}
				// changing their mind in the middle of the 50 ms crossfade: back to the mode that was fading out
				if (f % (AudioEngine.SampleRate * 3 / 2) == block * 2 && step % 2 == 0 && step >= 2)
				{
					sp.Set(plan[(step - 2) % plan.Length].Mode, plan[(step - 2) % plan.Length].K);
				}
				sp.Process(buf, f * 2, Math.Min(block, buf.Length / 2 - f));
			}
			string file = Path.Combine(outDir, "trocas.wav");
			using WaveFileWriter w = new WaveFileWriter(file, WaveFormat.CreateIeeeFloatWaveFormat(AudioEngine.SampleRate, 2));
			w.WriteSamples(buf, 0, buf.Length);
			App.Diagnose("SPATIAL RENDER " + file);
		}
		foreach ((SpatialMode mode, string name) in modes)
		{
			foreach (int pct in mode == SpatialMode.Off ? new[] { 0 } : new[] { 30, 60, 100 })
			{
				Spatializer sp = new Spatializer(AudioEngine.SampleRate);
				sp.Set(mode, pct / 100.0);
				// AUDIAL_RENDER_EQ="8,4,4.5,…": the equaliser in front, as in the app, to hear both together
				Dsp.Equalizer? eq = null;
				string? eqBands = Environment.GetEnvironmentVariable("AUDIAL_RENDER_EQ");
				if (!string.IsNullOrWhiteSpace(eqBands))
				{
					eq = new Dsp.Equalizer(AudioEngine.SampleRate);
					eq.SetGains(eqBands.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray());
				}
				float[] buf = (float[])all.Clone();
				const int block = 480;
				for (int f = 0; f < buf.Length / 2; f += block)
				{
					int n = Math.Min(block, buf.Length / 2 - f);
					eq?.Process(buf, f * 2, n);
					sp.Process(buf, f * 2, n);
				}
				string file = Path.Combine(outDir, mode == SpatialMode.Off ? $"{name}.wav" : $"{name}-{pct}.wav");
				using WaveFileWriter w = new WaveFileWriter(file, WaveFormat.CreateIeeeFloatWaveFormat(AudioEngine.SampleRate, 2));
				w.WriteSamples(buf, 0, buf.Length);
				App.Diagnose("SPATIAL RENDER " + file);
			}
		}
		App.Diagnose("SPATIAL RENDER DONE");
	}
}
