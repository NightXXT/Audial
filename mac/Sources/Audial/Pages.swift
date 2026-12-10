import AppKit
import SwiftUI

// MARK: - Início

struct HomeView: View {
	@Environment(Player.self) private var player
	@Environment(Navigator.self) private var nav
	@State private var shelves: [Shelf] = []
	@State private var failed: String?

	private var greeting: String {
		let h = Calendar.current.component(.hour, from: Date())
		return h < 12 ? "Bom dia" : (h < 18 ? "Boa tarde" : "Boa noite")
	}

	var body: some View {
		ScrollView {
			VStack(alignment: .leading, spacing: 32) {
				Text(greeting).font(.largeTitle.bold())
				if let track = player.current {
					ContinueCard(track: track)
				}
				if let failed {
					ContentUnavailableView {
						Label("Sem conexão", systemImage: "wifi.slash")
					} description: {
						Text("\(failed)\nAs músicas do Mac continuam tocando.")
					} actions: {
						Button("Tentar de novo") { Task { await load() } }
					}
				} else if shelves.isEmpty {
					LoadingShelves()
				}
				ForEach(shelves) { shelf in
					ShelfView(shelf: shelf)
				}
			}
			.padding(28)
		}
		.background(Color.audialBackground)
		.navigationTitle("Início")
		.task { if shelves.isEmpty { await load() } }
	}

	private func load() async {
		do {
			failed = nil
			shelves = try await YTMusic.shared.home()
		} catch {
			failed = error.localizedDescription
		}
	}
}

/// Destaque "Continuar ouvindo": a capa se estende por baixo da barra lateral (extensão de fundo).
struct ContinueCard: View {
	let track: Track
	@Environment(Player.self) private var player

	var body: some View {
		ZStack(alignment: .leading) {
			ArtworkView(url: track.artwork, size: 600, radius: 0)
				.frame(maxWidth: .infinity, maxHeight: 220)
				.blur(radius: 40)
				.opacity(0.55)
				.clipped()
			HStack(spacing: 24) {
				ArtworkView(url: track.artwork, size: 160, radius: 18)
					.shadow(color: .black.opacity(0.4), radius: 16, y: 8)
				VStack(alignment: .leading, spacing: 8) {
					Text("Continuar ouvindo").font(.subheadline.weight(.semibold)).foregroundStyle(Color.audialRoseLight)
					Text(track.title).font(.system(size: 30, weight: .bold)).lineLimit(2)
					Text(track.artist).font(.title3).foregroundStyle(.secondary)
					Button {
						player.toggle()
					} label: {
						Label(player.isPlaying ? "Pausar" : "Tocar", systemImage: player.isPlaying ? "pause.fill" : "play.fill")
							.padding(.horizontal, 8)
					}
					.buttonStyle(.glassProminent)
					.controlSize(.large)
					.padding(.top, 6)
				}
				Spacer()
			}
			.padding(28)
		}
		.frame(height: 220)
		.background(Color.audialSurface)
		.clipShape(RoundedRectangle(cornerRadius: 24, style: .continuous))
	}
}

struct ShelfView: View {
	let shelf: Shelf
	@Environment(Player.self) private var player
	@Environment(Navigator.self) private var nav

	var body: some View {
		VStack(alignment: .leading, spacing: 14) {
			SectionTitle(text: shelf.title)
			ScrollView(.horizontal, showsIndicators: false) {
				LazyHStack(alignment: .top, spacing: 20) {
					ForEach(Array(shelf.tracks.enumerated()), id: \.element.id) { i, t in
						CoverCard(title: t.title, subtitle: t.artist, artwork: t.artwork) {
							player.play(shelf.tracks, at: i)
						}
					}
					ForEach(shelf.collections) { c in
						CoverCard(title: c.title, subtitle: c.subtitle, artwork: c.artwork) {
							nav.open(.collection(c))
						}
					}
					ForEach(shelf.artists) { a in
						CoverCard(title: a.name, subtitle: "Artista", artwork: a.artwork, round: true) {
							nav.open(.artist(a))
						}
					}
				}
				.padding(.bottom, 8)
			}
		}
	}
}

