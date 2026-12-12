using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform;

/// <summary>A follow or a finished gift, ready for the overlay's white tag.</summary>
public sealed record LiveAlert(string Kind, string User, string Gift, int Count);

/// <summary>
/// Reads TikTok LIVE events from a tool the streamer already runs on this computer. The Audial never talks to TikTok:
/// - TikFinity: its desktop app serves the events on a local WebSocket ({"event":"follow"|"gift","data":{...}});
/// - Streamer.bot: its local WebSocket server (default port 8080) for YouTube events it reads itself (subscribers,
///   Super Chats, members, chat), and for TikTok, whose events come from TikFinity-triggered actions, a Fetch URL
///   sub-action calling http://localhost:8095/follow?user=... or /gift?user=...&amp;gift=...&amp;count=... on this app.
/// </summary>
public sealed class LiveAlertsSource : IDisposable
{
	private readonly CancellationTokenSource _cts = new CancellationTokenSource();

	public event Action<LiveAlert>? Alert;

	/// <summary>A chat line (user, text), for the song requests.</summary>
	public event Action<string, string>? Chat;

	/// <summary>A song request that is already the query (user, query), from Streamer.bot.</summary>
	public event Action<string, string>? Request;

	/// <summary>How the connection to TikFinity or Streamer.bot is doing, in words for the settings screen.</summary>
	public static string Status { get; private set; } = L.T("Desligado");

	private readonly string _tool;

	public LiveAlertsSource(string source, int port)
	{
		CancellationToken token = _cts.Token;
		_tool = source == "streamerbot" ? "Streamer.bot" : "TikFinity";
		// 8080 is Streamer.bot's port (and here also Steam's): TikFinity only ever listens on 21213
		if (source != "streamerbot" && port == 8080)
		{
			port = 21213;
		}
		Status = L.F("Procurando o {0} na porta {1}…", _tool, port);
		if (source == "streamerbot")
		{
			_ = Task.Run(() => ListenAsync(port, StreamerBotHello, ReadStreamerBot, token));
			_ = Task.Run(() => ServeAsync(FetchPort, token));
		}
		else
		{
			_ = Task.Run(() => ListenAsync(port, null, ReadTikFinity, token));
		}
	}

	/// <summary>Where Streamer.bot's Fetch URL actions (TikTok through TikFinity) call the app.</summary>
	public const int FetchPort = 8095;

	/// <summary>Streamer.bot sends nothing until asked: subscribe to the YouTube and Twitch events (and their chats, for the song requests).</summary>
	private static readonly string StreamerBotHello = JsonSerializer.Serialize(new
	{
		request = "Subscribe",
		id = "audial",
		events = new Dictionary<string, string[]>
		{
			["YouTube"] = new[] { "Message", "NewSubscriber", "SuperChat", "SuperSticker", "NewSponsor", "MembershipGift" },
			["Twitch"] = new[] { "ChatMessage", "Follow", "Sub", "ReSub", "GiftSub", "GiftBomb", "Cheer", "Raid" }
		}
	});

