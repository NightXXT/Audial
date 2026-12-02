using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace YtMusic.Services.Beta;

public sealed class CommunityAuthor
{
	public string Nick { get; set; } = "";

	public string Badge { get; set; } = "beta";

	public bool Creator { get; set; }

	/// <summary>Signed profile of the author (see <see cref="ProfileCard"/>); null when they have none.</summary>
	public string? Card { get; set; }

	public string? Signature { get; set; }

	/// <summary>The author's profile, only when the server's signature checks out on this PC.</summary>
	public ProfileCard? Profile => ProfileCard.Read(Card, Signature, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
}

public sealed class CommunityMe
{
	public string? Nick { get; set; }

	public string Badge { get; set; } = "beta";

	public bool Creator { get; set; }
}

public sealed class CommunityNews
{
	public string Id { get; set; } = "";

	public string Title { get; set; } = "";

	public string Body { get; set; } = "";

	/// <summary>Stays on top of the newer ones (the welcome message, for example).</summary>
	public bool Pinned { get; set; }

	public long CreatedAt { get; set; }

	public CommunityAuthor Author { get; set; } = new CommunityAuthor();
}

public sealed class CommunityPoll
{
	public string Id { get; set; } = "";

	public string Question { get; set; } = "";

	public string[] Options { get; set; } = Array.Empty<string>();

	public int[] Counts { get; set; } = Array.Empty<int>();

	public int Total { get; set; }

	public int? MyVote { get; set; }

	public bool Closed { get; set; }

	public long CreatedAt { get; set; }
}

public sealed class CommunityIdea
{
	public string Id { get; set; } = "";

	/// <summary>"ideia" or "bug".</summary>
	public string Kind { get; set; } = "ideia";

	public string Title { get; set; } = "";

	public string Body { get; set; } = "";

	/// <summary>nova, analisando, planejada, feita or nao.</summary>
	public string Status { get; set; } = "nova";

	public int Votes { get; set; }

	public bool Voted { get; set; }

	public bool Mine { get; set; }

	public int Comments { get; set; }

	public long CreatedAt { get; set; }

	public CommunityAuthor Author { get; set; } = new CommunityAuthor();
}

public sealed class CommunityComment
{
	public string Id { get; set; } = "";

	public string Text { get; set; } = "";

	public long CreatedAt { get; set; }

	public bool Mine { get; set; }

	public CommunityAuthor Author { get; set; } = new CommunityAuthor();
}

public sealed class CommunityFeed
{
	public CommunityMe Me { get; set; } = new CommunityMe();

	public List<CommunityNews> News { get; set; } = new List<CommunityNews>();

	public List<CommunityPoll> Polls { get; set; } = new List<CommunityPoll>();

	public List<CommunityIdea> Ideas { get; set; } = new List<CommunityIdea>();
}

/// <summary>Why the server said no. Status "nick" = choose a nickname first; "license" = no valid invite; "offline".</summary>
public sealed class CommunityException : Exception
{
	public CommunityException(string status, string message, CommunityMe? me = null)
		: base(message)
	{
		Status = status;
		Me = me;
	}

	public string Status { get; }

	public CommunityMe? Me { get; }
}

/// <summary>
/// The closed beta community (site/api/community.js). Every call carries the license the app already has, so there is
/// no login: the server checks the signature, the invite and this PC.
/// </summary>
public sealed class CommunityClient
{
	public static readonly IReadOnlyList<(string Id, string Label)> Statuses = new (string, string)[5]
	{
		("nova", "Nova"),
		("analisando", "Analisando"),
		("planejada", "Planejada"),
		("feita", "Feita"),
		("nao", "Não vai rolar")
	};

	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

	private readonly BetaAccessService _beta;

	private readonly HttpClient _http = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(20)
	};

	public CommunityClient(BetaAccessService beta)
	{
		_beta = beta;
		_http.DefaultRequestHeaders.UserAgent.ParseAdd("Audial");
	}

	public static string StatusLabel(string id)
	{
		foreach ((string Id, string Label) s in Statuses)
		{
			if (s.Id == id)
			{
				return s.Label;
			}
		}
		return id;
	}

	public async Task<CommunityFeed> FeedAsync(CancellationToken ct = default)
	{
		return (await CallAsync("feed", null, ct)).Deserialize<CommunityFeed>(Json) ?? new CommunityFeed();
	}

