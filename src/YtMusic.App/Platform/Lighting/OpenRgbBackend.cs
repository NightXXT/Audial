using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace YtMusic.App.Platform.Lighting;

/// <summary>
/// OpenRGB (openrgb.org), the free app that drives RGB of most brands, including the ones without an SDK of their own
/// (older HyperX, Corsair, Logitech, ASUS, MSI, Redragon…): Audial talks to its SDK server on 127.0.0.1:6742
/// (OpenRGB › SDK Server › Start Server; "Start at login" and "Start server" keep it on). Works in the background.
/// Speaks protocol version 0, which every OpenRGB version understands.
/// </summary>
internal sealed class OpenRgbBackend : ILightBackend
{
	private const int Port = 6742;

	private const uint RequestControllerCount = 0;

	private const uint RequestControllerData = 1;

	private const uint SetClientName = 50;

	private const uint DeviceListUpdated = 100;

	private const uint UpdateLeds = 1050;

	private const uint SetCustomMode = 1100;

	private static readonly TimeSpan Retry = TimeSpan.FromSeconds(20);

	private sealed class Surface : LightSurface
	{
		private readonly OpenRgbBackend _owner;

		private readonly uint _index;

		private readonly byte[] _packet;

		public Surface(OpenRgbBackend owner, uint index, string name, float[] x, float[] y)
			: base(name, x, y)
		{
			_owner = owner;
			_index = index;
			int payload = 4 + 2 + 4 * x.Length;
			_packet = new byte[16 + payload];
			WriteHeader(_packet, index, UpdateLeds, (uint)payload);
			BinaryPrimitives.WriteUInt32LittleEndian(_packet.AsSpan(16), (uint)payload);
			BinaryPrimitives.WriteUInt16LittleEndian(_packet.AsSpan(20), (ushort)x.Length);
		}

		protected override void Send()
		{
			for (int i = 0; i < Colors.Length; i++)
			{
				int at = 22 + 4 * i;
				_packet[at] = Colors[i].R;
				_packet[at + 1] = Colors[i].G;
				_packet[at + 2] = Colors[i].B;
				_packet[at + 3] = 0;
			}
			_owner.Write(_packet);
		}
	}

	private readonly object _writeGate = new object();

	private readonly object _replyGate = new object();

	private TcpClient? _client;

	private NetworkStream? _stream;

	private Timer? _retry;

	private CancellationTokenSource? _cts;

	private (uint Id, TaskCompletionSource<byte[]> Reply)? _waiting;

	private int _enumerating;

	private bool _started;

	private IReadOnlyList<LightSurface> _surfaces = Array.Empty<LightSurface>();

	public string Name => "OpenRGB";

	public IReadOnlyList<LightSurface> Surfaces => _surfaces;

	public event EventHandler? Changed;

	public void Start()
	{
		if (_started)
		{
			return;
		}
		_started = true;
		_retry = new Timer(delegate
		{
			if (_client == null)
			{
				_ = ConnectAsync();
			}
		}, null, TimeSpan.Zero, Retry);
	}

