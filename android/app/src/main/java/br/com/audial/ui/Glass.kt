package br.com.audial.ui

import androidx.compose.ui.Alignment
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.foundation.layout.requiredSize
import android.os.Build
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.drawOutline
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.BlurredEdgeTreatment
import androidx.compose.ui.draw.blur
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import coil3.compose.AsyncImage
import coil3.request.ImageRequest
import coil3.request.crossfade

/**
 * Fundo de vidro do Tocando agora: a capa enorme, desfocada e girando devagar, com um véu escuro por cima. A capa
 * vem pequena (64 px) e é esticada, o que já a deixa macia em qualquer Android; do 12 em diante ainda passa por um
 * desfoque de verdade. [dense] escurece mais, para a letra e a fila ficarem legíveis.
 */
@Composable
fun CoverBackdrop(artworkUrl: String?, dense: Boolean, modifier: Modifier = Modifier, vivid: Boolean = false) {
    val surface = MaterialTheme.colorScheme.surface
    val veil by animateFloatAsState(if (vivid) (if (dense) 0.5f else 0.34f) else if (dense) 0.62f else 0.45f, tween(500), label = "veil")
    val drift = rememberInfiniteTransition(label = "drift")
    val turn by drift.animateFloat(0f, 360f, infiniteRepeatable(tween(90_000, easing = LinearEasing)), label = "turn")
    val breathe by drift.animateFloat(1.0f, 1.2f, infiniteRepeatable(tween(14_000), RepeatMode.Reverse), label = "breathe")
    val context = LocalContext.current
    // a capa gira: um quadrado do tamanho da diagonal da tela cobre os cantos em qualquer ângulo
    androidx.compose.foundation.layout.BoxWithConstraints(modifier.fillMaxSize().background(surface).clipToBounds(), contentAlignment = Alignment.Center) {
        val diagonal = kotlin.math.sqrt(maxWidth.value * maxWidth.value + maxHeight.value * maxHeight.value).dp * 1.05f
        Crossfade(artworkUrl, animationSpec = tween(900), label = "backdrop") { url ->
            AsyncImage(
                model = ImageRequest.Builder(context).data(url).size(64).crossfade(true).build(),
                contentDescription = null,
                contentScale = ContentScale.Crop,
                // cores mais vivas, como o fundo do Apple Music
                colorFilter = if (vivid) androidx.compose.ui.graphics.ColorFilter.colorMatrix(androidx.compose.ui.graphics.ColorMatrix().apply { setToSaturation(1.5f) }) else null,
                modifier = Modifier.requiredSize(diagonal)
                    .graphicsLayer { rotationZ = turn; scaleX = breathe; scaleY = breathe }
                    .then(if (Build.VERSION.SDK_INT >= 31) Modifier.blur(100.dp, BlurredEdgeTreatment.Rectangle) else Modifier),
            )
        }
        Box(
            Modifier.fillMaxSize().background(
                Brush.verticalGradient(
                    0f to Color.Black.copy(alpha = veil * 0.8f),
                    0.5f to Color.Black.copy(alpha = veil),
                    1f to Color.Black.copy(alpha = minOf(1f, veil + 0.3f)),
                ),
            ),
        )
    }
}

/** Painel de vidro fosco: um branco bem leve com borda clara, sobre o fundo desfocado. */
fun Modifier.glass(shape: Shape = RoundedCornerShape(28.dp), strength: Float = 1f): Modifier =
    clip(shape)
        .background(
            Brush.verticalGradient(
                listOf(Color.White.copy(alpha = 0.10f * strength), Color.White.copy(alpha = 0.04f * strength)),
            ),
        )
        .border(1.dp, Brush.verticalGradient(listOf(Color.White.copy(alpha = 0.22f * strength), Color.White.copy(alpha = 0.06f * strength))), shape)

/**
 * O aviso de conexão ([br.com.audial.playback.ConnectionFlash]) por cima do vidro: verde ao conectar, vermelho ao
 * falhar. Acende rápido, fica um instante e some devagar.
 */
@Composable
fun Modifier.connectionFlash(shape: Shape = RoundedCornerShape(50)): Modifier {
    val event by br.com.audial.playback.ConnectionFlash.last.collectAsState()
    val glow = remember { androidx.compose.animation.core.Animatable(0f) }
    var color by remember { androidx.compose.runtime.mutableStateOf(Color.Transparent) }
    androidx.compose.runtime.LaunchedEffect(event?.id) {
        val e = event ?: return@LaunchedEffect
        // só o que acabou de acontecer: um aviso velho não pisca de novo quando a barra volta (ao fechar o Tocando agora)
        if (System.currentTimeMillis() - e.at > 1_500) return@LaunchedEffect
        color = if (e.ok) Color(0xFF22C55E) else Color(0xFFEF4444)
        glow.animateTo(0.55f, androidx.compose.animation.core.tween(180))
        kotlinx.coroutines.delay(650)
        glow.animateTo(0f, androidx.compose.animation.core.tween(900))
    }
    return this.drawWithContent {
        drawContent()
        val a = glow.value
        if (a > 0f) {
            val outline = shape.createOutline(size, layoutDirection, this)
            drawOutline(outline, color.copy(alpha = a * 0.55f))
            drawOutline(outline, color.copy(alpha = a), style = androidx.compose.ui.graphics.drawscope.Stroke(width = 2.dp.toPx()))
        }
    }
}
