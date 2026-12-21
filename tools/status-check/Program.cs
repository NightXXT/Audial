// O conferidor da página de status do Audial.
//
//   dotnet run --project tools/status-check -- --out status.json [--previous anterior.json] [--avisos status/avisos.json]
//
// Faz o que o app faz e escreve status.json: geral ("ok", "instavel" ou "fora"), cada parte com o estado, o tempo e
// um detalhe curto, os avisos escritos à mão (status/avisos.json) e o histórico dos últimos 7 dias (de --previous).
// Sem segredos: só endereços públicos. GITHUB_TOKEN, se existir, só evita o limite de consultas do GitHub.

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using YoutubeExplode;
using YoutubeExplode.Videos.Streams;
using YtMusic.Core.Models;
using YtMusic.Services.Auth;
using YtMusic.Services.Library;

string? Arg(string name)
{
	int i = Array.IndexOf(args, name);
	return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

string outPath = Arg("--out") ?? "status.json";
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("AudialStatus/1.0 (+https://audial.com.br/status)");
string? token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");

var results = new List<Item>();
IReadOnlyList<Track> found = Array.Empty<Track>();

results.Add(await Check("busca", "Buscar músicas", "Search", async () =>
{
	var catalog = new YouTubeMusicLibraryProvider(http, new PublicMusicAuthProvider(), authenticate: false);
	SearchResults r = await catalog.SearchAsync("Alok", SearchKind.Tracks, CancellationToken.None);
	found = r.Tracks;
	return found.Count > 0 ? ("ok", $"{found.Count} músicas na busca", $"{found.Count} songs found") : ("fora", "a busca voltou vazia", "the search came back empty");
}));

results.Add(await Check("tocar", "Tocar músicas", "Playing songs", async () =>
{
	// três músicas, cada uma com até três conexões novas (como o app faz quando o YouTube recusa a primeira)
	string[] ids = found.Where(t => !t.IsLocal).Select(t => t.Id).Take(3).ToArray();
	if (ids.Length == 0)
	{
		ids = new[] { "kJQP7kiw5Fk", "JGwWNGJdvx8", "OPf0YbXqDm0" };
	}
	int ok = 0;
	var why = new List<string>();
	foreach (string id in ids)
	{
		string? error = null;
		for (int attempt = 0; attempt < 3; attempt++)
		{
			try
			{
				// a new HttpClient each time, like the app: YoutubeExplode's shared one keeps the identity YouTube refused
				using var connection = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
				var yt = new YoutubeClient(connection);
				StreamManifest manifest = await yt.Videos.Streams.GetManifestAsync(id);
				IStreamInfo audio = manifest.GetAudioOnlyStreams().OrderByDescending(s => s.Bitrate).First();
				using var request = new HttpRequestMessage(HttpMethod.Get, audio.Url);
				request.Headers.Range = new RangeHeaderValue(0, 65535);
				using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead);
				byte[] bytes = await response.Content.ReadAsByteArrayAsync();
				if (response.IsSuccessStatusCode && bytes.Length >= 16384)
				{
					ok++;
					error = null;
					break;
				}
				error = $"áudio HTTP {(int)response.StatusCode}";
			}
			catch (Exception ex)
			{
				error = Short(ex);
				await Task.Delay((attempt + 1) * 400);
			}
		}
		if (error != null)
		{
			why.Add(error);
		}
	}
	// O YouTube pede "prove que não é um robô" para servidores de datacenter, como os do GitHub, mesmo com tudo
	// funcionando na casa das pessoas. Dali isso não prova nada: "desconhecido", e nunca "fora" (num PC comum, prova).
	bool datacenter = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
	if (datacenter && ok == 0 && why.Any(w => w.Contains("not a bot", StringComparison.OrdinalIgnoreCase)))
	{
		return ("desconhecido", "o YouTube não deixa conferir daqui do servidor de testes", "YouTube doesn't allow this check from the test server");
	}
	string state = ok == ids.Length ? "ok" : ok > 0 ? "instavel" : "fora";
	string reason = why.Count > 0 ? " · " + why.Distinct().First() : "";
	return (state, $"{ok} de {ids.Length} músicas tocaram" + reason, $"{ok} of {ids.Length} songs played" + reason);
}));

