import Foundation

/// Leitura do JSON do YouTube Music (mesmas regras do YouTubeMusicLibraryProvider do Windows).
enum JS {
	static func at(_ n: Any?, _ k: String) -> Any? { (n as? [String: Any])?[k] }
	static func str(_ n: Any?, _ k: String) -> String? { at(n, k) as? String }
	static func arr(_ n: Any?) -> [Any] { n as? [Any] ?? [] }

	/// Todos os valores com essa chave, em qualquer profundidade (sem descer dentro de um achado).
	static func find(_ n: Any?, _ name: String) -> [Any] {
		var out: [Any] = []
		func walk(_ x: Any?) {
			if let d = x as? [String: Any] {
				for (k, v) in d {
					if k == name { out.append(v) } else { walk(v) }
				}
			} else if let a = x as? [Any] {
				for v in a { walk(v) }
			}
		}
		walk(n)
		return out
	}

	static func firstString(_ n: Any?, _ name: String) -> String? {
		find(n, name).lazy.compactMap { $0 as? String }.first
	}

	static func text(_ n: Any?) -> String {
		if let s = str(n, "simpleText") { return s }
		return arr(at(n, "runs")).compactMap { str($0, "text") }.joined()
	}
}

/// O catálogo público do YouTube Music (cliente WEB_REMIX, sem conta).
final class YTMusic: @unchecked Sendable {
	static let shared = YTMusic()

	private let session: URLSession = {
		let c = URLSessionConfiguration.default
		c.timeoutIntervalForRequest = 20
		return URLSession(configuration: c)
	}()

	private enum Params {
		static let tracks = "EgWKAQIIAWoMEA4QChADEAQQCRAF"
		static let albums = "EgWKAQIYAWoMEA4QChADEAQQCRAF"
		static let artists = "EgWKAQIgAWoMEA4QChADEAQQCRAF"
		static let playlists = "Eg-KAQwIABAAGAAgACgBMABqChAEEAMQCRAFEAo%3D"
	}

	private func send(_ endpoint: String, _ body: [String: Any]) async throws -> Any {
		var b = body
		let df = DateFormatter()
		df.dateFormat = "yyyyMMdd"
		df.timeZone = TimeZone(identifier: "UTC")
		df.locale = Locale(identifier: "en_US_POSIX")
		b["context"] = [
			"client": ["clientName": "WEB_REMIX", "clientVersion": "1." + df.string(from: Date()) + ".01.00", "hl": "pt", "gl": "BR"],
			"user": [String: Any](),
		]
		var req = URLRequest(url: URL(string: "https://music.youtube.com/youtubei/v1/" + endpoint + "?alt=json")!)
		req.httpMethod = "POST"
		req.setValue("application/json", forHTTPHeaderField: "Content-Type")
		req.setValue("https://music.youtube.com", forHTTPHeaderField: "Origin")
		req.setValue("https://music.youtube.com/", forHTTPHeaderField: "Referer")
		req.setValue("AudialMac/0.1", forHTTPHeaderField: "User-Agent")
		req.httpBody = try JSONSerialization.data(withJSONObject: b)
		let data: Data
		let response: URLResponse
		do {
			(data, response) = try await session.data(for: req)
		} catch {
			throw AudialError("Não foi possível conectar ao YouTube Music. Confira sua conexão.")
		}
		guard let http = response as? HTTPURLResponse, http.statusCode == 200 else {
			let code = (response as? HTTPURLResponse)?.statusCode ?? 0
			throw AudialError("O YouTube Music não respondeu (HTTP \(code)). Tente novamente.")
		}
		return try JSONSerialization.jsonObject(with: data)
	}

	// MARK: - Consultas

	func home() async throws -> [Shelf] {
		let root = try await send("browse", ["browseId": "FEmusic_home"])
		return Self.shelves(root)
	}

	func suggestions(_ input: String) async throws -> [String] {
		let q = input.trimmingCharacters(in: .whitespaces)
		guard !q.isEmpty else { return [] }
		let root = try await send("music/get_search_suggestions", ["input": q])
		var found: [String] = []
		for r in JS.find(root, "searchSuggestionRenderer") {
			let text = JS.text(JS.at(r, "suggestion"))
			if !text.isEmpty, !found.contains(where: { $0.caseInsensitiveCompare(text) == .orderedSame }) {
				found.append(text)
			}
			if found.count >= 8 { break }
		}
		return found
	}

	func search(_ query: String) async throws -> SearchAll {
		let q = query.trimmingCharacters(in: .whitespaces)
		guard !q.isEmpty else { return SearchAll() }
		async let t = send("search", ["query": q, "params": Params.tracks])
		async let al = send("search", ["query": q, "params": Params.albums])
		async let ar = send("search", ["query": q, "params": Params.artists])
		async let pl = send("search", ["query": q, "params": Params.playlists])
		var result = SearchAll()
		result.tracks = Self.parseTracks(try await t)
		result.albums = Self.parseCollections(try await al)
		result.artists = Self.parseArtists(try await ar)
		result.playlists = Self.parseCollections(try await pl)
		return result
	}

