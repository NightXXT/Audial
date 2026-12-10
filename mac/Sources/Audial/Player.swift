import AppKit
import AVFoundation
import MediaPlayer
import Observation
import SwiftUI

enum RepeatMode: String { case off, all, one }

struct EQPreset: Identifiable, Hashable {
	let id: String
	let name: String
	let gains: [Double]

	static let frequencies: [Double] = [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000]
	static let labels = ["31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"]

	/// As mesmas predefinições do Audial no Windows (SoundOptions.Presets).
	static let all: [EQPreset] = [
		EQPreset(id: "flat", name: "Plano", gains: [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
		EQPreset(id: "bass", name: "Grave forte", gains: [6, 5.5, 4.5, 2.5, 0.5, 0, 0, 0, 0, 0]),
		EQPreset(id: "treble", name: "Mais agudos", gains: [0, 0, 0, 0, 0, 0.5, 2, 3.5, 5, 6]),
		EQPreset(id: "vocal", name: "Vocal", gains: [-2, -2, -1, 1, 3, 4, 3.5, 2, 0.5, 0]),
		EQPreset(id: "speech", name: "Fala e podcast", gains: [-6, -4.5, -2, 0.5, 2, 3, 3, 2, 0, -2]),
		EQPreset(id: "night", name: "Volume baixo", gains: [5, 4, 2.5, 1, 0, 0, 0.5, 1.5, 2.5, 3]),
		EQPreset(id: "acoustic", name: "Acústico", gains: [2.5, 2, 1.5, 0.5, 1, 1, 2, 2.5, 2, 1]),
		EQPreset(id: "oldies", name: "Anos 60 e 70", gains: [-2, -1, 1, 2.5, 3, 2.5, 1, -0.5, -1.5, -2.5]),
		EQPreset(id: "blues", name: "Blues", gains: [2, 2.5, 1.5, 1, -0.5, 0, 1, 1.5, 1, 0]),
		EQPreset(id: "classical", name: "Clássico", gains: [3, 2, 1, 0.5, 0, 0, -1, -0.5, 1.5, 2.5]),
		EQPreset(id: "country", name: "Country", gains: [1, 1, 0.5, 0, 0.5, 1.5, 2.5, 2, 2, 1.5]),
		EQPreset(id: "dance", name: "Dança", gains: [5.5, 4.5, 1.5, 0, -0.5, 1, 2, 2.5, 2.5, 2]),
		EQPreset(id: "electronic", name: "Eletrônica", gains: [5, 4.5, 2.5, 0, -1.5, 0, 1, 2.5, 3.5, 4]),
		EQPreset(id: "funk", name: "Funk", gains: [7, 6, 3, 0, -1, 0, 1.5, 1.5, 2, 2]),
		EQPreset(id: "grunge", name: "Grunge", gains: [3, 2.5, 1, 1, -1, -1.5, 1.5, 3, 2, 0.5]),
		EQPreset(id: "jazz", name: "Jazz", gains: [2.5, 2, 1, 1.5, -1, -1, 0, 1, 2, 2.5]),
		EQPreset(id: "metal", name: "Metal", gains: [4, 3.5, 1.5, -1, -2.5, 0, 2, 3.5, 3, 2.5]),
		EQPreset(id: "newage", name: "New Age", gains: [2, 1.5, 0.5, 0, 0, 0.5, 1, 2, 3, 3.5]),
		EQPreset(id: "opera", name: "Ópera", gains: [-1, -0.5, 0, 1, 2.5, 3, 2.5, 1.5, 0.5, 0]),
		EQPreset(id: "pop", name: "Pop", gains: [-1, 1, 2.5, 3, 2, 0, -0.5, -0.5, 1, 1.5]),
		EQPreset(id: "rap", name: "Rap e hip-hop", gains: [6, 5, 3, 1, -1, -0.5, 1, 0, 1.5, 2.5]),
		EQPreset(id: "reggae", name: "Reggae", gains: [4, 4, 2, 0, -2, -1, 0.5, 1.5, 2, 1]),
		EQPreset(id: "rock", name: "Rock", gains: [4.5, 3.5, 2, 0, -1.5, -1, 1, 2.5, 3.5, 4]),
		EQPreset(id: "sertanejo", name: "Sertanejo", gains: [1.5, 1.5, 1, 0.5, 0.5, 1.5, 2.5, 2.5, 1.5, 1]),
		EQPreset(id: "swing", name: "Swing", gains: [1, 0.5, 0, 1, 2, 2, 1, 0.5, 0, -0.5]),
		EQPreset(id: "custom", name: "Personalizado", gains: [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
	]
}

/// O player: fila, AVAudioEngine (arquivo → equalizador de 10 bandas → limitador → saída) e as teclas de mídia.
@MainActor
@Observable
final class Player {
	var queue: [Track] = []
	var index: Int = -1
	var isPlaying = false
	var isLoading = false
	var position: TimeInterval = 0
	var duration: TimeInterval = 0
	var format: String?
	var error: String?
	var shuffle = false
	var repeatMode: RepeatMode = .off

	var volume: Double = UserDefaults.standard.object(forKey: "volume") as? Double ?? 0.5 {
		didSet {
			engine.mainMixerNode.outputVolume = Float(volume)
			UserDefaults.standard.set(volume, forKey: "volume")
		}
	}

	var eqOn: Bool = UserDefaults.standard.bool(forKey: "eqOn") {
		didSet { UserDefaults.standard.set(eqOn, forKey: "eqOn"); applyEQ() }
	}

	var eqPreset: String = UserDefaults.standard.string(forKey: "eqPreset") ?? "flat" {
		didSet { UserDefaults.standard.set(eqPreset, forKey: "eqPreset") }
	}

	var eqGains: [Double] = (UserDefaults.standard.array(forKey: "eqGains") as? [Double]) ?? Array(repeating: 0, count: 10) {
		didSet { UserDefaults.standard.set(eqGains, forKey: "eqGains"); applyEQ() }
	}

	var current: Track? { queue.indices.contains(index) ? queue[index] : nil }
	var upcoming: [Track] { index + 1 < queue.count ? Array(queue[(index + 1)...]) : [] }

	private let engine = AVAudioEngine()
	private let node = AVAudioPlayerNode()
	private let eq = AVAudioUnitEQ(numberOfBands: 10)
	private let limiter = AVAudioUnitEffect(audioComponentDescription: AudioComponentDescription(
		componentType: kAudioUnitType_Effect, componentSubType: kAudioUnitSubType_PeakLimiter,
		componentManufacturer: kAudioUnitManufacturer_Apple, componentFlags: 0, componentFlagsMask: 0))
	@ObservationIgnored private var file: AVAudioFile?
	@ObservationIgnored private var connectedFormat: AVAudioFormat?
	@ObservationIgnored private var startFrame: AVAudioFramePosition = 0
	@ObservationIgnored private var loadGeneration = 0
	@ObservationIgnored private var segment = 0
	@ObservationIgnored private var timer: Timer?
	@ObservationIgnored private var loadTask: Task<Void, Never>?
	@ObservationIgnored private var artworkImage: NSImage?

	init() {
		if eqGains.count != 10 { eqGains = Array(repeating: 0, count: 10) }
		engine.attach(node)
		engine.attach(eq)
		engine.attach(limiter)
		let format = AVAudioFormat(standardFormatWithSampleRate: 44100, channels: 2)
		engine.connect(node, to: eq, format: format)
		engine.connect(eq, to: limiter, format: format)
		engine.connect(limiter, to: engine.mainMixerNode, format: format)
		connectedFormat = format
		engine.mainMixerNode.outputVolume = Float(volume)
		applyEQ()
		engine.prepare()
		setUpRemoteCommands()
	}

	// MARK: - Fila

	func play(_ tracks: [Track], at start: Int = 0) {
		guard tracks.indices.contains(start) else { return }
		queue = tracks
		index = start
		if shuffle { shuffleUpcoming() }
		startCurrent()
	}

	func playShuffled(_ tracks: [Track]) {
		guard !tracks.isEmpty else { return }
		shuffle = true
		play(tracks.shuffled(), at: 0)
	}

	func playNext(_ track: Track) {
		if current == nil { play([track]); return }
		queue.insert(track, at: index + 1)
		prefetchNext()
	}

	func addToQueue(_ track: Track) {
		if current == nil { play([track]); return }
		queue.append(track)
	}

	func jump(to i: Int) {
		guard queue.indices.contains(i) else { return }
		index = i
		startCurrent()
	}

	func removeUpcoming(at offsets: IndexSet) {
		let absolute = IndexSet(offsets.map { $0 + index + 1 })
		queue.remove(atOffsets: absolute)
	}

	func moveUpcoming(from source: IndexSet, to destination: Int) {
		var rest = upcoming
		rest.move(fromOffsets: source, toOffset: destination)
		queue = Array(queue[...index]) + rest
	}

	func clearQueue() {
		guard let c = current else { queue = []; index = -1; return }
		queue = [c]
		index = 0
	}

	func setShuffle(_ on: Bool) {
		shuffle = on
		if on { shuffleUpcoming() }
	}

	func cycleRepeat() {
		repeatMode = repeatMode == .off ? .all : (repeatMode == .all ? .one : .off)
	}

	private func shuffleUpcoming() {
		guard index + 1 < queue.count else { return }
		queue = Array(queue[...index]) + upcoming.shuffled()
	}

	// MARK: - Tocar

	func toggle() {
		if isPlaying { pause() } else { resume() }
	}

	func pause() {
		node.pause()
		isPlaying = false
		updateNowPlaying()
	}

	func resume() {
		guard current != nil else { return }
		if file == nil { startCurrent(); return }
		if !engine.isRunning { try? engine.start() }
		node.play()
		isPlaying = true
		startTimer()
		updateNowPlaying()
	}

	func next() {
		advance(auto: false)
	}

	func previous() {
		if position > 3 || index <= 0 {
			seek(to: 0)
		} else {
			index -= 1
			startCurrent()
		}
	}

	func seek(to time: TimeInterval) {
		guard let f = file else { return }
		let rate = f.processingFormat.sampleRate
		let wasPlaying = isPlaying
		schedule(from: AVAudioFramePosition(max(0, time) * rate))
		position = max(0, min(time, duration))
		if wasPlaying { node.play() }
		updateNowPlaying()
	}

	private func advance(auto: Bool) {
		if auto && repeatMode == .one {
			seek(to: 0)
			if !isPlaying { resume() }
			return
		}
		if index + 1 < queue.count {
			index += 1
			startCurrent()
		} else if repeatMode == .all && !queue.isEmpty {
			index = 0
			startCurrent()
		} else if let last = current, !last.isLocal {
			// fim da fila: continua com o rádio da última música, como o YouTube Music
			Task { [weak self] in
				let radio = (try? await YTMusic.shared.radio(last.id)) ?? []
				guard let self, self.current?.id == last.id, !radio.isEmpty else {
					self?.stopAtEnd()
					return
				}
				self.queue.append(contentsOf: radio.prefix(25))
				self.index += 1
				self.startCurrent()
			}
		} else {
			stopAtEnd()
		}
	}

	private func stopAtEnd() {
		node.stop()
		isPlaying = false
		position = 0
		updateNowPlaying()
	}

	private func startCurrent() {
		guard let track = current else { return }
		loadGeneration += 1
		let generation = loadGeneration
		segment += 1
		node.stop()
		file = nil
		isLoading = true
		isPlaying = false
		error = nil
		position = 0
		duration = track.duration ?? 0
		format = track.isLocal ? "No Mac" : nil
		artworkImage = nil
		updateNowPlaying()
		loadArtwork(for: track)
		loadTask?.cancel()
		loadTask = Task { [weak self] in
			do {
				let url: URL
				if let local = track.localURL {
					url = local
				} else {
					url = try await StreamResolver.shared.file(for: track.id)
				}
				let f = try AVAudioFile(forReading: url)
				var fmt: String? = "No Mac"
				if !track.isLocal { fmt = await StreamResolver.shared.format(of: track.id) }
				guard let self, generation == self.loadGeneration else { return }
				self.format = fmt
				self.begin(f)
			} catch {
				guard let self, generation == self.loadGeneration else { return }
				self.isLoading = false
				self.isPlaying = false
				self.error = (error as? AudialError)?.message ?? "Não foi possível abrir o áudio desta faixa."
				NSLog("Audial: falha ao tocar %@: %@", track.id, String(describing: error))
			}
		}
	}

	private func begin(_ f: AVAudioFile) {
		file = f
		let format = f.processingFormat
		if connectedFormat == nil || connectedFormat!.sampleRate != format.sampleRate || connectedFormat!.channelCount != format.channelCount {
			let running = engine.isRunning
			if running { engine.stop() }
			engine.disconnectNodeOutput(node)
			engine.connect(node, to: eq, format: format)
			connectedFormat = format
			if running { try? engine.start() }
		}
		duration = Double(f.length) / format.sampleRate
		do {
			if !engine.isRunning { try engine.start() }
		} catch {
			self.error = "A saída de áudio do Mac não abriu."
			isLoading = false
			return
		}
		schedule(from: 0)
		node.play()
		isPlaying = true
		isLoading = false
		startTimer()
		updateNowPlaying()
		prefetchNext()
	}

	private func schedule(from frame: AVAudioFramePosition) {
		guard let f = file else { return }
		segment += 1
		let mine = segment
		node.stop()
		let start = max(0, min(frame, f.length - 1))
		startFrame = start
		let count = AVAudioFrameCount(max(0, f.length - start))
		guard count > 0 else { return }
		node.scheduleSegment(f, startingFrame: start, frameCount: count, at: nil, completionCallbackType: .dataPlayedBack) { [weak self] _ in
			Task { @MainActor in self?.segmentEnded(mine) }
		}
	}

	private func segmentEnded(_ mine: Int) {
		guard mine == segment, isPlaying else { return }
		advance(auto: true)
	}

	private func prefetchNext() {
		guard index + 1 < queue.count else { return }
		let next = queue[index + 1]
		guard !next.isLocal else { return }
		Task.detached(priority: .utility) { _ = try? await StreamResolver.shared.file(for: next.id) }
	}

	private func startTimer() {
		guard timer == nil else { return }
		timer = Timer.scheduledTimer(withTimeInterval: 0.25, repeats: true) { [weak self] _ in
			MainActor.assumeIsolated { self?.tick() }
		}
	}

	private func tick() {
		guard isPlaying, let f = file,
			  let nodeTime = node.lastRenderTime, let playerTime = node.playerTime(forNodeTime: nodeTime) else { return }
		let t = Double(startFrame + playerTime.sampleTime) / f.processingFormat.sampleRate
		position = max(0, min(t, duration))
	}

	// MARK: - Equalizador

	func choosePreset(_ id: String) {
		eqPreset = id
		if let p = EQPreset.all.first(where: { $0.id == id }), id != "custom" {
			eqGains = p.gains
		}
		if id != "flat" { eqOn = true }
	}

	func setGain(_ band: Int, _ value: Double) {
		guard eqGains.indices.contains(band) else { return }
		eqGains[band] = (value * 2).rounded() / 2
		eqPreset = "custom"
	}

	private func applyEQ() {
		for (i, band) in eq.bands.enumerated() where i < 10 {
			band.filterType = .parametric
			band.frequency = Float(EQPreset.frequencies[i])
			band.bandwidth = 1.0
			band.gain = Float(eqGains.indices.contains(i) ? eqGains[i] : 0)
			band.bypass = false
		}
		// como no Windows: o pico da curva volta em parte (os primeiros 3 dB não, metade do resto)
		let peak = eqGains.max() ?? 0
		eq.globalGain = Float(-max(0, peak - 3) * 0.5)
		eq.bypass = !eqOn
	}

	// MARK: - Central de controle e teclas de mídia

	private func setUpRemoteCommands() {
		let center = MPRemoteCommandCenter.shared()
		center.togglePlayPauseCommand.addTarget { [weak self] _ in
			Task { @MainActor in self?.toggle() }
			return .success
		}
		center.playCommand.addTarget { [weak self] _ in
			Task { @MainActor in self?.resume() }
			return .success
		}
		center.pauseCommand.addTarget { [weak self] _ in
			Task { @MainActor in self?.pause() }
			return .success
		}
		center.nextTrackCommand.addTarget { [weak self] _ in
			Task { @MainActor in self?.next() }
			return .success
		}
		center.previousTrackCommand.addTarget { [weak self] _ in
			Task { @MainActor in self?.previous() }
			return .success
		}
		center.changePlaybackPositionCommand.addTarget { [weak self] event in
			guard let e = event as? MPChangePlaybackPositionCommandEvent else { return .commandFailed }
			let t = e.positionTime
			Task { @MainActor in self?.seek(to: t) }
			return .success
		}
	}

	private func updateNowPlaying() {
		let center = MPNowPlayingInfoCenter.default()
		guard let t = current else {
			center.nowPlayingInfo = nil
			center.playbackState = .stopped
			return
		}
		var info: [String: Any] = [
			MPMediaItemPropertyTitle: t.title,
			MPMediaItemPropertyArtist: t.artist,
			MPMediaItemPropertyPlaybackDuration: duration,
			MPNowPlayingInfoPropertyElapsedPlaybackTime: position,
			MPNowPlayingInfoPropertyPlaybackRate: isPlaying ? 1.0 : 0.0,
		]
		if let album = t.album { info[MPMediaItemPropertyAlbumTitle] = album }
		if let image = artworkImage {
			info[MPMediaItemPropertyArtwork] = MPMediaItemArtwork(boundsSize: image.size) { _ in image }
		}
		center.nowPlayingInfo = info
		center.playbackState = isPlaying ? .playing : .paused
	}

	private func loadArtwork(for track: Track) {
		guard let url = Artwork.sized(track.artwork, 600) else { return }
		Task { [weak self] in
			guard let result = try? await URLSession.shared.data(from: url), let image = NSImage(data: result.0) else { return }
			guard let self, self.current?.id == track.id else { return }
			self.artworkImage = image
			self.updateNowPlaying()
		}
	}
}
