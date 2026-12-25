using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;
using YtMusic.Core.Models;
using YtMusic.Services.Import;
using YtMusic.Services.Library;
using YtMusic.Core.Localization;

namespace YtMusic.App.Views;

/// <summary>
/// The search behind "Importar do Spotify", kept apart from the page so it goes on while the person listens to
/// something else or opens other pages (the page used to stop it when it was left). One import at a time; the page
/// shows it while it runs and its result when it ends, and the sidebar shows "Importando…" in the meantime.
/// Everything here runs on the UI thread (the progress reports come back to it), so the page and the sidebar read it
/// directly and listen to <see cref="Changed"/>.
/// </summary>
public sealed class SpotifyImportJob
{
	public enum JobState { Running, Finished }

	/// <summary>The import going on or waiting to be reviewed; null when there is none.</summary>
	public static SpotifyImportJob? Current { get; private set; }

	/// <summary>Raised on the UI thread when an import starts, moves, ends or is cleared.</summary>
	public static event EventHandler? Changed;

	private readonly CancellationTokenSource _cts = new CancellationTokenSource();

	private readonly TaskCompletionSource _done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

	public IReadOnlyList<ImportedPlaylist> Playlists { get; }

	public int Total { get; }

	public int Done { get; private set; }

	public int Found { get; private set; }

	public int Maybe { get; private set; }

	public int Missing { get; private set; }

	/// <summary>The playlist being searched, with its position when there are several.</summary>
	public string Which { get; private set; } = "";

	public JobState State { get; private set; } = JobState.Running;

	public bool Cancelled => _cts.IsCancellationRequested;

	/// <summary>YouTube stopped answering searches before the end.</summary>
	public bool Refused { get; private set; }

	public List<SpotifyImportPage.PlaylistResult> Results { get; } = new List<SpotifyImportPage.PlaylistResult>();

	public Task Completion => _done.Task;

	private SpotifyImportJob(IReadOnlyList<ImportedPlaylist> playlists)
	{
		Playlists = playlists;
		Total = playlists.Sum((ImportedPlaylist p) => p.Tracks.Count);
	}

	/// <summary>Starts an import (call on the UI thread); one that is still running is cancelled first.</summary>
	public static SpotifyImportJob Start(IReadOnlyList<ImportedPlaylist> playlists)
	{
		Current?._cts.Cancel();
		SpotifyImportJob job = new SpotifyImportJob(playlists);
		Current = job;
		Raise();
		_ = job.RunAsync();
		return job;
	}

	/// <summary>Forgets the finished import (saved, or set aside for another file).</summary>
	public static void Clear()
	{
		if (Current != null)
		{
			Current._cts.Cancel();
			Current = null;
			Raise();
		}
	}

	public void Cancel()
	{
		_cts.Cancel();
	}

	private static void Raise()
	{
		Changed?.Invoke(null, EventArgs.Empty);
	}

	private async Task RunAsync()
	{
		YouTubeMusicLibraryProvider music = App.GetService<YouTubeMusicLibraryProvider>();
		PlaylistImporter importer = new PlaylistImporter(async (string q, CancellationToken ct) => (await music.SearchAsync(q, SearchKind.Tracks, ct)).Tracks, music.GetTrackAsync);
		int offset = 0;
		try
		{
			foreach (ImportedPlaylist p in Playlists)
			{
				Which = Playlists.Count > 1 ? L.F("{0} ({1} de {2})", p.Name, Results.Count + 1, Playlists.Count) : p.Name;
				int start = offset, f0 = Found, m0 = Maybe, x0 = Missing;
				Progress<ImportProgress> progress = new Progress<ImportProgress>((ImportProgress pr) =>
				{
					if (Current != this)
					{
						return;
					}
					Done = start + pr.Done;
					Found = f0 + pr.Found;
					Maybe = m0 + pr.Maybe;
					Missing = x0 + pr.Missing;
					Raise();
				});
				IReadOnlyList<TrackMatch> matches = await importer.MatchAsync(p.Tracks, progress, _cts.Token);
				Refused = importer.Refused;
				SpotifyImportPage.PlaylistResult r = new SpotifyImportPage.PlaylistResult
				{
					Source = p,
					Matches = matches,
					Choice = matches.Select((TrackMatch m) => m.Status == MatchStatus.Missing ? -1 : 0).ToArray()
				};
				Results.Add(r);
				offset += p.Tracks.Count;
				Done = offset;
				Found = f0 + r.Count(MatchStatus.Found);
				Maybe = m0 + r.Count(MatchStatus.Maybe);
				Missing = x0 + r.Count(MatchStatus.Missing);
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex) when (!(ex is OutOfMemoryException))
		{
			App.Diagnose("Spotify import failed: " + ex.GetType().Name);
		}
		State = JobState.Finished;
		if (Current == this && Results.Count == 0 && Cancelled)
		{
			Current = null; // cancelled before anything was found: nothing to review
		}
		_done.TrySetResult();
		if (Current == this || Current == null)
		{
			Raise();
		}
	}
}
