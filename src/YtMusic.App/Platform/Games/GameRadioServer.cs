using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.App.Platform.Audio;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform.Games;

/// <summary>
/// "Rádio Audial": what the engine plays (after EQ, spatial sound and headphone correction, before the volume slider)
/// as a live MP3 stream on http://127.0.0.1:port/, for the radio of Euro Truck Simulator 2 / American Truck Simulator
/// (or any player). ICY StreamTitle carries "Artist - Title". Listens on loopback only.
/// </summary>
public sealed class GameRadioServer : IDisposable
{
	public const int Kbps = 192;

	private const int MetaInt = 16000;

	private readonly AppSettings _settings;

	private readonly PlaybackCoordinator _playback;

	private readonly object _gate = new object();

	private readonly List<Client> _clients = new List<Client>();

	private TcpListener? _listener;

	private CancellationTokenSource? _cts;

	private Thread? _encoderThread;

	private int _port;

	private volatile string _title = "Audial";

	public GameRadioServer(AppSettings settings, PlaybackCoordinator playback)
	{
		_settings = settings;
		_playback = playback;
		_playback.CurrentTrackChanged += (_, _) => UpdateTitle();
		UpdateTitle();
	}

	public bool Running => _listener != null;

	/// <summary>How many players are connected right now (the game counts once it tunes in).</summary>
	public int Listeners
	{
		get
		{
			lock (_gate)
			{
				return _clients.Count;
			}
		}
	}

	public string Url => $"http://127.0.0.1:{(_port > 0 ? _port : _settings.GameRadioPort)}/";

	public string? LastError { get; private set; }

	public event EventHandler? StatusChanged;

	public void ApplySettings()
	{
		bool want = _settings.GameRadioEnabled;
		if (want && (_listener == null || _port != _settings.GameRadioPort))
		{
			Stop();
			Start();
		}
		else if (!want)
		{
			Stop();
		}
		AudioEngine.MuteForGameRadio = want && _settings.GameRadioMuteLocal && Listeners > 0;
	}

	private void Start()
	{
		_port = _settings.GameRadioPort;
		try
		{
			var listener = new TcpListener(IPAddress.Loopback, _port);
			listener.Start();
			_listener = listener;
			LastError = null;
		}
		catch (SocketException ex)
		{
			LastError = L.F("A porta {0} já está em uso ({1}). Escolha outra.", _port, ex.SocketErrorCode);
			App.Diagnose("Game radio: " + LastError);
			StatusChanged?.Invoke(this, EventArgs.Empty);
			return;
		}
		_cts = new CancellationTokenSource();
		var tap = new GameRadioTap();
		AudioEngine.Tap = tap;
		CancellationToken token = _cts.Token;
		_ = AcceptLoopAsync(_listener, token);
		_encoderThread = new Thread(() => EncodeLoop(tap, token)) { IsBackground = true, Name = "Audial game radio", Priority = ThreadPriority.AboveNormal };
		_encoderThread.Start();
		App.Diagnose("Game radio: listening on " + Url);
		StatusChanged?.Invoke(this, EventArgs.Empty);
	}

	private void Stop()
	{
		if (_listener == null)
		{
			return;
		}
		AudioEngine.Tap = null;
		AudioEngine.MuteForGameRadio = false;
		_cts?.Cancel();
		try
		{
			_listener.Stop();
		}
		catch (SocketException)
		{
		}
		_listener = null;
		lock (_gate)
		{
			foreach (Client c in _clients)
			{
				c.Close();
			}
			_clients.Clear();
		}
		_encoderThread?.Join(2000);
		_encoderThread = null;
		_port = 0;
		StatusChanged?.Invoke(this, EventArgs.Empty);
	}

	private void UpdateTitle()
	{
		Track? t = _playback.CurrentTrack;
		_title = t == null ? "Audial" : string.IsNullOrWhiteSpace(t.Artist) ? t.Title : t.Artist + " - " + t.Title;
	}

	private async Task AcceptLoopAsync(TcpListener listener, CancellationToken token)
	{
		while (!token.IsCancellationRequested)
		{
			TcpClient tcp;
			try
			{
				tcp = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is OperationCanceledException || ex is SocketException || ex is ObjectDisposedException)
			{
				return;
			}
			_ = ServeAsync(tcp, token);
		}
	}

