using SkiaSharp;
using Tmds.DBus.Protocol;

namespace YtMusic.Linux.Platform;

/// <summary>
/// Ícone na bandeja do Linux pelo StatusNotifierItem (o padrão do KDE, do Ubuntu, do Cinnamon e do GNOME com a
/// extensão AppIndicator), com o menu pelo com.canonical.dbusmenu. O par do H.NotifyIcon do Windows.
///   clique: mostra o Audial · clique do meio: tocar/pausar · rolar: volume · botão direito: menu
/// Os comandos vão pelo mesmo <see cref="IMprisHost"/> do MPRIS. Sem D-Bus, ou sem bandeja na área de trabalho
/// (GNOME puro), o <see cref="StartAsync"/> só devolve false.
/// </summary>
public sealed class TrayIcon : IDisposable
{
	private const string ItemPath = "/StatusNotifierItem";
	private const string MenuPath = "/MenuBar";
	private const string ItemInterface = "org.kde.StatusNotifierItem";
	private const string MenuInterface = "com.canonical.dbusmenu";
	private const string PropertiesInterface = "org.freedesktop.DBus.Properties";

	// ids do menu
	private const int Show = 1, PlayPause = 2, Next = 3, Previous = 4, Quit = 5, Separator1 = 10, Separator2 = 11, NowPlaying = 12;

	private readonly IMprisHost _host;
	private readonly string _iconDir;
	private DBusConnection? _connection;
	private uint _revision = 1;
	private string _lastLayout = "";

	public TrayIcon(IMprisHost host, string iconDir)
	{
		_host = host;
		_iconDir = iconDir;
	}

	public Action<string>? Log { get; set; }

	public async Task<bool> StartAsync()
	{
		string? address = DBusAddress.Session;
		if (string.IsNullOrEmpty(address))
		{
			Log?.Invoke("Bandeja: sem barramento de sessão do D-Bus");
			return false;
		}
		try
		{
			WriteIcon();
			var connection = new DBusConnection(address);
			await connection.ConnectAsync();
			connection.AddMethodHandlers(new IPathMethodHandler[] { new Handler(this, ItemPath), new Handler(this, MenuPath) });
			string name = $"org.kde.StatusNotifierItem-{Environment.ProcessId}-1";
			await connection.RequestNameAsync(name, RequestNameOptions.Default);
			_connection = connection;
			_lastLayout = LayoutKey();
			await connection.CallMethodAsync(RegisterMessage(connection, name));
			Log?.Invoke("Bandeja: ícone registrado como " + name);
			return true;
		}
		catch (Exception ex)
		{
			// GNOME sem a extensão AppIndicator não tem o StatusNotifierWatcher: fica sem ícone, o resto segue
			Log?.Invoke("Bandeja: sem área de notificação (" + ex.Message + ")");
			Dispose();
			return false;
		}
	}

	/// <summary>Pede ao StatusNotifierWatcher (a bandeja da área de trabalho) para mostrar o ícone.</summary>
	private static MessageBuffer RegisterMessage(DBusConnection connection, string name)
	{
		using MessageWriter writer = connection.GetMessageWriter();
		writer.WriteMethodCallHeader("org.kde.StatusNotifierWatcher", "/StatusNotifierWatcher", "org.kde.StatusNotifierWatcher",
			"RegisterStatusNotifierItem", "s", MessageFlags.None);
		writer.WriteString(name);
		return writer.CreateMessage();
	}

	/// <summary>Chame quando a música ou o tocar/pausar mudar: atualiza o título e o menu.</summary>
	public void Update()
	{
		DBusConnection? connection = _connection;
		if (connection == null)
		{
			return;
		}
		string key = LayoutKey();
		if (key == _lastLayout)
		{
			return;
		}
		_lastLayout = key;
		uint revision = ++_revision;
		Signal(connection, ItemPath, ItemInterface, "NewTitle", null);
		Signal(connection, ItemPath, ItemInterface, "NewToolTip", null);
		using MessageWriter writer = connection.GetMessageWriter();
		writer.WriteSignalHeader(null, MenuPath, MenuInterface, "LayoutUpdated", "ui");
		writer.WriteUInt32(revision);
		writer.WriteInt32(0);
		connection.TrySendMessage(writer.CreateMessage());
	}

	private static void Signal(DBusConnection connection, string path, string iface, string member, string? signature)
	{
		using MessageWriter writer = connection.GetMessageWriter();
		writer.WriteSignalHeader(null, path, iface, member, signature);
		connection.TrySendMessage(writer.CreateMessage());
	}

	private string LayoutKey() => $"{_host.PlaybackStatus}|{_host.Track?.Id}|{_host.Track?.Title}";

