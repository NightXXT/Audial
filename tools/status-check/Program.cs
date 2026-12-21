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
using System.Text.RegularExpressions;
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

// Se muita gente está reclamando do YouTube Music, pelo Detector404 (detector404.com.br): a página pública deles, que o
// robots.txt libera, traz o resultado em JSON-LD. É a mesma leitura que um visitante faz, duas vezes por hora, com o
// nosso nome no User-Agent e o link da fonte na página. (Tocar uma música de verdade não dá para conferir daqui: o
// YouTube recusa os servidores do GitHub.) Se a página mudar ou não abrir, é "desconhecido", nunca "fora".
const string DetectorUrl = "https://detector404.com.br/youtubemusic";
results.Add(await Check("youtube", "YouTube Music", "YouTube Music", async () =>
{
	(string, string, string) unknown = ("desconhecido", "não deu para ler o Detector404 agora", "couldn't read Detector404 right now");
	try
	{
		string html = await http.GetStringAsync(DetectorUrl);
		JsonObject? data = Regex.Matches(html, @"<script[^>]*application/ld\+json[^>]*>(.*?)</script>", RegexOptions.Singleline)
			.Select(m => FindDataset(JsonNode.Parse(m.Groups[1].Value))).FirstOrDefault(d => d != null);
		bool? down = Flag(data, "network_unavailable"), complaints = Flag(data, "high_complaint_volume");
		if (down == null || complaints == null
			|| !DateTime.TryParse(data!["dateModified"]?.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture, out DateTime day) || (DateTime.UtcNow.Date - day.Date).TotalDays > 1)
		{
			return unknown;
		}
		return (down.Value, complaints.Value) switch
		{
			(true, true) => ("fora", "fora do ar e com muita gente reclamando", "down, with many people reporting problems"),
			(true, false) => ("instavel", "com falha de conexão em algumas cidades", "connection failures in some cities"),
			(false, true) => ("instavel", "muita gente reclamando agora", "many people reporting problems now"),
			_ => ("ok", "ninguém reclamando em peso", "no unusual reports"),
		};
	}
	catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
	{
		return unknown;
	}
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
	string version = Regex.Match(name, @"\d+\.\d+(\.\d+)?").Value;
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
		["fonte"] = r.Id == "youtube" ? "Detector404" : null,
		["fonte_url"] = r.Id == "youtube" ? DetectorUrl : null,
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

static JsonObject? FindDataset(JsonNode? node) => node switch
{
	JsonObject o when o["@type"] is JsonValue t && t.TryGetValue(out string? type) && type == "Dataset" => o,
	JsonObject o => o.Select(p => FindDataset(p.Value)).FirstOrDefault(d => d != null),
	JsonArray a => a.Select(FindDataset).FirstOrDefault(d => d != null),
	_ => null,
};

static bool? Flag(JsonObject? data, string id) =>
	(data?["variableMeasured"] as JsonArray)?.FirstOrDefault(v => v?["propertyID"]?.GetValue<string>() == id)?["value"] is JsonValue v && v.TryGetValue(out bool b) ? b : null;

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
