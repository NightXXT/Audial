using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace YtMusic.Services.Beta;

/// <summary>
/// A beta profile as the server signed it (site/api/_profile.js): display name, avatar and badges. The badges are only
/// ever read from here, after the signature checks out against the key built into the app, so nobody can give themselves
/// the Creator badge by editing a file or a message. The card also carries the public half of a key that only the owner's
/// PC has (<see cref="PublicKey"/>), used to prove in a listening room that the card is really theirs.
/// </summary>
public sealed record ProfileCard(
	string Pid,
	string Name,
	string AvatarKind,
	string? AvatarIcon,
	int AvatarColor,
	IReadOnlyList<string> Badges,
	string? PublicKey,
	string? PhotoHash,
	long IssuedAt,
	long Expires,
	string Card,
	string Signature)
{
	public const int NameLimit = 24;

	/// <summary>Ready-made avatars (same list as the server). The glyphs are Segoe Fluent Icons.</summary>
	public static readonly IReadOnlyList<(string Id, string Glyph, string Label)> Icons = new (string, string, string)[]
	{
		("fone", "", "Fone"), ("nota", "", "Nota"), ("disco", "", "Disco"), ("microfone", "", "Microfone"),
		("volume", "", "Volume"), ("equalizador", "", "Equalizador"), ("raio", "", "Raio"), ("estrela", "", "Estrela"),
		("coracao", "", "Coração"), ("lua", "", "Lua"), ("sol", "", "Sol"), ("planeta", "", "Planeta"),
		("jogo", "", "Jogo"), ("emoji", "", "Carinha"), ("cafe", "", "Café"), ("video", "", "Vídeo")
	};

	/// <summary>Avatar colors, by index (the server only stores the index).</summary>
	public static readonly IReadOnlyList<uint> Colors = new uint[] { 0xF43F5E, 0xF97316, 0xF59E0B, 0x84CC16, 0x10B981, 0x06B6D4, 0x3B82F6, 0x8B5CF6, 0xD946EF, 0x64748B };

	public bool IsCreator => Badges.Contains("criador");

	/// <summary>True when <paramref name="jpeg"/> is exactly the photo this (signed) card names.</summary>
	public bool IsMyPhoto(byte[] jpeg) => PhotoHash != null && PhotoHashOf(jpeg) == PhotoHash;

	public static string PhotoHashOf(byte[] jpeg) => Convert.ToHexString(SHA256.HashData(jpeg)).Substring(0, 32).ToLowerInvariant();

	public bool IsSupporter => Badges.Contains("apoiador");

	public bool IsBeta => Badges.Contains("beta");

	public string Initials => InitialsOf(Name);

	public string? Glyph => AvatarKind == "icon" ? Icons.FirstOrDefault(i => i.Id == AvatarIcon).Glyph : null;

	public static string InitialsOf(string name)
	{
		string[] words = name.Split(new[] { ' ', '.', '_', '-', '\'' }, StringSplitOptions.RemoveEmptyEntries);
		string first = words.Length > 0 ? words[0].Substring(0, 1) : "?";
		string second = words.Length > 1 ? words[^1].Substring(0, 1) : (words.Length == 1 && words[0].Length > 1 ? words[0].Substring(1, 1) : "");
		return (first + second).ToUpperInvariant();
	}

	/// <summary>
	/// The card when the server's signature matches these exact bytes, it is a profile (not a license) and it has not
	/// expired at <paramref name="now"/>; otherwise null. Anything odd inside (a name too long, control characters, an
	/// unknown badge) also rejects it.
	/// </summary>
	public static ProfileCard? Read(string? card, string? signature, long now) => Read(card, signature, now, BetaLicense.Verify);

	/// <summary>Same check against another key (only for the tests, which have no access to the server's private key).</summary>
	internal static ProfileCard? Read(string? card, string? signature, long now, Func<byte[], byte[], bool> verify)
	{
		if (string.IsNullOrEmpty(card) || string.IsNullOrEmpty(signature) || card.Length > 4096 || signature.Length > 256)
		{
			return null;
		}
		byte[] data;
		byte[] sig;
		try
		{
			data = Convert.FromBase64String(card);
			sig = Convert.FromBase64String(signature);
		}
		catch (FormatException)
		{
			return null;
		}
		if (!verify(data, sig))
		{
			return null;
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(Encoding.UTF8.GetString(data));
			JsonElement root = doc.RootElement;
			if (root.GetProperty("typ").GetString() != "audial-profile" || root.GetProperty("v").GetInt32() != 1)
			{
				return null;
			}
			long exp = root.GetProperty("exp").GetInt64();
			if (now >= exp)
			{
				return null;
			}
			string name = root.GetProperty("name").GetString() ?? "";
			if (name.Length < 2 || name.Length > NameLimit || name.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format))
			{
				return null;
			}
			JsonElement avatar = root.GetProperty("avatar");
			string kind = avatar.GetProperty("k").GetString() ?? "";
			string? icon = kind == "icon" ? avatar.GetProperty("id").GetString() : null;
			string? photo = kind == "photo" ? avatar.GetProperty("ph").GetString() : null;
			int color = avatar.GetProperty("c").GetInt32();
			if ((kind != "icon" && kind != "ini" && kind != "photo") || (icon != null && !Icons.Any(i => i.Id == icon)) || color < 0 || color >= Colors.Count)
			{
				return null;
			}
			if (kind == "photo" && (photo == null || photo.Length != 32 || !photo.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))))
			{
				return null;
			}
			List<string> badges = root.GetProperty("badges").EnumerateArray().Select(b => b.GetString() ?? "").ToList();
			if (badges.Any(b => b != "criador" && b != "beta" && b != "apoiador"))
			{
				return null;
			}
			JsonElement pk = root.GetProperty("pk");
			return new ProfileCard(
				root.GetProperty("pid").GetString() ?? "",
				name,
				kind,
				icon,
				color,
				badges,
				pk.ValueKind == JsonValueKind.String ? pk.GetString() : null,
				photo,
				root.GetProperty("iat").GetInt64(),
				exp,
				card,
				signature);
		}
		catch (Exception ex) when (ex is JsonException || ex is KeyNotFoundException || ex is InvalidOperationException || ex is FormatException)
		{
			return null;
		}
	}

	/// <summary>What a member signs in a listening room: the room and who they are in it, so the proof works nowhere else.</summary>
	public static byte[] RoomStatement(string roomCode, string peerId) => Encoding.UTF8.GetBytes("audial-room|v1|" + roomCode + "|" + peerId);

	/// <summary>
	/// True when <paramref name="proof"/> was made with the private key of the PC this card belongs to, over this room and
	/// this peer id. A card copied from someone else fails here.
	/// </summary>
	public bool ProvesRoom(string roomCode, string peerId, string? proof)
	{
		if (string.IsNullOrEmpty(PublicKey) || string.IsNullOrEmpty(proof) || proof.Length > 256)
		{
			return false;
		}
		try
		{
			byte[] sig = Convert.FromBase64String(proof);
			if (sig.Length != 64)
			{
				return false;
			}
			using ECDsa key = ECDsa.Create();
			key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
			return key.VerifyData(RoomStatement(roomCode, peerId), sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
		}
		catch (Exception ex) when (ex is FormatException || ex is CryptographicException)
		{
			return false;
		}
	}

	/// <summary>The card of a room member, only when both the server's signature and the member's proof check out.</summary>
	public static ProfileCard? ReadForRoom(string? card, string? signature, string? proof, string roomCode, string peerId, long now)
	{
		ProfileCard? read = Read(card, signature, now);
		return read != null && read.ProvesRoom(roomCode, peerId, proof) ? read : null;
	}
}
