using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Localization;
using YtMusic.Core.Playback;
using YtMusic.Presentation.ViewModels;

namespace YtMusic.App.Platform;

/// <summary>
/// The status of audial.com.br/status inside the app: the same status.json the page reads (published every 30 minutes
/// by tools/status-check on GitHub, without the history: about 1 KB). Read when the app opens, every hour while it is open, when Settings opens,
/// and when a track fails to play: then the error says whether it is YouTube, not the person's PC. One small file
/// from GitHub (the same host as the updates); nothing about the person is sent. Not in "Mesa de som e DJ" (Audial
/// Producer) for now.
/// </summary>
public sealed class AudialStatus : IDisposable
{
	public const string PageUrl = "https://audial.com.br/status";

	/// <summary>AUDIAL_STATUS_URL points a test copy at another file (a local server).</summary>
	private static readonly string JsonUrl = Environment.GetEnvironmentVariable("AUDIAL_STATUS_URL") is { Length: > 0 } test ? test : "https://raw.githubusercontent.com/NightXXT/Audial/status/status-app.json";

	private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

	private readonly ShellViewModel _shell;

	private readonly IUiDispatcher _ui;

	private Timer? _timer;

	private DateTime _readAt = DateTime.MinValue;

	private int _reading;

	public AudialStatus(PlaybackCoordinator playback, ShellViewModel shell, IUiDispatcher ui)
	{
		_shell = shell;
		_ui = ui;
		playback.PlaybackError += OnPlaybackError;
	}

	/// <summary>"ok", "instavel", "fora", or null before the first read (or when GitHub didn't answer).</summary>
	public string? Overall { get; private set; }

	/// <summary>The state of "Tocar músicas".</summary>
	public string? Playing { get; private set; }

	/// <summary>The title of the newest active notice written by hand, if any.</summary>
	public string? Notice { get; private set; }

	public DateTimeOffset? CheckedAt { get; private set; }

	/// <summary>The last read failed (no internet, or GitHub didn't answer).</summary>
	public bool Unreachable { get; private set; }

	public event EventHandler? Changed;

	public void Start()
	{
		_timer ??= new Timer(_ => _ = RefreshAsync(), null, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(60));
	}

	/// <summary>Reads status.json again, unless it was read less than <paramref name="maxAge"/> ago.</summary>
	public async Task RefreshAsync(TimeSpan? maxAge = null)
	{
		if (DateTime.UtcNow - _readAt < (maxAge ?? TimeSpan.FromMinutes(2)) || Interlocked.Exchange(ref _reading, 1) == 1)
		{
			return;
		}
		try
		{
			string json = await Http.GetStringAsync(JsonUrl + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 120);
			using JsonDocument doc = JsonDocument.Parse(json);
			JsonElement root = doc.RootElement;
			Overall = root.TryGetProperty("geral", out JsonElement g) ? g.GetString() : null;
			Playing = null;
			if (root.TryGetProperty("itens", out JsonElement items))
			{
				foreach (JsonElement item in items.EnumerateArray())
				{
					if (item.TryGetProperty("id", out JsonElement id) && id.GetString() == "tocar")
					{
						Playing = item.GetProperty("estado").GetString();
					}
				}
			}
			Notice = null;
			bool en = L.English;
			if (root.TryGetProperty("avisos", out JsonElement notices))
			{
				foreach (JsonElement n in notices.EnumerateArray())
				{
					if (n.TryGetProperty("ativo", out JsonElement active) && active.ValueKind == JsonValueKind.True)
					{
						string? title = en && n.TryGetProperty("titulo_en", out JsonElement te) ? te.GetString() : null;
						Notice = title ?? (n.TryGetProperty("titulo", out JsonElement t) ? t.GetString() : null);
					}
				}
			}
			CheckedAt = root.TryGetProperty("atualizado", out JsonElement at) && DateTimeOffset.TryParse(at.GetString(), out DateTimeOffset when) ? when : null;
			_readAt = DateTime.UtcNow;
			Unreachable = false;
			App.Diagnose($"Audial status: {Overall}, tocar {Playing}{(Notice != null ? ", aviso: " + Notice : "")}");
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			Unreachable = true;
			App.Diagnose("Audial status could not be read: " + ex.GetType().Name);
		}
		finally
		{
			Interlocked.Exchange(ref _reading, 0);
		}
		_ui.Post(() => Changed?.Invoke(this, EventArgs.Empty));
	}

