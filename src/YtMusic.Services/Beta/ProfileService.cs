using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace YtMusic.Services.Beta;

/// <summary>Why the profile server said no ("input" = the name or avatar was refused, "offline", "license"…).</summary>
public sealed class ProfileException : Exception
{
	public ProfileException(string status, string message)
		: base(message)
	{
		Status = status;
	}

	public string Status { get; }
}

/// <summary>
/// The beta profile of this invite (site/api/profile.js): name, avatar and the badges the server decides. Calls carry the
/// license the app already has. This PC keeps a P-256 key of its own (its public half goes into the signed card), the last
/// card and its signature in profile.bin (DPAPI, this Windows user), next to beta.bin.
/// </summary>
public sealed class ProfileService
{
	private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Audial.Profile.v1");

	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

	private readonly BetaAccessService _beta;

	private readonly string _path;

	/// <summary>dataDir\perfil: foto.jpg (the 128x128 photo), foto-original.* (the picture as chosen) and fotos\ (others' photos).</summary>
	private readonly string _photoDir;

	private readonly ConcurrentDictionary<string, Task<byte[]?>> _photoLoads = new ConcurrentDictionary<string, Task<byte[]?>>(StringComparer.Ordinal);

	private readonly object _gate = new object();

	private readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

	private readonly Stored _stored;

	private readonly ECDsa _key;