/// Blocos cinza pulsando enquanto carrega.
struct LoadingShelves: View {
	@State private var pulse = false
	var body: some View {
		VStack(alignment: .leading, spacing: 28) {
			ForEach(0..<2, id: \.self) { _ in
				VStack(alignment: .leading, spacing: 14) {
					RoundedRectangle(cornerRadius: 6).fill(Color.audialElevated).frame(width: 220, height: 22)
					HStack(spacing: 20) {
						ForEach(0..<5, id: \.self) { _ in
							RoundedRectangle(cornerRadius: 16).fill(Color.audialElevated).frame(width: 168, height: 168)
						}
					}
				}
			}
		}
		.opacity(pulse ? 0.45 : 1)
		.animation(.easeInOut(duration: 0.9).repeatForever(autoreverses: true), value: pulse)
		.onAppear { pulse = true }
	}
}

// MARK: - Lista de músicas

struct TrackList: View {
	let tracks: [Track]
	var showArtwork = true
	var numbered = true
	@Environment(Player.self) private var player

	var body: some View {
		LazyVStack(spacing: 2) {
			ForEach(Array(tracks.enumerated()), id: \.element.id) { i, t in
				TrackRow(track: t, number: numbered ? i + 1 : nil, showArtwork: showArtwork) {
					player.play(tracks, at: i)
				}
			}
		}
	}
}

struct TrackRow: View {
	let track: Track
	var number: Int?
	var showArtwork = true
	let play: () -> Void
	@Environment(Player.self) private var player
	@Environment(Navigator.self) private var nav
	@State private var hover = false

	private var isCurrent: Bool { player.current?.id == track.id }

	var body: some View {
		HStack(spacing: 14) {
			ZStack {
				if hover {
					Button(action: play) { Image(systemName: "play.fill") }.buttonStyle(.plain)
				} else if let number {
					Text("\(number)").foregroundStyle(isCurrent ? Color.audialRose : .secondary).monospacedDigit()
				}
			}
			.frame(width: 26)
			if showArtwork {
				ArtworkView(url: track.artwork, size: 44, radius: 8)
			}
			VStack(alignment: .leading, spacing: 2) {
				Text(track.title)
					.font(.body.weight(.medium))
					.foregroundStyle(isCurrent ? Color.audialRose : .primary)
					.lineLimit(1)
				Text(track.artist).font(.subheadline).foregroundStyle(.secondary).lineLimit(1)
			}
			Spacer(minLength: 12)
			if let album = track.album {
				Text(album).font(.subheadline).foregroundStyle(.secondary).lineLimit(1).frame(maxWidth: 260, alignment: .leading)
			}
			Text(Format.time(track.duration)).font(.subheadline).foregroundStyle(.secondary).monospacedDigit().frame(width: 52, alignment: .trailing)
			Menu {
				TrackMenu(track: track)
			} label: {
				Image(systemName: "ellipsis")
			}
			.menuStyle(.button)
			.buttonStyle(.plain)
			.menuIndicator(.hidden)
			.frame(width: 28)
		}
		.padding(.horizontal, 12)
		.padding(.vertical, 8)
		.background(
			RoundedRectangle(cornerRadius: 12, style: .continuous)
				.fill(isCurrent ? Color.audialElevated : (hover ? Color.white.opacity(0.05) : .clear))
		)
		.contentShape(Rectangle())
		.onTapGesture(count: 2, perform: play)
		.onHover { hover = $0 }
		.contextMenu { TrackMenu(track: track) }
	}
}

struct TrackMenu: View {
	let track: Track
	@Environment(Player.self) private var player
	@Environment(Navigator.self) private var nav