results.Add(await Check("letras", "Letras", "Lyrics", async () =>
{
	using HttpResponseMessage r = await http.GetAsync("https://lrclib.net/api/search?q=Alok%20Hear%20Me%20Now");
	string body = await r.Content.ReadAsStringAsync();
	return r.IsSuccessStatusCode && body.TrimStart().StartsWith('[') ? ("ok", "lrclib respondeu", "lrclib answered") : ("instavel", $"lrclib HTTP {(int)r.StatusCode}", $"lrclib HTTP {(int)r.StatusCode}");
}));

results.Add(await Check("windows", "Atualizações do Windows", "Windows updates", async () =>
{
	JsonNode? r = await GitHub("https://api.github.com/repos/NightXXT/Audial/releases/latest");
	string? tag = r?["tag_name"]?.GetValue<string>();
	string[] assets = r?["assets"]?.AsArray().Select(a => a?["name"]?.GetValue<string>() ?? "").ToArray() ?? Array.Empty<string>();
	bool exe = assets.Contains("AudialSetup.exe"), sig = assets.Contains("AudialSetup.exe.sig");
	if (tag == null || !exe)
	{
		return ("fora", "o instalador não está na última versão", "the installer is missing from the latest release");
	}
	string v = tag.TrimStart('v');
	return sig ? ("ok", $"versão {v}", $"version {v}") : ("instavel", $"versão {v} sem a assinatura (o app não atualiza)", $"version {v} without its signature (the app won't update)");
}));

results.Add(await Check("android", "Android (APK)", "Android (APK)", async () =>
{
	JsonNode? r = await GitHub("https://api.github.com/repos/NightXXT/Audial/releases/tags/android");
	string name = r?["name"]?.GetValue<string>() ?? "";
	bool apk = r?["assets"]?.AsArray().Any(a => (a?["name"]?.GetValue<string>() ?? "").EndsWith(".apk", StringComparison.OrdinalIgnoreCase)) ?? false;
	string version = System.Text.RegularExpressions.Regex.Match(name, @"\d+\.\d+(\.\d+)?").Value;
	return apk ? ("ok", version.Length > 0 ? $"versão {version}" : "APK disponível", version.Length > 0 ? $"version {version}" : "APK available") : ("fora", "o APK não está na página de download", "the APK is missing from the download page");
}));

results.Add(await Check("site", "Site", "Website", async () =>
{
	using HttpResponseMessage r = await http.GetAsync("https://audial.com.br/");
	return r.IsSuccessStatusCode ? ("ok", "no ar", "online") : ("fora", $"HTTP {(int)r.StatusCode}", $"HTTP {(int)r.StatusCode}");
}));

// ---------- avisos e histórico ----------

DateTimeOffset now = DateTimeOffset.UtcNow;
JsonArray avisos = new JsonArray();
string? avisosPath = Arg("--avisos");
if (avisosPath != null && File.Exists(avisosPath))
{
	foreach (JsonNode? a in JsonNode.Parse(File.ReadAllText(avisosPath))?.AsArray() ?? new JsonArray())
	{
		if (a == null)
		{
			continue;
		}
		DateTimeOffset? fim = DateTimeOffset.TryParse(a["fim"]?.GetValue<string>(), out var f) ? f : null;
		// os que terminaram há mais de 7 dias saem da página
		if (fim == null || now - fim < TimeSpan.FromDays(7))
		{
			JsonNode copy = a.DeepClone();
			copy["ativo"] = fim == null || fim > now;
			avisos.Add(copy);
		}
	}
}

var history = new JsonObject();
string? previousPath = Arg("--previous");
JsonObject? previous = null;
if (previousPath != null && File.Exists(previousPath))
{
	try
	{
		previous = JsonNode.Parse(File.ReadAllText(previousPath)) as JsonObject;
	}
	catch (JsonException)
	{
	}
}
long cutoff = now.AddDays(-7).ToUnixTimeSeconds();
foreach (Item item in results)
{
	var list = new JsonArray();
	foreach (JsonNode? e in previous?["historico"]?[item.Id]?.AsArray() ?? new JsonArray())
	{
		if (e is JsonArray pair && pair.Count == 2 && pair[0]!.GetValue<long>() >= cutoff)
		{
			list.Add(pair.DeepClone());
		}
	}
	if (item.State != "desconhecido")
	{
		list.Add(new JsonArray(now.ToUnixTimeSeconds(), item.State));
	}
	history[item.Id] = list;
}

