package br.com.audial.playback

import android.app.PendingIntent
import android.content.Intent
import android.os.SystemClock
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.common.util.StuckPlayerException
import androidx.media3.datasource.DataSource
import androidx.media3.datasource.ResolvingDataSource
import androidx.media3.datasource.okhttp.OkHttpDataSource
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import androidx.media3.session.MediaSession
import androidx.media3.session.MediaSessionService
import br.com.audial.Log
import br.com.audial.MainActivity
import br.com.audial.data.Track
import br.com.audial.data.YouTubeMusic
import br.com.audial.net.Http
import com.google.common.util.concurrent.Futures
import com.google.common.util.concurrent.ListenableFuture
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.withContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Serviço de primeiro plano da música: o ExoPlayer com a fila toda, a MediaSession (notificação, tela de bloqueio,
 * fone Bluetooth, Android Auto) e o "continuar tocando" quando a fila acaba. Fica vivo com a tela desligada.
 */
class PlaybackService : MediaSessionService() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var session: MediaSession? = null
    private lateinit var player: ExoPlayer
    private var continueJob: Job? = null

    /** A música que o [continueJob] está continuando, e as novas tentativas quando o YouTube recusa. */
    private var continueSeed: String? = null
    private var continueRetry: Job? = null
    private var continueTries = 0

    /** Até quando não pedir mais nada para o "continuar tocando" (relógio do aparelho desde que ligou). */
    private var continueNotBefore = 0L
    private var continueRefused = false
    private var endedAt = 0L

    /** As que vieram das curtidas e do histórico enquanto o YouTube recusava: o estilo continua sendo o de antes delas. */
    private val fromLibrary = HashSet<String>()
    private var libraryJob: Job? = null

    /** Quando a música parou por falta de internet (0: não parou), e as novas tentativas com a rede ruim. */
    private var netStopAt = 0L
    private var netTries = 0
    private var netWait: Job? = null
    private var blockedWait: Job? = null
    private var blockedTries = 0

    /** Novas tentativas quando quem falha é a saída de som (a caixa, o fone), e se a música está parada por causa dela. */
    private var outputTries = 0
    private var outputWait: Job? = null
    private var outputStopped = false

    /** Músicas recusadas puladas em seguida: depois de [MAX_SKIPS], para (uma rádio inteira pode vir recusada). */
    private var skipsInARow = 0

    /** Uma nova tentativa por música quando o link falha (403, link vencido). */
    private val retried = HashSet<String>()

    /** O outro lançamento de cada música não liberada aqui; nulo quando não há, ou quando ela mesma já entrou no lugar. */
    private val twins = HashMap<String, Track?>()
    private var twinJob: Job? = null

    override fun onCreate() {
        super.onCreate()
        // cada abertura usa o cliente do YouTube da vez (ele é trocado quando as conexões ficam presas)
        val http = DataSource.Factory { YouTubeDataSource(OkHttpDataSource.Factory(Http.youtube).createDataSource()) }
        // o que o modo estrada adiantou toca do arquivo (com ou sem rede); o resto, do link do YouTube
        val any = androidx.media3.datasource.DefaultDataSource.Factory(this, http)
        val resolving = ResolvingDataSource.Factory(any) { spec ->
            MediaItems.videoIdOf(spec.uri)?.let(RoadMode::fileFor)?.let { spec.withUri(android.net.Uri.fromFile(it)) } ?: spec
        }
        player = ExoPlayer.Builder(this, Sound.renderersFactory(this))
            .setMediaSourceFactory(DefaultMediaSourceFactory(resolving).setLoadErrorHandlingPolicy(noBlindRetries))
            .setAudioAttributes(
                AudioAttributes.Builder().setUsage(C.USAGE_MEDIA).setContentType(C.AUDIO_CONTENT_TYPE_MUSIC).build(),
                true,
            )
            .setLoadControl(
                // guarda até 5 min de música adiantada (o padrão é 50 s): um buraco na rede passa sem ninguém ouvir
                androidx.media3.exoplayer.DefaultLoadControl.Builder()
                    .setBufferDurationsMs(120_000, 300_000, 1_500, 4_000).build(),
            )
            .setHandleAudioBecomingNoisy(true)
            .setWakeMode(C.WAKE_MODE_NETWORK)
            // a caixa Bluetooth pode aceitar o som e ficar parada: percebe em 10 s (o padrão são 30 s de silêncio)
            .setStuckPlayingDetectionTimeoutMs(10_000)
            .build()
        player.addListener(listener)
        // ligou o modo estrada com a fila já tocando: adianta na hora, sem esperar a troca de música
        scope.launch { Settings.changes.collect { roadQueueChanged() } }
        scope.launch { RoadMode.online.collect { online ->
            if (online) resumeAfterNet()
            if (!online) skipToRoadReady()
            else if (player.mediaItemCount > 0 && player.currentMediaItemIndex == player.mediaItemCount - 1) {
                // a espera era só da rede que caiu; se foi o YouTube que recusou, ela continua valendo
                if (!continueRefused) { continueNotBefore = 0; continueTries = 0 }
                continuePlaying()
            }
        } }
        scope.launch {
            while (true) { kotlinx.coroutines.delay(15_000); if (player.isPlaying) saveForRoad() }
        }
        // trocou de saída (a caixa voltou, ou o som foi para o celular): a música que parou por causa dela segue
        scope.launch { OutputDevices.current.collect { retryOutput() } }
        val open = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        // o "A" do Audial na barra de status
        setMediaNotificationProvider(
            androidx.media3.session.DefaultMediaNotificationProvider.Builder(this).build().apply { setSmallIcon(br.com.audial.R.drawable.ic_notification) },
        )
        session = MediaSession.Builder(this, player)
            .setSessionActivity(open)
            .setCallback(callback)
            .build()
    }

    /**
     * O ExoPlayer tenta o mesmo carregamento de novo sozinho (com o mesmo link). Para link recusado (403/410) ou
     * vídeo recusado isso só gasta tempo e pedidos: o erro sobe na hora e o [listener] decide (link novo, pular, esperar).
     */
    private companion object {
        const val MAX_SKIPS = 5

        val OUTPUT_ERRORS = setOf(
            PlaybackException.ERROR_CODE_AUDIO_TRACK_INIT_FAILED, PlaybackException.ERROR_CODE_AUDIO_TRACK_WRITE_FAILED,
            PlaybackException.ERROR_CODE_AUDIO_TRACK_OFFLOAD_INIT_FAILED, PlaybackException.ERROR_CODE_AUDIO_TRACK_OFFLOAD_WRITE_FAILED,
        )

        /** Intervalo, em segundos, entre os pedidos do "continuar tocando" depois das 2 primeiras. */
        const val CONTINUE_PACE_S = 8
    }

    private val noBlindRetries = object : androidx.media3.exoplayer.upstream.DefaultLoadErrorHandlingPolicy() {
        override fun getRetryDelayMsFor(info: androidx.media3.exoplayer.upstream.LoadErrorHandlingPolicy.LoadErrorInfo): Long {
            val final = generateSequence<Throwable>(info.exception) { it.cause }.any {
                it is StreamResolver.Unplayable || it is StreamResolver.Blocked ||
                    (it is androidx.media3.datasource.HttpDataSource.InvalidResponseCodeException && it.responseCode in setOf(403, 410))
            }
            return if (final) C.TIME_UNSET else super.getRetryDelayMsFor(info)
        }
    }

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo): MediaSession? = session

    private val callback = object : MediaSession.Callback {
        // os itens chegam do controlador sem endereço: refaz o "audial://yt/<id>" de cada um
        override fun onAddMediaItems(
            mediaSession: MediaSession,
            controller: MediaSession.ControllerInfo,
            mediaItems: MutableList<MediaItem>,
        ): ListenableFuture<MutableList<MediaItem>> =
            Futures.immediateFuture(mediaItems.map(MediaItems::withUri).toMutableList())
    }

    private val listener = object : Player.Listener {
        override fun onMediaItemTransition(mediaItem: MediaItem?, reason: Int) {
            retried.clear()
            blockedWait?.cancel()
            netWait?.cancel()
            mediaItem?.let { Library.onPlayed(MediaItems.toTrack(it)) }
            roadQueueChanged()
            skipToRoadReady()
            if (player.currentMediaItemIndex >= player.mediaItemCount - 3) continuePlaying()
            swapNextForSongVersion()
        }

        override fun onTimelineChanged(timeline: androidx.media3.common.Timeline, reason: Int) {
            if (reason == Player.TIMELINE_CHANGE_REASON_PLAYLIST_CHANGED && player.mediaItemCount > 0 &&
                player.currentMediaItemIndex >= player.mediaItemCount - 3
            ) continuePlaying()
            if (reason == Player.TIMELINE_CHANGE_REASON_PLAYLIST_CHANGED) roadQueueChanged()
        }

        override fun onIsPlayingChanged(isPlaying: Boolean) {
            if (isPlaying) { blockedTries = 0; skipsInARow = 0; netStopAt = 0; netTries = 0; netWait?.cancel() } else saveForRoad()
            // "tocando" não prova que a caixa voltou (ela pode aceitar o som e ficar parada): só vale se o tempo andar
            if (isPlaying && outputStopped) scope.launch {
                val at = player.currentPosition
                delay(3_000)
                if (player.isPlaying && player.currentPosition > at + 1_000) {
                    Log.write("Som: voltou em ${OutputDevices.describeNow()}")
                    outputOk()
                }
            }
        }

        override fun onPlayWhenReadyChanged(playWhenReady: Boolean, reason: Int) {
            when (reason) {
                Player.PLAY_WHEN_READY_CHANGE_REASON_AUDIO_FOCUS_LOSS -> Log.write("Som: pausou, o Android deu o som a outro app (ou não liberou)")
                Player.PLAY_WHEN_READY_CHANGE_REASON_AUDIO_BECOMING_NOISY -> Log.write("Som: pausou, a caixa ou o fone desconectou")
            }
            if (!playWhenReady && outputStopped) outputOk() // a pessoa pausou: não tenta mais sozinho
            // a fila que voltou pausada só pede as próximas quando a pessoa dá play
            if (playWhenReady && player.mediaItemCount > 0 && player.currentMediaItemIndex >= player.mediaItemCount - 3) continuePlaying()
        }

        override fun onPlaybackStateChanged(playbackState: Int) {
            watchSlowNet(playbackState)
            if (playbackState == Player.STATE_ENDED) endedAt = SystemClock.elapsedRealtime()
        }

        override fun onPlayerError(error: PlaybackException) {
            val item = player.currentMediaItem ?: return
            val causes = generateSequence<Throwable>(error) { it.cause }.toList()
            Log.write(
                "Player: ${error.errorCodeName} em ${item.mediaId} (${item.mediaMetadata.title}), ${player.currentPosition / 1000} s, saída ${OutputDevices.describeNow()}, " +
                    "${RoadMode.networkNow()}: " + causes.joinToString(" < ") { "${it.javaClass.simpleName}: ${it.message}" },
            )
            // a caixa ou o fone não aceitou o som: a música está boa, então nem link novo nem pular a fila
            if (outputFailed(error, causes)) return waitForOutput()
            StreamResolver.forget(item.mediaId)
            // sem sinal: pula para a próxima que o modo estrada adiantou (sem erro e sem mexer na fila)
            // ou fica nesta, no mesmo ponto, até a internet voltar (pular a fila sem rede só perdia o lugar)
            if (!RoadMode.online.value) {
                if (netStopAt == 0L) netStopAt = SystemClock.elapsedRealtime()
                Log.write("Sem internet: parei nesta e espero ela voltar")
                PlaybackProblem.set("Sem internet. A música volta sozinha quando ela voltar.")
                skipToRoadReady(force = true)
                return
            }
            if (causes.any { it is StreamResolver.Blocked }) return waitForYouTube()
            if (causes.any { it is YouTubeDataSource.LinkRefused }) return linkRefused()
            PlaybackProblem.set(null)
            val unplayable = causes.any { it is StreamResolver.Unplayable }
            if (unplayable && playOtherUpload(item)) return
            // o link pode ter vencido ou a conexão ficou presa: uma tentativa com link e conexão novos
            // (vídeo recusado de vez pula direto: o resolvedor já tentou com identidade nova)
            if (!unplayable && retried.add(item.mediaId)) {
                Http.renewYouTube(Http.youtube)
                val at = player.currentPosition
                player.prepare()
                player.seekTo(at) // sem play(): quem estava pausado continua pausado
            } else if (causes.any { it is java.net.SocketException || it is java.net.UnknownHostException || it is java.net.SocketTimeoutException } && waitForNet()) {
                // a rede diz que está ligada mas não passa nada: espera nesta música em vez de pular
            } else if (unplayable && ++skipsInARow > MAX_SKIPS) {
                Log.write("$MAX_SKIPS músicas recusadas seguidas: parei")
                skipsInARow = 0
            } else if (player.hasNextMediaItem()) {
                player.seekToNextMediaItem()
                player.prepare()
            }
        }
    }

    /**
     * Esta versão não é liberada aqui (cada gravadora escolhe os países): procura outro lançamento da mesma música, do
     * mesmo artista, e toca no lugar. A resposta fica guardada: escolher a mesma música de novo troca na hora. Não
     * achou: segue para a próxima, como antes. False se já se sabe que não há outro.
     */
    private fun playOtherUpload(item: MediaItem): Boolean {
        if (twins.size > 500) twins.clear()
        val known = twins[item.mediaId]
        if (known == null && item.mediaId in twins) return false
        twinJob?.cancel()
        twinJob = scope.launch {
            val track = MediaItems.toTrack(item)
            val answer = if (known != null) Result.success(known) else withTimeoutOrNull(10_000) { runCatching { YouTubeMusic.otherUpload(track) } }
            ensureActive()
            // busca que falhou ou demorou não conta como "não existe": na próxima vez procura de novo
            val twin = answer?.getOrNull()
            if (answer?.isSuccess == true) twins[item.mediaId] = twin
            else Log.write("Procura de outra versão de ${item.mediaId} falhou: ${answer?.exceptionOrNull() ?: "demorou"}")
            val index = player.currentMediaItemIndex
            if (player.currentMediaItem?.mediaId != item.mediaId || player.playerError == null) return@launch
            if (twin != null) {
                Log.write("Versão não liberada: ${item.mediaId} deu lugar a ${twin.id} (${twin.title})")
                twins[twin.id] = null // se ela também não tocar, não fica trocando uma pela outra
                if (continueSeed == item.mediaId) continueSeed = twin.id
                player.replaceMediaItem(index, MediaItems.fromTrack(twin.copy(album = twin.album ?: track.album), MediaItems.isSuggested(item)))
                player.prepare()
            } else if (++skipsInARow <= MAX_SKIPS && player.hasNextMediaItem()) {
                player.seekToNextMediaItem()
                player.prepare()
            }
        }
        return true
    }

    /**
     * O YouTube não liberou esta música nem com outros links: passa para a próxima. Se ele está assim com todas, para aqui
     * (seguir tocaria só o começo de cada uma até esvaziar a fila).
     */
    private fun linkRefused() {
        if (StreamResolver.onlyBeginnings) {
            Log.write("O YouTube só libera o começo das músicas: parei")
            PlaybackProblem.set("O YouTube está liberando só o começo das músicas agora. Tente de novo daqui a uns minutos.")
            return
        }
        if (!player.hasNextMediaItem()) {
            PlaybackProblem.set("O YouTube não liberou esta música agora. Tente de novo ou toque outra.")
            return
        }
        // a próxima já toca, mas sem o aviso parecia que o app pulou a música à toa
        val text = "O YouTube não liberou a música inteira. Passei para a próxima."
        PlaybackProblem.set(text, now = true)
        scope.launch {
            delay(6_000)
            if (PlaybackProblem.now.value == text) PlaybackProblem.set(null)
        }
        player.seekToNextMediaItem()
        player.prepare()
    }

    /** A saída de som falhou: não abriu, recusou o áudio, ou aceitou e ficou parada (o player desiste depois de 10 s). */
    private fun outputFailed(error: PlaybackException, causes: List<Throwable>): Boolean =
        error.errorCode in OUTPUT_ERRORS ||
            causes.any { it is StuckPlayerException && it.stuckType == StuckPlayerException.STUCK_PLAYING_NO_PROGRESS }

    /**
     * Fica na mesma música, no mesmo ponto, e abre a saída de som de novo: já, em 2 s e em 5 s. Não voltou: para e diz
     * que é a caixa. Reconectar a caixa ou mudar a saída ([retryOutput]) continua sozinho; o play também.
     */
    private fun waitForOutput() {
        outputStopped = true
        PlaybackProblem.set(OutputDevices.problemText(), now = true)
        val wait = longArrayOf(0, 2_000, 5_000).getOrNull(outputTries)
        if (wait == null) {
            outputTries = 0
            Log.write("Som: a saída segue sem responder, parei nesta música")
            return
        }
        outputTries++
        Log.write("Som: a saída não respondeu, abro de novo em ${wait / 1000} s ($outputTries de 3)")
        outputWait?.cancel()
        outputWait = scope.launch {
            delay(wait)
            player.prepare()
        }
    }

    private fun outputOk() {
        outputWait?.cancel()
        outputStopped = false
        outputTries = 0
        PlaybackProblem.set(null)
    }

    /** A saída mudou com a música parada por causa dela: tenta na nova. */
    private fun retryOutput() {
        if (!outputStopped || player.playerError == null || !player.playWhenReady) return
        Log.write("Som: saída agora é ${OutputDevices.describeNow()}, tento de novo")
        outputTries = 0
        outputWait?.cancel()
        player.prepare()
    }

    /** Rede ruim, sem o Android avisar que caiu: tenta esta mesma em 5, 15, 30 e 60 s. False quando já tentou tudo. */
    private fun waitForNet(): Boolean {
        val wait = longArrayOf(5_000, 15_000, 30_000, 60_000).getOrNull(netTries) ?: return false.also { netTries = 0 }
        netTries++
        if (netStopAt == 0L) netStopAt = SystemClock.elapsedRealtime()
        Log.write("Rede ruim: nova tentativa em ${wait / 1000} s")
        netWait?.cancel()
        netWait = scope.launch {
            delay(wait)
            player.prepare()
        }
        return true
    }

    /**
     * A internet voltou: a música que parou por causa dela segue do mesmo ponto. Depois de 10 min parada, só no play da
     * pessoa (ninguém quer música começando sozinha muito depois). prepare() não tira ninguém da pausa.
     */
    private fun resumeAfterNet() {
        if (netStopAt == 0L || player.playbackState != Player.STATE_IDLE || player.playerError == null) return
        val stopped = SystemClock.elapsedRealtime() - netStopAt
        if (player.playWhenReady && stopped > 10 * 60_000) return
        Log.write("Internet de volta: a música segue de onde parou")
        netWait?.cancel()
        netTries = 0
        retried.clear()
        Http.renewYouTube(Http.youtube)
        player.prepare()
    }

    /**
     * O YouTube está recusando tudo: fica nesta música e tenta de novo com espera crescente (15 s, 30 s, 1 min, 2 min, ou
     * o descanso do [StreamResolver], quando é maior), em vez de pular a fila inteira. Se continuar recusando, para e deixa o erro na tela.
     */
    private fun waitForYouTube() {
        if (blockedWait?.isActive == true) return
        if (blockedTries >= 4) {
            blockedTries = 0
            Log.write("YouTube segue recusando: parei")
            PlaybackProblem.set("O YouTube segue recusando as músicas. Toque em play para tentar de novo.")
            return
        }
        // antes do fim do descanso nenhum pedido sai: tentar ali só gastava as tentativas
        val wait = maxOf(15_000L shl blockedTries++, StreamResolver.restingMs + 1_000)
        Log.write("YouTube recusando tudo: nova tentativa em ${wait / 1000} s")
        PlaybackProblem.set("O YouTube está recusando as músicas agora. Não é o seu aparelho. Tento de novo sozinho em ${br.com.audial.data.formatTime(wait)}.")
        blockedWait = scope.launch {
            kotlinx.coroutines.delay(wait)
            player.prepare()
        }
    }

    private var slowWatch: Job? = null
    private var played: String? = null

    /**
     * Rede lotada: a música demora a começar, ou para no meio à espera de dados. Ela segue do mesmo ponto no link leve,
     * que veio na mesma resposta do YouTube (nenhum pedido a mais), e as próximas já vêm leves.
     */
    private fun watchSlowNet(playbackState: Int) {
        slowWatch?.cancel()
        val id = player.currentMediaItem?.mediaId ?: return
        if (playbackState == Player.STATE_READY) { played = id; return }
        if (playbackState != Player.STATE_BUFFERING) return
        slowWatch = scope.launch {
            val begun = played == id && player.currentPosition > 1_000
            delay(if (begun) 1_500 else 2_500)
            // o link pode nem ter chegado ainda: o leve vem junto com ele
            while (player.playbackState == Player.STATE_BUFFERING && player.currentMediaItem?.mediaId == id) {
                if (player.playWhenReady && !StreamResolver.isLight(id) && StreamResolver.knowsLight(id) && RoadMode.fileFor(id) == null && RoadMode.online.value) {
                    delay(if (begun) 500 else 2_500)
                    if (player.playbackState != Player.STATE_BUFFERING || player.currentMediaItem?.mediaId != id) return@launch
                    StreamResolver.noteSlow(if (begun) "a música parou" else "a música não chegava")
                    Log.write("Segue de ${player.currentPosition / 1000} s no link leve")
                    val at = player.currentPosition
                    player.stop()
                    player.seekTo(at)
                    player.prepare()
                    return@launch
                }
                delay(300)
            }
        }
    }

    /** O autoplay da sessão: começa no estilo da música escolhida e continua enquanto as sugeridas tocam. */
    private var autoplay: br.com.audial.data.Autoplay? = null

    /**
     * "Continuar tocando": quando começa a última da fila, entram as próximas no jeito do YouTube (pedrada atrás da
     * outra, no mesmo estilo), uma a uma, 8 por vez, quando faltam 3; marcadas como sugeridas. Se o autoplay não achar nada, a
     * rádio do YouTube Music.
     */
    private fun continuePlaying() {
        if (!Settings.continuePlaying || player.mediaItemCount == 0 || player.repeatMode != Player.REPEAT_MODE_OFF) return
        if (!player.playWhenReady) return
        // continua do fim da fila (faltando 3, a fila ganha mais 8: sempre tem o que vem a seguir)
        val last = player.getMediaItemAt(player.mediaItemCount - 1)
        if (continueJob?.isActive == true) {
            // outra música foi escolhida enquanto procurava: o que viria era para a fila antiga
            if (MediaItems.isSuggested(last) || last.mediaId == continueSeed) return
            continueJob?.cancel()
        }
        // ainda na espera de uma recusa: a tentativa marcada cuida disso, seja qual for a música
        if (SystemClock.elapsedRealtime() < continueNotBefore) return
        continueRetry?.cancel()
        continueSeed = last.mediaId
        continueJob = scope.launch {
            musicFirst()
            val from = styleItem()
            val seed = MediaItems.toTrack(from)
            var added = 0
            try {
                // a última da fila foi escolhida pela pessoa: o estilo recomeça dela
                if (!MediaItems.isSuggested(from)) autoplay = null
                val auto = autoplay ?: br.com.audial.data.Autoplay.forSeed(seed)
                ensureActive()
                autoplay = auto
                val skip = ((0 until player.mediaItemCount).map { player.getMediaItemAt(it).mediaId } +
                    Library.history.value.take(30).map { it.id }).toMutableSet()
                var current = seed
                while (added < 8 && player.currentMediaItem != null) {
                    val next = withTimeoutOrNull(12_000) { auto.next(current, skip) } ?: break
                    ensureActive()
                    skip += next.id
                    player.addMediaItem(MediaItems.fromTrack(next, suggested = true))
                    if (player.currentMediaItemIndex + 1 == player.mediaItemCount - 1) swapNextForSongVersion()
                    playIfWaiting()
                    current = next
                    added++
                    // com 2 à frente não há pressa: pedir as 8 de uma vez fazia o Google recusar ("consultas automatizadas")
                    // (quem pula rápido até o fim não espera)
                    if (added in 2..7) repeat(CONTINUE_PACE_S) { if (player.currentMediaItemIndex < player.mediaItemCount - 2) delay(1_000) }
                }
                if (added == 0) {
                    val radio = YouTubeMusic.radio(seed.id).filter { it.id !in skip }.take(20)
                    ensureActive()
                    if (radio.isNotEmpty() && player.mediaItemCount > 0 && player.getMediaItemAt(player.mediaItemCount - 1).mediaId == continueSeed) {
                        player.addMediaItems(radio.map { MediaItems.fromTrack(it, suggested = true) })
                        swapNextForSongVersion()
                        playIfWaiting()
                    }
                }
                libraryJob?.cancel()
                continueTries = 0
                continueRefused = false
                Log.write("Continuar tocando: $added no jeito do YouTube depois de ${seed.title}")
            } catch (e: br.com.audial.data.MusicException) {
                ensureActive()
                Log.write("Continuar tocando: $added antes de falhar (${e.message})")
                continueLater(e.refused)
            }
        }
    }

    /** A última da fila que não veio da biblioteca ([fromLibrary]): é ela que dá o estilo. */
    private fun styleItem(): MediaItem {
        val items = (player.mediaItemCount - 1 downTo 0).map { player.getMediaItemAt(it) }
        return items.firstOrNull { !MediaItems.isSuggested(it) || it.mediaId !in fromLibrary } ?: items.first()
    }

    /**
     * Enquanto o YouTube não responde, a música não para: quando a última está acabando, entra uma das curtidas ou do
     * histórico, uma por vez (assim que o YouTube voltar, as próximas são dele de novo).
     */
    private fun playLibraryMeanwhile() {
        if (libraryJob?.isActive == true) return
        libraryJob = scope.launch {
            while (true) {
                delay(1_000)
                if (player.mediaItemCount == 0) return@launch
                if (player.hasNextMediaItem() || !player.playWhenReady || !Settings.continuePlaying || !RoadMode.online.value) continue
                if (continueJob?.isActive == true) continue // a resposta ainda pode vir
                val ended = player.playbackState == Player.STATE_ENDED
                if (ended && SystemClock.elapsedRealtime() - endedAt > 5 * 60_000) return@launch
                if (!ended && (player.playbackState != Player.STATE_READY || player.duration == C.TIME_UNSET || player.duration - player.currentPosition > 20_000)) continue
                val queue = (0 until player.mediaItemCount).map { MediaItems.toTrack(player.getMediaItemAt(it)) }
                val next = br.com.audial.data.Autoplay.fromLibrary(MediaItems.toTrack(styleItem()), autoplay, queue, Library.liked.value, Library.history.value)
                    ?: return@launch
                Log.write("Continuar tocando: das suas músicas, ${next.title}")
                fromLibrary += next.id
                player.addMediaItem(MediaItems.fromTrack(next, suggested = true))
                if (ended) playIfWaiting() else prefetchNext(player.mediaItemCount - 1)
            }
        }
    }

    /** A fila acabou esperando a resposta: segue tocando, se faz pouco tempo (seekToNext não tira ninguém da pausa). */
    private fun playIfWaiting() {
        if (player.playbackState == Player.STATE_ENDED && player.hasNextMediaItem() &&
            SystemClock.elapsedRealtime() - endedAt < 5 * 60_000
        ) player.seekToNextMediaItem()
    }

    /**
     * O YouTube recusou ou a rede falhou: sem isto a música parava no fim da fila. Tenta de novo com espera crescente e um
     * pedido só por vez, mais longa quando é recusa (1, 3 e 5 min); depois para, e só uma música nova tenta outra vez,
     * passados 10 min. Sem internet não gasta tentativa: a volta da rede chama de novo.
     */
    private fun continueLater(refused: Boolean) {
        if (!RoadMode.online.value) return
        playLibraryMeanwhile()
        continueRefused = refused
        val waits = if (refused) longArrayOf(60_000, 180_000, 300_000) else longArrayOf(20_000, 60_000, 180_000)
        val wait = waits.getOrNull(continueTries)
        continueNotBefore = SystemClock.elapsedRealtime() + (wait ?: 600_000)
        if (wait == null) { continueTries = 0; Log.write("Continuar tocando: segue sem resposta, volto a tentar em 10 min"); return }
        continueTries++
        Log.write("Continuar tocando: nova tentativa em ${wait / 1000} s")
        continueRetry = scope.launch {
            delay(wait)
            continueRetry = null // senão continuePlaying cancelaria este próprio trabalho
            continueNotBefore = 0
            if (player.mediaItemCount > 0 && player.currentMediaItemIndex >= player.mediaItemCount - 3) continuePlaying()
        }
    }

    /**
     * Um clipe na fila dá lugar à versão de áudio oficial da mesma música (sem introdução nem esquete, e a letra
     * sincronizada bate com ela). Feito para a próxima da fila, enquanto a atual toca.
     */
    private fun swapNextForSongVersion() {
        val index = player.currentMediaItemIndex + 1
        if (index >= player.mediaItemCount) return
        val next = player.getMediaItemAt(index)
        // já adiantada pelo modo estrada: fica como está (trocar jogaria fora o arquivo)
        if (RoadMode.has(next.mediaId)) return prefetchNext(index)
        nextJob?.cancel()
        nextJob = scope.launch {
            delay(1_500) // quem pula várias seguidas não gasta pedidos com as que nem vai ouvir
            musicFirst()
            val track = MediaItems.toTrack(next)
            val song = withTimeoutOrNull(6_000) { runCatching { YouTubeMusic.songVersion(track) }.getOrNull() }
            ensureActive()
            if (song != null && index < player.mediaItemCount && player.getMediaItemAt(index).mediaId == next.mediaId) {
                if (continueSeed == next.mediaId) continueSeed = song.id // é a mesma música: a procura em andamento vale
                player.replaceMediaItem(index, MediaItems.fromTrack(song.copy(album = song.album ?: track.album), MediaItems.isSuggested(next)))
            }
            prefetchNext(index)
        }
    }

    private var nextJob: Job? = null

    /** A música escolhida ainda está chegando: o que é para depois espera, para não disputar a internet com ela. */
    private suspend fun musicFirst() {
        var waited = 0
        while (player.playbackState == Player.STATE_BUFFERING && player.playWhenReady && waited++ < 150) delay(200)
    }

    /** Avisa o modo estrada da fila (da que toca em diante) e salva a fila inteira para sobreviver ao app morto. */
    private fun roadQueueChanged() {
        if (!RoadMode.enabled) return
        val from = player.currentMediaItemIndex.coerceAtLeast(0)
        RoadMode.queueChanged((from until player.mediaItemCount).map { MediaItems.toTrack(player.getMediaItemAt(it)) })
        saveForRoad()
    }

    private fun saveForRoad() {
        if (!RoadMode.enabled || player.mediaItemCount == 0) return
        val items = (0 until player.mediaItemCount).map(player::getMediaItemAt)
        RoadMode.saveQueue(RoadMode.SavedQueue(items.map(MediaItems::toTrack), items.map(MediaItems::isSuggested), player.currentMediaItemIndex, player.currentPosition))
    }

    /**
     * Sem sinal e a música da vez não foi adiantada: vai para a próxima que foi (a ordem da fila não muda). Sem
     * [force], só se ela ainda não começou a tocar (o que já carregou toca até o fim).
     */
    private fun skipToRoadReady(force: Boolean = false) {
        if (RoadMode.online.value || !RoadMode.enabled || player.mediaItemCount == 0) return
        val cur = player.currentMediaItemIndex
        if (RoadMode.has(player.getMediaItemAt(cur).mediaId)) return
        if (!force && player.isPlaying && player.bufferedPosition > player.currentPosition + 5_000) return
        val next = (cur + 1 until player.mediaItemCount).firstOrNull { RoadMode.has(player.getMediaItemAt(it).mediaId) }
        if (next == null) { Log.write("Sem sinal e nada adiantado depois desta"); return }
        Log.write("Sem sinal: pulei para a próxima adiantada (${next - cur} à frente)")
        val play = player.playWhenReady
        player.seekTo(next, 0)
        player.prepare()
        player.playWhenReady = play
    }

    /** Busca já o link da próxima, para a troca de faixa ser instantânea (uma só, sem insistir). */
    private fun prefetchNext(index: Int) {
        if (index >= player.mediaItemCount || StreamResolver.looksBlocked) return
        val id = player.getMediaItemAt(index).mediaId
        if (RoadMode.has(id) || !RoadMode.online.value) return
        scope.launch(Dispatchers.IO) { runCatching { StreamResolver.resolve(id) } }
    }

    override fun onTaskRemoved(rootIntent: Intent?) {
        // tirou o app dos recentes com a música parada: o serviço vai junto
        val p = session?.player
        if (p == null || !p.playWhenReady || p.mediaItemCount == 0) stopSelf()
    }

    override fun onDestroy() {
        scope.cancel()
        session?.run {
            player.release()
            release()
        }
        session = null
        super.onDestroy()
    }
}
