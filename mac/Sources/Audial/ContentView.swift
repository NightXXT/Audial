import Observation
import SwiftUI

enum SidebarItem: String, Hashable, CaseIterable {
	case inicio, buscar, biblioteca, curtidas, playlists, albuns, musicasMac, ouvirJunto, dispositivos
}

enum Route: Hashable {
	case collection(MusicCollection)
	case artist(Artist)
	case queue
}

@MainActor
@Observable
final class Navigator {
	var section: SidebarItem? = .inicio
	var path: [Route] = []
	var query = ""
	var submitted = ""
	var suggestions: [String] = []
	var showSound = false

	func open(_ route: Route) { path.append(route) }

	func search(_ text: String) {
		let q = text.trimmingCharacters(in: .whitespaces)
		guard !q.isEmpty else { return }
		submitted = q
		section = .buscar
		path = []
	}

	func toggleQueue() {
		if path.last == .queue { path.removeLast() } else { path.append(.queue) }
	}
}

struct ContentView: View {
	@Environment(Player.self) private var player
	@Environment(Navigator.self) private var nav

	var body: some View {
		@Bindable var nav = nav
		NavigationSplitView {
			Sidebar()
				.navigationSplitViewColumnWidth(min: 200, ideal: 240, max: 300)
		} detail: {
			NavigationStack(path: $nav.path) {
				root
					.navigationDestination(for: Route.self) { route in
						switch route {
						case .collection(let c): CollectionView(ref: c)
						case .artist(let a): ArtistView(ref: a)
						case .queue: QueueView()
						}
					}
			}
			.safeAreaBar(edge: .bottom) {
				VStack(spacing: 8) {
					if let error = player.error {
						Notice(text: error)
					}
					PlayerBar()
				}
				.padding(.horizontal, 20)
				.padding(.bottom, 14)
			}
		}
		.searchable(text: $nav.query, placement: .toolbar, prompt: "Buscar músicas, álbuns, artistas ou colar um link…")
		.searchSuggestions {
			ForEach(nav.suggestions, id: \.self) { s in
				Label(s, systemImage: "magnifyingglass").searchCompletion(s)
			}
		}
		.onSubmit(of: .search) { nav.search(nav.query) }
		.task(id: nav.query) {
			let q = nav.query
			try? await Task.sleep(for: .milliseconds(250))
			guard !Task.isCancelled else { return }
			nav.suggestions = (try? await YTMusic.shared.suggestions(q)) ?? []
		}
		.toolbar {
			ToolbarItemGroup(placement: .primaryAction) {
				Button { nav.toggleQueue() } label: {
					Label("Fila", systemImage: "list.bullet")
				}
				.help("Fila de reprodução")
				Button { nav.showSound.toggle() } label: {
					Label("Som e efeitos", systemImage: "slider.vertical.3")
				}
				.help("Som e efeitos")
			}
		}
		.inspector(isPresented: $nav.showSound) {
			SoundPanel()
				.inspectorColumnWidth(min: 300, ideal: 340, max: 420)
		}
		.onChange(of: nav.section) { nav.path = [] }
	}

	@ViewBuilder private var root: some View {
		switch nav.section ?? .inicio {
		case .inicio: HomeView()
		case .buscar: SearchView()
		case .musicasMac: LocalMusicView()
		case .biblioteca: LocalMusicView(title: "Biblioteca")
		case .curtidas: Placeholder(title: "Curtidas", icon: "heart", text: "Suas músicas curtidas aparecem aqui quando a conta do YouTube Music chegar no Mac.")
		case .playlists: Placeholder(title: "Playlists", icon: "music.note.list", text: "Suas playlists aparecem aqui quando a conta do YouTube Music chegar no Mac.")
		case .albuns: Placeholder(title: "Seus álbuns", icon: "square.stack", text: "Seus álbuns salvos aparecem aqui quando a conta do YouTube Music chegar no Mac.")
		case .ouvirJunto: Placeholder(title: "Ouvir junto", icon: "person.2.wave.2", text: "Salas para ouvir com os amigos, no mesmo segundo, chegam em breve no Mac.")
		case .dispositivos: Placeholder(title: "Dispositivos", icon: "iphone.radiowaves.left.and.right", text: "Controlar o Audial pelo celular chega em breve no Mac.")
		}
	}
}

struct Sidebar: View {
	@Environment(Navigator.self) private var nav

	var body: some View {
		@Bindable var nav = nav
		List(selection: $nav.section) {
			Section("Principal") {
				Label("Início", systemImage: "house").tag(SidebarItem.inicio)
				Label("Buscar", systemImage: "magnifyingglass").tag(SidebarItem.buscar)
				Label("Biblioteca", systemImage: "books.vertical").tag(SidebarItem.biblioteca)
			}
			Section("Coleção") {
				Label("Curtidas", systemImage: "heart").tag(SidebarItem.curtidas)
				Label("Playlists", systemImage: "music.note.list").tag(SidebarItem.playlists)
				Label("Seus álbuns", systemImage: "square.stack").tag(SidebarItem.albuns)
				Label("Músicas do Mac", systemImage: "laptopcomputer").tag(SidebarItem.musicasMac)
			}
			Section("Social e conexão") {
				Label("Ouvir junto", systemImage: "person.2.wave.2").tag(SidebarItem.ouvirJunto)
				Label("Dispositivos", systemImage: "iphone.radiowaves.left.and.right").tag(SidebarItem.dispositivos)
			}
		}
		.safeAreaInset(edge: .bottom) {
			SettingsLink {
				Label("Ajustes", systemImage: "gearshape")
					.frame(maxWidth: .infinity, alignment: .leading)
			}
			.buttonStyle(.plain)
			.padding(.horizontal, 18)
			.padding(.vertical, 12)
		}
	}
}

struct Placeholder: View {
	let title: String
	let icon: String
	let text: String

	var body: some View {
		ContentUnavailableView {
			Label(title, systemImage: icon)
		} description: {
			Text(text)
		}
		.frame(maxWidth: .infinity, maxHeight: .infinity)
		.background(Color.audialBackground)
		.navigationTitle(title)
	}
}
