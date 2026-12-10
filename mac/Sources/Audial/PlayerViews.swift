import AppKit
import SwiftUI

/// Barra do player: uma cápsula de vidro flutuando sobre o conteúdo. Dentro dela os botões são só ícones (nada de
/// vidro sobre vidro); o tocar/pausar é o único com cor.
struct PlayerBar: View {
	@Environment(Player.self) private var player
	@Environment(Navigator.self) private var nav
	@Environment(\.openWindow) private var openWindow

	var body: some View {
		@Bindable var player = player
		HStack(spacing: 18) {
			HStack(spacing: 12) {
				ArtworkView(url: player.current?.artwork, size: 46, radius: 10)
				VStack(alignment: .leading, spacing: 2) {
					Text(player.current?.title ?? "Pronto para tocar").font(.headline).lineLimit(1)
					Text(player.current?.artist ?? "Audial para Mac").font(.subheadline).foregroundStyle(.secondary).lineLimit(1)
				}
			}
			.frame(width: 250, alignment: .leading)

			Spacer(minLength: 8)

			VStack(spacing: 4) {
				TransportButtons(size: 34)
				ProgressRow()
					.frame(maxWidth: 520)
			}

			Spacer(minLength: 8)

			HStack(spacing: 14) {
				if let format = player.format {
					Text(format)
						.font(.caption.weight(.semibold))
						.foregroundStyle(Color.audialRoseLight)
						.padding(.horizontal, 8)
						.padding(.vertical, 3)
						.background(Color.audialRose.opacity(0.15), in: Capsule())
				}
				Button { openWindow(id: "mini") } label: { Image(systemName: "pip.enter") }
					.buttonStyle(.plain)
					.help("Mini player")
				Image(systemName: player.volume == 0 ? "speaker.slash.fill" : "speaker.wave.2.fill")
					.foregroundStyle(.secondary)
				Slider(value: $player.volume, in: 0...1)
					.frame(width: 100)
					.help("Volume")
			}
			.frame(width: 290, alignment: .trailing)
		}
		.padding(.horizontal, 20)
		.padding(.vertical, 10)
		.glassEffect(.regular, in: .capsule)
	}
}

struct TransportButtons: View {
	var size: CGFloat = 34
	var compact = false
	@Environment(Player.self) private var player

	var body: some View {
		HStack(spacing: compact ? 14 : 20) {
			if !compact {
				Button { player.setShuffle(!player.shuffle) } label: {
					Image(systemName: "shuffle").foregroundStyle(player.shuffle ? Color.audialRose : .secondary)
				}
				.help("Aleatório")
			}
			Button { player.previous() } label: { Image(systemName: "backward.fill") }
				.help("Anterior")
			Button { player.toggle() } label: {
				ZStack {
					Circle().fill(Color.audialRose)
					if player.isLoading {
						ProgressView().controlSize(.small).tint(.white)
					} else {
						Image(systemName: player.isPlaying ? "pause.fill" : "play.fill")
							.font(.system(size: size * 0.42, weight: .bold))
							.foregroundStyle(.white)
					}
				}
				.frame(width: size, height: size)
			}
			.help(player.isPlaying ? "Pausar" : "Tocar")
			Button { player.next() } label: { Image(systemName: "forward.fill") }
				.help("Próxima")
			if !compact {
				Button { player.cycleRepeat() } label: {
					Image(systemName: player.repeatMode == .one ? "repeat.1" : "repeat")
						.foregroundStyle(player.repeatMode == .off ? .secondary : Color.audialRose)
				}
				.help("Repetir")
			}
		}
		.buttonStyle(.plain)
		.font(.system(size: 15))
	}
}

struct ProgressRow: View {
	@Environment(Player.self) private var player
	@State private var scrub: Double?