	var body: some View {
		Button { player.play([track]) } label: { Label("Tocar", systemImage: "play") }
		Button { player.playNext(track) } label: { Label("Tocar em seguida", systemImage: "text.line.first.and.arrowtriangle.forward") }
		Button { player.addToQueue(track) } label: { Label("Adicionar à fila", systemImage: "text.badge.plus") }
		if !track.isLocal {
			Divider()
			if let albumId = track.albumId {
				Button { nav.open(.collection(MusicCollection(id: albumId, title: track.album ?? "Álbum"))) } label: {
					Label("Ir para o álbum", systemImage: "square.stack")
				}
			}
			Button { nav.search(track.artist) } label: { Label("Buscar o artista", systemImage: "music.mic") }
			Button {
				NSPasteboard.general.clearContents()
				NSPasteboard.general.setString("https://music.youtube.com/watch?v=" + track.id, forType: .string)
			} label: { Label("Copiar link", systemImage: "link") }
		}
	}
}

// MARK: - Buscar

enum SearchFilter: String, CaseIterable, Identifiable {
	case tudo, musicas, albuns, artistas, playlists
	var id: String { rawValue }
	var title: String {
		switch self {
		case .tudo: "Tudo"
		case .musicas: "Músicas"
		case .albuns: "Álbuns"
		case .artistas: "Artistas"
		case .playlists: "Playlists"
		}
	}
}

struct SearchView: View {
	@Environment(Player.self) private var player
	@Environment(Navigator.self) private var nav
	@State private var results = SearchAll()
	@State private var loading = false
	@State private var failed: String?
	@State private var filter = SearchFilter.tudo

	private let grid = [GridItem(.adaptive(minimum: 168, maximum: 200), spacing: 20, alignment: .top)]

	var body: some View {
		ScrollView {
			VStack(alignment: .leading, spacing: 28) {
				if nav.submitted.isEmpty {
					ContentUnavailableView {
						Label("Busque qualquer música", systemImage: "magnifyingglass")
					} description: {
						Text("Digite no campo de busca no topo da janela e já sai tocando.")
					}
					.padding(.top, 80)
				} else {
					HStack {
						Picker("Filtro", selection: $filter) {
							ForEach(SearchFilter.allCases) { Text($0.title).tag($0) }
						}
						.pickerStyle(.segmented)
						.labelsHidden()
						.fixedSize()
						Spacer()
						Text("Resultados para “\(nav.submitted)”").foregroundStyle(.secondary)
					}
					if loading {
						LoadingShelves()
					} else if let failed {
						Notice(text: failed, icon: "wifi.slash")
					} else if results.isEmpty {
						ContentUnavailableView.search(text: nav.submitted)
					} else {
						content
					}
				}
			}
			.padding(28)
		}
		.background(Color.audialBackground)
		.navigationTitle("Buscar")
		.task(id: nav.submitted) { await run() }
	}

	@ViewBuilder private var content: some View {
		if filter == .tudo, let best = results.tracks.first {
			HStack(alignment: .top, spacing: 28) {
				VStack(alignment: .leading, spacing: 12) {
					SectionTitle(text: "Melhor resultado")
					BestResultCard(track: best) { player.play(results.tracks, at: 0) }
				}
				.frame(width: 380)
				VStack(alignment: .leading, spacing: 12) {
					SectionTitle(text: "Músicas")
					TrackList(tracks: Array(results.tracks.prefix(5)), numbered: false)
				}
			}
		}
		if filter == .musicas {
			TrackList(tracks: results.tracks)
		}
		if filter == .tudo || filter == .artistas, !results.artists.isEmpty {
			VStack(alignment: .leading, spacing: 14) {
				SectionTitle(text: "Artistas")
				LazyVGrid(columns: grid, alignment: .leading, spacing: 24) {
					ForEach(results.artists.prefix(filter == .tudo ? 6 : 40)) { a in
						CoverCard(title: a.name, subtitle: "Artista", artwork: a.artwork, round: true) { nav.open(.artist(a)) }
					}
				}
			}
		}
		if filter == .tudo || filter == .albuns, !results.albums.isEmpty {
			VStack(alignment: .leading, spacing: 14) {
				SectionTitle(text: "Álbuns")
				LazyVGrid(columns: grid, alignment: .leading, spacing: 24) {
					ForEach(results.albums.prefix(filter == .tudo ? 6 : 40)) { c in
						CoverCard(title: c.title, subtitle: c.subtitle, artwork: c.artwork) { nav.open(.collection(c)) }
					}
				}
			}
		}
		if filter == .tudo || filter == .playlists, !results.playlists.isEmpty {
			VStack(alignment: .leading, spacing: 14) {
				SectionTitle(text: "Playlists")
				LazyVGrid(columns: grid, alignment: .leading, spacing: 24) {
					ForEach(results.playlists.prefix(filter == .tudo ? 6 : 40)) { c in
						CoverCard(title: c.title, subtitle: c.subtitle, artwork: c.artwork) { nav.open(.collection(c)) }
					}
				}
			}
		}
	}