	private async Task ListenAsync(int port, string? hello, Action<byte[]> read, CancellationToken token)
	{
		byte[] buffer = new byte[16384];
		while (!token.IsCancellationRequested)
		{
			try
			{
				using ClientWebSocket socket = new ClientWebSocket();
				await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), token);
				Status = L.F("Conectado ao {0} (porta {1}).", _tool, port);
				if (hello != null)
				{
					await socket.SendAsync(Encoding.UTF8.GetBytes(hello), WebSocketMessageType.Text, true, token);
				}
				while (socket.State == WebSocketState.Open)
				{
					using MemoryStream message = new MemoryStream();
					WebSocketReceiveResult result;
					do
					{
						result = await socket.ReceiveAsync(buffer, token);
						if (result.MessageType == WebSocketMessageType.Close)
						{
							break;
						}
						if (message.Length + result.Count > 65536)
						{
							throw new InvalidDataException();
						}
						message.Write(buffer, 0, result.Count);
					}
					while (!result.EndOfMessage);
					if (result.MessageType == WebSocketMessageType.Text)
					{
						read(message.ToArray());
					}
				}
			}
			catch (Exception) when (!token.IsCancellationRequested)
			{
			}
			catch (OperationCanceledException)
			{
				return;
			}
			if (!token.IsCancellationRequested)
			{
				Status = L.F("{0} não encontrado na porta {1}: abra o {2} e confira a porta. Tentando de novo…", _tool, port, _tool);
			}
			// TikFinity closed or not open yet: try again in a few seconds
			try
			{
				await Task.Delay(5000, token);
			}
			catch (OperationCanceledException)
			{
				return;
			}
		}
	}

	private void ReadTikFinity(byte[] json)
	{
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			JsonElement root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object)
			{
				return;
			}
			string kind = Text(root, "event");
			string user = Text(data, "nickname");
			if (user.Length == 0)
			{
				user = Text(data, "uniqueId");
			}
			if (kind == "social" && Text(data, "displayType").Contains("follow", StringComparison.OrdinalIgnoreCase))
			{
				kind = "follow";
			}
			if (kind == "chat")
			{
				RaiseChat(Chat, user, Text(data, "comment"));
			}
			else if (kind == "follow")
			{
				Raise(new LiveAlert("follow", user, "", 0));
			}
			else if (kind == "gift")
			{
				// a streakable gift (giftType 1) sends one event per step: only the last one, with the total, is shown
				bool streak = Number(data, "giftType") == 1;
				bool ended = data.TryGetProperty("repeatEnd", out JsonElement end) && (end.ValueKind == JsonValueKind.True || (end.ValueKind == JsonValueKind.Number && end.GetDouble() == 1));
				if (!streak || ended)
				{
					Raise(new LiveAlert("gift", user, Text(data, "giftName"), (int)Math.Max(1, Number(data, "repeatCount"))));
				}
			}
		}
		catch (JsonException)
		{
		}
	}

	/// <summary>{"event":{"source":"YouTube","type":"SuperChat"},"data":{"user":{"name":...},"amount":"R$ 10,00",...}}</summary>
	private void ReadStreamerBot(byte[] json)
	{
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			JsonElement root = doc.RootElement;
			if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("event", out JsonElement ev) || ev.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object)
			{
				return;
			}
			string source = Text(ev, "source");
			string user = Name(data, "user");
			if (string.Equals(source, "Twitch", StringComparison.OrdinalIgnoreCase))
			{
				ReadTwitch(Text(ev, "type"), data, user);
				return;
			}
			if (!string.Equals(source, "YouTube", StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			switch (Text(ev, "type"))
			{
			case "Message":
				RaiseChat(Chat, user, Text(data, "message"));
				break;
			case "NewSubscriber":
				Raise(new LiveAlert("sub", user, "", 0));
				break;
			case "SuperChat":
			case "SuperSticker":
				Raise(new LiveAlert(Text(ev, "type") == "SuperChat" ? "superchat" : "sticker", user, Text(data, "amount"), 0));
				break;
			case "NewSponsor":
				Raise(new LiveAlert("member", user, Text(data, "levelName"), 0));
				break;
			case "MembershipGift":
				Raise(new LiveAlert("gifted", user, "", (int)Math.Max(1, Number(data, "count"))));
				break;
			}
		}
		catch (JsonException)
		{
		}
	}

	/// <summary>
	/// Twitch through Streamer.bot (field names from its WebSocket event docs). A gift bomb also arrives as one GiftSub
	/// per recipient marked fromCommunitySubGift: only the bomb is shown.
	/// </summary>
	private void ReadTwitch(string type, JsonElement data, string user)
	{
		switch (type)
		{
		case "ChatMessage":
		{
			string text = Text(data, "text");
			if (text.Length == 0 && data.TryGetProperty("message", out JsonElement m) && m.ValueKind == JsonValueKind.Object)
			{
				text = Text(m, "message");
			}
			RaiseChat(Chat, user, text);
			break;
		}
		case "Follow":
			// the follower comes as user, targetUser or flat fields depending on the Streamer.bot version
			Raise(new LiveAlert("follow", First(user, Name(data, "targetUser"), Text(data, "user_name"), Text(data, "userName"), Text(data, "displayName")), "", 0));
			break;
		case "Sub":
			Raise(new LiveAlert("sub", user, "", 0));
			break;
		case "ReSub":
			Raise(new LiveAlert("resub", user, "", (int)Number(data, "cumulativeMonths")));
			break;
		case "GiftSub":
			if (!(data.TryGetProperty("fromCommunitySubGift", out JsonElement community) && community.ValueKind == JsonValueKind.True))
			{
				Raise(new LiveAlert("giftsub", user, "", 1));
			}
			break;
		case "GiftBomb":
			Raise(new LiveAlert("giftsub", user, "", (int)Math.Max(1, Number(data, "total"))));
			break;
		case "Cheer":
			Raise(new LiveAlert("bits", First(user, data.TryGetProperty("anonymous", out JsonElement anon) && anon.ValueKind == JsonValueKind.True ? L.T("Anônimo") : ""), "", (int)Math.Max(1, Number(data, "bits"))));
			break;
		case "Raid":
			Raise(new LiveAlert("raid", First(Name(data, "raider"), user, Text(data, "from_broadcaster_user_name")), "", (int)Number(data, "viewers")));
			break;
		}
	}

	private static string Name(JsonElement obj, string property)
	{
		return obj.TryGetProperty(property, out JsonElement u) && u.ValueKind == JsonValueKind.Object ? First(Text(u, "name"), Text(u, "login")) : "";
	}

	private static string First(params string[] values)
	{
		foreach (string v in values)
		{
			if (!string.IsNullOrWhiteSpace(v))
			{
				return v;
			}
		}
		return "";
	}

	private async Task ServeAsync(int port, CancellationToken token)
	{
		using HttpListener listener = new HttpListener();
		listener.Prefixes.Add($"http://localhost:{port}/");
		try
		{
			listener.Start();
		}
		catch (HttpListenerException)
		{
			return;
		}
		using (token.Register(listener.Stop))
		{
			while (!token.IsCancellationRequested)
			{
				HttpListenerContext context;
				try
				{
					context = await listener.GetContextAsync();
				}
				catch (Exception) when (token.IsCancellationRequested || !listener.IsListening)
				{
					return;
				}
				catch (HttpListenerException)
				{
					continue;
				}
				try
				{
					HttpListenerRequest request = context.Request;
					// Streamer.bot sends none of these headers. A page in a browser can drop Origin and Referer
					// (<img referrerpolicy="no-referrer">), but every current browser sends Sec-Fetch-* to localhost:
					// so no site can put text on the stream or requests in the queue
					if (!FromBrowser(request) && request.Url != null)
					{
						string path = request.Url.AbsolutePath.Trim('/').ToLowerInvariant();
						string user = request.QueryString["user"] ?? "";
						if (path == "follow")
						{
							Raise(new LiveAlert("follow", user, "", 0));
						}
						else if (path == "pedido")
						{
							RaiseChat(Request, user, request.QueryString["q"] ?? "");
						}
						else if (path == "gift")
						{
							int.TryParse(request.QueryString["count"], out int count);
							Raise(new LiveAlert("gift", user, request.QueryString["gift"] ?? "", Math.Clamp(count, 1, 1000)));
						}
					}
					context.Response.StatusCode = 204;
					context.Response.Close();
				}
				catch (Exception ex) when (ex is HttpListenerException || ex is InvalidOperationException || ex is ObjectDisposedException)
				{
				}
			}
		}
	}

	private static bool FromBrowser(HttpListenerRequest request)
	{
		if (request.Headers["Origin"] != null || request.Headers["Referer"] != null)
		{
			return true;
		}
		foreach (string? name in request.Headers.AllKeys)
		{
			if (name != null && name.StartsWith("Sec-Fetch-", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	private void Raise(LiveAlert alert)
	{
		string user = alert.User.Trim();
		if (user.Length == 0)
		{
			return;
		}
		Alert?.Invoke(alert with
		{
			User = Cut(user, 40),
			Gift = Cut(alert.Gift.Trim(), 30),
			Count = Math.Clamp(alert.Count, 0, 999999)
		});
	}

	private static void RaiseChat(Action<string, string>? handler, string user, string text)
	{
		user = Cut(user.Trim(), 40);
		if (user.Length > 0 && text.Length > 0 && text.Length <= 300)
		{
			handler?.Invoke(user, text);
		}
	}

	private static string Cut(string text, int max)
	{
		return text.Length <= max ? text : text.Substring(0, max);
	}

	private static string Text(JsonElement obj, string name)
	{
		return obj.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";
	}

	private static double Number(JsonElement obj, string name)
	{
		return obj.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
	}

	private int _disposed;

	/// <summary>Safe to call twice: the window releases it on close and the service container again when a session is
	/// rebuilt (a second Cancel on a disposed source threw and cut the rebuild in half, leaving the old player alive).</summary>
	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}
		Status = L.T("Desligado");
		_cts.Cancel();
		_cts.Dispose();
	}
}
