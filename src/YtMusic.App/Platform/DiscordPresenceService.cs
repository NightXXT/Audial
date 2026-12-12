using System;
using System.Linq;
using System.Text;
using DiscordRPC;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Core.Playback;
using YtMusic.Services.Together;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform;

public sealed class DiscordPresenceService : IDisposable
{
	private const string DefaultApplicationId = "1561465254960169070";

	private const string LogoUrl = "https://raw.githubusercontent.com/NightXXT/Audial/main/docs/logo.png";

	private const string SiteUrl = "https://audial.com.br/";

	private const int ImageKeyLimit = 256;

	private const int ButtonUrlLimit = 128;

	private static readonly TimeSpan SeekTolerance = TimeSpan.FromSeconds(3.0);

	private readonly AppSettings _settings;

	private readonly PlaybackCoordinator _playback;

	private readonly IUiDispatcher _dispatcher;

	private DiscordRpcClient? _client;

	private string? _clientId;

	private bool _shown;

	private DateTime? _startedAt;

	private bool _disposed;

	private readonly ListenRoom _room;

	/// <summary>The room as the presence last showed it (code and size), so other room news do not resend it.</summary>
	private string? _roomShown;

	public DiscordPresenceService(AppSettings settings, PlaybackCoordinator playback, IUiDispatcher dispatcher, ListenRoom room)
	{
		InviteFields.Install();
		_settings = settings;
		_playback = playback;
		_dispatcher = dispatcher;
		_room = room;
		_room.Changed += delegate
		{
			_dispatcher.Post(delegate
			{
				string? key = RoomKey();
				if (key != _roomShown)
				{
					RefreshPresence();
				}
			});
		};
		_playback.CurrentTrackChanged += OnPlaybackChanged;
		_playback.Player.StateChanged += OnPlaybackStateChanged;
		_playback.Player.PositionChanged += OnPositionChanged;
	}

	/// <summary>A room code from a Discord invite the user clicked "Entrar" on (UI thread).</summary>
	public event EventHandler<string>? JoinRequested;

	public void ApplySettings()
	{
		if (_disposed)
		{
			return;
		}
		string text = _settings.DiscordApplicationId?.Trim();
		if (string.IsNullOrEmpty(text))
		{
			text = DefaultApplicationId;
		}
		// with the room's code on Discord ("Juntar-se"), whoever arrives asks first
		_room.AskBeforeJoin = _settings.DiscordPresenceEnabled;
		// with "Mostrar no Discord" off Audial still connects, showing nothing: a friend's invite ("Entrar") needs this
		// link to Discord to open Audial and reach the room (RefreshPresence keeps the activity clear)
		if (!text.All(char.IsAsciiDigit))
		{
			ReleaseClient();
			return;
		}
		if (_client == null || !string.Equals(_clientId, text, StringComparison.Ordinal))
		{
			ReleaseClient();
			try
			{
				_client = new DiscordRpcClient(text);
				// Discord's own invite ("Convidar para ouvir" in the chat's "+"): the friend's click reaches this event,
				// and Discord opens Audial first when it is closed (the discord-<id> scheme points at this exe)
				try
				{
					// quoted: the library writes the path as the command as-is, and an unquoted one breaks on a folder
					// with a space (C:\Users\Maria Silva\...), so Discord could not open Audial
					_client.RegisterUriScheme(null, "\"" + Environment.ProcessPath + "\"");
				}
				catch (Exception ex) when (!(ex is OutOfMemoryException))
				{
				}
				_client.OnJoin += (_, message) =>
				{
					string? code = RoomSignal.ParseCode(message.Secret);
					if (code != null)
					{
						_dispatcher.Post(() => JoinRequested?.Invoke(this, code));
					}
				};
				_client.Initialize();
				if (_client.HasRegisteredUriScheme)
				{
					_client.Subscribe(EventType.Join);
				}
				_clientId = text;
			}
			catch (Exception ex) when (!(ex is OutOfMemoryException))
			{
				ReleaseClient();
				return;
			}
		}
		RefreshPresence();
	}

	private void OnPlaybackChanged(object? sender, EventArgs e)
	{
		_dispatcher.Post(RefreshPresence);
	}

	private void OnPlaybackStateChanged(object? sender, PlayerState e)
	{
		_dispatcher.Post(RefreshPresence);
	}

	private void OnPositionChanged(object? sender, EventArgs e)
	{
		if (!_shown)
		{
			return;
		}
		bool outOfSync = (_startedAt is DateTime startedAt)
			? (DateTime.UtcNow - startedAt - _playback.Player.Position).Duration() > SeekTolerance
			: _playback.Player.Duration > TimeSpan.Zero;
		if (outOfSync)
		{
			_dispatcher.Post(RefreshPresence);
		}
	}