	var body: some View {
		HStack(spacing: 10) {
			Text(Format.time(scrub ?? player.position)).monospacedDigit()
			Slider(
				value: Binding(get: { scrub ?? player.position }, set: { scrub = $0 }),
				in: 0...max(player.duration, 1),
				onEditingChanged: { editing in
					if !editing, let s = scrub {
						player.seek(to: s)
						scrub = nil
					}
				}
			)
			.controlSize(.small)
			.disabled(player.current == nil || player.duration <= 0)
			Text(Format.time(player.duration > 0 ? player.duration : player.current?.duration)).monospacedDigit()
		}
		.font(.caption)
		.foregroundStyle(.secondary)
	}
}

// MARK: - Som e efeitos

struct SoundPanel: View {
	@Environment(Player.self) private var player
	@Environment(Navigator.self) private var nav

	var body: some View {
		@Bindable var player = player
		Form {
			Section("Equalizador (10 bandas)") {
				Toggle("Ligado", isOn: $player.eqOn)
				Picker("Predefinição", selection: Binding(get: { player.eqPreset }, set: { player.choosePreset($0) })) {
					ForEach(EQPreset.all) { Text($0.name).tag($0.id) }
				}
				HStack(alignment: .bottom, spacing: 0) {
					ForEach(0..<10, id: \.self) { i in
						VStack(spacing: 6) {
							Text(String(format: "%+.0f", player.eqGains[i]))
								.font(.caption2.monospacedDigit())
								.foregroundStyle(.secondary)
							Slider(value: Binding(get: { player.eqGains[i] }, set: { player.setGain(i, $0) }), in: -12...12)
								.controlSize(.mini)
								.rotationEffect(.degrees(-90))
								.frame(width: 140)
								.frame(width: 26, height: 140)
							Text(EQPreset.labels[i]).font(.caption2).foregroundStyle(.secondary)
						}
						.frame(maxWidth: .infinity)
					}
				}
				.disabled(!player.eqOn)
				.opacity(player.eqOn ? 1 : 0.5)
			}

			Section {
				Toggle("Som espacial", isOn: .constant(false)).disabled(true)
				Toggle("Automix", isOn: .constant(false)).disabled(true)
				Toggle("Volume igual entre as músicas", isOn: .constant(false)).disabled(true)
			} header: {
				Text("Processamento de áudio")
			} footer: {
				Text("O som espacial, o Automix e o volume igual estão sendo portados do Windows e chegam na próxima versão do Mac.")
			}

			Section("Saída de áudio") {
				Label("Saída padrão do sistema", systemImage: "hifispeaker")
				Text("Para trocar entre alto-falantes, AirPods e fones, use o Som na barra de menus do Mac.")
					.font(.caption)
					.foregroundStyle(.secondary)
			}
		}
		.formStyle(.grouped)
		.toolbar {
			ToolbarItem {
				Button { nav.showSound = false } label: { Label("Fechar", systemImage: "xmark") }
					.help("Fechar Som e efeitos")
			}
		}
	}
}

// MARK: - Mini player, barra de menus e ajustes

struct MiniPlayerView: View {
	@Environment(Player.self) private var player
	@Environment(\.openWindow) private var openWindow
	@Environment(\.dismissWindow) private var dismissWindow

	var body: some View {
		VStack(spacing: 10) {
			HStack(spacing: 12) {
				ArtworkView(url: player.current?.artwork, size: 64, radius: 12)
				VStack(alignment: .leading, spacing: 3) {
					Text(player.current?.title ?? "Pronto para tocar").font(.headline).lineLimit(1)
					Text(player.current?.artist ?? "Audial").font(.subheadline).foregroundStyle(.secondary).lineLimit(1)
				}
				Spacer(minLength: 4)
				Button {
					openWindow(id: "main")
					NSApplication.shared.activate()
					dismissWindow(id: "mini")
				} label: {
					Image(systemName: "arrow.up.left.and.arrow.down.right")
				}
				.buttonStyle(.plain)
				.help("Voltar para a janela grande")
			}
			HStack {
				TransportButtons(size: 30, compact: true)
				Spacer()
				Text("\(Format.time(player.position)) / \(Format.time(player.duration))")
					.font(.caption.monospacedDigit())
					.foregroundStyle(.secondary)
			}
			ProgressView(value: min(player.position, max(player.duration, 1)), total: max(player.duration, 1))
				.progressViewStyle(.linear)
				.tint(.audialRose)
				.controlSize(.mini)
		}
		.padding(16)
		.frame(width: 360)
		.glassEffect(.regular, in: .rect(cornerRadius: 24))
		.containerBackground(.clear, for: .window)
	}
}

