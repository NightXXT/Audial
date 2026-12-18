package br.com.audial.ui

import android.content.Context
import android.os.Build
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.material3.ColorScheme
import androidx.compose.material3.MaterialExpressiveTheme
import androidx.compose.material3.MotionScheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.dynamicDarkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.palette.graphics.Palette
import br.com.audial.playback.Library
import br.com.audial.playback.PlayerConnection
import br.com.audial.playback.Settings
import coil3.SingletonImageLoader
import coil3.request.ImageRequest
import coil3.request.SuccessResult
import coil3.request.allowHardware
import coil3.toBitmap
import com.materialkolor.PaletteStyle
import com.materialkolor.dynamicColorScheme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.util.concurrent.ConcurrentHashMap

/** O esquema escuro gerado do rosa do Audial (#F43F5E), o mesmo do beta. */
val AudialScheme = darkColorScheme(
    primary = Color(0xFFFFB2BB),
    onPrimary = Color(0xFF67001F),
    primaryContainer = Color(0xFF8E0F35),
    onPrimaryContainer = Color(0xFFFFD9DC),
    secondaryContainer = Color(0xFF5C3F43),
    onSecondaryContainer = Color(0xFFFFD9DC),
    tertiary = Color(0xFFD0BCFF),
    onTertiary = Color(0xFF381E72),
    background = Color(0xFF191113),
    surface = Color(0xFF191113),
    surfaceContainerLowest = Color(0xFF140C0E),
    surfaceContainerLow = Color(0xFF22191B),
    surfaceContainer = Color(0xFF261D1F),
    surfaceContainerHigh = Color(0xFF31282A),
    surfaceContainerHighest = Color(0xFF3D3234),
    onSurface = Color(0xFFF0DEE0),
    onBackground = Color(0xFFF0DEE0),
    onSurfaceVariant = Color(0xFFD6C2C4),
    outline = Color(0xFF9F8C8E),
    outlineVariant = Color(0xFF524345),
    errorContainer = Color(0xFF93000A),
    onErrorContainer = Color(0xFFFFDAD6),
)

/** A cor marcante de cada capa (guardada por endereço: voltar a uma música não lê a imagem de novo). */
private object CoverColor {
    private val cache = ConcurrentHashMap<String, Int>()

    suspend fun of(context: Context, url: String): Color? {
        cache[url]?.let { return Color(it) }
        val request = ImageRequest.Builder(context).data(url).size(160).allowHardware(false).build()
        val bitmap = (SingletonImageLoader.get(context).execute(request) as? SuccessResult)?.image?.toBitmap() ?: return null
        val rgb = withContext(Dispatchers.Default) {
            val p = Palette.from(bitmap).maximumColorCount(16).generate()
            // a cor viva da capa; numa capa sem cor (preto e branco), a que mais aparece
            (p.vibrantSwatch ?: p.lightVibrantSwatch ?: p.darkVibrantSwatch ?: p.dominantSwatch)?.rgb
        } ?: return null
        if (cache.size > 200) cache.clear()
        cache[url] = rgb
        return Color(rgb)
    }
}

/**
 * Material 3 Expressive, escuro. As cores vêm da capa que está tocando (mudam suavemente a cada música), do papel de
 * parede (Android 12+) ou do rosa do Audial, conforme as Configurações.
 */