	private func run() async {
		let q = nav.submitted
		guard !q.isEmpty else { return }
		loading = true
		failed = nil
		do {
			let r = try await YTMusic.shared.search(q)
			guard q == nav.submitted else { return }
			results = r
		} catch {
			failed = error.localizedDescription
		}
		loading = false
	}
}

struct BestResultCard: View {
	let track: Track
	let play: () -> Void

	var body: some View {
		VStack(alignment: .leading, spacing: 14) {
			ArtworkView(url: track.artwork, size: 120, radius: 14)
			Text(track.title).font(.system(size: 26, weight: .bold)).lineLimit(2)
			HStack {
				Text("Música • " + track.artist).foregroundStyle(.secondary).lineLimit(1)
				Spacer()
				Button(action: play) {
					Image(systemName: "play.fill").font(.title2).frame(width: 34, height: 34)
				}
				.buttonStyle(.glassProminent)
				.buttonBorderShape(.circle)
			}
		}
		.padding(22)
		.frame(maxWidth: .infinity, alignment: .leading)
		.background(Color.audialSurface, in: RoundedRectangle(cornerRadius: 24, style: .continuous))
	}
}

// MARK: - Playlist / Álbum

struct CollectionView: View {
	let ref: MusicCollection
	@Environment(Player.self) private var player
	@State private var page: CollectionPage?
	@State private var failed: String?

	var body: some View {
		ScrollView {
			VStack(alignment: .leading, spacing: 24) {
				header
				if let page {
					TrackList(tracks: page.tracks, showArtwork: !ref.isAlbum)
				} else if let failed {
					Notice(text: failed, icon: "wifi.slash")
				} else {
					ProgressView().frame(maxWidth: .infinity).padding(40)
				}
			}
			.padding(28)
		}
		.background(Color.audialBackground)
		.navigationTitle(page?.title ?? ref.title)
		.task {
			do { page = try await YTMusic.shared.collection(ref.id) } catch { failed = error.localizedDescription }
		}
	}

	private var header: some View {
		let art = page?.artwork ?? ref.artwork
		let tracks = page?.tracks ?? []
		return ZStack(alignment: .bottomLeading) {
			ArtworkView(url: art, size: 700, radius: 0)
				.frame(maxWidth: .infinity, maxHeight: 280)
				.blur(radius: 50)
				.opacity(0.5)
				.clipped()
				.backgroundExtensionEffect()
			HStack(alignment: .bottom, spacing: 28) {
				ArtworkView(url: art, size: 220, radius: 20)
					.shadow(color: .black.opacity(0.45), radius: 20, y: 10)
				VStack(alignment: .leading, spacing: 10) {
					Text(ref.kindLabel).font(.subheadline.weight(.semibold)).foregroundStyle(Color.audialRoseLight)
					Text(page?.title ?? ref.title).font(.system(size: 40, weight: .bold)).lineLimit(2)
					if let sub = page?.subtitle, !sub.isEmpty {
						Text(sub).foregroundStyle(.secondary).lineLimit(2)
					} else if !tracks.isEmpty {
						Text("\(tracks.count) músicas • \(Format.totalDuration(tracks))").foregroundStyle(.secondary)
					}
					GlassEffectContainer(spacing: 12) {
						HStack(spacing: 12) {
							Button { player.play(tracks) } label: {
								Label("Tocar", systemImage: "play.fill").padding(.horizontal, 6)
							}
							.buttonStyle(.glassProminent)
							Button { player.playShuffled(tracks) } label: {
								Label("Aleatório", systemImage: "shuffle").padding(.horizontal, 6)
							}
							.buttonStyle(.glass)
						}
					}
					.controlSize(.large)
					.disabled(tracks.isEmpty)
					.padding(.top, 6)
				}
				Spacer()
			}
			.padding(28)
		}
		.frame(minHeight: 280)
		.background(Color.audialSurface)
		.clipShape(RoundedRectangle(cornerRadius: 24, style: .continuous))
	}
}

