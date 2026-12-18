package br.com.audial.playback

import android.net.Uri
import android.os.Bundle
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import br.com.audial.data.Track

/**
 * A música vira MediaItem com o endereço "audial://yt/<videoId>": o link de verdade do YouTube só é buscado na
 * hora de tocar (ResolvingDataSource no PlaybackService), porque vence em algumas horas.
 */
object MediaItems {
    const val SCHEME = "audial"
    private const val KEY_DURATION = "audial.duration"
    private const val KEY_SUGGESTED = "audial.suggested"

    fun uriOf(videoId: String): Uri = Uri.parse("$SCHEME://yt/$videoId")

    fun videoIdOf(uri: Uri?): String? = if (uri?.scheme == SCHEME) uri.lastPathSegment else null

    fun fromTrack(track: Track, suggested: Boolean = false): MediaItem {
        val extras = Bundle().apply {
            track.durationSec?.let { putInt(KEY_DURATION, it) }
            putBoolean(KEY_SUGGESTED, suggested)
        }
        val metadata = MediaMetadata.Builder()
            .setTitle(track.title)
            .setArtist(track.artist)
            .setAlbumTitle(track.album)
            .setArtworkUri(track.artworkUrl?.let { Uri.parse(br.com.audial.ui.sizedArtwork(it, 544)) })
            .setDurationMs(track.durationSec?.let { it * 1000L })
            .setIsPlayable(true)
            .setIsBrowsable(false)
            .setExtras(extras)
            .build()
        return MediaItem.Builder()
            .setMediaId(track.id)
            .setUri(uriOf(track.id))
            .setMediaMetadata(metadata)
            .build()
    }

    /** O MediaItem que chega de um controlador vem sem endereço: refaz pelo id. */
    fun withUri(item: MediaItem): MediaItem =
        if (item.localConfiguration != null) item else item.buildUpon().setUri(uriOf(item.mediaId)).build()

    fun toTrack(item: MediaItem): Track {
        val m = item.mediaMetadata
        return Track(
            id = item.mediaId,
            title = m.title?.toString() ?: "",
            artist = m.artist?.toString() ?: "",
            album = m.albumTitle?.toString(),
            durationSec = m.extras?.getInt(KEY_DURATION)?.takeIf { it > 0 },
            artworkUrl = m.artworkUri?.toString(),
        )
    }

    fun isSuggested(item: MediaItem): Boolean = item.mediaMetadata.extras?.getBoolean(KEY_SUGGESTED) == true
}