	private string Title()
	{
		MprisTrack? t = _host.Track;
		return t == null ? "Audial" : $"{t.Title} · {t.Artist}";
	}

	/// <summary>O logo do Audial em PNG 64×64 numa pasta própria (IconThemePath + IconName "audial-tray").</summary>
	private void WriteIcon()
	{
		string logo = Path.Combine(AppContext.BaseDirectory, "Assets", "Logo.png");
		string target = Path.Combine(_iconDir, "audial-tray.png");
		string themed = Path.Combine(_iconDir, "hicolor", "64x64", "apps", "audial-tray.png");
		if (File.Exists(target) && File.Exists(themed) && File.GetLastWriteTimeUtc(target) >= File.GetLastWriteTimeUtc(logo))
		{
			return;
		}
		using SKBitmap? source = SKBitmap.Decode(logo);
		if (source == null)
		{
			return;
		}
		using SKBitmap small = source.Resize(new SKImageInfo(64, 64, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKCubicResampler.Mitchell));
		using SKData png = small.Encode(SKEncodedImageFormat.Png, 100);
		Directory.CreateDirectory(Path.GetDirectoryName(themed)!);
		File.WriteAllBytes(target, png.ToArray());
		File.WriteAllBytes(themed, png.ToArray());
	}

	private Dictionary<string, VariantValue> ItemProperties()
	{
		return new Dictionary<string, VariantValue>
		{
			["Category"] = "ApplicationStatus",
			["Id"] = "audial",
			["Title"] = Title(),
			["Status"] = "Active",
			["IconName"] = "audial-tray",
			["IconThemePath"] = _iconDir,
			["Menu"] = new ObjectPath(MenuPath),
			["ItemIsMenu"] = false,
			["WindowId"] = 0,
		};
	}

	private static Dictionary<string, VariantValue> MenuProperties()
	{
		return new Dictionary<string, VariantValue>
		{
			["Version"] = (uint)3,
			["TextDirection"] = "ltr",
			["Status"] = "normal",
			["IconThemePath"] = VariantValue.Array(Array.Empty<string>()),
		};
	}

	/// <summary>Itens do menu: (id, propriedades).</summary>
	private List<(int Id, Dictionary<string, VariantValue> Props)> Items()
	{
		MprisTrack? t = _host.Track;
		bool playing = _host.PlaybackStatus == "Playing";
		var items = new List<(int, Dictionary<string, VariantValue>)>();
		if (t != null)
		{
			items.Add((NowPlaying, new() { ["label"] = Escape(Title()), ["enabled"] = false }));
			items.Add((Separator1, new() { ["type"] = "separator" }));
		}
		items.Add((Show, new() { ["label"] = "Mostrar o Audial" }));
		items.Add((PlayPause, new() { ["label"] = playing ? "Pausar" : "Tocar", ["enabled"] = t != null }));
		items.Add((Next, new() { ["label"] = "Próxima", ["enabled"] = t != null }));
		items.Add((Previous, new() { ["label"] = "Anterior", ["enabled"] = t != null }));
		items.Add((Separator2, new() { ["type"] = "separator" }));
		items.Add((Quit, new() { ["label"] = "Sair" }));
		return items;
	}

	/// <summary>No dbusmenu "_" marca a tecla de atalho; num título de música ele tem que aparecer como está.</summary>
	private static string Escape(string text) => text.Replace("_", "__");

	private void OnMenuEvent(int id, string eventId)
	{
		if (eventId != "clicked")
		{
			return;
		}
		switch (id)
		{
			case Show:
				_host.Raise();
				break;
			case PlayPause:
				_host.PlayPause();
				break;
			case Next:
				_host.Next();
				break;
			case Previous:
				_host.Previous();
				break;
			case Quit:
				_host.Quit();
				break;
		}
	}

	private void HandleItem(MethodContext context, string member, Reader reader)
	{
		switch (member)
		{
			case "Activate":
				_host.Raise();
				break;
			case "SecondaryActivate":
				_host.PlayPause();
				break;
			case "ContextMenu":
				break; // a bandeja mostra o menu pelo dbusmenu
			case "Scroll":
			{
				int delta = reader.ReadInt32();
				string orientation = reader.ReadString();
				if (orientation == "vertical" && delta != 0)
				{
					// cada "dente" da rodinha costuma vir como ±120
					double step = Math.Clamp(delta / 120.0, -3, 3) * 0.05;
					_host.SetVolume(Math.Clamp(_host.Volume + step, 0, 1));
				}
				break;
			}
			default:
				context.ReplyUnknownMethodError();
				return;
		}
		ReplyEmpty(context);
	}

