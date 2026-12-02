using System;
using System.Security.Cryptography;
using System.Text.Json;

namespace YtMusic.Services.Updates;

public sealed record AppUpdate(Version Version, string Url, string Sha256, string SignatureUrl);

/// <summary>
/// Reads a GitHub release and checks the installer's signature. Every release carries AudialSetup.exe and
/// AudialSetup.exe.sig: "v2 &lt;version&gt; &lt;signature&gt;", an ECDSA P-256 signature of
/// "audial-update|v2|&lt;version&gt;|&lt;SHA-256&gt;" made with the project's private key, which never goes to GitHub. The
/// version is inside the signature, so an old signed installer can't be republished under a newer tag (a downgrade to
/// a version with known bugs). The app only runs an installer that one of the public keys below accepts, so whoever takes over
/// the GitHub account (or the release files) still can't push an update to the people using Audial.
/// Signing: tools\AudialSign (see installer\Audial.iss).
/// </summary>
public static class UpdateRelease
{
	public const string DownloadPrefix = "https://github.com/NightXXT/Audial/releases/download/";

	public const string InstallerName = "AudialSetup.exe";

	public const string SignatureName = "AudialSetup.exe.sig";

	public const int SignatureFileLimit = 1024;

	/// <summary>
	/// Public keys (SubjectPublicKeyInfo, base64) whose signatures are accepted. To replace the key, ship a version that
	/// lists both the old and the new one, sign with the new one from then on, and drop the old one later.
	/// </summary>
	private static readonly string[] PublicKeys = new string[1]
	{
		// created 2026-11-04; private key in Documents\Audial-backups\assinatura\audial-atualizacao.pem
		"MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEOzwjrvlwgup133MkW+G1qAcN+E2UH31Jj3Z1749gdiGIjGnAzZKCfXBgzu92kLgor/Idsvv/95OF1jq15qbGGg=="
	};

	public static Version Normalize(Version version)
	{
		return new Version(version.Major, version.Minor, Math.Max(version.Build, 0));
	}

	/// <summary>The update in a "latest release" answer, or null when it is not newer or lacks the installer, its digest or its signature.</summary>
	public static AppUpdate? Parse(JsonElement root, Version current)
	{
		string tag = root.GetProperty("tag_name").GetString() ?? "";
		if (!Version.TryParse(tag.TrimStart('v'), out Version? version) || Normalize(version) <= Normalize(current))
		{
			return null;
		}
		string? url = null;
		string? digest = null;
		string? signature = null;
		foreach (JsonElement asset in root.GetProperty("assets").EnumerateArray())
		{
			string name = asset.GetProperty("name").GetString() ?? "";
			string link = asset.GetProperty("browser_download_url").GetString() ?? "";
			if (!link.StartsWith(DownloadPrefix, StringComparison.Ordinal) || !link.EndsWith("/" + name, StringComparison.Ordinal))
			{
				continue;
			}
			if (name == InstallerName)
			{
				string value = asset.TryGetProperty("digest", out JsonElement d) ? (d.GetString() ?? "") : "";
				if (value.StartsWith("sha256:", StringComparison.Ordinal))
				{
					url = link;
					digest = value.Substring("sha256:".Length);
				}
			}
			else if (name == SignatureName)
			{
				signature = link;
			}
		}
		if (url == null || digest == null || signature == null)
		{
			return null;
		}
		return new AppUpdate(Normalize(version), url, digest, signature);
	}

	/// <summary>What is signed: the installer's SHA-256 and the version it is published as.</summary>
	public static byte[] Statement(ReadOnlySpan<byte> sha256, Version version)
	{
		return System.Text.Encoding.ASCII.GetBytes("audial-update|v2|" + Normalize(version) + "|" + Convert.ToHexString(sha256));
	}

	/// <summary>
	/// True when the signature file ("v2 &lt;version&gt; &lt;base64&gt;") is a valid signature of this SHA-256 AS this version
	/// by one of the project's keys. The old format (a signature of the hash alone) is no longer accepted.
	/// </summary>
	public static bool Verify(ReadOnlySpan<byte> sha256, Version version, string signatureText)
	{
		if (sha256.Length != 32 || PublicKeys.Length == 0)
		{
			return false;
		}
		string[] parts = signatureText.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if (parts.Length != 3 || parts[0] != "v2" || !Version.TryParse(parts[1], out Version? signedVersion) || Normalize(signedVersion) != Normalize(version))
		{
			return false;
		}
		byte[] signature;
		try
		{
			signature = Convert.FromBase64String(parts[2]);
		}
		catch (FormatException)
		{
			return false;
		}
		if (signature.Length != 64)
		{
			return false;
		}
		byte[] statement = Statement(sha256, version);
		foreach (string key in PublicKeys)
		{
			using ECDsa ecdsa = ECDsa.Create();
			ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
			if (ecdsa.KeySize == 256 && ecdsa.VerifyData(statement, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>The text of a signature file for this SHA-256 and version (used by tools\AudialSign).</summary>
	public static string Sign(ReadOnlySpan<byte> sha256, Version version, ECDsa privateKey)
	{
		byte[] signature = privateKey.SignData(Statement(sha256, version), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
		return "v2 " + Normalize(version) + " " + Convert.ToBase64String(signature) + "\n";
	}

	public static bool HasKeys => PublicKeys.Length > 0;
}