	public async Task<CommunityMe> SetNickAsync(string nick, CancellationToken ct = default)
	{
		JsonElement root = await CallAsync("setNick", new Dictionary<string, object?> { ["nick"] = nick }, ct);
		return root.GetProperty("me").Deserialize<CommunityMe>(Json) ?? new CommunityMe();
	}

	public async Task<List<CommunityComment>> CommentsAsync(string ideaId, CancellationToken ct = default)
	{
		JsonElement root = await CallAsync("comments", new Dictionary<string, object?> { ["id"] = ideaId }, ct);
		return root.GetProperty("comments").Deserialize<List<CommunityComment>>(Json) ?? new List<CommunityComment>();
	}

	public Task CreateIdeaAsync(string kind, string title, string body) => Do("createIdea", ("kind", kind), ("title", title), ("body", body));

	public Task VoteAsync(string ideaId) => Do("vote", ("id", ideaId));

	public Task CommentAsync(string ideaId, string text) => Do("comment", ("id", ideaId), ("text", text));

	public Task DeleteCommentAsync(string ideaId, string commentId) => Do("deleteComment", ("id", ideaId), ("commentId", commentId));

	public Task DeleteIdeaAsync(string ideaId) => Do("deleteIdea", ("id", ideaId));

	public Task VotePollAsync(string pollId, int option) => Do("votePoll", ("id", pollId), ("option", option));

	public Task SetStatusAsync(string ideaId, string status) => Do("setStatus", ("id", ideaId), ("status", status));

	public Task PostNewsAsync(string title, string body, bool pinned = false) => Do("postNews", ("title", title), ("body", body), ("pinned", pinned));

	public Task PinNewsAsync(string id, bool pinned) => Do("pinNews", ("id", id), ("pinned", pinned));

	public Task DeleteNewsAsync(string id) => Do("deleteNews", ("id", id));

	public Task CreatePollAsync(string question, IEnumerable<string> options) => Do("createPoll", ("question", question), ("options", options));

	public Task ClosePollAsync(string id, bool closed = true) => Do("closePoll", ("id", id), ("closed", closed));

	public Task DeletePollAsync(string id) => Do("deletePoll", ("id", id));

	private Task Do(string action, params (string Key, object? Value)[] fields)
	{
		Dictionary<string, object?> data = new Dictionary<string, object?>();
		foreach ((string Key, object? Value) f in fields)
		{
			data[f.Key] = f.Value;
		}
		return CallAsync(action, data, default);
	}

	private async Task<JsonElement> CallAsync(string action, Dictionary<string, object?>? data, CancellationToken ct)
	{
		(string License, string Signature)? credentials = _beta.Credentials;
		if (credentials == null)
		{
			throw new CommunityException("license", "A Comunidade beta abre para quem tem um convite válido neste computador.");
		}
		(string license, string signature) = credentials.Value;
		Dictionary<string, object?> body = data ?? new Dictionary<string, object?>();
		body["action"] = action;
		body["license"] = license;
		body["signature"] = signature;
		HttpResponseMessage response;
		try
		{
			response = await _http.PostAsJsonAsync(_beta.Server + "/api/community", body, ct);
		}
		catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
		{
			throw new CommunityException("offline", "Sem conexão com o servidor do Audial. Confira sua internet e tente de novo.");
		}
		using (response)
		{
			JsonElement root;
			try
			{
				root = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).Clone();
			}
			catch (Exception ex) when (ex is JsonException || ex is NotSupportedException)
			{
				throw new CommunityException("error", $"O servidor do Audial respondeu de um jeito inesperado (erro {(int)response.StatusCode}).");
			}
			string status = root.TryGetProperty("status", out JsonElement s) ? (s.GetString() ?? "error") : "error";
			if (response.IsSuccessStatusCode && status == "ok")
			{
				return root;
			}
			string message = root.TryGetProperty("message", out JsonElement m) ? (m.GetString() ?? "") : "";
			CommunityMe? me = root.TryGetProperty("me", out JsonElement meJson) ? meJson.Deserialize<CommunityMe>(Json) : null;
			throw new CommunityException(status, string.IsNullOrEmpty(message) ? "Algo deu errado. Tente de novo." : message, me);
		}
	}
}