// MARK: - Artista

struct ArtistView: View {
	let ref: Artist
	@Environment(Player.self) private var player
	@State private var page: ArtistPage?
	@State private var failed: String?

	var body: some View {
		ScrollView {
			VStack(alignment: .leading, spacing: 32) {
				ZStack(alignment: .bottomLeading) {
					ArtworkView(url: page?.artwork ?? ref.artwork, size: 1200, radius: 0)
						.frame(maxWidth: .infinity, maxHeight: 340)
						.clipped()
						.overlay(LinearGradient(colors: [.clear, .black.opacity(0.75)], startPoint: .center, endPoint: .bottom))
						.backgroundExtensionEffect()
					VStack(alignment: .leading, spacing: 14) {
						Text(page?.name ?? ref.name).font(.system(size: 56, weight: .heavy)).lineLimit(1).minimumScaleFactor(0.5)
						GlassEffectContainer(spacing: 12) {
							HStack(spacing: 12) {
								Button { player.play(page?.songs ?? []) } label: {
									Label("Tocar", systemImage: "play.fill").padding(.horizontal, 6)
								}
								.buttonStyle(.glassProminent)
								Button { player.playShuffled(page?.songs ?? []) } label: {
									Label("Aleatório", systemImage: "shuffle").padding(.horizontal, 6)
								}
								.buttonStyle(.glass)
							}
						}
						.controlSize(.large)
						.disabled((page?.songs ?? []).isEmpty)
					}
					.padding(28)
				}
				.frame(height: 340)
				.clipShape(RoundedRectangle(cornerRadius: 24, style: .continuous))

				if let page {
					if !page.songs.isEmpty {
						VStack(alignment: .leading, spacing: 12) {
							SectionTitle(text: "Populares")
							TrackList(tracks: page.songs)
						}
					}
					ForEach(page.shelves) { ShelfView(shelf: $0) }
				} else if let failed {
					Notice(text: failed, icon: "wifi.slash")
				} else {
					ProgressView().frame(maxWidth: .infinity)
				}
			}
			.padding(28)
		}
		.background(Color.audialBackground)
		.navigationTitle(page?.name ?? ref.name)
		.task {
			do { page = try await YTMusic.shared.artist(ref.id) } catch { failed = error.localizedDescription }
		}
	}
}

// MARK: - Fila

struct QueueView: View {
	@Environment(Player.self) private var player

	var body: some View {
		List {
			if let current = player.current {
				Section("Tocando agora") {
					TrackRow(track: current, number: nil) {}
				}
			}
			Section {
				ForEach(Array(player.upcoming.enumerated()), id: \.offset) { i, t in
					TrackRow(track: t, number: i + 1) { player.jump(to: player.index + 1 + i) }
				}
				.onMove { player.moveUpcoming(from: $0, to: $1) }
				.onDelete { player.removeUpcoming(at: $0) }
			} header: {
				HStack {
					Text("A seguir")
					Spacer()
					Text(player.upcoming.isEmpty ? "" : "Duração restante: \(Format.totalDuration(player.upcoming))")
						.foregroundStyle(.secondary)
				}
			}
		}
		.scrollContentBackground(.hidden)
		.background(Color.audialBackground)
		.navigationTitle("Fila de reprodução")
		.toolbar {
			ToolbarItem {
				Button { player.clearQueue() } label: { Label("Limpar fila", systemImage: "xmark") }
					.help("Limpar fila")
					.disabled(player.upcoming.isEmpty)
			}
		}
		.overlay {
			if player.current == nil {
				ContentUnavailableView("Nada na fila", systemImage: "list.bullet", description: Text("Toque uma música para começar."))
			}
		}
	}
}

