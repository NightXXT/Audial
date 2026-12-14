using YtMusic.Core.Models;

namespace YtMusic.App.Views;

/// <summary>Uma linha de "Em alta esta semana" na busca: a posição (01, 02…) e a música.</summary>
public sealed class TrendRow
{
	public string Rank { get; }

	public Track Track { get; }

	/// <summary>A lista toda (mundo ou Brasil): o clique toca ela a partir desta música.</summary>
	public System.Collections.Generic.IReadOnlyList<Track> List { get; }

	public TrendRow(string rank, Track track, System.Collections.Generic.IReadOnlyList<Track> list)
	{
		Rank = rank;
		Track = track;
		List = list;
	}
}
