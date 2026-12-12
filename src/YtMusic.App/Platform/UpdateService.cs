using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Services.Updates;

namespace YtMusic.App.Platform;

/// <summary>
/// Looks for a newer installer in the GitHub releases of the project. An installer only runs when its URL belongs to
/// this repository, its hash matches the digest published by GitHub and it carries a signature made with the project's
/// own key (see <see cref="UpdateRelease"/>), checked again right before it starts.
/// </summary>
public sealed class UpdateService
{
	private const string LatestRelease = "https://api.github.com/repos/NightXXT/Audial/releases/latest";

	private const long InstallerLimit = 512L * 1024 * 1024;

	private static readonly HttpClient Http = CreateClient();

	private string? _verifiedPath;

	private byte[]? _verifiedHash;

	public Version CurrentVersion { get; } = UpdateRelease.Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0));

	public bool IsInstalled => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

	private static HttpClient CreateClient()
	{
		HttpClient httpClient = new HttpClient
		{
			Timeout = TimeSpan.FromMinutes(10.0)
		};
		httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Audial");
		return httpClient;
	}

	public async Task<AppUpdate?> CheckAsync(CancellationToken ct)
	{
		// the installer of the last update (~100 MB) stays in the temp folder after it ran: an update downloads its own
		// copy again anyway, so whatever is there from an earlier run goes
		try
		{
			string old = Path.Combine(Path.GetTempPath(), "Audial-update", UpdateRelease.InstallerName);
			if (File.Exists(old) && DateTime.UtcNow - File.GetLastWriteTimeUtc(old) > TimeSpan.FromMinutes(10))
			{
				File.Delete(old);
			}
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
		using HttpResponseMessage response = await Http.GetAsync(LatestRelease, ct);
		if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
		{
			return null; // no published release (closed beta): nothing to update to
		}
		response.EnsureSuccessStatusCode();
		using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
		return UpdateRelease.Parse(document.RootElement, CurrentVersion);
	}

	public async Task<string> DownloadAsync(AppUpdate update, CancellationToken ct)
	{
		string signature = await DownloadSignatureAsync(update.SignatureUrl, ct);
		string folder = Path.Combine(Path.GetTempPath(), "Audial-update");
		Directory.CreateDirectory(folder);
		string path = Path.Combine(folder, UpdateRelease.InstallerName);
		_verifiedPath = null;
		_verifiedHash = null;
		using (HttpResponseMessage response = await Http.GetAsync(update.Url, HttpCompletionOption.ResponseHeadersRead, ct))
		{
			response.EnsureSuccessStatusCode();
			if (response.Content.Headers.ContentLength > InstallerLimit)
			{
				throw new InvalidDataException("O instalador publicado é grande demais.");
			}
			// the limit holds without a Content-Length too (a chunked answer): counted while it is written
			await using FileStream file = File.Create(path);
			await using Stream body = await response.Content.ReadAsStreamAsync(ct);
			byte[] buffer = new byte[81920];
			long total = 0;
			int read;
			while ((read = await body.ReadAsync(buffer, ct)) > 0)
			{
				total += read;
				if (total > InstallerLimit)
				{
					throw new InvalidDataException("O instalador publicado é grande demais.");
				}
				await file.WriteAsync(buffer.AsMemory(0, read), ct);
			}
		}
		byte[] hash;
		await using (FileStream file = File.OpenRead(path))
		{
			hash = await SHA256.HashDataAsync(file, ct);
		}
		if (!string.Equals(Convert.ToHexString(hash), update.Sha256, StringComparison.OrdinalIgnoreCase) || !UpdateRelease.Verify(hash, update.Version, signature))
		{
			File.Delete(path);
			throw new InvalidDataException("O instalador baixado não tem a assinatura do Audial.");
		}
		_verifiedPath = path;
		_verifiedHash = hash;
		return path;
	}

	private static async Task<string> DownloadSignatureAsync(string url, CancellationToken ct)
	{
		using HttpResponseMessage response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
		response.EnsureSuccessStatusCode();
		await using Stream stream = await response.Content.ReadAsStreamAsync(ct);
		byte[] buffer = new byte[UpdateRelease.SignatureFileLimit + 1];
		int total = 0;
		int read;
		while (total < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(total), ct)) > 0)
		{
			total += read;
		}
		if (total > UpdateRelease.SignatureFileLimit)
		{
			throw new InvalidDataException("A assinatura publicada não é válida.");
		}
		return Encoding.ASCII.GetString(buffer, 0, total);
	}

	/// <summary>
	/// Starts the installer that <see cref="DownloadAsync"/> checked. The file waited in the temp folder while the dialog
	/// was open, so it is hashed again and only runs if it is still the very file that was signed.
	/// </summary>
	public void StartInstaller(string path)
	{
		if (path != _verifiedPath || _verifiedHash == null)
		{
			throw new InvalidOperationException("Instalador não verificado.");
		}
		// kept open (others may only read it) from the hash until the installer has started, so nothing can swap the file
		// in between
		using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
		byte[] hash = SHA256.HashData(file);
		if (!CryptographicOperations.FixedTimeEquals(hash, _verifiedHash))
		{
			file.Dispose();
			File.Delete(path);
			throw new InvalidDataException("O instalador mudou depois de baixado.");
		}
		Process.Start(new ProcessStartInfo(path, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /FORCECLOSEAPPLICATIONS /RESTARTAPP")
		{
			UseShellExecute = true
		});
	}
}
