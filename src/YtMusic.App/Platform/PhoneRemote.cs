using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Localization;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;
using YtMusic.Services;
using YtMusic.Services.Auth;

namespace YtMusic.App.Platform;

/// <summary>
/// Lets the Audial Android app control this PC over the home network (the same Wi-Fi), with no server in between.
///
/// <list type="bullet">
/// <item>Off until the person turns it on in Devices. Only addresses of a private network (home Wi-Fi, 10.x, 172.16–31.x,
/// 192.168.x, link-local, IPv6 ULA) are answered: anything else is closed without a word.</item>
/// <item>Pairing: the Devices page shows a 6-digit code, renewed every 10 minutes, after each pairing and after 5 wrong
/// tries. The phone sends it once and gets a random 32-byte secret, kept here encrypted with DPAPI.</item>
/// <item>Afterwards the secret never crosses the network: each connection starts with a random challenge and the phone
/// answers with HMAC-SHA256(secret, challenge).</item>
/// <item>Protocol: one JSON object per line over TCP 47960. Discovery: the phone broadcasts "AUDIAL?" on UDP 47961 and
/// the PC answers with its name and port.</item>
/// <item>Songs from "Músicas do PC" never leave the computer: the phone gets only their title and artist.</item>
/// </list>
/// </summary>
public sealed class PhoneRemote : ObservableObject, IDisposable
{
#if DEBUG
	// test hook (Debug builds only): AUDIAL_PHONE_PORT puts a test copy on another port (the installed Audial uses 47960)
	public static readonly int Port = int.TryParse(Environment.GetEnvironmentVariable("AUDIAL_PHONE_PORT"), out int test) ? test : 47960;
#else
	public const int Port = 47960;
#endif

	public const int DiscoveryPort = 47961;