	func collection(_ id: String) async throws -> CollectionPage {
		let browseId = (id.hasPrefix("MP") || id.hasPrefix("VL")) ? id : "VL" + id
		let root = try await send("browse", ["browseId": browseId])
		let header = (JS.find(root, "musicResponsiveHeaderRenderer") + JS.find(root, "musicDetailHeaderRenderer")).first
		let subtitle = [JS.text(JS.at(header, "subtitle")), JS.text(JS.at(header, "secondSubtitle"))]
			.filter { !$0.isEmpty }.joined(separator: " • ")
		return CollectionPage(
			title: JS.text(JS.at(header, "title")),
			subtitle: subtitle,
			artwork: Self.artwork(header),
			tracks: Self.parseTracks(root, isAlbum: browseId.hasPrefix("MP"))
		)
	}

	func artist(_ id: String) async throws -> ArtistPage {
		let root = try await send("browse", ["browseId": id])
		let header = (JS.find(root, "musicImmersiveHeaderRenderer") + JS.find(root, "musicVisualHeaderRenderer")).first
		let songShelf = JS.find(root, "musicShelfRenderer").first
		return ArtistPage(
			name: JS.text(JS.at(header, "title")),
			artwork: Self.artwork(header),
			songs: songShelf.map { Self.parseTracks($0) } ?? [],
			shelves: Self.shelves(root)
		)
	}

	/// O rádio da música: o que o YouTube Music tocaria "a seguir" depois dela.
	func radio(_ videoId: String) async throws -> [Track] {
		let root = try await send("next", ["videoId": videoId, "playlistId": "RDAMVM" + videoId, "isAudioOnly": true])
		guard let panel = JS.find(root, "playlistPanelRenderer").first else { return [] }
		var list: [Track] = []
		var seen: Set<String> = [videoId]
		for item in JS.arr(JS.at(panel, "contents")) {
			var row = JS.at(item, "playlistPanelVideoRenderer")
			if row == nil {
				row = JS.at(JS.at(JS.at(item, "playlistPanelVideoWrapperRenderer"), "primaryRenderer"), "playlistPanelVideoRenderer")
			}
			guard let row, JS.at(row, "unplayableText") == nil,
				  let id = JS.str(row, "videoId"), !seen.contains(id) else { continue }
			let title = JS.text(JS.at(row, "title"))
			guard !title.isEmpty else { continue }
			let runs = JS.arr(JS.at(JS.at(row, "longBylineText"), "runs"))
			let artists = runs.filter { (JS.firstString(JS.at($0, "navigationEndpoint"), "browseId") ?? "").hasPrefix("UC") }
				.compactMap { JS.str($0, "text") }.filter { !$0.isEmpty }
			var artist = artists.isEmpty
				? JS.text(JS.at(row, "shortBylineText")).components(separatedBy: "•")[0].trimmingCharacters(in: .whitespaces)
				: artists.joined(separator: ", ")
			if artist.isEmpty { artist = "Artista" }
			seen.insert(id)
			list.append(Track(id: id, title: title, artist: artist,
							  duration: Self.parseDuration(JS.text(JS.at(row, "lengthText"))),
							  artwork: Self.artwork(row)))
		}
		return list
	}

	// MARK: - Leitura das respostas

	private static func shelves(_ root: Any) -> [Shelf] {
		var out: [Shelf] = []
		for shelf in JS.find(root, "musicCarouselShelfRenderer") {
			let title = JS.text(JS.at(JS.at(JS.at(shelf, "header"), "musicCarouselShelfBasicHeaderRenderer"), "title"))
			let contents: Any = JS.at(shelf, "contents") ?? [Any]()
			let s = Shelf(title: title.isEmpty ? "Para você" : title,
						  collections: parseCollections(contents),
						  tracks: parseTracks(contents),
						  artists: parseArtists(contents))
			if !s.collections.isEmpty || !s.tracks.isEmpty || !s.artists.isEmpty {
				out.append(s)
			}
		}
		return out
	}

	static func renderers(_ node: Any?) -> [Any] {
		var out: [Any] = []
		func walk(_ x: Any?) {
			if let d = x as? [String: Any] {
				for (k, v) in d {
					if k == "musicResponsiveListItemRenderer" || k == "musicTwoRowItemRenderer" || k == "musicMultiRowListItemRenderer" {
						out.append(v)
					} else {
						walk(v)
					}
				}
			} else if let a = x as? [Any] {
				for v in a { walk(v) }
			}
		}
		walk(node)
		return out
	}

	private static func flex(_ row: Any) -> [Any] {
		JS.arr(JS.at(row, "flexColumns")).map { JS.at(JS.at($0, "musicResponsiveListItemFlexColumnRenderer"), "text") as Any }
	}

	static func artwork(_ row: Any?) -> URL? {
		let lists = JS.find(JS.at(row, "thumbnail"), "thumbnails") + JS.find(JS.at(row, "thumbnailRenderer"), "thumbnails")
		let urls = lists.flatMap { JS.arr($0) }.compactMap { JS.str($0, "url") }.filter { $0.hasPrefix("https://") }
		return urls.last.flatMap { URL(string: $0) }
	}

