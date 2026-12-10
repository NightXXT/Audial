import SwiftUI

extension Color {
	init(hex: UInt32) {
		self.init(red: Double((hex >> 16) & 0xFF) / 255, green: Double((hex >> 8) & 0xFF) / 255, blue: Double(hex & 0xFF) / 255)
	}

	static let audialBackground = Color(hex: 0x0D0E12)
	static let audialSurface = Color(hex: 0x14161D)
	static let audialElevated = Color(hex: 0x1E2029)
	static let audialRose = Color(hex: 0xF43F5E)
	static let audialRoseLight = Color(hex: 0xFB7185)
	static let audialViolet = Color(hex: 0x8B5CF6)
	static let audialPink = Color(hex: 0xF751A1)
}

/// Capa quadrada com cantos arredondados; sem imagem, um bloco com uma nota.
struct ArtworkView: View {
	let url: URL?
	var size: CGFloat = 160
	var radius: CGFloat = 14
	var round = false

	var body: some View {
		AsyncImage(url: Artwork.sized(url, Int(size * 2))) { phase in
			if let image = phase.image {
				image.resizable().aspectRatio(contentMode: .fill)
			} else {
				ZStack {
					Color.audialElevated
					Image(systemName: "music.note")
						.font(.system(size: size * 0.3))
						.foregroundStyle(.tertiary)
				}
			}
		}
		.frame(width: size, height: size)
		.clipShape(round ? AnyShape(Circle()) : AnyShape(RoundedRectangle(cornerRadius: radius, style: .continuous)))
	}
}

/// Cartão de capa (álbum, playlist, música ou artista). O cartão é conteúdo: sem vidro; sobe 2 px no hover.
struct CoverCard: View {
	let title: String
	let subtitle: String?
	let artwork: URL?
	var round = false
	var size: CGFloat = 168
	let action: () -> Void
	@State private var hover = false

	var body: some View {
		Button(action: action) {
			VStack(alignment: round ? .center : .leading, spacing: 8) {
				ArtworkView(url: artwork, size: size, radius: 16, round: round)
					.shadow(color: .black.opacity(hover ? 0.45 : 0.25), radius: hover ? 14 : 8, y: 6)
				Text(title)
					.font(.headline)
					.lineLimit(2)
					.multilineTextAlignment(round ? .center : .leading)
				if let subtitle, !subtitle.isEmpty {
					Text(subtitle)
						.font(.subheadline)
						.foregroundStyle(.secondary)
						.lineLimit(1)
				}
			}
			.frame(width: size, alignment: round ? .center : .leading)
			.offset(y: hover ? -2 : 0)
			.contentShape(Rectangle())
		}
		.buttonStyle(.plain)
		.onHover { h in withAnimation(.easeOut(duration: 0.15)) { hover = h } }
	}
}

struct SectionTitle: View {
	let text: String
	var body: some View {
		Text(text).font(.title2.bold())
	}
}

/// Aviso discreto (erro ao tocar, sem conexão).
struct Notice: View {
	let text: String
	var icon = "exclamationmark.triangle"
	var body: some View {
		Label(text, systemImage: icon)
			.font(.callout)
			.padding(.horizontal, 14)
			.padding(.vertical, 8)
			.glassEffect(.regular, in: .capsule)
	}
}