struct MenuBarView: View {
	@Environment(Player.self) private var player
	@Environment(\.openWindow) private var openWindow

	var body: some View {
		VStack(alignment: .leading, spacing: 12) {
			HStack(spacing: 12) {
				ArtworkView(url: player.current?.artwork, size: 52, radius: 10)
				VStack(alignment: .leading, spacing: 2) {
					Text(player.current?.title ?? "Nada tocando").font(.headline).lineLimit(1)
					Text(player.current?.artist ?? "Audial").font(.subheadline).foregroundStyle(.secondary).lineLimit(1)
				}
			}
			TransportButtons(size: 30, compact: true)
				.frame(maxWidth: .infinity)
			Divider()
			Button("Abrir Audial") {
				openWindow(id: "main")
				NSApplication.shared.activate()
			}
			Button("Mini player") { openWindow(id: "mini") }
			Button("Sair do Audial") { NSApplication.shared.terminate(nil) }
		}
		.buttonStyle(.plain)
		.padding(16)
		.frame(width: 280)
	}
}

struct SettingsView: View {
	@Environment(Player.self) private var player

	var body: some View {
		@Bindable var player = player
		TabView {
			Tab("Conta", systemImage: "person.crop.circle") {
				Form {
					LabeledContent("Conta", value: "Sem conta")
					Text("Busca e toca o catálogo público, sem anúncio e sem rastreamento. Entrar com a conta do YouTube Music chega depois no Mac.")
						.foregroundStyle(.secondary)
				}
				.formStyle(.grouped)
			}
			Tab("Som", systemImage: "slider.vertical.3") {
				Form {
					Toggle("Equalizador", isOn: $player.eqOn)
					LabeledContent("Volume") {
						Slider(value: $player.volume, in: 0...1).frame(width: 200)
					}
					Text("O resto fica em Som e efeitos (⌥⌘E).").foregroundStyle(.secondary)
				}
				.formStyle(.grouped)
			}
			Tab("Atalhos", systemImage: "command") {
				Form {
					LabeledContent("Buscar", value: "⌘F")
					LabeledContent("Próxima / anterior", value: "⌘→ / ⌘←")
					LabeledContent("Volume", value: "⌘↑ / ⌘↓")
					LabeledContent("Mini player", value: "⇧⌘M")
					LabeledContent("Som e efeitos", value: "⌥⌘E")
					LabeledContent("Ajustes", value: "⌘,")
					Text("As teclas de mídia do teclado e a Central de Controle também comandam o Audial.").foregroundStyle(.secondary)
				}
				.formStyle(.grouped)
			}
			Tab("Armazenamento", systemImage: "internaldrive") {
				Form {
					LabeledContent("Cache das músicas", value: "~/Library/Caches/Audial")
					Text("Guarda só as músicas dos últimos 3 dias, para tocar de novo sem baixar.").foregroundStyle(.secondary)
				}
				.formStyle(.grouped)
			}
			Tab("Sobre", systemImage: "info.circle") {
				Form {
					LabeledContent("Versão", value: "Audial para Mac 0.1 (prévia)")
					Text("Grátis, sem conta, sem anúncio e sem rastreamento.")
					Text("Não é afiliado ao YouTube nem ao Google.").foregroundStyle(.secondary)
				}
				.formStyle(.grouped)
			}
		}
		.frame(width: 560, height: 380)
	}
}