	private async Task ServeAsync(TcpClient tcp, CancellationToken token)
	{
		tcp.NoDelay = true;
		NetworkStream stream = tcp.GetStream();
		string request;
		try
		{
			request = await ReadHeadersAsync(stream, token).ConfigureAwait(false);
		}
		catch (Exception)
		{
			tcp.Dispose();
			return;
		}
		// The game asks with a plain HTTP request. A web page can point an <audio> at this port too: it would listen in
		// and, with "mute local" on, silence this PC. Browsers always send Origin, Referer or Sec-Fetch-* to localhost.
		int clients;
		lock (_gate)
		{
			clients = _clients.Count;
		}
		if (FromBrowser(request) || clients >= MaxClients)
		{
			try
			{
				await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.0 403 Forbidden\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"), token).ConfigureAwait(false);
			}
			catch (Exception)
			{
			}
			tcp.Dispose();
			return;
		}
		bool head = request.StartsWith("HEAD ", StringComparison.OrdinalIgnoreCase);
		bool icy = request.IndexOf("icy-metadata: 1", StringComparison.OrdinalIgnoreCase) >= 0
			|| request.IndexOf("icy-metadata:1", StringComparison.OrdinalIgnoreCase) >= 0;
		var sb = new StringBuilder();
		sb.Append("HTTP/1.0 200 OK\r\n");
		sb.Append("Content-Type: audio/mpeg\r\n");
		sb.Append("Cache-Control: no-cache, no-store\r\n");
		sb.Append("Connection: close\r\n");
		sb.Append("icy-name: Audial\r\n");
		sb.Append("icy-genre: Audial\r\n");
		sb.Append($"icy-br: {Kbps}\r\n");
		sb.Append("icy-pub: 0\r\n");
		if (icy)
		{
			sb.Append($"icy-metaint: {MetaInt}\r\n");
		}
		sb.Append("\r\n");
		byte[] header = Encoding.ASCII.GetBytes(sb.ToString());
		try
		{
			await stream.WriteAsync(header, token).ConfigureAwait(false);
		}
		catch (Exception)
		{
			tcp.Dispose();
			return;
		}
		if (head)
		{
			tcp.Dispose();
			return;
		}
		var client = new Client(tcp, icy);
		lock (_gate)
		{
			_clients.Add(client);
		}
		App.Diagnose("Game radio: listener connected" + (icy ? " (ICY)" : ""));
		OnListenersChanged();
		try
		{
			await client.PumpAsync(this, token).ConfigureAwait(false);
		}
		finally
		{
			client.Close();
			lock (_gate)
			{
				_clients.Remove(client);
			}
			App.Diagnose("Game radio: listener left");
			OnListenersChanged();
		}
	}

	private void OnListenersChanged()
	{
		AudioEngine.MuteForGameRadio = _settings.GameRadioEnabled && _settings.GameRadioMuteLocal && Listeners > 0;
		StatusChanged?.Invoke(this, EventArgs.Empty);
	}

	private const int MaxClients = 8;

