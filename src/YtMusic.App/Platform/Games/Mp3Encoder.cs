using System;
using System.Runtime.InteropServices;
using NAudio.MediaFoundation;

namespace YtMusic.App.Platform.Games;

/// <summary>
/// MP3 encoder that ships with Windows (Media Foundation "MP3 Encoder ACM Wrapper MFT"), driven directly as a transform
/// so it can encode a live stream: 16-bit PCM in, MP3 frames out, no file or sink writer in between. No LGPL library.
/// Not thread-safe: one thread feeds it.
/// </summary>
internal sealed class Mp3Encoder : IDisposable
{
	private static readonly Guid Mp3EncoderClsid = new Guid("11103421-354C-4CCA-A7A3-1AFF9A5B6701");

	private static readonly Guid MajorAudio = new Guid("73647561-0000-0010-8000-00AA00389B71");

	private static readonly Guid SubtypePcm = new Guid("00000001-0000-0010-8000-00AA00389B71");

	private static readonly Guid SubtypeMp3 = new Guid("00000055-0000-0010-8000-00AA00389B71");

	private static readonly Guid MtMajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");

	private static readonly Guid MtSubtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");

	private static readonly Guid MtChannels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");

	private static readonly Guid MtSampleRate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");

	private static readonly Guid MtBlockAlign = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");

	private static readonly Guid MtAvgBytes = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");

	private static readonly Guid MtBits = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");

	private static readonly Guid MtAllIndependent = new Guid("c9173739-5e56-461c-b713-46fb995cb95f");

	private static bool _started;

	private readonly IMFTransform _mft;

	private readonly int _sampleRate;

	private readonly int _outSize;

	private long _time;

	public Mp3Encoder(int sampleRate, int channels, int kbps)
	{
		if (!_started)
		{
			MediaFoundationApi.Startup();
			_started = true;
		}
		_sampleRate = sampleRate;
		Type type = Type.GetTypeFromCLSID(Mp3EncoderClsid, throwOnError: true)!;
		_mft = (IMFTransform)Activator.CreateInstance(type)!;
		// Ask Media Foundation for an output type the installed MP3 encoder really offers (closest bitrate).
		MediaType chosen = NAudio.Wave.MediaFoundationEncoder.SelectMediaType(SubtypeMp3, new NAudio.Wave.WaveFormat(sampleRate, 16, channels), kbps * 1000)
			?? throw new NotSupportedException("O Windows não tem o codificador MP3 da Media Foundation.");
		IMFMediaType output = chosen.MediaFoundationObject;
		IMFMediaType input = MediaFoundationApi.CreateMediaType();
		input.SetGUID(MtMajorType, MajorAudio);
		input.SetGUID(MtSubtype, SubtypePcm);
		input.SetUINT32(MtChannels, channels);
		input.SetUINT32(MtSampleRate, sampleRate);
		input.SetUINT32(MtBits, 16);
		input.SetUINT32(MtBlockAlign, channels * 2);
		input.SetUINT32(MtAvgBytes, sampleRate * channels * 2);
		input.SetUINT32(MtAllIndependent, 1);
		// The MP3 encoder wants its output type first.
		_mft.SetOutputType(0, output, _MFT_SET_TYPE_FLAGS.None);
		_mft.SetInputType(0, input, _MFT_SET_TYPE_FLAGS.None);
		Marshal.ReleaseComObject(input);
		_mft.GetOutputStreamInfo(0, out MFT_OUTPUT_STREAM_INFO info);
		_outSize = Math.Max(info.cbSize, 16384);
		_mft.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, IntPtr.Zero);
		_mft.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_START_OF_STREAM, IntPtr.Zero);
	}

	/// <summary>Encodes interleaved 16-bit PCM; every MP3 byte that comes out is handed to <paramref name="sink"/>.</summary>
	public void Encode(byte[] pcm, int count, Action<byte[], int> sink)
	{
		IMFMediaBuffer buffer = MediaFoundationApi.CreateMemoryBuffer(count);
		buffer.Lock(out IntPtr ptr, out _, out _);
		Marshal.Copy(pcm, 0, ptr, count);
		buffer.Unlock();
		buffer.SetCurrentLength(count);
		IMFSample sample = MediaFoundationApi.CreateSample();
		sample.AddBuffer(buffer);
		long frames = count / 4;
		sample.SetSampleTime(_time * 10_000_000 / _sampleRate);
		sample.SetSampleDuration(frames * 10_000_000 / _sampleRate);
		_time += frames;
		_mft.ProcessInput(0, sample, 0);
		Marshal.ReleaseComObject(buffer);
		Marshal.ReleaseComObject(sample);
		Drain(sink);
	}

	private void Drain(Action<byte[], int> sink)
	{
		while (true)
		{
			IMFMediaBuffer buffer = MediaFoundationApi.CreateMemoryBuffer(_outSize);
			IMFSample sample = MediaFoundationApi.CreateSample();
			sample.AddBuffer(buffer);
			MFT_OUTPUT_DATA_BUFFER[] data = { new MFT_OUTPUT_DATA_BUFFER { pSample = sample } };
			int hr = _mft.ProcessOutput(_MFT_PROCESS_OUTPUT_FLAGS.None, 1, data, out _);
			try
			{
				if (hr == unchecked((int)0xC00D6D72)) // MF_E_TRANSFORM_NEED_MORE_INPUT
				{
					return;
				}
				Marshal.ThrowExceptionForHR(hr);
				buffer.GetCurrentLength(out int length);
				if (length > 0)
				{
					byte[] bytes = new byte[length];
					buffer.Lock(out IntPtr ptr, out _, out _);
					Marshal.Copy(ptr, bytes, 0, length);
					buffer.Unlock();
					sink(bytes, length);
				}
				else
				{
					return;
				}
			}
			finally
			{
				Marshal.ReleaseComObject(buffer);
				Marshal.ReleaseComObject(sample);
			}
		}
	}

	public void Dispose()
	{
		try
		{
			_mft.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_END_STREAMING, IntPtr.Zero);
		}
		catch (COMException)
		{
		}
		Marshal.ReleaseComObject(_mft);
	}
}
