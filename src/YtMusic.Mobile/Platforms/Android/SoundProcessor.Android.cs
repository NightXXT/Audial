using System.Runtime.InteropServices;
using Android.Content;
using Android.Runtime;
using AndroidX.Media3.Common.Audio;
using AndroidX.Media3.ExoPlayer;
using AndroidX.Media3.ExoPlayer.Audio;
using Java.Nio;
using YtMusic.Mobile.Platform;

namespace YtMusic.Mobile.Platforms.Android;

/// <summary>
/// O som do Audial dentro do ExoPlayer: cada bloco de PCM 16 bits estéreo que sai do decodificador passa pela mesma
/// cadeia do Windows (<see cref="SoundChain"/>) antes de ir para a saída do Android. Outros formatos (mono, multicanal,
/// float) passam direto, sem efeito. Roda na thread de áudio do ExoPlayer.
/// </summary>
internal sealed class SoundProcessor : BaseAudioProcessor
{
	private SoundChain? _chain;

	private float[] _samples = new float[8192];

	private byte[] _bytes = new byte[16384];

	protected override AudioProcessorAudioFormat OnConfigure(AudioProcessorAudioFormat? inputAudioFormat)
	{
		if (inputAudioFormat == null || inputAudioFormat.Encoding != AndroidX.Media3.Common.C.EncodingPcm16bit || inputAudioFormat.ChannelCount != 2)
		{
			// NOT_SET: o ExoPlayer pula este processador para esse formato
			_chain?.Detach();
			_chain = null;
			return AudioProcessorAudioFormat.NotSet!;
		}
		if (_chain == null || _chain.Rate != inputAudioFormat.SampleRate)
		{
			_chain?.Detach();
			_chain = new SoundChain(inputAudioFormat.SampleRate);
		}
		return inputAudioFormat;
	}

	public override void QueueInput(ByteBuffer? inputBuffer)
	{
		if (inputBuffer == null)
		{
			return;
		}
		int position = inputBuffer.Position();
		int limit = inputBuffer.Limit();
		int size = limit - position;
		if (size <= 0)
		{
			return;
		}
		if (_bytes.Length < size)
		{
			_bytes = new byte[size];
			_samples = new float[size / 2];
		}
		// cópia em bloco (o ExoPlayer usa buffers diretos); ler amostra por amostra pela ponte Java seria lento demais
		IntPtr input = JNIEnv.GetDirectBufferAddress(inputBuffer.Handle);
		if (input != IntPtr.Zero)
		{
			Marshal.Copy(input + position, _bytes, 0, size);
			inputBuffer.Position(limit);
		}
		else
		{
			inputBuffer.Get(_bytes, 0, size);
		}
		int count = size / 2;
		int frames = count / 2;
		for (int i = 0; i < count; i++)
		{
			_samples[i] = (short)(_bytes[2 * i] | (_bytes[2 * i + 1] << 8)) / 32768f;
		}
		_chain?.Process(_samples, frames);
		for (int i = 0; i < count; i++)
		{
			float v = _samples[i] * 32768f;
			short s = v >= 32767f ? (short)32767 : v <= -32768f ? (short)-32768 : (short)MathF.Round(v);
			_bytes[2 * i] = (byte)s;
			_bytes[2 * i + 1] = (byte)(s >> 8);
		}
		ByteBuffer output = ReplaceOutputBuffer(size)!;
		IntPtr target = JNIEnv.GetDirectBufferAddress(output.Handle);
		if (target != IntPtr.Zero)
		{
			Marshal.Copy(_bytes, 0, target, size);
			output.Position(size);
		}
		else
		{
			output.Put(_bytes, 0, size);
		}
		output.Flip();
	}

	protected override void OnReset()
	{
		_chain?.Detach();
		_chain = null;
	}
}

/// <summary>Os renderizadores padrão do ExoPlayer, com o <see cref="SoundProcessor"/> na saída de áudio.</summary>
internal sealed class SoundRenderersFactory : DefaultRenderersFactory
{
	public SoundRenderersFactory(Context context)
		: base(context)
	{
	}

	protected override IAudioSink? BuildAudioSink(Context? context, bool enableFloatOutput, bool enableAudioTrackPlaybackParams)
	{
		// sempre 16 bits: o processador trabalha nesse formato (em float o ExoPlayer pularia os efeitos)
		return new DefaultAudioSink.Builder(context!)
			.SetAudioProcessors(new IAudioProcessor[] { new SoundProcessor() })!
			.SetEnableFloatOutput(false)!
			.Build();
	}
}
