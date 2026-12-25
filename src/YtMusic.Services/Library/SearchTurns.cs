using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using YtMusic.Core.Abstractions;

namespace YtMusic.Services.Library;

/// <summary>
/// Turns for the searches Audial makes on its own: the album cover or the audio version of a music video. YouTube
/// refuses every search from a network that asks for too many, the ones the person types included, so these are few:
/// one at a time, a handful an hour and none for hours after a refusal. The count is kept on disk: opening the app
/// again doesn't start it over. What they find is kept too (<see cref="KnownSongs"/>), so nothing is asked twice.
/// </summary>
public sealed class SearchTurns
{
	/// <summary>Covers of a list can wait; the song about to play uses what they leave of <see cref="PerHour"/>.</summary>
	public const int CoversPerHour = 12;

	public const int PerHour = 20;

	public const int PerDay = 80;

	private static readonly TimeSpan BetweenCovers = TimeSpan.FromSeconds(4);

	private static readonly TimeSpan BetweenSongs = TimeSpan.FromSeconds(1);

	private static readonly TimeSpan AfterRefusal = TimeSpan.FromHours(6);

	private sealed record Kept(long Refused, List<long> Asked);

	private readonly object _gate = new object();

	private readonly string _path;

	private readonly TimeProvider _time;

	private readonly List<long> _asked = new List<long>();

	private long _refused;

	public SearchTurns(string path, TimeProvider? time = null)
	{
		_path = path;
		_time = time ?? TimeProvider.System;
		try
		{
			if (File.Exists(path) && JsonSerializer.Deserialize<Kept>(File.ReadAllText(path)) is Kept kept)
			{
				_refused = kept.Refused;
				_asked.AddRange(kept.Asked ?? new List<long>());
			}
		}
		catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
		{
		}
	}

	private long Now => _time.GetUtcNow().ToUnixTimeMilliseconds();

	/// <summary>Waits for the turn of one search. False when there is none to give now: the caller goes without.</summary>
	/// <param name="playing">For the song about to play, not for the covers of a list.</param>
	public async Task<bool> TakeAsync(bool playing, CancellationToken ct)
	{
		while (true)
		{
			TimeSpan wait;
			lock (_gate)
			{
				long now = Now;
				// times ahead of the clock are from before it was set back
				_asked.RemoveAll((long at) => at > now || now - at > TimeSpan.FromDays(1).TotalMilliseconds);
				if (SearchPause.SecondsLeft > 0 || (_refused <= now && now - _refused < AfterRefusal.TotalMilliseconds)
					|| _asked.Count >= PerDay
					|| _asked.Count((long at) => now - at < TimeSpan.FromHours(1).TotalMilliseconds) >= (playing ? PerHour : CoversPerHour))
				{
					return false;
				}
				long last = _asked.Count > 0 ? _asked.Max() : 0;
				wait = TimeSpan.FromMilliseconds(last - now) + (playing ? BetweenSongs : BetweenCovers);
				if (wait <= TimeSpan.Zero)
				{
					_asked.Add(now);
					Save();
					return true;
				}
			}
			await Task.Delay(wait, _time, ct);
		}
	}

	/// <summary>YouTube refused a search, typed or not.</summary>
	public void Refused()
	{
		lock (_gate)
		{
			_refused = Now;
			Save();
		}
	}

	private void Save()
	{
		try
		{
			File.WriteAllText(_path, JsonSerializer.Serialize(new Kept(_refused, _asked)));
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}
}