// MARK: - Músicas do Mac

struct LocalMusicView: View {
	var title = "Músicas do Mac"
	@Environment(Player.self) private var player
	@AppStorage("musicFolder") private var folderPath = ""
	@State private var tracks: [Track] = []
	@State private var grid = false

	var body: some View {
		ScrollView {
			VStack(alignment: .leading, spacing: 24) {
				if folderPath.isEmpty {
					VStack(alignment: .leading, spacing: 14) {
						Label("Escolha uma pasta de músicas", systemImage: "folder.badge.plus").font(.title2.bold())
						Text("O Audial toca MP3, M4A/AAC, FLAC, WAV e AIFF e acompanha a pasta. Os arquivos nunca saem do seu Mac.")
							.foregroundStyle(.secondary)
						HStack {
							Button("Usar a pasta Música") { setFolder(FileManager.default.urls(for: .musicDirectory, in: .userDomainMask)[0]) }
								.buttonStyle(.glassProminent)
							Button("Escolher outra pasta…") { choose() }
								.buttonStyle(.glass)
						}
						.controlSize(.large)
					}
					.padding(28)
					.frame(maxWidth: .infinity, alignment: .leading)
					.background(Color.audialSurface, in: RoundedRectangle(cornerRadius: 24, style: .continuous))
				} else {
					HStack {
						Text("\(tracks.count) músicas em \(URL(fileURLWithPath: folderPath).lastPathComponent)").foregroundStyle(.secondary)
						Spacer()
						GlassEffectContainer(spacing: 10) {
							HStack(spacing: 10) {
								Button { player.play(tracks) } label: { Label("Tocar", systemImage: "play.fill") }
									.buttonStyle(.glassProminent)
									.disabled(tracks.isEmpty)
								Button { player.playShuffled(tracks) } label: { Label("Aleatório", systemImage: "shuffle") }
									.buttonStyle(.glass)
									.disabled(tracks.isEmpty)
								Button { choose() } label: { Label("Trocar pasta", systemImage: "folder") }
									.buttonStyle(.glass)
							}
						}
					}
					if tracks.isEmpty {
						ContentUnavailableView("Nenhuma música nesta pasta", systemImage: "music.note", description: Text("Coloque arquivos de áudio nela ou escolha outra pasta."))
					} else {
						TrackList(tracks: tracks, showArtwork: false)
					}
				}
			}
			.padding(28)
		}
		.background(Color.audialBackground)
		.navigationTitle(title)
		.task(id: folderPath) { scan() }
	}

	private func choose() {
		let panel = NSOpenPanel()
		panel.canChooseDirectories = true
		panel.canChooseFiles = false
		panel.allowsMultipleSelection = false
		panel.prompt = "Usar esta pasta"
		if panel.runModal() == .OK, let url = panel.url { setFolder(url) }
	}

	private func setFolder(_ url: URL) {
		folderPath = url.path
	}

	private func scan() {
		guard !folderPath.isEmpty else { tracks = []; return }
		let root = URL(fileURLWithPath: folderPath)
		let kinds: Set<String> = ["mp3", "m4a", "aac", "flac", "wav", "aif", "aiff", "caf", "alac"]
		var found: [Track] = []
		if let e = FileManager.default.enumerator(at: root, includingPropertiesForKeys: nil, options: [.skipsHiddenFiles]) {
			for case let url as URL in e where kinds.contains(url.pathExtension.lowercased()) {
				let name = url.deletingPathExtension().lastPathComponent
				let parts = name.components(separatedBy: " - ")
				let artist = parts.count > 1 ? parts[0].trimmingCharacters(in: .whitespaces) : url.deletingLastPathComponent().lastPathComponent
				let title = parts.count > 1 ? parts.dropFirst().joined(separator: " - ").trimmingCharacters(in: .whitespaces) : name
				found.append(Track(id: "local:" + url.path, title: title, artist: artist, localURL: url))
				if found.count >= 5000 { break }
			}
		}
		tracks = found.sorted { $0.artist.localizedStandardCompare($1.artist) == .orderedAscending }
	}
}
