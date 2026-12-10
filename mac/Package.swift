// swift-tools-version:6.0
// Audial para Mac: app nativo em SwiftUI com o Liquid Glass do macOS 26.
// Compilar: sh build-app.sh  (gera build/Audial.app)
import PackageDescription

let package = Package(
	name: "Audial",
	platforms: [.macOS("26.0")],
	targets: [
		.executableTarget(
			name: "Audial",
			path: "Sources/Audial",
			swiftSettings: [.swiftLanguageMode(.v5)]
		)
	]
)
