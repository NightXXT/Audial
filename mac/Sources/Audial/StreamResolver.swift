import AVFoundation
import Foundation

/// Acha o áudio de uma música e baixa para o cache (~5 MB, menos de 1 s). Pede o endereço ao YouTube pelo mesmo
/// cliente que o YoutubeExplode do Windows usa (VISIONOS), que entrega o endereço direto, sem cifra. No Mac toca o
/// AAC (~128 kbps): o Opus vem num WebM, que o macOS não abre.
actor StreamResolver {
	static let shared = StreamResolver()

	private var visitor: String?
	private var running: [String: Task<URL, Error>] = [:]
	private(set) var formats: [String: String] = [:]

	private let folder: URL = {
		let base = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
		let dir = base.appendingPathComponent("Audial/musicas", isDirectory: true)
		try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
		return dir
	}()

	init() {
		// o cache guarda só os últimos dias
		let dir = folder
		let old = Date().addingTimeInterval(-3 * 24 * 3600)
		if let files = try? FileManager.default.contentsOfDirectory(at: dir, includingPropertiesForKeys: [.contentModificationDateKey]) {
			for f in files {
				let date = (try? f.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate ?? .distantPast
				if date < old { try? FileManager.default.removeItem(at: f) }
			}
		}
	}

	func format(of id: String) -> String? { formats[id] }

	/// O arquivo de áudio da música, baixando se ainda não estiver no cache.
	func file(for id: String) async throws -> URL {
		let dest = folder.appendingPathComponent(id + ".m4a")
		if FileManager.default.fileExists(atPath: dest.path) {
			if formats[id] == nil { formats[id] = "AAC" }
			return dest
		}
		if let task = running[id] { return try await task.value }
		let task = Task { try await self.download(id, to: dest) }
		running[id] = task
		defer { running[id] = nil }
		return try await task.value
	}

	private func visitorData() async throws -> String {
		if let visitor { return visitor }
		var req = URLRequest(url: URL(string: "https://www.youtube.com/")!)
		req.setValue("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Safari/605.1.15", forHTTPHeaderField: "User-Agent")
		req.setValue("SOCS=CAI", forHTTPHeaderField: "Cookie")
		let (data, _) = try await URLSession.shared.data(for: req)
		let html = String(decoding: data, as: UTF8.self)
		let marker = "\"VISITOR_DATA\":\""
		guard let start = html.range(of: marker),
			  let end = html[start.upperBound...].firstIndex(of: "\"") else {
			throw AudialError("O YouTube não respondeu. Tente de novo em alguns minutos.")
		}
		let value = String(html[start.upperBound..<end])
		visitor = value
		return value
	}

	private func download(_ id: String, to dest: URL) async throws -> URL {
		let vd = try await visitorData()
		let body: [String: Any] = [
			"videoId": id,
			"contentCheckOk": true,
			"racyCheckOk": true,
			"context": ["client": [
				"clientName": "VISIONOS", "clientVersion": "1.02", "deviceMake": "Apple",
				"deviceModel": "RealityDevice17,1", "osName": "visionOS", "osVersion": "26.5.23O471",
				"visitorData": vd, "hl": "en", "gl": "US", "utcOffsetMinutes": 0,
			]],
		]
		var req = URLRequest(url: URL(string: "https://www.youtube.com/youtubei/v1/player")!)
		req.httpMethod = "POST"
		req.setValue("application/json", forHTTPHeaderField: "Content-Type")
		req.httpBody = try JSONSerialization.data(withJSONObject: body)
		let (data, _) = try await URLSession.shared.data(for: req)
		let root = try JSONSerialization.jsonObject(with: data)
		let status = JS.str(JS.at(root, "playabilityStatus"), "status") ?? ""
		guard status == "OK" else {
			let reason = JS.str(JS.at(root, "playabilityStatus"), "reason")
			throw AudialError(reason ?? "Esta música não está disponível.")
		}
		let formatsList = JS.arr(JS.at(JS.at(root, "streamingData"), "adaptiveFormats"))
		let aac = formatsList.filter { (JS.str($0, "mimeType") ?? "").hasPrefix("audio/mp4") && JS.str($0, "url") != nil }
		let chosen = aac.first { (JS.at($0, "itag") as? Int) == 140 }
			?? aac.max { ((JS.at($0, "bitrate") as? Int) ?? 0) < ((JS.at($1, "bitrate") as? Int) ?? 0) }
		guard let chosen, let urlText = JS.str(chosen, "url"), let url = URL(string: urlText) else {
			throw AudialError("Esta música não tem áudio disponível.")
		}
		var get = URLRequest(url: url)
		if let len = JS.str(chosen, "contentLength"), let n = Int(len), n > 0 {
			// pedir o arquivo inteiro como faixa evita a entrega lenta do YouTube
			get.setValue("bytes=0-\(n - 1)", forHTTPHeaderField: "Range")
		}
		let (tmp, response) = try await URLSession.shared.download(for: get)
		guard let http = response as? HTTPURLResponse, (200...299).contains(http.statusCode) else {
			throw AudialError("Não foi possível baixar o áudio desta faixa.")
		}
		// O YouTube entrega MP4 fragmentado; se o AVAudioFile não ler direto, refaz o arquivo sem fragmentos.
		let raw = folder.appendingPathComponent(id + ".raw.m4a")
		try? FileManager.default.removeItem(at: raw)
		try FileManager.default.moveItem(at: tmp, to: raw)
		if let f = try? AVAudioFile(forReading: raw), f.length > 0 {
			try? FileManager.default.removeItem(at: dest)
			try FileManager.default.moveItem(at: raw, to: dest)
		} else {
			let asset = AVURLAsset(url: raw)
			guard let export = AVAssetExportSession(asset: asset, presetName: AVAssetExportPresetPassthrough) else {
				throw AudialError("Não foi possível abrir o áudio desta faixa.")
			}
			try? FileManager.default.removeItem(at: dest)
			try await export.export(to: dest, as: .m4a)
			try? FileManager.default.removeItem(at: raw)
		}
		let kbps = Int((Double((JS.at(chosen, "bitrate") as? Int) ?? 128_000) / 1000).rounded())
		formats[id] = "AAC \(kbps) kbps"
		return dest
	}
}
