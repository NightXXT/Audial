using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace YtMusic.Services.Beta;

/// <summary>The answer of the invite server, or why there is none.</summary>
/// <param name="Offline">True when the server could not be reached (or failed): the last license still counts.</param>
public sealed record BetaResult(bool Ok, string Status, string Message, bool Offline = false);

/// <summary>
/// Closed beta invites. The PC is activated once with a code (AUD-XXXX-XXXX) and the app checks it with the server on
/// startup and every few hours; offline it keeps going with the last signed license for up to 7 days.
/// Only the code and an anonymous id of the PC (a hash of the Windows MachineGuid) are sent.
/// The license, the code and the latest time seen live in beta.bin (DPAPI, this Windows user), next to settings.json,
/// which is never touched here: when access ends the app only goes back to the invite screen.
/// </summary>
public sealed class BetaAccessService
{
	/// <summary>
	/// Whether the app locks without a valid invite. ON since 2026-11-11 (server live, owner's PC activated with no expiry);
	/// In Debug builds AUDIAL_BETA_LOCK=1 turns it on for a test copy (and =0 off); release builds ignore the variable.
	/// </summary>
	public const bool LockByDefault = false; // OFF from 2026-11-25 while the invite database is over its quota: turn back ON after the move to Redis Cloud

	private const string DefaultServer = "https://audial.com.br";

	private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Audial.Beta.v1");

	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
	{
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
	};

	private readonly HttpClient _http;

	private readonly string _server;

	private readonly string _path;

	private readonly object _gate = new object();

	private Stored _stored;

	public BetaAccessService(string? server = null, string? dataDirectory = null)
	{
		_server = (server ?? Environment.GetEnvironmentVariable("AUDIAL_BETA_SERVER") ?? DefaultServer).TrimEnd('/');
		_path = Path.Combine(dataDirectory ?? AppPaths.DataDirectory, "beta.bin");
		_http = new HttpClient
		{
			Timeout = TimeSpan.FromSeconds(15)
		};
		_http.DefaultRequestHeaders.UserAgent.ParseAdd("Audial");
		_stored = Load();
		Machine = ComputeMachineId(_stored);
#if DEBUG
		// Debug builds only: in a release build anyone could turn the lock off with this variable
		LockEnabled = Environment.GetEnvironmentVariable("AUDIAL_BETA_LOCK") switch
		{
			"1" => true,
			"0" => false,
			_ => LockByDefault
		};
#else
		LockEnabled = LockByDefault;
#endif
	}

	public bool LockEnabled { get; }

	/// <summary>Anonymous id of this PC: 32 characters of a SHA-256 of the Windows MachineGuid.</summary>
	public string Machine { get; }

	public string? Code => _stored.Code;

	/// <summary>The server the app talks to (audial.com.br, or AUDIAL_BETA_SERVER for a test copy).</summary>
	public string Server => _server;

	/// <summary>The saved license and its signature while access is valid: what proves who we are to the community.</summary>
	public (string License, string Signature)? Credentials
	{
		get
		{
			lock (_gate)
			{
				return Current.IsValid && _stored.License != null && _stored.Signature != null ? (_stored.License, _stored.Signature) : null;
			}
		}
	}

	/// <summary>What the server said the last time it refused (cancelled, expired…), for the invite screen.</summary>
	public string? LastMessage => _stored.Message;

	public event EventHandler? Changed;

	/// <summary>Access right now, from the saved license only (no network).</summary>
	public BetaState Current
	{
		get
		{
			lock (_gate)
			{
				long now = Now();
				if (now > _stored.LastSeen + 3600)
				{
					_stored.LastSeen = now;
					Save();
				}
				return BetaLicense.Evaluate(BetaLicense.Read(_stored.License, _stored.Signature), Machine, now, _stored.Revoked);
			}
		}
	}

	/// <summary>The latest time this PC has seen: its clock, the last save and the server's time on the license.</summary>
	private long Now()
	{
		long clock = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		long issued = BetaLicense.Read(_stored.License, _stored.Signature)?.IssuedAt ?? 0;
		return Math.Max(clock, Math.Max(_stored.LastSeen, issued));
	}

	public Task<BetaResult> ActivateAsync(string typed, CancellationToken ct = default)
	{
		string? code = BetaLicense.NormalizeCode(typed);
		if (code == null)
		{
			return Task.FromResult(new BetaResult(false, "invalid", "Esse código não parece um convite do Audial. Ele tem o formato AUD-XXXX-XXXX."));
		}
		return CallAsync("activate", code, ct);
	}

