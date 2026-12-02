using System.Text;
using Tmds.DBus.Protocol;

namespace YtMusic.Linux.Platform;

/// <summary>A música atual como o MPRIS mostra (tempos em microssegundos, como pede a especificação).</summary>
public sealed record MprisTrack(string Id, string Title, string Artist, string Album, long LengthUs, string? ArtUrl);

/// <summary>
/// O que o servidor MPRIS pergunta e pede ao app. As leituras vêm de qualquer thread (a do D-Bus): devolva valores
/// já guardados. Os comandos também chegam na thread do D-Bus: quem implementa leva para a thread da tela.
/// </summary>
public interface IMprisHost
{
	string PlaybackStatus { get; }   // "Playing" | "Paused" | "Stopped"
	string LoopStatus { get; }       // "None" | "Track" | "Playlist"
	bool Shuffle { get; }
	double Volume { get; }           // 0..1
	long PositionUs { get; }
	MprisTrack? Track { get; }
	bool CanGoNext { get; }
	bool CanGoPrevious { get; }

	void Raise();
	void Quit();
	void Play();
	void Pause();
	void PlayPause();
	void Stop();
	void Next();
	void Previous();
	void SeekBy(long offsetUs);
	void SetPosition(string trackId, long positionUs);
	void SetLoopStatus(string status);
	void SetShuffle(bool on);
	void SetVolume(double volume);
}

/// <summary>
/// MPRIS 2 no barramento de sessão do D-Bus: é o que faz as teclas de mídia, o painel do GNOME/KDE, o
/// <c>playerctl</c> e o relógio do fone Bluetooth controlarem o Audial no Linux (o par do SMTC do Windows).
/// Nome: org.mpris.MediaPlayer2.audial (com ".instancePID" se já houver outro Audial aberto).
/// Sem D-Bus (Windows, ou Linux sem sessão gráfica) o <see cref="StartAsync"/> só devolve false.
/// </summary>
public sealed class MprisServer : IPathMethodHandler, IDisposable
{
	private const string ObjectPathName = "/org/mpris/MediaPlayer2";
	private const string RootInterface = "org.mpris.MediaPlayer2";
	private const string PlayerInterface = "org.mpris.MediaPlayer2.Player";
	private const string PropertiesInterface = "org.freedesktop.DBus.Properties";

	private readonly IMprisHost _host;
	private readonly string _identity;
	private readonly string _desktopEntry;
	private readonly object _gate = new();
	private DBusConnection? _connection;
	private Dictionary<string, string> _lastSent = new();

	public MprisServer(IMprisHost host, string identity = "Audial", string desktopEntry = "br.com.audial")
	{
		_host = host;
		_identity = identity;
		_desktopEntry = desktopEntry;
	}

	public string? BusName { get; private set; }

	public Action<string>? Log { get; set; }

	string IPathMethodHandler.Path => ObjectPathName;

	bool IPathMethodHandler.HandlesChildPaths => false;

	/// <summary>Liga no barramento de sessão e pega o nome. False quando não há D-Bus (nada quebra).</summary>
	public async Task<bool> StartAsync()
	{
		string? address = DBusAddress.Session;
		if (string.IsNullOrEmpty(address))
		{
			Log?.Invoke("MPRIS: sem barramento de sessão do D-Bus, teclas de mídia desligadas");
			return false;
		}
		try
		{
			var connection = new DBusConnection(address);
			await connection.ConnectAsync();
			connection.AddMethodHandler(this);
			string name = "org.mpris.MediaPlayer2.audial";
			if (!await TryNameAsync(connection, name))
			{
				name += ".instance" + Environment.ProcessId;
				await connection.RequestNameAsync(name, RequestNameOptions.Default);
			}
			lock (_gate)
			{
				_connection = connection;
				_lastSent = Snapshot();
			}
			BusName = name;
			Log?.Invoke("MPRIS: pronto como " + name);
			return true;
		}
		catch (Exception ex)
		{
			Log?.Invoke("MPRIS: não deu para ligar no D-Bus: " + ex.Message);
			return false;
		}
	}