	private static bool FromBrowser(string request)
	{
		foreach (string line in request.Split('\n'))
		{
			string l = line.TrimStart();
			if (l.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase) || l.StartsWith("Referer:", StringComparison.OrdinalIgnoreCase)
				|| l.StartsWith("Sec-Fetch-", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	private static async Task<string> ReadHeadersAsync(NetworkStream stream, CancellationToken token)
	{
		var buffer = new byte[4096];
		int total = 0;
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
		timeout.CancelAfter(TimeSpan.FromSeconds(5));
		while (total < buffer.Length)
		{
			int n = await stream.ReadAsync(buffer.AsMemory(total), timeout.Token).ConfigureAwait(false);
			if (n == 0)
			{
				break;
			}
			total += n;
			string text = Encoding.ASCII.GetString(buffer, 0, total);
			if (text.Contains("\r\n\r\n") || text.Contains("\n\n"))
			{
				return text;
			}
		}
		return Encoding.ASCII.GetString(buffer, 0, total);
	}

	/// <summary>
	/// Paced by the wall clock, so the stream keeps flowing (as silence) while the engine's output is closed or paused
	/// and the game does not drop the station. Only encodes while someone listens.
	/// </summary>
	private void EncodeLoop(GameRadioTap tap, CancellationToken token)
	{
		Mp3Encoder? encoder = null;
		var pcm = new byte[AudioEngine.SampleRate * 4];
		var clock = Stopwatch.StartNew();
		long sent = 0;
		try
		{
			while (!token.IsCancellationRequested)
			{
				Thread.Sleep(20);
				if (Listeners == 0)
				{
					tap.Clear();
					encoder?.Dispose();
					encoder = null;
					continue;
				}
				if (encoder == null)
				{
					encoder = new Mp3Encoder(AudioEngine.SampleRate, 2, Kbps);
					clock.Restart();
					sent = 0;
				}
				long due = clock.ElapsedTicks * AudioEngine.SampleRate / Stopwatch.Frequency;
				int want = (int)Math.Clamp(due - sent, 0, pcm.Length / 4);
				// Take what the engine produced; never more than ~0.5 s ahead of the clock (engine clock drift).
				int frames = tap.Take(pcm, Math.Min(pcm.Length / 4, want + AudioEngine.SampleRate / 2));
				long lag = due - sent - frames;
				if (lag > AudioEngine.SampleRate * 3 / 10)
				{
					// The engine is not delivering (paused for a while, output closed): fill with silence.
					int silence = (int)Math.Min(lag - AudioEngine.SampleRate / 10, pcm.Length / 4 - frames);
					Array.Clear(pcm, frames * 4, silence * 4);
					frames += silence;
				}
				if (frames <= 0)
				{
					continue;
				}
				sent += frames;
				encoder.Encode(pcm, frames * 4, Broadcast);
			}
		}
		catch (Exception ex) // Windows' encoder says "out of memory" for its own reasons too, and on this thread that closed the app
		{
			LastError = L.T("O codificador MP3 do Windows falhou: ") + ex.Message;
			App.Diagnose("Game radio encoder: " + ex);
			StatusChanged?.Invoke(this, EventArgs.Empty);
		}
		finally
		{
			encoder?.Dispose();
		}
	}

	private void Broadcast(byte[] data, int count)
	{
		Client[] clients;
		lock (_gate)
		{
			clients = _clients.ToArray();
		}
		foreach (Client c in clients)
		{
			c.Enqueue(data, count);
		}
	}

	private sealed class Client
	{
		private readonly TcpClient _tcp;

		private readonly bool _icy;

		private readonly BlockingCollection<byte[]> _queue = new BlockingCollection<byte[]>(new ConcurrentQueue<byte[]>(), 256);

		private int _untilMeta = MetaInt;

		private string _lastTitle = "";

		public Client(TcpClient tcp, bool icy)
		{
			_tcp = tcp;
			_icy = icy;
		}

		/// <summary>A listener that falls ~10 s behind is dropped rather than slowing everyone down.</summary>
		public void Enqueue(byte[] data, int count)
		{
			if (!_queue.TryAdd(count == data.Length ? data : data.AsSpan(0, count).ToArray()))
			{
				Close();
			}
		}

		public async Task PumpAsync(GameRadioServer server, CancellationToken token)
		{
			NetworkStream stream = _tcp.GetStream();
			try
			{
				await Task.Run(async () =>
				{
					foreach (byte[] chunk in _queue.GetConsumingEnumerable(token))
					{
						if (!_icy)
						{
							await stream.WriteAsync(chunk, token).ConfigureAwait(false);
							continue;
						}
						int pos = 0;
						while (pos < chunk.Length)
						{
							int n = Math.Min(_untilMeta, chunk.Length - pos);
							await stream.WriteAsync(chunk.AsMemory(pos, n), token).ConfigureAwait(false);
							pos += n;
							_untilMeta -= n;
							if (_untilMeta == 0)
							{
								await stream.WriteAsync(MetaBlock(server._title), token).ConfigureAwait(false);
								_untilMeta = MetaInt;
							}
						}
					}
				}, token).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is IOException || ex is OperationCanceledException || ex is ObjectDisposedException || ex is InvalidOperationException || ex is SocketException)
			{
			}
		}

		/// <summary>ICY metadata: one length byte (x16), then StreamTitle padded with zeros; empty when unchanged.</summary>
		private byte[] MetaBlock(string title)
		{
			if (title == _lastTitle)
			{
				return new byte[1];
			}
			_lastTitle = title;
			string clean = title.Replace("'", "’").Replace("\r", " ").Replace("\n", " ");
			byte[] text = Encoding.UTF8.GetBytes("StreamTitle='" + clean + "';");
			if (text.Length > 16 * 255)
			{
				Array.Resize(ref text, 16 * 255);
			}
			int blocks = (text.Length + 15) / 16;
			var block = new byte[1 + blocks * 16];
			block[0] = (byte)blocks;
			Buffer.BlockCopy(text, 0, block, 1, text.Length);
			return block;
		}

		public void Close()
		{
			_queue.CompleteAdding();
			try
			{
				_tcp.Dispose();
			}
			catch (Exception)
			{
			}
		}
	}

	public void Dispose()
	{
		Stop();
	}
}

/// <summary>
/// Lock-light ring between the audio thread and the encoder: the audio thread converts its block to 16-bit and copies
/// it in; when the encoder is not reading (nobody listening) old audio is overwritten. Holds ~2 s.
/// </summary>
internal sealed class GameRadioTap
{
	private readonly short[] _ring = new short[AudioEngine.SampleRate * 2 * 2];

	private long _write;

	private long _read;

	private readonly object _gate = new object();

	public void Write(float[] buffer, int offset, int frames)
	{
		lock (_gate)
		{
			int len = _ring.Length;
			for (int i = 0; i < frames * 2; i++)
			{
				float v = buffer[offset + i];
				v = v > 1f ? 1f : v < -1f ? -1f : v;
				_ring[(int)(_write++ % len)] = (short)(v * 32767f);
			}
			if (_write - _read > len)
			{
				_read = _write - len;
			}
		}
	}

	/// <summary>Up to <paramref name="maxFrames"/> frames as 16-bit little-endian bytes; returns frames taken.</summary>
	public int Take(byte[] pcm, int maxFrames)
	{
		lock (_gate)
		{
			int frames = (int)Math.Min((_write - _read) / 2, maxFrames);
			int len = _ring.Length;
			for (int i = 0; i < frames * 2; i++)
			{
				short s = _ring[(int)(_read++ % len)];
				pcm[i * 2] = (byte)s;
				pcm[i * 2 + 1] = (byte)(s >> 8);
			}
			return frames;
		}
	}

	public void Clear()
	{
		lock (_gate)
		{
			_read = _write;
		}
	}
}