	private void RefreshPresence()
	{
		if (_disposed || _client == null)
		{
			return;
		}
		if (!_settings.DiscordPresenceEnabled)
		{
			ClearPresence();
			return;
		}
		PlayerState state = _playback.Player.State;
		if (state == PlayerState.Loading)
		{
			return;
		}
		Track currentTrack = _playback.CurrentTrack;
		if (state != PlayerState.Playing || (object)currentTrack == null || currentTrack.IsDemo)
		{
			ClearPresence();
			return;
		}
		// a file on this PC: its tags never leave it (friends see only that it is one, never its title, artist or cover)
		string text = currentTrack.IsLocal ? L.T("Música do PC") : Clean(currentTrack.Title, 128);
		string text2 = currentTrack.IsLocal ? "" : Clean(currentTrack.Artist, 128);
		if (text.Length == 0)
		{
			ClearPresence();
			return;
		}
		TimeSpan position = _playback.Player.Position;
		TimeSpan timeSpan = currentTrack.Duration ?? _playback.Player.Duration;
		Timestamps timestamps = null;
		DateTime? startedAt = null;
		if (timeSpan > TimeSpan.Zero)
		{
			TimeSpan timeSpan2 = TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0L, timeSpan.Ticks));
			DateTime dateTime = DateTime.UtcNow - timeSpan2;
			timestamps = new Timestamps(dateTime, dateTime + timeSpan);
			startedAt = dateTime;
		}
		// a file on this PC: no album either, and its cover never leaves (see Artwork)
		string album = currentTrack.IsLocal ? "" : Clean(currentTrack.Album, 128);
		try
		{
			_client.SetPresence(new RichPresence
			{
				Details = text,
				State = ((text2.Length == 0) ? "Audial" : text2),
				Timestamps = timestamps,
				Assets = new Assets
				{
					LargeImageKey = Artwork(currentTrack),
					LargeImageText = ((album.Length < 2) ? "Audial" : album),
					SmallImageKey = LogoUrl,
					SmallImageText = "Audial"
				},
				Party = RoomParty(),
				// Discord takes either buttons or secrets, never both: while hosting, the invite carries the code
				Secrets = RoomSecrets(),
				Buttons = RoomSecrets() == null ? Buttons() : null
			}
			// Discord offers its invite only on a game ("Jogando"): while hosting a room, that is what the presence says
			.WithType(RoomSecrets() == null ? ActivityType.Listening : ActivityType.Playing).WithStatusDisplay(StatusDisplayType.Details));
			_shown = true;
			_roomShown = RoomKey();
			_startedAt = startedAt;
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
	}

	private static string Artwork(Track track)
	{
		string? url = track.ArtworkUrl;
		if (!ArtworkHosts.IsAllowed(url) || ArtworkHosts.IsVideoFrame(url) || Encoding.UTF8.GetByteCount(url!) > ImageKeyLimit)
		{
			return LogoUrl;
		}
		return url;
	}

	/// <summary>The room this PC hosts, as shown on Discord: its code and how many are in it (null: no room to join).</summary>
	private string? RoomKey() => _room.Role == RoomRole.Host && _room.Code != null ? _room.Code + "|" + _room.Members.Count : null;

	/// <summary>"2 de 8" under the song while hosting a room. The party id is a hash, not the code.</summary>
	private Party? RoomParty()
	{
		if (_room.Role != RoomRole.Host || _room.Code == null)
		{
			return null;
		}
		string id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("audial-room:" + _room.Code))).Substring(0, 32);
		return new Party
		{
			ID = id,
			Size = Math.Max(1, _room.Members.Count),
			Max = ListenRoom.MaxGuests + 1,
			Privacy = Party.PrivacySetting.Private
		};
	}

	/// <summary>The room's code as Discord's join secret, so a chat invite opens it in the friend's Audial.</summary>
	private Secrets? RoomSecrets()
	{
		if (_room.Role != RoomRole.Host || _room.Code == null)
		{
			return null;
		}
		return new Secrets { JoinSecret = _room.Code };
	}

	/// <summary>
	/// "Juntar-se" while hosting a room (a page of the site that opens the room in Audial, or tells who has no Audial
	/// what it is), and "Conhecer o Audial" always.
	/// </summary>
	private DiscordRPC.Button[] Buttons()
	{
		DiscordRPC.Button about = new DiscordRPC.Button
		{
			Label = L.T("Conhecer o Audial"),
			Url = SiteUrl
		};
		if (_room.Role != RoomRole.Host || _room.Code == null)
		{
			return new DiscordRPC.Button[1] { about };
		}
		string join = SiteUrl + "juntar?sala=" + Uri.EscapeDataString(_room.Code);
		if (join.Length > ButtonUrlLimit)
		{
			return new DiscordRPC.Button[1] { about };
		}
		return new DiscordRPC.Button[2]
		{
			new DiscordRPC.Button
			{
				Label = L.T("Juntar-se"),
				Url = join
			},
			about
		};
	}

	private void ClearPresence()
	{
		_shown = false;
		_roomShown = null;
		_startedAt = null;
		try
		{
			_client?.ClearPresence();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
	}

	private void ReleaseClient()
	{
		DiscordRpcClient client = _client;
		_client = null;
		_clientId = null;
		_shown = false;
		_roomShown = null;
		_startedAt = null;
		if (client == null)
		{
			return;
		}
		try
		{
			client.ClearPresence();
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
		}
		try
		{
			client.Dispose();
		}
		catch (Exception ex2) when (!(ex2 is OutOfMemoryException))
		{
		}
	}

	private static string Clean(string? value, int limit)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return "";
		}
		string text = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
		if (Encoding.UTF8.GetByteCount(text) <= limit)
		{
			return text;
		}
		int length = Math.Min(text.Length, limit - 3);
		while (Encoding.UTF8.GetByteCount(text.AsSpan(0, length)) > limit - 3)
		{
			length--;
		}
		if (char.IsHighSurrogate(text[length - 1]))
		{
			length--;
		}
		return text.Substring(0, length) + "…";
	}

	public void Dispose()
	{
		if (!_disposed)
		{
			_disposed = true;
			_playback.CurrentTrackChanged -= OnPlaybackChanged;
			_playback.Player.StateChanged -= OnPlaybackStateChanged;
			_playback.Player.PositionChanged -= OnPositionChanged;
			ReleaseClient();
		}
	}
}