// Não deu para conferir agora, mas outra rodada (a do PC) conferiu há menos de 2 horas: vale o resultado dela.
for (int i = 0; i < results.Count; i++)
{
	Item item = results[i];
	if (item.State == "desconhecido" && history[item.Id] is JsonArray { Count: > 0 } h && h[^1] is JsonArray last
		&& now.ToUnixTimeSeconds() - last[0]!.GetValue<long>() < 2 * 3600)
	{
		string at = DateTimeOffset.FromUnixTimeSeconds(last[0]!.GetValue<long>()).ToOffset(TimeSpan.FromHours(-3)).ToString("HH:mm");
		results[i] = item with { State = last[1]!.GetValue<string>(), Detail = $"última conferência às {at}", DetailEn = $"last checked at {at} (Brasília time)" };
	}
}

int Rank(string s) => s switch { "fora" => 2, "instavel" => 1, _ => 0 };
string worst = results.Select(r => r.State).OrderByDescending(Rank).First();
foreach (JsonNode? a in avisos)
{
	if (a?["ativo"]?.GetValue<bool>() == true && a["nivel"]?.GetValue<string>() is string n && Rank(n) > Rank(worst))
	{
		worst = n;
	}
}

var status = new JsonObject
{
	["atualizado"] = now.ToString("o"),
	["geral"] = worst,
	["itens"] = new JsonArray(results.Select(r => (JsonNode)new JsonObject
	{
		["id"] = r.Id,
		["nome"] = r.Name,
		["nome_en"] = r.NameEn,
		["estado"] = r.State,
		["detalhe"] = r.Detail,
		["detalhe_en"] = r.DetailEn,
		["ms"] = r.Ms,
	}).ToArray()),
	["avisos"] = avisos,
	["historico"] = history,
};
var jsonOptions = new JsonSerializerOptions { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
File.WriteAllText(outPath, status.ToJsonString(jsonOptions));
// o arquivo do app: o mesmo sem o histórico (~1 KB em vez de ~40 KB), porque cada app aberto lê ele de hora em hora
string appPath = Arg("--out-app") ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outPath))!, "status-app.json");
var forApp = (JsonObject)status.DeepClone();
forApp.Remove("historico");
File.WriteAllText(appPath, forApp.ToJsonString(jsonOptions));
foreach (Item r in results)
{
	Console.WriteLine($"{r.State,-8} {r.Name,-24} {r.Ms,6} ms  {r.Detail}");
}
Console.WriteLine($"geral: {worst} -> {outPath}");
return 0;

async Task<Item> Check(string id, string name, string nameEn, Func<Task<(string State, string Detail, string DetailEn)>> run)
{
	var watch = Stopwatch.StartNew();
	try
	{
		Task<(string, string, string)> work = run();
		if (await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(90))) != work)
		{
			return new Item(id, name, nameEn, "fora", "não respondeu em 90 s", "no answer in 90 s", (int)watch.ElapsedMilliseconds);
		}
		var (state, detail, detailEn) = await work;
		return new Item(id, name, nameEn, state, detail, detailEn, (int)watch.ElapsedMilliseconds);
	}
	catch (Exception ex)
	{
		return new Item(id, name, nameEn, "fora", Short(ex), Short(ex), (int)watch.ElapsedMilliseconds);
	}
}

async Task<JsonNode?> GitHub(string url)
{
	using var request = new HttpRequestMessage(HttpMethod.Get, url);
	request.Headers.Accept.ParseAdd("application/vnd.github+json");
	if (!string.IsNullOrEmpty(token))
	{
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
	}
	using HttpResponseMessage r = await http.SendAsync(request);
	if (r.StatusCode == HttpStatusCode.NotFound)
	{
		return null;
	}
	r.EnsureSuccessStatusCode();
	return JsonNode.Parse(await r.Content.ReadAsStringAsync());
}

static string Short(Exception ex)
{
	string m = ex.Message.Split('\n')[0].Trim();
	// "Video 'X' is not available. Reason: Sign in to confirm you're not a bot." → só o motivo
	int reason = m.IndexOf("Reason:", StringComparison.Ordinal);
	if (reason >= 0)
	{
		m = m[(reason + 7)..].Trim();
	}
	return (ex.GetType().Name.Replace("Exception", "") + ": " + m).Trim()[..Math.Min(140, (ex.GetType().Name.Replace("Exception", "") + ": " + m).Trim().Length)];
}

record Item(string Id, string Name, string NameEn, string State, string Detail, string DetailEn, int Ms);