	/// <summary>One line for Settings: "Tudo funcionando", "O YouTube está instável agora"… or null if unknown.</summary>
	public string? Summary()
	{
		// an old result says nothing about now (the checker runs every 30 minutes)
		if (Overall == null || CheckedAt is DateTimeOffset seen && DateTimeOffset.UtcNow - seen > TimeSpan.FromHours(2))
		{
			return null;
		}
		string line = Notice ?? Overall switch
		{
			// "desconhecido": GitHub's servers can't check the playing part (YouTube refuses them), so don't promise it
			"ok" => Playing is "desconhecido" ? L.T("Nenhum problema conhecido") : L.T("Tudo funcionando"),
			"fora" => Playing is "fora" ? L.T("O YouTube não está deixando tocar músicas agora") : L.T("Uma parte do Audial está fora do ar"),
			_ => Playing is "instavel" or "fora" ? L.T("O YouTube está instável agora: algumas músicas podem demorar") : L.T("Algumas coisas estão instáveis"),
		};
		return CheckedAt is DateTimeOffset at ? L.F("{0} (conferido às {1:HH:mm})", line, at.ToLocalTime()) : line;
	}

	/// <summary>A track failed: if the status says YouTube is having trouble, the error says so (it isn't the PC).</summary>
	internal void OnPlaybackError(object? sender, string message)
	{
		_ = Task.Run(async delegate
		{
			await RefreshAsync(TimeSpan.FromMinutes(2));
			if (Summary() == null || (Notice == null && Playing is not ("instavel" or "fora")))
			{
				return;
			}
			string hint = Notice != null
				? L.F("Aviso do Audial: {0}. Não é problema no seu PC.", Notice.TrimEnd('.'))
				: L.T("O YouTube está instável agora, não é problema no seu PC. Mais em audial.com.br/status.");
			_ui.Post(delegate
			{
				// only if that error is still the one on screen
				if (_shell.StatusMessage == message)
				{
					_shell.StatusMessage = message + " " + hint;
				}
			});
		});
	}

	/// <summary>--status-test (AUDIAL_DIAGNOSTICS, AUDIAL_STATUS_URL): reads the file, then a made-up playback error.</summary>
	internal async Task RunTestAsync()
	{
		try
		{
			_readAt = DateTime.MinValue;
			await RefreshAsync();
			App.Diagnose($"STATUS TEST summary: {Summary() ?? "(none)"}");
			if (Overall == null)
			{
				throw new InvalidOperationException("status not read");
			}
			const string error = "Não foi possível reproduzir o áudio desta faixa.";
			_ui.Post(() => _shell.StatusMessage = error);
			await Task.Delay(300);
			OnPlaybackError(this, error);
			DateTime until = DateTime.UtcNow.AddSeconds(10);
			string? shown = null;
			while (DateTime.UtcNow < until)
			{
				await Task.Delay(250);
				var done = new TaskCompletionSource<string>();
				_ui.Post(() => done.TrySetResult(_shell.StatusMessage));
				shown = await done.Task;
				if (shown != error)
				{
					break;
				}
			}
			App.Diagnose($"STATUS TEST error shown: {shown}");
			bool expectHint = Notice != null || Playing is "instavel" or "fora";
			App.Diagnose(expectHint == (shown != error) ? "STATUS TEST PASS" : "STATUS TEST FAIL hint");
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("STATUS TEST FAIL " + ex.Message);
		}
	}

	public void Dispose()
	{
		_timer?.Dispose();
		_timer = null;
	}
}
