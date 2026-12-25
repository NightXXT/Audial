package br.com.audial

import android.app.Application
import br.com.audial.net.Http
import br.com.audial.net.NewPipeDownloader
import br.com.audial.playback.Library
import br.com.audial.playback.Settings
import br.com.audial.playback.Sound
import coil3.ImageLoader
import coil3.PlatformContext
import coil3.SingletonImageLoader
import coil3.network.okhttp.OkHttpNetworkFetcherFactory
import coil3.request.crossfade
import org.schabi.newpipe.extractor.NewPipe
import org.schabi.newpipe.extractor.localization.ContentCountry
import org.schabi.newpipe.extractor.localization.Localization

class AudialApp : Application(), SingletonImageLoader.Factory {
    override fun onCreate() {
        super.onCreate()
        Settings.init(this)
        Library.init(this)
        br.com.audial.data.KnownSongs.init(filesDir)
        br.com.audial.data.SearchTurns.init(filesDir)
        Sound.init(this)
        br.com.audial.playback.OutputDevices.init(this)
        br.com.audial.playback.PcRemote.init(this)
        br.com.audial.playback.Handoff.init(this)
        br.com.audial.playback.RoadMode.init(this)
        NewPipe.init(NewPipeDownloader, Localization("pt", "BR"), ContentCountry("BR"))
        Log.init(this)
    }

    override fun newImageLoader(context: PlatformContext): ImageLoader =
        ImageLoader.Builder(context)
            .components { add(OkHttpNetworkFetcherFactory(callFactory = { Http.client })) }
            .crossfade(true)
            .build()
}
