using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace YtMusic.Services.Beta;

/// <summary>What a license says. Times are Unix seconds from the server's clock.</summary>
/// <param name="Until">When the app must have talked to the server again (7 days offline at most, never past the end).</param>
/// <param name="ExpiresAt">End of the invite; null when it has no limit.</param>
public sealed record BetaLicenseInfo(string Code, string Machine, string Badge, long IssuedAt, long Until, long? ExpiresAt)
{
	public bool IsSupporter => Badge == "apoiador";
}

public enum BetaAccess
{
	/// <summary>No license for this PC (never activated, or the server dropped it).</summary>
	Missing,
	Valid,
	/// <summary>The invite's term is over.</summary>
	Expired,
	/// <summary>The license is fine but more than 7 days passed without reaching the server.</summary>
	NeedsCheck,
	/// <summary>The server said the invite was cancelled or this PC was removed from it.</summary>
	Revoked
}

public sealed record BetaState(BetaAccess Access, BetaLicenseInfo? License, int? DaysLeft)
{
	public bool IsValid => Access == BetaAccess.Valid;

	/// <summary>"Beta · 12 dias restantes", "Beta · sem prazo"…</summary>
	public string Summary => License == null ? "Sem convite ativado" : Access switch
	{
		BetaAccess.Valid => DaysLeft switch
		{
			null => "Beta · sem prazo",
			1 => "Beta · 1 dia restante",
			_ => $"Beta · {DaysLeft} dias restantes"
		},
		BetaAccess.Expired => "Beta · o período de teste terminou",
		BetaAccess.NeedsCheck => "Beta · conecte à internet para conferir o convite",
		_ => "Beta · convite inválido"
	};
}

/// <summary>
/// The license the invite server (site/api on Vercel) hands out: base64 of a small JSON plus an ECDSA P-256 / SHA-256
/// signature of those bytes (IEEE P1363). The private key is only a secret of the Vercel project; the app holds the
/// public half below. Same scheme as the installer signature (tools\AudialSign), with a key of its own.
/// </summary>
public static class BetaLicense
{
	public const long Day = 86400;

	// created 2026-11-11 (2nd key; the first was replaced before use); private key in Documents\Audial-backups\assinatura\audial-licenca.pem and in Vercel (AUDIAL_LICENSE_KEY)
	private const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEbVtJrGBUX9WyYW9yo4I3v95Vyie4rz62nFS3+NKH5rxVBecE0flUM6UAJCgM/wsOl38xXuNLBijQMpp2l0oc+w==";

	/// <summary>True when <paramref name="signature"/> (IEEE P1363, 64 bytes) is the server's over exactly <paramref name="data"/>.</summary>
	internal static bool Verify(byte[] data, byte[] signature)
	{
		if (signature.Length != 64)
		{
			return false;
		}
		using ECDsa key = ECDsa.Create();
		key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
		return key.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
	}

	/// <summary>The license's contents when the signature is ours and the JSON is well formed; otherwise null.</summary>
	public static BetaLicenseInfo? Read(string? license, string? signature)
	{
		if (string.IsNullOrEmpty(license) || string.IsNullOrEmpty(signature) || license.Length > 4096 || signature.Length > 256)
		{
			return null;
		}
		byte[] data;
		byte[] sig;
		try
		{
			data = Convert.FromBase64String(license);
			sig = Convert.FromBase64String(signature);
		}
		catch (FormatException)
		{
			return null;
		}
		if (sig.Length != 64)
		{
			return null;
		}
		using (ECDsa key = ECDsa.Create())
		{
			key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
			if (!key.VerifyData(data, sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
			{
				return null;
			}
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(Encoding.UTF8.GetString(data));
			JsonElement root = doc.RootElement;
			if (root.GetProperty("v").GetInt32() != 1)
			{
				return null;
			}
			JsonElement exp = root.GetProperty("exp");
			return new BetaLicenseInfo(
				root.GetProperty("code").GetString() ?? "",
				root.GetProperty("mid").GetString() ?? "",
				root.GetProperty("badge").GetString() ?? "beta",
				root.GetProperty("iat").GetInt64(),
				root.GetProperty("until").GetInt64(),
				exp.ValueKind == JsonValueKind.Null ? null : exp.GetInt64());
		}
		catch (Exception ex) when (ex is JsonException || ex is KeyNotFoundException || ex is InvalidOperationException || ex is FormatException)
		{
			return null;
		}
	}

	/// <summary>
	/// Decides access at <paramref name="now"/>, which the caller passes as the latest time it has ever seen (its own
	/// clock, the last time it saved and the license's issue time, whichever is later), so turning the PC clock back
	/// never buys more days.
	/// </summary>
	public static BetaState Evaluate(BetaLicenseInfo? license, string machine, long now, bool revoked = false)
	{
		if (license == null || license.Machine != machine)
		{
			return new BetaState(BetaAccess.Missing, null, null);
		}
		if (revoked)
		{
			return new BetaState(BetaAccess.Revoked, license, null);
		}
		int? left = license.ExpiresAt is long end ? (int)Math.Max(0, (end - now + Day - 1) / Day) : null;
		if (license.ExpiresAt is long expires && now >= expires)
		{
			return new BetaState(BetaAccess.Expired, license, 0);
		}
		if (now >= license.Until)
		{
			return new BetaState(BetaAccess.NeedsCheck, license, left);
		}
		return new BetaState(BetaAccess.Valid, license, left);
	}

	/// <summary>"AUD-7K2M-9XQP" from whatever was typed (spaces, lowercase, without dashes); null when it can't be one.</summary>
	public static string? NormalizeCode(string? text)
	{
		StringBuilder sb = new StringBuilder();
		foreach (char c in text ?? "")
		{
			if (char.IsAsciiLetterOrDigit(c))
			{
				sb.Append(char.ToUpperInvariant(c));
			}
		}
		string raw = sb.ToString();
		if (raw.StartsWith("AUD", StringComparison.Ordinal))
		{
			raw = raw.Substring(3);
		}
		if (raw.Length != 8)
		{
			return null;
		}
		foreach (char c in raw)
		{
			if (!"23456789ABCDEFGHJKMNPQRSTVWXYZ".Contains(c))
			{
				return null;
			}
		}
		return "AUD-" + raw.Substring(0, 4) + "-" + raw.Substring(4);
	}
}