	private void HandleMenu(MethodContext context, string member, Reader reader)
	{
		switch (member)
		{
			case "GetLayout":
			{
				reader.ReadInt32(); // parentId: o menu é de um nível só, sempre devolve tudo
				using MessageWriter writer = context.CreateReplyWriter("u(ia{sv}av)");
				writer.WriteUInt32(_revision);
				writer.WriteStructureStart();
				writer.WriteInt32(0);
				writer.WriteDictionary(new Dictionary<string, VariantValue> { ["children-display"] = "submenu" });
				writer.WriteArray(Items().Select(i => VariantValue.Struct(i.Id, new Dict<string, VariantValue>(i.Props), VariantValue.ArrayOfVariant(Array.Empty<VariantValue>()))).ToArray());
				context.Reply(writer.CreateMessage());
				return;
			}
			case "GetGroupProperties":
			{
				int[] ids = reader.ReadArrayOfInt32();
				using MessageWriter writer = context.CreateReplyWriter("a(ia{sv})");
				ArrayStart start = writer.WriteArrayStart(DBusType.Struct);
				foreach ((int id, Dictionary<string, VariantValue> props) in Items())
				{
					if (ids.Length == 0 || ids.Contains(id))
					{
						writer.WriteStructureStart();
						writer.WriteInt32(id);
						writer.WriteDictionary(props);
					}
				}
				writer.WriteArrayEnd(start);
				context.Reply(writer.CreateMessage());
				return;
			}
			case "GetProperty":
			{
				int id = reader.ReadInt32();
				string name = reader.ReadString();
				Dictionary<string, VariantValue>? props = Items().FirstOrDefault(i => i.Id == id).Props;
				if (props == null || !props.TryGetValue(name, out VariantValue value))
				{
					context.ReplyError("org.freedesktop.DBus.Error.InvalidArgs", "sem essa propriedade");
					return;
				}
				using MessageWriter writer = context.CreateReplyWriter("v");
				writer.WriteVariant(value);
				context.Reply(writer.CreateMessage());
				return;
			}
			case "Event":
			{
				int id = reader.ReadInt32();
				string eventId = reader.ReadString();
				OnMenuEvent(id, eventId);
				break;
			}
			case "EventGroup":
			{
				ArrayEnd end = reader.ReadArrayStart(DBusType.Struct);
				while (reader.HasNext(end))
				{
					reader.AlignStruct();
					int id = reader.ReadInt32();
					string eventId = reader.ReadString();
					reader.ReadVariantValue();
					reader.ReadUInt32();
					OnMenuEvent(id, eventId);
				}
				using MessageWriter writer = context.CreateReplyWriter("ai");
				writer.WriteArray(Array.Empty<int>());
				context.Reply(writer.CreateMessage());
				return;
			}
			case "AboutToShow":
			{
				using MessageWriter writer = context.CreateReplyWriter("b");
				writer.WriteBool(false);
				context.Reply(writer.CreateMessage());
				return;
			}
			case "AboutToShowGroup":
			{
				using MessageWriter writer = context.CreateReplyWriter("aiai");
				writer.WriteArray(Array.Empty<int>());
				writer.WriteArray(Array.Empty<int>());
				context.Reply(writer.CreateMessage());
				return;
			}
			default:
				context.ReplyUnknownMethodError();
				return;
		}
		ReplyEmpty(context);
	}