	private static async Task<bool> TryNameAsync(DBusConnection connection, string name)
	{
		try
		{
			return await connection.TryRequestNameAsync(name, RequestNameOptions.Default);
		}
		catch (DBusErrorReplyException)
		{
			return false;
		}
	}

	/// <summary>
	/// Chame depois de qualquer mudança (música, tocar/pausar, aleatório, repetir, volume): manda o PropertiesChanged
	/// só com o que mudou. A posição não entra (o MPRIS pede só o sinal Seeked quando ela pula).
	/// </summary>
	public void NotifyChanged()
	{
		DBusConnection? connection;
		Dictionary<string, VariantValue> changed = new();
		lock (_gate)
		{
			connection = _connection;
			if (connection == null)
			{
				return;
			}
			Dictionary<string, string> now = Snapshot();
			Dictionary<string, VariantValue> values = PlayerProperties();
			foreach ((string key, string value) in now)
			{
				if (!_lastSent.TryGetValue(key, out string? old) || old != value)
				{
					changed[key] = values[key];
				}
			}
			_lastSent = now;
		}
		if (changed.Count == 0)
		{
			return;
		}
		using MessageWriter writer = connection.GetMessageWriter();
		writer.WriteSignalHeader(null, ObjectPathName, PropertiesInterface, "PropertiesChanged", "sa{sv}as");
		writer.WriteString(PlayerInterface);
		writer.WriteDictionary(changed);
		writer.WriteArray(Array.Empty<string>());
		connection.TrySendMessage(writer.CreateMessage());
	}

	/// <summary>Chame quando a posição pular (busca na barra, Automix) — não a cada segundo.</summary>
	public void NotifySeeked()
	{
		DBusConnection? connection = _connection;
		if (connection == null)
		{
			return;
		}
		using MessageWriter writer = connection.GetMessageWriter();
		writer.WriteSignalHeader(null, ObjectPathName, PlayerInterface, "Seeked", "x");
		writer.WriteInt64(_host.PositionUs);
		connection.TrySendMessage(writer.CreateMessage());
	}

	/// <summary>Texto de cada propriedade, para saber o que mudou desde o último aviso.</summary>
	private Dictionary<string, string> Snapshot()
	{
		MprisTrack? t = _host.Track;
		return new Dictionary<string, string>
		{
			["PlaybackStatus"] = _host.PlaybackStatus,
			["LoopStatus"] = _host.LoopStatus,
			["Shuffle"] = _host.Shuffle.ToString(),
			["Volume"] = Math.Round(_host.Volume, 3).ToString(System.Globalization.CultureInfo.InvariantCulture),
			["Metadata"] = t == null ? "" : $"{t.Id}|{t.Title}|{t.Artist}|{t.Album}|{t.LengthUs}|{t.ArtUrl}",
			["CanGoNext"] = _host.CanGoNext.ToString(),
			["CanGoPrevious"] = _host.CanGoPrevious.ToString(),
			["CanPlay"] = (t != null).ToString(),
			["CanPause"] = (t != null).ToString(),
			["CanSeek"] = (t != null && t.LengthUs > 0).ToString(),
		};
	}

	private Dictionary<string, VariantValue> RootProperties()
	{
		return new Dictionary<string, VariantValue>
		{
			["CanQuit"] = true,
			["CanRaise"] = true,
			["HasTrackList"] = false,
			["Identity"] = _identity,
			["DesktopEntry"] = _desktopEntry,
			["SupportedUriSchemes"] = VariantValue.Array(Array.Empty<string>()),
			["SupportedMimeTypes"] = VariantValue.Array(Array.Empty<string>()),
		};
	}

	private Dictionary<string, VariantValue> PlayerProperties()
	{
		MprisTrack? t = _host.Track;
		return new Dictionary<string, VariantValue>
		{
			["PlaybackStatus"] = _host.PlaybackStatus,
			["LoopStatus"] = _host.LoopStatus,
			["Rate"] = 1.0,
			["Shuffle"] = _host.Shuffle,
			["Metadata"] = Metadata(t),
			["Volume"] = _host.Volume,
			["Position"] = _host.PositionUs,
			["MinimumRate"] = 1.0,
			["MaximumRate"] = 1.0,
			["CanGoNext"] = _host.CanGoNext,
			["CanGoPrevious"] = _host.CanGoPrevious,
			["CanPlay"] = t != null,
			["CanPause"] = t != null,
			["CanSeek"] = t != null && t.LengthUs > 0,
			["CanControl"] = true,
		};
	}