	private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);

	private readonly PlayerViewModel _vm;

	private readonly IUiDispatcher _ui;

	private readonly DpapiTokenStore _store = new DpapiTokenStore(Path.Combine(AppPaths.DataDirectory, "phone-remote.bin"));

	private readonly object _gate = new object();

	private readonly List<Session> _sessions = new List<Session>();

	private List<PairedPhone> _phones = new List<PairedPhone>();

	private CancellationTokenSource? _life;

	private TcpListener? _listener;

	private UdpClient? _discovery;

	private bool _enabled;

	private string _code = "";

	private DateTime _codeAt;

	private int _wrongTries;

	private string _status = "";

	private Timer? _push;

	private int _dirty;

	public sealed record PairedPhone(string Id, string Name, string Secret, DateTime PairedAt);

	public bool Enabled
	{
		get => _enabled;
		private set => SetProperty(ref _enabled, value, nameof(Enabled));
	}

	/// <summary>"123 456" while on; renewed every 10 minutes.</summary>
	public string PairingCode
	{
		get
		{
			RenewCodeIfOld();
			return _code.Length == 6 ? _code[..3] + " " + _code[3..] : _code;
		}
	}

	public string Status
	{
		get => _status;
		private set => SetProperty(ref _status, value, nameof(Status));
	}

	public IReadOnlyList<PairedPhone> Phones => _phones;

	/// <summary>Names of the phones connected right now.</summary>
	public IReadOnlyList<string> Connected
	{
		get
		{
			lock (_gate)
			{
				return _sessions.Where(s => s.Phone != null).Select(s => s.Phone!.Name).Distinct().ToList();
			}
		}
	}

	public string ComputerName { get; } = Environment.MachineName;

	public PhoneRemote(PlayerViewModel vm, IUiDispatcher ui)
	{
		_vm = vm;
		_ui = ui;
	}

	/// <summary>Reads the saved state and starts listening if it was on.</summary>
	public async Task InitAsync()
	{
		Saved? saved = null;
		try
		{
			string? json = await _store.LoadAsync(CancellationToken.None);
			if (!string.IsNullOrEmpty(json))
			{
				saved = JsonSerializer.Deserialize<Saved>(json);
			}
		}
		catch (Exception ex) when (ex is JsonException || ex is IOException || ex is CryptographicException)
		{
			App.Diagnose("Phone remote: saved state unreadable (" + ex.GetType().Name + ")");
		}
		_phones = saved?.Phones ?? new List<PairedPhone>();
		_pauseWhenLeaving = saved?.PauseWhenLeaving == true;
		OnPropertyChanged(nameof(Phones));
#if DEBUG
		// test hook (Debug builds only): AUDIAL_PHONE_REMOTE=1 turns it on without the Devices page
		if (Environment.GetEnvironmentVariable("AUDIAL_PHONE_REMOTE") == "1")
		{
			saved = new Saved { Enabled = true, Phones = _phones };
			_pauseWhenLeaving = _pauseWhenLeaving || Environment.GetEnvironmentVariable("AUDIAL_PHONE_PAUSE_LEAVE") == "1";
		}
#endif
		if (saved?.Enabled == true)
		{
			Start();
		}
		else
		{
			Status = L.T("Desligado");
		}
	}

	public async Task SetEnabledAsync(bool on)
	{
		if (on == Enabled)
		{
			return;
		}
		if (on)
		{
			Start();
		}
		else
		{
			Stop();
		}
		await SaveAsync();
	}

	private bool _pauseWhenLeaving;

	/// <summary>
	/// "Pausar quando o celular sair de casa": a phone that was connected and stops answering all of a sudden (it left
	/// the Wi-Fi; a phone that hangs up normally does not count) pauses the music here, since it goes on playing there.
	/// Only phones that send the "still here" signal (Audial 0.3.6 or newer) can trigger it. Off by default: a phone
	/// in deep sleep at home can also go silent.
	/// </summary>
	public bool PauseWhenLeaving => _pauseWhenLeaving;

	public async Task SetPauseWhenLeavingAsync(bool on)
	{
		if (_pauseWhenLeaving == on)
		{
			return;
		}
		_pauseWhenLeaving = on;
		OnPropertyChanged(nameof(PauseWhenLeaving));
		await SaveAsync();
		// the phones learn it with the next state (their "you left" notice says the PC was paused)
		Interlocked.Exchange(ref _dirty, 2);
	}

	public async Task ForgetAsync(string id)
	{
		_phones = _phones.Where(p => p.Id != id).ToList();
		lock (_gate)
		{
			foreach (Session s in _sessions.Where(s => s.Phone?.Id == id).ToList())
			{
				s.Close();
			}
		}
		OnPropertyChanged(nameof(Phones));
		await SaveAsync();
	}

	private void Start()
	{
		_life = new CancellationTokenSource();
		try
		{
			TcpListener listener = new TcpListener(IPAddress.IPv6Any, Port);
			listener.Server.DualMode = true;
			listener.Start();
			_listener = listener;
			UdpClient udp = new UdpClient(AddressFamily.InterNetwork);
			udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
			udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
			_discovery = udp;
		}
		catch (SocketException ex)
		{
			App.Diagnose("Phone remote: could not listen (" + ex.SocketErrorCode + ")");
			Status = string.Format(L.T("Não deu para abrir a porta {0} (outro programa está usando?)"), Port);
			_listener?.Stop();
			_listener = null;
			return;
		}
		NewCode();
		Enabled = true;
		Status = L.T("Esperando o celular");
		CancellationToken ct = _life.Token;
		_ = AcceptLoopAsync(ct);
		_ = DiscoveryLoopAsync(ct);
		_vm.PropertyChanged += OnPlayerChanged;
		_vm.Playback.Queue.Changed += OnQueueChanged;
		_vm.Playback.ModesChanged += OnQueueChanged;
		// position and anything that changed, at most ~6 times a second; a full refresh every 5 s keeps the clock honest
		_push = new Timer(_ => PushIfDirty(), null, 160, 160);
		App.Diagnose("Phone remote: listening on " + Port);
	}

	private void Stop()
	{
		_vm.PropertyChanged -= OnPlayerChanged;
		_vm.Playback.Queue.Changed -= OnQueueChanged;
		_vm.Playback.ModesChanged -= OnQueueChanged;
		_push?.Dispose();
		_push = null;
		_life?.Cancel();
		_listener?.Stop();
		_listener = null;
		_discovery?.Dispose();
		_discovery = null;
		lock (_gate)
		{
			foreach (Session s in _sessions.ToList())
			{
				s.Close();
			}
			_sessions.Clear();
		}
		Enabled = false;
		Status = L.T("Desligado");
		OnPropertyChanged(nameof(Connected));
	}

	private void NewCode()
	{
		_code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
		_codeAt = DateTime.UtcNow;
		_wrongTries = 0;
		OnPropertyChanged(nameof(PairingCode));
#if DEBUG
		if (Environment.GetEnvironmentVariable("AUDIAL_PHONE_REMOTE") == "1")
		{
			App.Diagnose("Phone remote test code: " + _code);
		}
#endif
	}

	private void RenewCodeIfOld()
	{
		if (Enabled && DateTime.UtcNow - _codeAt > CodeLifetime)
		{
			NewCode();
		}
	}

	private async Task SaveAsync()
	{
		string json = JsonSerializer.Serialize(new Saved { Enabled = Enabled, PauseWhenLeaving = _pauseWhenLeaving, Phones = _phones });
		await _store.SaveAsync(json, CancellationToken.None);
	}

	private sealed class Saved
	{
		public bool Enabled { get; set; }

		public bool PauseWhenLeaving { get; set; }

		public List<PairedPhone> Phones { get; set; } = new List<PairedPhone>();
	}

	// ---------- network ----------

	/// <summary>Home network only: private IPv4 ranges, link-local, loopback and IPv6 unique-local.</summary>
	internal static bool IsHomeAddress(IPAddress address)
	{
		if (address.IsIPv4MappedToIPv6)
		{
			address = address.MapToIPv4();
		}
		if (IPAddress.IsLoopback(address))
		{
			return true;
		}
		if (address.AddressFamily == AddressFamily.InterNetwork)
		{
			byte[] b = address.GetAddressBytes();
			return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
		}
		if (address.AddressFamily == AddressFamily.InterNetworkV6)
		{
			byte[] b = address.GetAddressBytes();
			return address.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC;
		}
		return false;
	}

	private async Task DiscoveryLoopAsync(CancellationToken ct)
	{
		UdpClient? udp = _discovery;
		if (udp == null)
		{
			return;
		}
		while (!ct.IsCancellationRequested)
		{
			UdpReceiveResult got;
			try
			{
				got = await udp.ReceiveAsync(ct);
			}
			catch (Exception ex) when (ex is OperationCanceledException || ex is ObjectDisposedException || ex is SocketException)
			{
				if (ct.IsCancellationRequested)
				{
					return;
				}
				continue;
			}
			if (!IsHomeAddress(got.RemoteEndPoint.Address) || got.Buffer.Length > 64 || Encoding.ASCII.GetString(got.Buffer) != "AUDIAL?")
			{
				continue;
			}
			byte[] reply = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { t = "audial", v = 1, name = ComputerName, port = Port }));
			try
			{
				await udp.SendAsync(reply, got.RemoteEndPoint, ct);
			}
			catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException || ex is OperationCanceledException)
			{
			}
		}
	}

	private async Task AcceptLoopAsync(CancellationToken ct)
	{
		TcpListener? listener = _listener;
		while (listener != null && !ct.IsCancellationRequested)
		{
			TcpClient client;
			try
			{
				client = await listener.AcceptTcpClientAsync(ct);
			}
			catch (Exception ex) when (ex is OperationCanceledException || ex is ObjectDisposedException || ex is SocketException)
			{
				return;
			}
			if (client.Client.RemoteEndPoint is not IPEndPoint remote || !IsHomeAddress(remote.Address))
			{
				client.Dispose();
				continue;
			}
			lock (_gate)
			{
				if (_sessions.Count >= 8)
				{
					client.Dispose();
					continue;
				}
			}
			Session session = new Session(this, client);
			lock (_gate)
			{
				_sessions.Add(session);
			}
			_ = session.RunAsync(ct);
		}
	}

	private void Ended(Session session)
	{
		lock (_gate)
		{
			_sessions.Remove(session);
		}
		_ui.Post(() =>
		{
			OnPropertyChanged(nameof(Connected));
			UpdateStatus();
			// the phone went quiet without hanging up: it left home with the music
			if (session.Vanished && _pauseWhenLeaving && _vm.IsPlaying)
			{
				App.Diagnose("Phone remote: " + session.Phone?.Name + " left, pausing");
				_ = _vm.Playback.TogglePlayPauseAsync();
			}
		});
	}

	private void UpdateStatus()
	{
		if (!Enabled)
		{
			return;
		}
		IReadOnlyList<string> names = Connected;
		Status = names.Count == 0 ? L.T("Esperando o celular") : L.T("Conectado: ") + string.Join(", ", names);
	}

	// ---------- pairing ----------

	/// <summary>Checks the code; on success creates and saves the phone's secret.</summary>
	private async Task<PairedPhone?> PairAsync(string code, string name)
	{
		RenewCodeIfOld();
		byte[] want = Encoding.ASCII.GetBytes(_code);
		byte[] got = Encoding.ASCII.GetBytes(new string(code.Where(char.IsDigit).ToArray()));
		if (_code.Length != 6 || !CryptographicOperations.FixedTimeEquals(want, got))
		{
			if (++_wrongTries >= 5)
			{
				_ui.Post(NewCode); // too many guesses: the code changes
			}
			return null;
		}
		string clean = new string((name ?? "").Where(c => !char.IsControl(c)).Take(60).ToArray()).Trim();
		PairedPhone phone = new PairedPhone(Guid.NewGuid().ToString("N"), clean.Length > 0 ? clean : "Celular", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), DateTime.UtcNow);
		_phones = _phones.Append(phone).ToList();
		_ui.Post(() =>
		{
			NewCode();
			OnPropertyChanged(nameof(Phones));
		});
		await SaveAsync();
		return phone;
	}

	private PairedPhone? Verify(string id, string proof, byte[] nonce)
	{
		PairedPhone? phone = _phones.FirstOrDefault(p => p.Id == id);
		if (phone == null)
		{
			return null;
		}
		byte[] expected = HMACSHA256.HashData(Convert.FromBase64String(phone.Secret), nonce);
		byte[] given;
		try
		{
			given = Convert.FromBase64String(proof);
		}
		catch (FormatException)
		{
			return null;
		}
		return CryptographicOperations.FixedTimeEquals(expected, given) ? phone : null;
	}

	// ---------- state ----------

	private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e) => Interlocked.Exchange(ref _dirty, 1);

	private void OnQueueChanged(object? sender, EventArgs e) => Interlocked.Exchange(ref _dirty, 2);

	private DateTime _lastFull;

	private void PushIfDirty()
	{
		int dirty = Interlocked.Exchange(ref _dirty, 0);
		bool full = DateTime.UtcNow - _lastFull > TimeSpan.FromSeconds(5);
		if (dirty == 0 && !full)
		{
			return;
		}
		if (full || dirty == 2)
		{
			_lastFull = DateTime.UtcNow;
		}
		bool withQueue = full || dirty == 2;
		_ui.Post(() =>
		{
			string line = BuildState(withQueue);
			lock (_gate)
			{
				foreach (Session s in _sessions.Where(s => s.Phone != null))
				{
					s.Send(line);
				}
			}
		});
	}

	/// <summary>Runs on the UI thread (the view model is not thread-safe).</summary>
	private string BuildState(bool withQueue)
	{
		PlaybackCoordinator pb = _vm.Playback;
		JsonObject state = new JsonObject
		{
			["t"] = "state",
			["track"] = pb.CurrentTrack is Track t ? TrackJson(t) : null,
			["playing"] = _vm.IsPlaying,
			["loading"] = _vm.IsLoading,
			["position"] = _vm.PositionSeconds,
			["duration"] = _vm.DurationSeconds,
			["volume"] = _vm.Volume,
			["shuffle"] = pb.Shuffle,
			["repeat"] = pb.Repeat switch { RepeatMode.One => "one", RepeatMode.All => "all", _ => "off" },
			["source"] = _vm.SourceText,
			["index"] = pb.Queue.CurrentIndex,
			["pauseOnLeave"] = _pauseWhenLeaving,
		};
		if (withQueue)
		{
			// the current one and up to 60 after it (the phone shows "a seguir")
			IReadOnlyList<Track> items = pb.Queue.Items;
			int from = Math.Max(0, pb.Queue.CurrentIndex);
			JsonArray queue = new JsonArray();
			for (int i = from; i < items.Count && i < from + 61; i++)
			{
				JsonObject item = TrackJson(items[i]);
				item["i"] = i;
				item["suggested"] = pb.IsSuggested(items[i].Id);
				queue.Add(item);
			}
			state["queue"] = queue;
		}
		return state.ToJsonString();
	}

	private static JsonObject TrackJson(Track t)
	{
		if (t.IsLocal)
		{
			// "Músicas do PC": title and artist only (the id, the cover and the path stay on the computer)
			return new JsonObject { ["id"] = "local", ["title"] = t.Title, ["artist"] = t.Artist, ["duration"] = t.Duration?.TotalSeconds };
		}
		return new JsonObject
		{
			["id"] = t.Id,
			["title"] = t.Title,
			["artist"] = t.Artist,
			["album"] = t.Album,
			["duration"] = t.Duration?.TotalSeconds,
			["art"] = t.ArtworkUrl,
		};
	}

	private static Track? TrackFrom(JsonNode? node)
	{
		string? id = node?["id"]?.GetValue<string>();
		string? title = node?["title"]?.GetValue<string>();
		// only catalog ids: a phone can never point this PC at a local file or anything else
		if (id == null || title == null || id.Length > 32 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '-'))
		{
			return null;
		}
		double? seconds = node?["duration"] is JsonValue dv && dv.TryGetValue(out double d) ? d : null;
		string? art = node?["art"]?.GetValue<string>();
		if (art != null && !art.StartsWith("https://", StringComparison.Ordinal))
		{
			art = null;
		}
		return new Track(id, Trim(title), Trim(node?["artist"]?.GetValue<string>() ?? ""), node?["album"]?.GetValue<string>() is string a ? Trim(a) : null,
			seconds is double s && s > 0 && s < 86400 ? TimeSpan.FromSeconds(s) : null, art);
	}

	private static string Trim(string s) => s.Length > 200 ? s[..200] : s;

	/// <summary>A command from a paired phone; runs on the UI thread.</summary>
	private void Run(JsonNode cmd)
	{
		PlaybackCoordinator pb = _vm.Playback;
		string? c = cmd["c"]?.GetValue<string>();
		switch (c)
		{
			case "toggle":
				_ = pb.TogglePlayPauseAsync();
				break;
			case "next":
				_ = pb.NextAsync();
				break;
			case "previous":
				_ = pb.PreviousAsync();
				break;
			case "seek":
				_ = _vm.SeekToAsync(Math.Clamp(cmd["v"]?.GetValue<double>() ?? 0, 0, 86400));
				break;
			case "volume":
				_vm.Volume = Math.Clamp(cmd["v"]?.GetValue<double>() ?? _vm.Volume, 0, 100);
				break;
			case "shuffle":
				_vm.ShuffleCommand.Execute(null);
				break;
			case "repeat":
				_vm.RepeatCommand.Execute(null);
				break;
			case "playIndex":
				if (cmd["i"]?.GetValue<int>() is int i && i >= 0 && i < pb.Queue.Items.Count)
				{
					_ = pb.PlayIndexAsync(i);
				}
				break;
			case "remove":
				if (cmd["i"]?.GetValue<int>() is int r && r > pb.Queue.CurrentIndex && r < pb.Queue.Items.Count)
				{
					_ = pb.RemoveAsync(r);
				}
				break;
			case "play":
				{
					List<Track> tracks = (cmd["tracks"] as JsonArray ?? new JsonArray()).Take(200).Select(TrackFrom).OfType<Track>().ToList();
					int at = cmd["index"]?.GetValue<int>() ?? 0;
					if (tracks.Count > 0)
					{
						_ = pb.PlayQueueAsync(tracks, Math.Clamp(at, 0, tracks.Count - 1));
					}
					break;
				}
			case "enqueue":
				if (TrackFrom(cmd["track"]) is Track e)
				{
					pb.Enqueue(e);
				}
				break;
			case "playNext":
				if (TrackFrom(cmd["track"]) is Track n)
				{
					int next = Math.Max(0, pb.Queue.CurrentIndex + 1);
					if (next >= pb.Queue.Items.Count)
					{
						pb.Queue.Add(n);
					}
					else
					{
						pb.Queue.Insert(next, n);
					}
				}
				break;
		}
		Interlocked.Exchange(ref _dirty, 2);
	}

	public void Dispose()
	{
		if (Enabled)
		{
			Stop();
		}
	}

	// ---------- one phone ----------

	private sealed class Session
	{
		private readonly PhoneRemote _owner;

		private readonly TcpClient _client;

		private readonly SemaphoreSlim _writeGate = new SemaphoreSlim(1, 1);

		private StreamWriter? _writer;

		public PairedPhone? Phone { get; private set; }

		/// <summary>The phone sends "ping" every 5 s (Audial 0.3.6+): only then can its silence mean it left.</summary>
		public bool Pings { get; private set; }

		/// <summary>It stopped answering (15 s without a line) instead of hanging up.</summary>
		public bool Vanished { get; private set; }

		public Session(PhoneRemote owner, TcpClient client)
		{
			_owner = owner;
			_client = client;
		}

		public void Close()
		{
			try
			{
				_client.Dispose();
			}
			catch (ObjectDisposedException)
			{
			}
		}

		public void Send(string line)
		{
			_ = SendAsync(line);
		}

		private async Task SendAsync(string line)
		{
			StreamWriter? writer = _writer;
			if (writer == null)
			{
				return;
			}
			await _writeGate.WaitAsync();
			try
			{
				await writer.WriteAsync(line + "\n");
				await writer.FlushAsync();
			}
			catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException)
			{
				Close();
			}
			finally
			{
				_writeGate.Release();
			}
		}

		public async Task RunAsync(CancellationToken ct)
		{
			try
			{
				_client.NoDelay = true;
				NetworkStream stream = _client.GetStream();
				_writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = false };
				StreamReader reader = new StreamReader(stream, Encoding.UTF8);
				byte[] nonce = RandomNumberGenerator.GetBytes(16);
				await SendAsync(JsonSerializer.Serialize(new { t = "hi", v = 1, name = _owner.ComputerName, nonce = Convert.ToBase64String(nonce) }));

				// the first message has 15 s to arrive and must authenticate (or pair)
				using (CancellationTokenSource first = CancellationTokenSource.CreateLinkedTokenSource(ct))
				{
					first.CancelAfter(TimeSpan.FromSeconds(15));
					JsonNode? hello = await ReadAsync(reader, first.Token);
					string? kind = hello?["t"]?.GetValue<string>();
					if (kind == "pair")
					{
						PairedPhone? paired = await _owner.PairAsync(hello?["code"]?.GetValue<string>() ?? "", hello?["name"]?.GetValue<string>() ?? "");
						if (paired == null)
						{
							await SendAsync("{\"t\":\"error\",\"why\":\"code\"}");
							return;
						}
						Phone = paired;
						await SendAsync(JsonSerializer.Serialize(new { t = "paired", id = paired.Id, secret = paired.Secret, name = _owner.ComputerName }));
					}
					else if (kind == "auth")
					{
						Phone = _owner.Verify(hello?["id"]?.GetValue<string>() ?? "", hello?["proof"]?.GetValue<string>() ?? "", nonce);
						if (Phone == null)
						{
							await SendAsync("{\"t\":\"error\",\"why\":\"unknown\"}");
							return;
						}
						await SendAsync("{\"t\":\"ok\"}");
					}
					else
					{
						return;
					}
				}
				App.Diagnose("Phone remote: " + Phone.Name + " connected");
				_owner._ui.Post(() =>
				{
					_owner.OnPropertyChanged(nameof(Connected));
					_owner.UpdateStatus();
					Send(_owner.BuildState(withQueue: true));
				});
				while (!ct.IsCancellationRequested)
				{
					JsonNode? message;
					if (Pings)
					{
						using CancellationTokenSource quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
						quiet.CancelAfter(TimeSpan.FromSeconds(15));
						try
						{
							message = await ReadAsync(reader, quiet.Token);
						}
						catch (OperationCanceledException) when (!ct.IsCancellationRequested)
						{
							App.Diagnose("Phone remote: " + Phone.Name + " stopped answering");
							Vanished = true;
							return;
						}
					}
					else
					{
						message = await ReadAsync(reader, ct);
					}
					if (message == null)
					{
						return;
					}
					if (message["t"]?.GetValue<string>() == "ping")
					{
						Pings = true;
						continue;
					}
					if (message["t"]?.GetValue<string>() == "cmd")
					{
						_owner._ui.Post(() =>
						{
							try
							{
								_owner.Run(message);
							}
							catch (Exception ex) when (ex is InvalidOperationException || ex is FormatException || ex is ArgumentException)
							{
								App.Diagnose("Phone remote: bad command (" + ex.GetType().Name + ")");
							}
						});
					}
				}
			}
			catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is OperationCanceledException || ex is SocketException || ex is JsonException || ex is InvalidOperationException)
			{
			}
			finally
			{
				Close();
				_owner.Ended(this);
			}
		}

		/// <summary>One line, at most 256 KB (a queue of 200 songs fits); null when the phone hung up.</summary>
		private static async Task<JsonNode?> ReadAsync(StreamReader reader, CancellationToken ct)
		{
			StringBuilder line = new StringBuilder();
			char[] one = new char[1];
			while (true)
			{
				int n = await reader.ReadAsync(one.AsMemory(), ct);
				if (n == 0)
				{
					return null;
				}
				if (one[0] == '\n')
				{
					break;
				}
				if (line.Length > 256 * 1024)
				{
					throw new InvalidOperationException("line too long");
				}
				line.Append(one[0]);
			}
			return JsonNode.Parse(line.ToString());
		}
	}
}