@Composable
fun AudialTheme(content: @Composable () -> Unit) {
    val changes by Settings.changes.collectAsState()
    val source = changes.let { Settings.colorSource }
    val context = LocalContext.current
    val player by PlayerConnection.state.collectAsState()
    var seed by remember { mutableStateOf<Color?>(null) }
    val history by Library.history.collectAsState()
    // parado, fica a capa da última música ouvida
    val artwork = player.track?.artworkUrl ?: history.firstOrNull()?.artworkUrl
    LaunchedEffect(artwork, source) {
        if (source == "cover" && artwork != null) runCatching { CoverColor.of(context, artwork) }.getOrNull()?.let { seed = it }
    }
    val target = when {
        source == "cover" && seed != null -> remember(seed) { dynamicColorScheme(seedColor = seed!!, isDark = true, style = PaletteStyle.TonalSpot) }
        source == "wallpaper" && Build.VERSION.SDK_INT >= Build.VERSION_CODES.S -> dynamicDarkColorScheme(context)
        else -> AudialScheme
    }
    val black = when (changes.let { Settings.blackBackground }) {
        "on" -> true
        "off" -> false
        else -> remember { Panel.looksOled(context) }
    }
    MaterialExpressiveTheme(colorScheme = animated(if (black) target.onBlack() else target), motionScheme = MotionScheme.expressive(), content = content)
}

/**
 * Fundo preto puro, para telas OLED/AMOLED: o pixel preto fica apagado (preto de verdade e menos bateria). Os cartões
 * continuam um pouco acima do preto, com a cor do tema, para não sumirem.
 */
private fun ColorScheme.onBlack(): ColorScheme {
    fun dim(c: Color, k: Float) = androidx.compose.ui.graphics.lerp(c, Color.Black, k)
    return copy(
        background = Color.Black, surface = Color.Black, surfaceContainerLowest = Color.Black,
        surfaceContainerLow = dim(surfaceContainerLow, 0.6f), surfaceContainer = dim(surfaceContainer, 0.45f),
        surfaceContainerHigh = dim(surfaceContainerHigh, 0.35f), surfaceContainerHighest = dim(surfaceContainerHighest, 0.3f),
    )
}

/**
 * O Android não diz se a tela é OLED ou LCD. Quase toda OLED de celular (intermediários e topo de linha) aceita HDR
 * ou cor ampla; as LCD/IPS dos aparelhos de entrada quase nunca. É uma estimativa: as Configurações deixam escolher.
 */
object Panel {
    fun looksOled(context: android.content.Context): Boolean = runCatching {
        val wide = context.resources.configuration.isScreenWideColorGamut
        val display = if (Build.VERSION.SDK_INT >= 30) context.display else
            @Suppress("DEPRECATION") (context.getSystemService(android.content.Context.WINDOW_SERVICE) as android.view.WindowManager).defaultDisplay
        @Suppress("DEPRECATION")
        val hdr = if (Build.VERSION.SDK_INT >= 34) display?.mode?.supportedHdrTypes?.isNotEmpty() == true
        else display?.hdrCapabilities?.supportedHdrTypes?.isNotEmpty() == true
        wide || hdr
    }.getOrDefault(false)
}

/** Cada cor do esquema desliza até a nova em 0,8 s (trocar de música não pisca a tela). */
@Composable
private fun animated(s: ColorScheme): ColorScheme {
    @Composable
    fun a(c: Color) = animateColorAsState(c, tween(800), label = "cor").value
    return s.copy(
        primary = a(s.primary), onPrimary = a(s.onPrimary),
        primaryContainer = a(s.primaryContainer), onPrimaryContainer = a(s.onPrimaryContainer),
        secondary = a(s.secondary), onSecondary = a(s.onSecondary),
        secondaryContainer = a(s.secondaryContainer), onSecondaryContainer = a(s.onSecondaryContainer),
        tertiary = a(s.tertiary), onTertiary = a(s.onTertiary),
        background = a(s.background), surface = a(s.surface),
        surfaceContainerLowest = a(s.surfaceContainerLowest), surfaceContainerLow = a(s.surfaceContainerLow),
        surfaceContainer = a(s.surfaceContainer), surfaceContainerHigh = a(s.surfaceContainerHigh),
        surfaceContainerHighest = a(s.surfaceContainerHighest),
        onSurface = a(s.onSurface), onBackground = a(s.onBackground), onSurfaceVariant = a(s.onSurfaceVariant),
        outline = a(s.outline), outlineVariant = a(s.outlineVariant),
    )
}
