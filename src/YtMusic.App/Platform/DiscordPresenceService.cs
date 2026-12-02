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
		if (!_settings.DiscordPresenceEnabled || !text.All(char.IsAsciiDigit))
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
				_client.Initialize();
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
		string text = Clean(currentTrack.Title, 128);
		string text2 = Clean(currentTrack.Artist, 128);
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
		// a file on this PC shows only its title and artist (no album, and its cover never leaves: see Artwork)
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
				Buttons = Buttons()
			}.WithType(ActivityType.Listening).WithStatusDisplay(StatusDisplayType.Details));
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