	private async Task ConnectAsync()
	{
		if (Interlocked.Exchange(ref _enumerating, 1) == 1)
		{
			return;
		}
		TcpClient client = new TcpClient { NoDelay = true };
		try
		{
			using (CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
			{
				await client.ConnectAsync("127.0.0.1", Port, timeout.Token);
			}
			if (!_started)
			{
				client.Dispose();
				return;
			}
			_client = client;
			_stream = client.GetStream();
			_cts = new CancellationTokenSource();
			_ = Task.Run(() => ReadLoopAsync(_stream, _cts.Token));
			byte[] name = Encoding.UTF8.GetBytes("Audial\0");
			Send(0, SetClientName, name);
			App.Diagnose("OpenRGB: connected");
			Interlocked.Exchange(ref _enumerating, 0);
			await EnumerateAsync();
		}
		catch (Exception ex) when (ex is SocketException || ex is IOException || ex is OperationCanceledException || ex is ObjectDisposedException || ex is InvalidDataException)
		{
			client.Dispose();
			if (_client == client)
			{
				Disconnect();
			}
		}
		finally
		{
			Interlocked.Exchange(ref _enumerating, 0);
		}
	}

	/// <summary>Asks for every controller, puts each in Direct mode and builds its lamp layout.</summary>
	private async Task EnumerateAsync()
	{
		if (Interlocked.Exchange(ref _enumerating, 1) == 1)
		{
			return;
		}
		try
		{
			byte[] countReply = await RequestAsync(0, RequestControllerCount);
			uint count = BinaryPrimitives.ReadUInt32LittleEndian(countReply);
			List<LightSurface> surfaces = new List<LightSurface>();
			for (uint i = 0; i < Math.Min(count, 64u); i++)
			{
				byte[] data = await RequestAsync(i, RequestControllerData);
				Surface? surface = Parse(i, data);
				if (surface != null)
				{
					Send(i, SetCustomMode, Array.Empty<byte>());
					surfaces.Add(surface);
					App.Diagnose($"OpenRGB device: {surface.Name} ({surface.X.Length} LEDs)");
				}
			}
			_surfaces = surfaces;
			Changed?.Invoke(this, EventArgs.Empty);
		}
		finally
		{
			Interlocked.Exchange(ref _enumerating, 0);
		}
	}

	/// <summary>Reads the controller description (protocol 0) and places its LEDs: matrix zones by row and column, the rest in a line.</summary>
	private Surface? Parse(uint index, byte[] data)
	{
		Reader r = new Reader(data);
		r.U32(); // data size
		r.I32(); // device type
		string name = r.Str();
		r.Str(); // description
		r.Str(); // version
		r.Str(); // serial
		r.Str(); // location
		int modes = r.U16();
		r.I32(); // active mode
		for (int m = 0; m < modes; m++)
		{
			r.Str();
			r.Skip(4 * 9); // value, flags, speed min/max, colours min/max, speed, direction, colour mode
			r.Skip(4 * r.U16());
		}
		int zones = r.U16();
		List<(int Count, uint Height, uint Width, uint[]? Map)> zoneList = new List<(int, uint, uint, uint[]?)>();
		for (int z = 0; z < zones; z++)
		{
			r.Str();
			r.I32(); // zone type
			r.Skip(8); // leds min/max
			int ledCount = (int)r.U32();
			int matrixLength = r.U16();
			uint height = 0, width = 0;
			uint[]? map = null;
			if (matrixLength > 0)
			{
				height = r.U32();
				width = r.U32();
				if (height * width > 4096)
				{
					throw new InvalidDataException();
				}
				map = new uint[height * width];
				for (int k = 0; k < map.Length; k++)
				{
					map[k] = r.U32();
				}
			}
			zoneList.Add((ledCount, height, width, map));
		}
		int leds = r.U16();
		if (leds == 0 || leds > 4096)
		{
			return null;
		}
		float[] x = new float[leds];
		float[] y = new float[leds];
		for (int i = 0; i < leds; i++)
		{
			x[i] = leds > 1 ? i / (float)(leds - 1) : 0.5f;
			y[i] = 0.5f;
		}
		int start = 0;
		foreach ((int count, uint height, uint width, uint[]? map) in zoneList)
		{
			if (map != null && width > 0 && height > 0)
			{
				for (uint row = 0; row < height; row++)
				{
					for (uint col = 0; col < width; col++)
					{
						uint led = map[row * width + col];
						if (led != uint.MaxValue && start + led < leds)
						{
							x[start + led] = width > 1 ? col / (float)(width - 1) : 0.5f;
							y[start + led] = height > 1 ? row / (float)(height - 1) : 0.5f;
						}
					}
				}
			}
			else if (count > 0)
			{
				for (int i = 0; i < count && start + i < leds; i++)
				{
					x[start + i] = count > 1 ? i / (float)(count - 1) : 0.5f;
				}
			}
			start += count;
		}
		return new Surface(this, index, name.Length > 0 ? name : "Aparelho RGB", x, y);
	}

	private async Task<byte[]> RequestAsync(uint device, uint id)
	{
		TaskCompletionSource<byte[]> reply = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
		lock (_replyGate)
		{
			_waiting = (id, reply);
		}
		Send(device, id, Array.Empty<byte>());
		using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
		using (timeout.Token.Register(() => reply.TrySetException(new IOException("OpenRGB não respondeu."))))
		{
			return await reply.Task;
		}
	}

	private async Task ReadLoopAsync(NetworkStream stream, CancellationToken ct)
	{
		byte[] header = new byte[16];
		try
		{
			while (!ct.IsCancellationRequested)
			{
				await stream.ReadExactlyAsync(header, ct);
				if (header[0] != (byte)'O' || header[1] != (byte)'R' || header[2] != (byte)'G' || header[3] != (byte)'B')
				{
					throw new InvalidDataException();
				}
				uint id = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8));
				uint size = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12));
				if (size > 1 << 20)
				{
					throw new InvalidDataException();
				}
				byte[] payload = new byte[size];
				await stream.ReadExactlyAsync(payload, ct);
				if (id == DeviceListUpdated)
				{
					_ = Task.Run(async () =>
					{
						try
						{
							await EnumerateAsync();
						}
						catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException || ex is InvalidDataException)
						{
						}
					});
					continue;
				}
				TaskCompletionSource<byte[]>? reply = null;
				lock (_replyGate)
				{
					if (_waiting is { } w && w.Id == id)
					{
						reply = w.Reply;
						_waiting = null;
					}
				}
				reply?.TrySetResult(payload);
			}
		}
		catch (Exception ex) when (ex is IOException || ex is SocketException || ex is OperationCanceledException || ex is ObjectDisposedException || ex is InvalidDataException || ex is EndOfStreamException)
		{
		}
		if (!ct.IsCancellationRequested)
		{
			App.Diagnose("OpenRGB: disconnected");
			Disconnect();
		}
	}

	private void Send(uint device, uint id, byte[] payload)
	{
		byte[] packet = new byte[16 + payload.Length];
		WriteHeader(packet, device, id, (uint)payload.Length);
		payload.CopyTo(packet, 16);
		Write(packet);
	}

	private void Write(byte[] packet)
	{
		NetworkStream? stream = _stream;
		if (stream == null)
		{
			return;
		}
		try
		{
			lock (_writeGate)
			{
				stream.Write(packet);
			}
		}
		catch (Exception ex) when (ex is IOException || ex is SocketException || ex is ObjectDisposedException)
		{
			Disconnect();
		}
	}

	private static void WriteHeader(byte[] packet, uint device, uint id, uint size)
	{
		packet[0] = (byte)'O';
		packet[1] = (byte)'R';
		packet[2] = (byte)'G';
		packet[3] = (byte)'B';
		BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), device);
		BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), id);
		BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(12), size);
	}

	private void Disconnect()
	{
		bool had = _surfaces.Count > 0;
		_surfaces = Array.Empty<LightSurface>();
		_cts?.Cancel();
		_cts = null;
		_stream = null;
		_client?.Dispose();
		_client = null;
		if (had)
		{
			Changed?.Invoke(this, EventArgs.Empty);
		}
	}

	public void Dispose()
	{
		_started = false;
		_retry?.Dispose();
		_retry = null;
		Disconnect();
	}

	private ref struct Reader
	{
		private readonly ReadOnlySpan<byte> _data;

		private int _at;

		public Reader(byte[] data)
		{
			_data = data;
			_at = 0;
		}

		private ReadOnlySpan<byte> Take(int count)
		{
			if (count < 0 || _at + count > _data.Length)
			{
				throw new InvalidDataException();
			}
			ReadOnlySpan<byte> slice = _data.Slice(_at, count);
			_at += count;
			return slice;
		}

		public void Skip(int count)
		{
			Take(count);
		}

		public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

		public int I32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

		public int U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

		public string Str()
		{
			int length = U16();
			return Encoding.UTF8.GetString(Take(length)).TrimEnd('\0');
		}
	}
}
