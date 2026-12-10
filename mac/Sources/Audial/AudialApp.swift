import AppKit
import SwiftUI

@main
struct AudialApp: App {
	@State private var player = Player()
	@State private var nav = Navigator()

	init() {
		// rodando direto do terminal (swift run) o app também ganha ícone no Dock e janela na frente
		NSApplication.shared.setActivationPolicy(.regular)
		DispatchQueue.main.async { NSApplication.shared.activate() }
	}

	var body: some Scene {
		WindowGroup("Audial", id: "main") {
			ContentView()
				.environment(player)
				.environment(nav)
				.preferredColorScheme(.dark)
				.tint(.audialRose)
				.frame(minWidth: 1024, minHeight: 640)
		}
		.defaultSize(width: 1440, height: 900)
		.commands { AudialCommands(player: player, nav: nav) }

		Window("Mini player", id: "mini") {
			MiniPlayerView()
				.environment(player)
				.preferredColorScheme(.dark)
				.tint(.audialRose)
		}
		.windowStyle(.plain)
		.windowBackgroundDragBehavior(.enabled)
		.windowResizability(.contentSize)
		.windowLevel(.floating)
		.defaultPosition(.topTrailing)

		MenuBarExtra("Audial", systemImage: "music.note") {
			MenuBarView()
				.environment(player)
				.preferredColorScheme(.dark)
				.tint(.audialRose)
		}
		.menuBarExtraStyle(.window)

		Settings {
			SettingsView()
				.environment(player)
				.preferredColorScheme(.dark)
				.tint(.audialRose)
		}
	}
}

struct AudialCommands: Commands {
	let player: Player
	let nav: Navigator
	@Environment(\.openWindow) private var openWindow

	var body: some Commands {
		CommandMenu("Controles") {
			Button(player.isPlaying ? "Pausar" : "Tocar") { player.toggle() }
			Button("Próxima") { player.next() }
				.keyboardShortcut(.rightArrow, modifiers: .command)
			Button("Anterior") { player.previous() }
				.keyboardShortcut(.leftArrow, modifiers: .command)
			Divider()
			Button("Aumentar volume") { player.volume = min(1, player.volume + 0.1) }
				.keyboardShortcut(.upArrow, modifiers: .command)
			Button("Diminuir volume") { player.volume = max(0, player.volume - 0.1) }
				.keyboardShortcut(.downArrow, modifiers: .command)
			Divider()
			Button(player.shuffle ? "Desligar aleatório" : "Aleatório") { player.setShuffle(!player.shuffle) }
			Button("Repetir: " + (player.repeatMode == .off ? "desligado" : (player.repeatMode == .all ? "tudo" : "uma"))) {
				player.cycleRepeat()
			}
		}
		CommandGroup(after: .windowArrangement) {
			Button("Mini player") { openWindow(id: "mini") }
				.keyboardShortcut("m", modifiers: [.command, .shift])
			Button("Som e efeitos") { nav.showSound.toggle() }
				.keyboardShortcut("e", modifiers: [.command, .option])
		}
	}
}