/// <summary>
/// Fixes what DiscordRichPresence 1.6.1.70 sends for Discord's own invite ("Convidar" in the chat's "+"):
/// it sends its old <c>MatchSecret</c> field as <c>"MatchSecret": null</c> beside the join secret, and Discord then
/// refuses every invite ("Sua mensagem não pôde ser entregue", Lachee/discord-rpc-csharp#286), and it never sends
/// <c>supported_platforms</c>, without which Discord does not offer the invite at all. The library writes with
/// <see cref="Newtonsoft.Json.JsonConvert"/>'s default settings, so a resolver there drops the one field and adds the
/// other. Audial itself does not use Newtonsoft, so nothing else is touched.
/// </summary>
internal sealed class InviteFields : Newtonsoft.Json.Serialization.DefaultContractResolver
{
	private static bool _installed;

	public static void Install()
	{
		if (_installed)
		{
			return;
		}
		_installed = true;
		Func<Newtonsoft.Json.JsonSerializerSettings>? previous = Newtonsoft.Json.JsonConvert.DefaultSettings;
		Newtonsoft.Json.JsonConvert.DefaultSettings = () =>
		{
			Newtonsoft.Json.JsonSerializerSettings settings = previous?.Invoke() ?? new Newtonsoft.Json.JsonSerializerSettings();
			settings.ContractResolver ??= new InviteFields();
			return settings;
		};
	}

	protected override System.Collections.Generic.IList<Newtonsoft.Json.Serialization.JsonProperty> CreateProperties(Type type, Newtonsoft.Json.MemberSerialization memberSerialization)
	{
		System.Collections.Generic.IList<Newtonsoft.Json.Serialization.JsonProperty> properties = base.CreateProperties(type, memberSerialization);
		if (typeof(BaseRichPresence).IsAssignableFrom(type))
		{
			// Discord offers and delivers the invite only when the activity says where a friend can join from
			properties.Add(new Newtonsoft.Json.Serialization.JsonProperty
			{
				PropertyName = "supported_platforms",
				PropertyType = typeof(string[]),
				DeclaringType = type,
				Readable = true,
				Writable = false,
				ValueProvider = new DesktopOnly(),
				ShouldSerialize = o => ((BaseRichPresence)o).Secrets != null
			});
		}
		return properties;
	}

	private sealed class DesktopOnly : Newtonsoft.Json.Serialization.IValueProvider
	{
		public object GetValue(object target) => new[] { "desktop" };

		public void SetValue(object target, object? value) { }
	}

	protected override Newtonsoft.Json.Serialization.JsonProperty CreateProperty(System.Reflection.MemberInfo member, Newtonsoft.Json.MemberSerialization memberSerialization)
	{
		Newtonsoft.Json.Serialization.JsonProperty property = base.CreateProperty(member, memberSerialization);
		if (member.DeclaringType == typeof(Secrets) && member.Name == "MatchSecret")
		{
			property.Ignored = true;
		}
		return property;
	}
}
