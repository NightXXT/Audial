using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Services.Together;

namespace YtMusic.Services.Beta;

/// <summary>
/// Gets short-lived TURN credentials from the Audial server (site/api/turn.js) for "Ouvir junto", so a room still
/// connects when one side's network blocks the direct path. Needs the beta license; without it, or offline, the rooms
/// simply stay direct-only. Credentials are kept until they get close to expiring.
/// </summary>
public sealed class RelayClient
{
	private static readonly TimeSpan Margin = TimeSpan.FromHours(2);

	private readonly BetaAccessService _beta;

	private readonly HttpClient _http = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(8)
	};

	private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

	private IReadOnlyList<RoomIceServer> _cached = Array.Empty<RoomIceServer>();

	private DateTime _expiresAt = DateTime.MinValue;

	private readonly Action<string>? _log;

	public RelayClient(BetaAccessService beta, Action<string>? log = null)
	{
		_beta = beta;
		_log = log;
		_http.DefaultRequestHeaders.UserAgent.ParseAdd("Audial");
	}

	public async Task<IReadOnlyList<RoomIceServer>> GetAsync(CancellationToken ct = default)
	{
		await _gate.WaitAsync(ct);
		try
		{
			if (_cached.Count > 0 && DateTime.UtcNow < _expiresAt - Margin)
			{
				return _cached;
			}
			(string License, string Signature)? credentials = _beta.Credentials;
			if (credentials == null)
			{
				return Array.Empty<RoomIceServer>();
			}
			try
			{
				using HttpResponseMessage response = await _http.PostAsJsonAsync(_beta.Server + "/api/turn", new Dictionary<string, string>
				{
					["license"] = credentials.Value.License,
					["signature"] = credentials.Value.Signature
				}, ct);
				if (!response.IsSuccessStatusCode)
				{
					Diag("relay: server answered " + (int)response.StatusCode);
					return _cached;
				}
				using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
				List<RoomIceServer> servers = new List<RoomIceServer>();
				foreach (JsonElement server in doc.RootElement.GetProperty("iceServers").EnumerateArray())
				{
					string? user = server.GetProperty("username").GetString();
					string? pass = server.GetProperty("credential").GetString();
					foreach (JsonElement url in server.GetProperty("urls").EnumerateArray())
					{
						string? u = url.GetString();
						if (!string.IsNullOrEmpty(u))
						{
							servers.Add(new RoomIceServer(u, user, pass));
						}
					}
				}
				int ttl = doc.RootElement.TryGetProperty("ttl", out JsonElement t) && t.TryGetInt32(out int v) ? v : 3600;
				_cached = servers;
				_expiresAt = DateTime.UtcNow.AddSeconds(ttl);
				Diag("relay: " + servers.Count + " TURN url(s)");
				return _cached;
			}
			catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is JsonException || ex is KeyNotFoundException || ex is InvalidOperationException)
			{
				Diag("relay: " + ex.GetType().Name);
				return _cached;
			}
		}
		finally
		{
			_gate.Release();
		}
	}

	private void Diag(string text)
	{
		_log?.Invoke("Room " + text);
	}
}