	/// <summary>Asks the server for a fresh license with the saved code. Without a code there is nothing to check.</summary>
	public Task<BetaResult> RefreshAsync(CancellationToken ct = default)
	{
		string? code = _stored.Code;
		return code == null
			? Task.FromResult(new BetaResult(false, "nocode", "Nenhum convite ativado neste computador."))
			: CallAsync("check", code, ct);
	}

	private async Task<BetaResult> CallAsync(string endpoint, string code, CancellationToken ct)
	{
		Answer? answer;
		int status;
		try
		{
			using HttpResponseMessage response = await _http.PostAsJsonAsync(_server + "/api/" + endpoint, new { code, machine = Machine }, ct);
			status = (int)response.StatusCode;
			try
			{
				answer = await response.Content.ReadFromJsonAsync<Answer>(ct);
			}
			catch (Exception ex) when (ex is JsonException || ex is NotSupportedException)
			{
				answer = null;
			}
		}
		catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
		{
			return new BetaResult(false, "offline", "Sem conexão com o servidor do Audial. Confira sua internet e tente de novo.", Offline: true);
		}
		if (status == 200 && answer?.Status == "ok")
		{
			BetaLicenseInfo? info = BetaLicense.Read(answer.License, answer.Signature);
			if (info == null || info.Machine != Machine || info.Code != code)
			{
				return new BetaResult(false, "signature", "A resposta do servidor não tem uma licença válida.", Offline: true);
			}
			lock (_gate)
			{
				_stored = new Stored
				{
					Code = code,
					License = answer.License,
					Signature = answer.Signature,
					// the server's clock wins: fixes a PC clock that ran ahead, and one turned back gains nothing
					LastSeen = info.IssuedAt,
					Machine = _stored.Machine
				};
				Save();
			}
			Changed?.Invoke(this, EventArgs.Empty);
			return new BetaResult(true, "ok", "");
		}
		string message = answer?.Message ?? "O servidor do Audial não respondeu direito (erro " + status + "). Tente de novo mais tarde.";
		string kind = answer?.Status ?? "error";
		// the server knows this invite and refuses it: the saved license stops counting (activation errors only
		// concern the code that was typed, so they don't touch what is saved)
		if (endpoint == "check" && kind is "expired" or "cancelled" or "unregistered" or "unknown")
		{
			lock (_gate)
			{
				_stored.Revoked = true;
				_stored.Message = message;
				Save();
			}
			Changed?.Invoke(this, EventArgs.Empty);
			return new BetaResult(false, kind, message);
		}
		return new BetaResult(false, kind, message, Offline: status == 429 || status >= 500);
	}

	// ---------- storage ----------

	private sealed class Stored
	{
		public string? Code { get; set; }

		public string? License { get; set; }

		public string? Signature { get; set; }

		public long LastSeen { get; set; }

		public bool Revoked { get; set; }

		public string? Message { get; set; }

		/// <summary>Random id used only when the MachineGuid can't be read.</summary>
		public string? Machine { get; set; }
	}

	private sealed class Answer
	{
		[JsonPropertyName("status")]
		public string? Status { get; set; }

		[JsonPropertyName("message")]
		public string? Message { get; set; }

		[JsonPropertyName("license")]
		public string? License { get; set; }

		[JsonPropertyName("signature")]
		public string? Signature { get; set; }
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
		catch (Exception ex) when (ex is IOException || ex is CryptographicException || ex is JsonException || ex is UnauthorizedAccessException)
		{
		}
		return new Stored();
	}

	private void Save()
	{
		try
		{
			byte[] data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(_stored, Json), Entropy, DataProtectionScope.CurrentUser);
			string temp = _path + ".tmp";
			File.WriteAllBytes(temp, data);
			File.Move(temp, _path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException || ex is CryptographicException || ex is UnauthorizedAccessException)
		{
		}
	}

	private string ComputeMachineId(Stored stored)
	{
		string? guid = null;
		try
		{
			using RegistryKey hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
			using RegistryKey? key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
			guid = key?.GetValue("MachineGuid") as string;
		}
		catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException || ex is PlatformNotSupportedException)
		{
		}
		if (string.IsNullOrWhiteSpace(guid))
		{
			if (stored.Machine == null)
			{
				stored.Machine = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
				lock (_gate)
				{
					Save();
				}
			}
			guid = stored.Machine;
		}
		byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes("audial-beta-v1|" + guid.Trim().ToLowerInvariant()));
		return Convert.ToBase64String(hash).TrimEnd('=').Replace('+', '-').Replace('/', '_').Substring(0, 32);
	}
}
