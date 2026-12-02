using YtMusic.Core.Localization;
namespace YtMusic.Core.Playback;

/// <summary>Where the queue came from, for "Tocando da playlist …" and to go back there.</summary>
public enum PlaySourceKind
{
	Playlist,
	Album,
	Liked,
	/// <summary>A playlist saved on this PC.</summary>
	LocalPlaylist,
	/// <summary>"Músicas do PC".</summary>
	Computer,
	Artist,
	Search,
	Mix,
	Recent,
}

/// <param name="Name">what to show: the playlist's or artist's name, the search text…</param>
/// <param name="Id">what to open it again with: the playlist or channel id (none for liked, search, recent)</param>
public sealed record PlaySource(PlaySourceKind Kind, string Name, string? Id = null)
{
	/// <summary>"da playlist Músicas pra estudar", "do artista Fulano", "da busca \"neon\""…</summary>
	public string Phrase => Kind switch
	{
		PlaySourceKind.Playlist => L.T("da playlist ") + Name,
		PlaySourceKind.Album => L.T("do álbum ") + Name,
		PlaySourceKind.Liked => L.T("das músicas curtidas"),
		PlaySourceKind.LocalPlaylist => L.T("da playlist ") + Name,
		PlaySourceKind.Computer => L.T("das músicas do PC"),
		PlaySourceKind.Artist => L.T("do artista ") + Name,
		PlaySourceKind.Search => L.T("da busca \"") + Name + "\"",
		PlaySourceKind.Mix => L.T("do mix ") + Name,
		PlaySourceKind.Recent => L.T("das tocadas recentemente"),
		_ => Name,
	};
}