	private static VariantValue Metadata(MprisTrack? t)
	{
		var meta = new Dict<string, VariantValue>();
		if (t == null)
		{
			meta.Add("mpris:trackid", new ObjectPath("/org/mpris/MediaPlayer2/TrackList/NoTrack"));
			return meta;
		}
		meta.Add("mpris:trackid", new ObjectPath(TrackPath(t.Id)));
		meta.Add("xesam:title", t.Title);
		meta.Add("xesam:artist", VariantValue.Array(new[] { t.Artist }));
		if (!string.IsNullOrEmpty(t.Album))
		{
			meta.Add("xesam:album", t.Album);
		}
		if (t.LengthUs > 0)
		{
			meta.Add("mpris:length", t.LengthUs);
		}
		if (!string.IsNullOrEmpty(t.ArtUrl))
		{
			meta.Add("mpris:artUrl", t.ArtUrl);
		}
		return meta;
	}

	/// <summary>O id da música vira um caminho de objeto válido (só letras, números e "_").</summary>
	public static string TrackPath(string id)
	{
		var path = new StringBuilder("/br/com/audial/track/t");
		foreach (char c in id)
		{
			path.Append(char.IsAsciiLetterOrDigit(c) ? c : '_');
		}
		return path.ToString();
	}

	ValueTask IPathMethodHandler.HandleMethodAsync(MethodContext context)
	{
		try
		{
			Handle(context);
		}
		catch (Exception ex)
		{
			Log?.Invoke("MPRIS: erro em " + context.Request.MemberAsString + ": " + ex.Message);
			if (!context.ReplySent && !context.NoReplyExpected)
			{
				context.ReplyError("org.freedesktop.DBus.Error.Failed", ex.Message);
			}
		}
		return default;
	}

	private void Handle(MethodContext context)
	{
		if (context.IsDBusIntrospectRequest)
		{
			context.ReplyIntrospectXml(new ReadOnlyMemory<byte>[] { IntrospectXml }, Array.Empty<string>());
			return;
		}
		string iface = context.Request.InterfaceAsString ?? "";
		string member = context.Request.MemberAsString ?? "";
		Reader reader = context.Request.GetBodyReader();
		switch (iface, member)
		{
			case (PropertiesInterface, "Get"):
			{
				string target = reader.ReadString();
				string name = reader.ReadString();
				Dictionary<string, VariantValue> props = target == RootInterface ? RootProperties() : PlayerProperties();
				if (!props.TryGetValue(name, out VariantValue value))
				{
					context.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", name);
					return;
				}
				using MessageWriter writer = context.CreateReplyWriter("v");
				writer.WriteVariant(value);
				context.Reply(writer.CreateMessage());
				return;
			}
			case (PropertiesInterface, "GetAll"):
			{
				string target = reader.ReadString();
				Dictionary<string, VariantValue> props = target == RootInterface ? RootProperties()
					: target == PlayerInterface ? PlayerProperties() : new Dictionary<string, VariantValue>();
				using MessageWriter writer = context.CreateReplyWriter("a{sv}");
				writer.WriteDictionary(props);
				context.Reply(writer.CreateMessage());
				return;
			}
			case (PropertiesInterface, "Set"):
			{
				reader.ReadString();
				string name = reader.ReadString();
				VariantValue value = reader.ReadVariantValue();
				switch (name)
				{
					case "LoopStatus":
						_host.SetLoopStatus(value.GetString());
						break;
					case "Shuffle":
						_host.SetShuffle(value.GetBool());
						break;
					case "Volume":
						_host.SetVolume(Math.Clamp(value.GetDouble(), 0, 1));
						break;
					default:
						context.ReplyError("org.freedesktop.DBus.Error.PropertyReadOnly", name);
						return;
				}
				ReplyEmpty(context);
				return;
			}
			case (RootInterface, "Raise"):
				_host.Raise();
				break;
			case (RootInterface, "Quit"):
				_host.Quit();
				break;
			case (PlayerInterface, "Play"):
				_host.Play();
				break;
			case (PlayerInterface, "Pause"):
				_host.Pause();
				break;
			case (PlayerInterface, "PlayPause"):
				_host.PlayPause();
				break;
			case (PlayerInterface, "Stop"):
				_host.Stop();
				break;
			case (PlayerInterface, "Next"):
				_host.Next();
				break;
			case (PlayerInterface, "Previous"):
				_host.Previous();
				break;
			case (PlayerInterface, "Seek"):
				_host.SeekBy(reader.ReadInt64());
				break;
			case (PlayerInterface, "SetPosition"):
			{
				string track = reader.ReadObjectPathAsString();
				long position = reader.ReadInt64();
				_host.SetPosition(track, position);
				break;
			}
			case (PlayerInterface, "OpenUri"):
				context.ReplyError("org.freedesktop.DBus.Error.NotSupported", "O Audial não abre endereços pelo MPRIS.");
				return;
			default:
				context.ReplyUnknownMethodError();
				return;
		}
		ReplyEmpty(context);
	}