	private void HandleProperties(MethodContext context, string path, string member, Reader reader)
	{
		string iface = reader.ReadString();
		Dictionary<string, VariantValue> props = path == ItemPath && iface == ItemInterface ? ItemProperties()
			: path == MenuPath && iface == MenuInterface ? MenuProperties()
			: new Dictionary<string, VariantValue>();
		if (member == "GetAll")
		{
			using MessageWriter writer = context.CreateReplyWriter("a{sv}");
			writer.WriteDictionary(props);
			context.Reply(writer.CreateMessage());
			return;
		}
		if (member == "Get")
		{
			string name = reader.ReadString();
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
		context.ReplyError("org.freedesktop.DBus.Error.PropertyReadOnly", "a bandeja não aceita mudanças");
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

	private static readonly ReadOnlyMemory<byte> ItemXml = System.Text.Encoding.UTF8.GetBytes("""
		<interface name="org.kde.StatusNotifierItem">
		  <method name="Activate"><arg name="x" type="i" direction="in"/><arg name="y" type="i" direction="in"/></method>
		  <method name="SecondaryActivate"><arg name="x" type="i" direction="in"/><arg name="y" type="i" direction="in"/></method>
		  <method name="ContextMenu"><arg name="x" type="i" direction="in"/><arg name="y" type="i" direction="in"/></method>
		  <method name="Scroll"><arg name="delta" type="i" direction="in"/><arg name="orientation" type="s" direction="in"/></method>
		  <signal name="NewTitle"/>
		  <signal name="NewIcon"/>
		  <signal name="NewToolTip"/>
		  <signal name="NewStatus"><arg name="status" type="s"/></signal>
		  <property name="Category" type="s" access="read"/>
		  <property name="Id" type="s" access="read"/>
		  <property name="Title" type="s" access="read"/>
		  <property name="Status" type="s" access="read"/>
		  <property name="WindowId" type="i" access="read"/>
		  <property name="IconName" type="s" access="read"/>
		  <property name="IconThemePath" type="s" access="read"/>
		  <property name="Menu" type="o" access="read"/>
		  <property name="ItemIsMenu" type="b" access="read"/>
		</interface>
		""");

	private static readonly ReadOnlyMemory<byte> MenuXml = System.Text.Encoding.UTF8.GetBytes("""
		<interface name="com.canonical.dbusmenu">
		  <method name="GetLayout"><arg type="i" name="parentId" direction="in"/><arg type="i" name="recursionDepth" direction="in"/><arg type="as" name="propertyNames" direction="in"/><arg type="u" name="revision" direction="out"/><arg type="(ia{sv}av)" name="layout" direction="out"/></method>
		  <method name="GetGroupProperties"><arg type="ai" name="ids" direction="in"/><arg type="as" name="propertyNames" direction="in"/><arg type="a(ia{sv})" name="properties" direction="out"/></method>
		  <method name="GetProperty"><arg type="i" name="id" direction="in"/><arg type="s" name="name" direction="in"/><arg type="v" name="value" direction="out"/></method>
		  <method name="Event"><arg type="i" name="id" direction="in"/><arg type="s" name="eventId" direction="in"/><arg type="v" name="data" direction="in"/><arg type="u" name="timestamp" direction="in"/></method>
		  <method name="EventGroup"><arg type="a(isvu)" name="events" direction="in"/><arg type="ai" name="idErrors" direction="out"/></method>
		  <method name="AboutToShow"><arg type="i" name="id" direction="in"/><arg type="b" name="needUpdate" direction="out"/></method>
		  <method name="AboutToShowGroup"><arg type="ai" name="ids" direction="in"/><arg type="ai" name="updatesNeeded" direction="out"/><arg type="ai" name="idErrors" direction="out"/></method>
		  <signal name="ItemsPropertiesUpdated"><arg type="a(ia{sv})" name="updatedProps"/><arg type="a(ias)" name="removedProps"/></signal>
		  <signal name="LayoutUpdated"><arg type="u" name="revision"/><arg type="i" name="parent"/></signal>
		  <property name="Version" type="u" access="read"/>
		  <property name="TextDirection" type="s" access="read"/>
		  <property name="Status" type="s" access="read"/>
		  <property name="IconThemePath" type="as" access="read"/>
		</interface>
		""");

	/// <summary>Um objeto no barramento (o ícone em /StatusNotifierItem, o menu em /MenuBar).</summary>
	private sealed class Handler : IPathMethodHandler
	{
		private readonly TrayIcon _tray;

		public Handler(TrayIcon tray, string path)
		{
			_tray = tray;
			Path = path;
		}

		public string Path { get; }

		public bool HandlesChildPaths => false;

		public ValueTask HandleMethodAsync(MethodContext context)
		{
			try
			{
				if (context.IsDBusIntrospectRequest)
				{
					context.ReplyIntrospectXml(new[] { Path == ItemPath ? ItemXml : MenuXml }, Array.Empty<string>());
					return default;
				}
				string iface = context.Request.InterfaceAsString ?? "";
				string member = context.Request.MemberAsString ?? "";
				Reader reader = context.Request.GetBodyReader();
				if (iface == PropertiesInterface)
				{
					_tray.HandleProperties(context, Path, member, reader);
				}
				else if (Path == ItemPath)
				{
					_tray.HandleItem(context, member, reader);
				}
				else
				{
					_tray.HandleMenu(context, member, reader);
				}
			}
			catch (Exception ex)
			{
				_tray.Log?.Invoke("Bandeja: erro em " + context.Request.MemberAsString + ": " + ex.Message);
				if (!context.ReplySent && !context.NoReplyExpected)
				{
					context.ReplyError("org.freedesktop.DBus.Error.Failed", ex.Message);
				}
			}
			return default;
		}
	}

	public void Dispose()
	{
		DBusConnection? connection = _connection;
		_connection = null;
		connection?.Dispose();
	}
}
