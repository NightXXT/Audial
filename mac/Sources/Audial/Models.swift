import Foundation

/// Uma música do catálogo (id do vídeo) ou do Mac (id "local:…", com o arquivo em `localURL`).
struct Track: Identifiable, Hashable, Sendable {
	let id: String
	let title: String
	let artist: String
	var album: String? = nil
	var albumId: String? = nil
	var duration: TimeInterval? = nil
	var artwork: URL? = nil
	var localURL: URL? = nil

	var isLocal: Bool { localURL != nil }
}

/// Uma playlist ("VL…" sem o prefixo) ou um álbum ("MP…").
struct MusicCollection: Identifiable, Hashable, Sendable {
	let id: String
	let title: String
	var subtitle: String? = nil
	var artwork: URL? = nil

	var isAlbum: Bool { id.hasPrefix("MP") }
	var kindLabel: String { isAlbum ? "Álbum" : "Playlist" }
}

struct Artist: Identifiable, Hashable, Sendable {
	let id: String
	let name: String
	var artwork: URL? = nil
}

/// Uma fileira da tela de início ou da página do artista.
struct Shelf: Identifiable, Sendable {
	let id = UUID()
	let title: String
	var collections: [MusicCollection] = []
	var tracks: [Track] = []
	var artists: [Artist] = []
}

struct CollectionPage: Sendable {
	var title: String
	var subtitle: String
	var artwork: URL?
	var tracks: [Track]
}

struct ArtistPage: Sendable {
	var name: String
	var artwork: URL?
	var songs: [Track]
	var shelves: [Shelf]
}

struct SearchAll: Sendable {
	var tracks: [Track] = []
	var albums: [MusicCollection] = []
	var artists: [Artist] = []
	var playlists: [MusicCollection] = []

	var isEmpty: Bool { tracks.isEmpty && albums.isEmpty && artists.isEmpty && playlists.isEmpty }
}

struct AudialError: LocalizedError {
	let message: String
	init(_ message: String) { self.message = message }
	var errorDescription: String? { message }
}

enum Artwork {
	/// As capas do YouTube Music vêm pequenas ("=w60-h60-…"); o mesmo endereço entrega o tamanho pedido.
	static func sized(_ url: URL?, _ size: Int) -> URL? {
		guard let url else { return nil }
		let s = url.absoluteString
		guard s.contains("googleusercontent.com") || s.contains("ggpht.com") else { return url }
		if let r = s.range(of: "=w[0-9]+-h[0-9]+", options: .regularExpression) {
			return URL(string: s.replacingCharacters(in: r, with: "=w\(size)-h\(size)"))
		}
		return url
	}
}

enum Format {
	static func time(_ t: TimeInterval?) -> String {
		guard let t, t.isFinite, t >= 0 else { return "–:––" }
		let total = Int(t.rounded(.down))
		let h = total / 3600, m = (total % 3600) / 60, s = total % 60
		return h > 0 ? String(format: "%d:%02d:%02d", h, m, s) : String(format: "%d:%02d", m, s)
	}

	static func totalDuration(_ tracks: [Track]) -> String {
		let sum = tracks.compactMap(\.duration).reduce(0, +)
		let minutes = Int(sum / 60)
		return minutes >= 60 ? "\(minutes / 60) h \(minutes % 60) min" : "\(minutes) min"
	}
}