	private static void ReplyEmpty(MethodContext context)
	{
		if (context.NoReplyExpected)
		{
			return;
		}
		using MessageWriter writer = context.CreateReplyWriter(null);
		context.Reply(writer.CreateMessage());
	}

	private static readonly ReadOnlyMemory<byte> IntrospectXml = Encoding.UTF8.GetBytes("""
		<interface name="org.mpris.MediaPlayer2">
		  <method name="Raise"/>
		  <method name="Quit"/>
		  <property name="CanQuit" type="b" access="read"/>
		  <property name="CanRaise" type="b" access="read"/>
		  <property name="HasTrackList" type="b" access="read"/>
		  <property name="Identity" type="s" access="read"/>
		  <property name="DesktopEntry" type="s" access="read"/>
		  <property name="SupportedUriSchemes" type="as" access="read"/>
		  <property name="SupportedMimeTypes" type="as" access="read"/>
		</interface>
		<interface name="org.mpris.MediaPlayer2.Player">
		  <method name="Next"/>
		  <method name="Previous"/>
		  <method name="Pause"/>
		  <method name="PlayPause"/>
		  <method name="Stop"/>
		  <method name="Play"/>
		  <method name="Seek"><arg direction="in" name="Offset" type="x"/></method>
		  <method name="SetPosition"><arg direction="in" name="TrackId" type="o"/><arg direction="in" name="Position" type="x"/></method>
		  <method name="OpenUri"><arg direction="in" name="Uri" type="s"/></method>
		  <signal name="Seeked"><arg name="Position" type="x"/></signal>
		  <property name="PlaybackStatus" type="s" access="read"/>
		  <property name="LoopStatus" type="s" access="readwrite"/>
		  <property name="Rate" type="d" access="readwrite"/>
		  <property name="Shuffle" type="b" access="readwrite"/>
		  <property name="Metadata" type="a{sv}" access="read"/>
		  <property name="Volume" type="d" access="readwrite"/>
		  <property name="Position" type="x" access="read"/>
		  <property name="MinimumRate" type="d" access="read"/>
		  <property name="MaximumRate" type="d" access="read"/>
		  <property name="CanGoNext" type="b" access="read"/>
		  <property name="CanGoPrevious" type="b" access="read"/>
		  <property name="CanPlay" type="b" access="read"/>
		  <property name="CanPause" type="b" access="read"/>
		  <property name="CanSeek" type="b" access="read"/>
		  <property name="CanControl" type="b" access="read"/>
		</interface>
		""");

	public void Dispose()
	{
		DBusConnection? connection;
		lock (_gate)
		{
			connection = _connection;
			_connection = null;
		}
		connection?.Dispose();
	}
}