	private static func firstDuration(_ node: Any?) -> String? {
		for x in JS.find(node, "text") {
			let s = (x as? String) ?? JS.text(x)
			if s.range(of: "^[0-9]{1,3}:[0-9]{2}(:[0-9]{2})?$", options: .regularExpression) != nil {
				return s
			}
		}
		return nil
	}

	static func parseDuration(_ s: String?) -> TimeInterval? {
		guard let s, !s.isEmpty else { return nil }
		let parts = s.split(separator: ":").compactMap { Double($0) }
		guard parts.count >= 2 else { return nil }
		return parts.reduce(0) { $0 * 60 + $1 }
	}

	static func parseTracks(_ root: Any, isAlbum: Bool = false) -> [Track] {
		let header = (JS.find(root, "musicResponsiveHeaderRenderer") + JS.find(root, "musicDetailHeaderRenderer")).first
		let headerTitle = JS.text(JS.at(header, "title"))
		let headerArt = artwork(header)
		var list: [Track] = []
		var seen = Set<String>()
		for item in renderers(root) {
			// linhas que abrem uma página (álbum, playlist, artista) não são músicas
			if let b = JS.firstString(JS.at(item, "navigationEndpoint"), "browseId"), !b.isEmpty { continue }
			let columns = flex(item)
			let first = columns.first
			var title = JS.text(JS.at(item, "title"))
			if title.isEmpty { title = JS.text(first) }
			let vid = JS.str(JS.at(item, "playlistItemData"), "videoId")
				?? JS.firstString(JS.at(first, "runs"), "videoId")
				?? JS.firstString(JS.at(item, "overlay"), "videoId")
				?? JS.firstString(JS.at(item, "navigationEndpoint"), "videoId")
			guard !title.isEmpty, let id = vid, !id.isEmpty, (JS.at(item, "isUnavailable") as? Bool) != true, !seen.contains(id) else { continue }
			let rest = Array(columns.dropFirst())
			let runs = rest.flatMap { JS.arr(JS.at($0, "runs")) }
			let artists = runs.filter { (JS.firstString(JS.at($0, "navigationEndpoint"), "browseId") ?? "").hasPrefix("UC") }
				.compactMap { JS.str($0, "text") }.filter { !$0.isEmpty }
			let albumRun = runs.first { (JS.firstString(JS.at($0, "navigationEndpoint"), "browseId") ?? "").hasPrefix("MP") }
			var artist: String
			if !artists.isEmpty {
				artist = artists.joined(separator: ", ")
			} else if let r = rest.first {
				artist = JS.text(r).components(separatedBy: "•")[0].trimmingCharacters(in: .whitespaces)
			} else {
				artist = JS.text(JS.at(item, "subtitle")).components(separatedBy: "•").last?.trimmingCharacters(in: .whitespaces) ?? ""
			}
			if artist.isEmpty { artist = "Artista" }
			var durationText = firstDuration(JS.at(item, "fixedColumns"))
			if durationText == nil {
				for r in rest { if let d = firstDuration(r) { durationText = d; break } }
			}
			var album = JS.str(albumRun, "text")
			if album == nil, isAlbum, !headerTitle.isEmpty { album = headerTitle }
			seen.insert(id)
			list.append(Track(id: id, title: title, artist: artist, album: album,
							  albumId: JS.firstString(JS.at(albumRun, "navigationEndpoint"), "browseId"),
							  duration: parseDuration(durationText),
							  artwork: artwork(item) ?? headerArt))
		}
		return list
	}

	static func parseCollections(_ root: Any) -> [MusicCollection] {
		var list: [MusicCollection] = []
		var seen = Set<String>()
		for item in renderers(root) {
			var node = JS.at(item, "title")
			var title = JS.text(node)
			if title.isEmpty {
				node = flex(item).first
				title = JS.text(node)
			}
			guard !title.isEmpty,
				  var id = JS.firstString(JS.at(item, "navigationEndpoint"), "browseId") ?? JS.firstString(node, "browseId"),
				  id.hasPrefix("VL") || id.hasPrefix("MP") else { continue }
			if id.hasPrefix("VL") { id = String(id.dropFirst(2)) }
			guard id != "LM", id != "SE", !seen.contains(id) else { continue }
			seen.insert(id)
			let subtitle = JS.text(JS.at(item, "subtitle"))
			list.append(MusicCollection(id: id, title: title, subtitle: subtitle.isEmpty ? nil : subtitle, artwork: artwork(item)))
		}
		return list
	}

	static func parseArtists(_ root: Any) -> [Artist] {
		var list: [Artist] = []
		var seen = Set<String>()
		for item in renderers(root) {
			var node = JS.at(item, "title")
			var name = JS.text(node)
			if name.isEmpty {
				node = flex(item).first
				name = JS.text(node)
			}
			guard !name.isEmpty,
				  let id = JS.firstString(JS.at(item, "navigationEndpoint"), "browseId") ?? JS.firstString(node, "browseId"),
				  id.hasPrefix("UC"), !seen.contains(id) else { continue }
			seen.insert(id)
			list.append(Artist(id: id, name: name, artwork: artwork(item)))
		}
		return list
	}
}