	public ProfileService(BetaAccessService beta, string? dataDirectory = null)
	{
		_beta = beta;
		_path = Path.Combine(dataDirectory ?? AppPaths.DataDirectory, "profile.bin");
		_photoDir = Path.Combine(dataDirectory ?? AppPaths.DataDirectory, "perfil");
		_http.DefaultRequestHeaders.UserAgent.ParseAdd("Audial");
		_stored = Load();
		_key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
		bool imported = false;
		if (_stored.Key != null)
		{
			try
			{
				_key.ImportPkcs8PrivateKey(Convert.FromBase64String(_stored.Key), out _);
				imported = true;
			}
			catch (Exception ex) when (ex is FormatException || ex is CryptographicException)
			{
			}
		}
		if (!imported)
		{
			_key.GenerateKey(ECCurve.NamedCurves.nistP256);
			_stored.Key = Convert.ToBase64String(_key.ExportPkcs8PrivateKey());
			Save();
		}
		PublicKey = Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());
	}

	/// <summary>Public half of this PC's key (SPKI, base64).</summary>
	public string PublicKey { get; }

	public event EventHandler? Changed;

	/// <summary>This PC's profile, only when the saved card still checks out (signature, not expired, our key).</summary>
	public ProfileCard? Current
	{
		get
		{
			lock (_gate)
			{
				ProfileCard? card = ProfileCard.Read(_stored.Card, _stored.Signature, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
				return card != null && card.PublicKey == PublicKey ? card : null;
			}
		}
	}

	/// <summary>The badges of this invite the last time the server answered (even without a profile).</summary>
	public IReadOnlyList<string> Badges { get; private set; } = Array.Empty<string>();

	/// <summary>Signs a listening room statement with this PC's key (see <see cref="ProfileCard.ProvesRoom"/>).</summary>
	public string Prove(string roomCode, string peerId)
	{
		lock (_gate)
		{
			return Convert.ToBase64String(_key.SignData(ProfileCard.RoomStatement(roomCode, peerId), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
		}
	}

	/// <summary>Fetches a fresh card (new badges, 7 more days). Offline, the saved card keeps counting until it expires.</summary>
	public Task<ProfileCard?> RefreshAsync(CancellationToken ct = default) => CallAsync("get", null, ct);

	/// <summary>
	/// Saves the profile. With <paramref name="avatarKind"/> "photo", <paramref name="newPhoto"/> is a newly chosen photo
	/// (128x128 JPEG) or null to keep the current one. <paramref name="photoOnlyHere"/> keeps the photo on this PC: the
	/// server gets the initials on the same color, which is what the others see.
	/// </summary>
	public async Task<ProfileCard?> SaveAsync(string name, string avatarKind, string? icon, int color, byte[]? newPhoto = null, bool photoOnlyHere = false, CancellationToken ct = default)
	{
		if (newPhoto != null)
		{
			WritePhoto(newPhoto);
		}
		byte[]? photo = avatarKind == "photo" ? OwnPhoto : null;
		if (avatarKind == "photo" && photo == null)
		{
			throw new ProfileException("input", "Escolha uma foto.");
		}
		Dictionary<string, object?> avatar = new Dictionary<string, object?> { ["k"] = avatarKind == "photo" && photoOnlyHere ? "ini" : avatarKind, ["c"] = color };
		if (avatarKind == "icon")
		{
			avatar["id"] = icon;
		}
		Dictionary<string, object?> body = new Dictionary<string, object?> { ["name"] = name, ["avatar"] = avatar };
		// the photo goes up when it is new, or when the server does not have this one yet
		if (avatarKind == "photo" && !photoOnlyHere && (newPhoto != null || Current?.PhotoHash != ProfileCard.PhotoHashOf(photo!)))
		{
			body["photo"] = Convert.ToBase64String(photo!);
		}
		lock (_gate)
		{
			_stored.PhotoOnlyHere = avatarKind == "photo" && photoOnlyHere;
			Save();
		}
		return await CallAsync("set", body, ct);
	}

	/// <summary>The photo was chosen but stays only on this PC (the others see the initials).</summary>
	public bool PhotoOnlyHere => _stored.PhotoOnlyHere;

	/// <summary>Whether the friends panel is folded (kept here so it survives updates).</summary>
	public bool FriendsCollapsed
	{
		get => _stored.FriendsCollapsed;
		set
		{
			lock (_gate)
			{
				_stored.FriendsCollapsed = value;
				Save();
			}
		}
	}

	/// <summary>This PC's 128x128 photo (perfil\foto.jpg), or null.</summary>
	public byte[]? OwnPhoto
	{
		get
		{
			try
			{
				string file = Path.Combine(_photoDir, "foto.jpg");
				return File.Exists(file) ? File.ReadAllBytes(file) : null;
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				return null;
			}
		}
	}

	/// <summary>Keeps the picture exactly as chosen (perfil\foto-original.ext).</summary>
	public void KeepOriginal(byte[] data, string extension)
	{
		try
		{
			Directory.CreateDirectory(_photoDir);
			foreach (string old in Directory.GetFiles(_photoDir, "foto-original.*"))
			{
				File.Delete(old);
			}
			string ext = extension.Length is > 1 and <= 6 && extension.StartsWith('.') ? extension.ToLowerInvariant() : ".jpg";
			File.WriteAllBytes(Path.Combine(_photoDir, "foto-original" + ext), data);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}

	private void WritePhoto(byte[] jpeg)
	{
		Directory.CreateDirectory(_photoDir);
		string file = Path.Combine(_photoDir, "foto.jpg");
		File.WriteAllBytes(file + ".tmp", jpeg);
		File.Move(file + ".tmp", file, overwrite: true);
	}

	/// <summary>
	/// The photo a card names: this PC's own, the local cache (perfil\fotos) or the server. Only bytes whose hash is the
	/// card's "ph" are returned (and cached), so a photo can't be swapped behind a valid card. For this PC's own profile
	/// with the photo kept here, the local photo.
	/// </summary>
	public Task<byte[]?> PhotoAsync(ProfileCard card)
	{
		ProfileCard? mine = Current;
		if (mine != null && card.Pid == mine.Pid && (PhotoOnlyHere || card.AvatarKind == "photo"))
		{
			byte[]? own = OwnPhoto;
			if (own != null && (PhotoOnlyHere || card.IsMyPhoto(own)))
			{
				return Task.FromResult<byte[]?>(own);
			}
		}
		if (card.PhotoHash == null)
		{
			return Task.FromResult<byte[]?>(null);
		}
		return _photoLoads.GetOrAdd(card.PhotoHash, _ => LoadPhotoAsync(card));
	}

	private async Task<byte[]?> LoadPhotoAsync(ProfileCard card)
	{
		string file = Path.Combine(_photoDir, "fotos", card.PhotoHash + ".jpg");
		try
		{
			if (File.Exists(file))
			{
				byte[] cached = await File.ReadAllBytesAsync(file);
				if (card.IsMyPhoto(cached))
				{
					return cached;
				}
			}
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
		try
		{
			JsonElement root = await RawCallAsync("photo", new Dictionary<string, object?> { ["h"] = card.PhotoHash }, default);
			string? b64 = root.TryGetProperty("photo", out JsonElement p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
			byte[]? data = b64 == null ? null : Convert.FromBase64String(b64);
			if (data == null || data.Length > 16 * 1024 || !card.IsMyPhoto(data))
			{
				_photoLoads.TryRemove(card.PhotoHash!, out _);
				return null;
			}
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			await File.WriteAllBytesAsync(file, data);
			return data;
		}
		catch (Exception ex) when (ex is ProfileException || ex is FormatException || ex is IOException || ex is UnauthorizedAccessException)
		{
			_photoLoads.TryRemove(card.PhotoHash!, out _);
			return null;
		}
	}

	private async Task<JsonElement> RawCallAsync(string action, Dictionary<string, object?> body, CancellationToken ct)
	{
		(string License, string Signature)? credentials = _beta.Credentials;
		if (credentials == null)
		{
			throw new ProfileException("license", "O perfil é para quem tem um convite válido neste computador.");
		}
		body["action"] = action;
		body["license"] = credentials.Value.License;
		body["signature"] = credentials.Value.Signature;
		try
		{
			using HttpResponseMessage response = await _http.PostAsJsonAsync(_beta.Server + "/api/profile", body, ct);
			JsonElement root = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).Clone();
			string status = root.TryGetProperty("status", out JsonElement s) ? (s.GetString() ?? "error") : "error";
			if (!response.IsSuccessStatusCode || status != "ok")
			{
				throw new ProfileException(status, root.TryGetProperty("message", out JsonElement m) ? (m.GetString() ?? "") : "");
			}
			return root;
		}
		catch (Exception ex) when (ex is HttpRequestException || ex is JsonException || ex is NotSupportedException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
		{
			throw new ProfileException("offline", "Sem conexão com o servidor do Audial.");
		}
	}

	public Task<ProfileCard?> DeleteAsync(CancellationToken ct = default) => CallAsync("delete", null, ct);

	private async Task<ProfileCard?> CallAsync(string action, Dictionary<string, object?>? data, CancellationToken ct)
	{
		(string License, string Signature)? credentials = _beta.Credentials;
		if (credentials == null)
		{
			throw new ProfileException("license", "O perfil é para quem tem um convite válido neste computador.");
		}
		Dictionary<string, object?> body = data ?? new Dictionary<string, object?>();
		body["action"] = action;
		body["license"] = credentials.Value.License;
		body["signature"] = credentials.Value.Signature;
		body["pk"] = PublicKey;
		HttpResponseMessage response;
		try
		{
			response = await _http.PostAsJsonAsync(_beta.Server + "/api/profile", body, ct);
		}
		catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
		{
			throw new ProfileException("offline", "Sem conexão com o servidor do Audial. Confira sua internet e tente de novo.");
		}
		using (response)
		{
			Answer? answer;
			try
			{
				answer = await response.Content.ReadFromJsonAsync<Answer>(Json, ct);
			}
			catch (Exception ex) when (ex is JsonException || ex is NotSupportedException)
			{
				throw new ProfileException("error", $"O servidor do Audial respondeu de um jeito inesperado (erro {(int)response.StatusCode}).");
			}
			if (answer == null || !response.IsSuccessStatusCode || answer.Status != "ok")
			{
				throw new ProfileException(answer?.Status ?? "error", string.IsNullOrEmpty(answer?.Message) ? "Algo deu errado. Tente de novo." : answer.Message);
			}
			ProfileCard? card = ProfileCard.Read(answer.Card, answer.Signature, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
			if (answer.Card != null && card == null)
			{
				throw new ProfileException("error", "O perfil recebido não tem uma assinatura válida do Audial.");
			}
			lock (_gate)
			{
				Badges = answer.Badges ?? Array.Empty<string>();
				_stored.Card = card?.Card;
				_stored.Signature = card?.Signature;
				Save();
			}
			Changed?.Invoke(this, EventArgs.Empty);
			return card != null && card.PublicKey == PublicKey ? card : null;
		}
	}

	private Stored Load()
	{
		try
		{
			if (File.Exists(_path))
			{
				byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(_path), Entropy, DataProtectionScope.CurrentUser);
				return JsonSerializer.Deserialize<Stored>(plain, Json) ?? new Stored();
			}
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException || ex is JsonException)
		{
		}
		return new Stored();
	}

	private void Save()
	{
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
			byte[] data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(_stored, Json), Entropy, DataProtectionScope.CurrentUser);
			string temp = _path + ".tmp";
			File.WriteAllBytes(temp, data);
			File.Move(temp, _path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException)
		{
		}
	}

	private sealed class Stored
	{
		public string? Key { get; set; }

		public string? Card { get; set; }

		public string? Signature { get; set; }

		public bool PhotoOnlyHere { get; set; }

		public bool FriendsCollapsed { get; set; }
	}

	private sealed class Answer
	{
		public string? Status { get; set; }

		public string? Message { get; set; }

		public string? Card { get; set; }

		public string? Signature { get; set; }

		public string[]? Badges { get; set; }
	}
}
