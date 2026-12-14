using YtMusic.Core.Models;

namespace YtMusic.App.Views;

/// <summary>Uma linha de "Em alta esta semana" na busca: a posição (01, 02…) e a música.</summary>
public sealed class TrendRow
{
	public string Rank { get; }

	public Track Track { get; }

	public TrendRow(string rank, Track track)
	{
		Rank = rank;
		Track = track;
	}
}
