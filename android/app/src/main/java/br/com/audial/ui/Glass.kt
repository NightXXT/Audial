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
import androidx.compose.ui.graphics.addOutline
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
 * O aviso de conexão ([br.com.audial.playback.ConnectionFlash]) na borda do vidro: uma luz dá uma volta pela borda,
 * com um rastro que some, verde (forte, com brilho) ao conectar e vermelha ao falhar. O vidro em si não muda.
 */
@Composable
fun Modifier.connectionFlash(shape: Shape = RoundedCornerShape(50)): Modifier {
    val event by br.com.audial.playback.ConnectionFlash.last.collectAsState()
    val lap = remember { androidx.compose.animation.core.Animatable(0f) }
    val fade = remember { androidx.compose.animation.core.Animatable(0f) }
    var ok by remember { androidx.compose.runtime.mutableStateOf(true) }
    androidx.compose.runtime.LaunchedEffect(event?.id) {
        val e = event ?: return@LaunchedEffect
        if (!br.com.audial.playback.ConnectionFlash.shouldShow(e)) return@LaunchedEffect
        ok = e.ok
        lap.snapTo(0f)
        fade.snapTo(1f)
        lap.animateTo(1f, androidx.compose.animation.core.tween(1_100, easing = androidx.compose.animation.core.FastOutSlowInEasing))
        fade.animateTo(0f, androidx.compose.animation.core.tween(350))
    }
    return this.drawWithContent {
        drawContent()
        val alpha = fade.value
        if (alpha <= 0f) return@drawWithContent
        // fina, como a borda do vidro, e por dentro dela (o traço centrado na borda saía meio para fora)
        val width = 1.5f * density
        val inset = width / 2
        val inner = androidx.compose.ui.geometry.Size(size.width - width, size.height - width)
        val path = androidx.compose.ui.graphics.Path().apply {
            addOutline(shape.createOutline(inner, layoutDirection, this@drawWithContent))
            translate(androidx.compose.ui.geometry.Offset(inset, inset))
        }
        val measure = androidx.compose.ui.graphics.PathMeasure().apply { setPath(path, false) }
        val length = measure.length
        if (length <= 0f) return@drawWithContent
        val color = if (ok) Color(0xFF16A34A) else Color(0xFFFF4D4D)
        // a cabeça anda uma volta inteira; o rastro (um terço da borda) vai apagando atrás dela
        val head = lap.value * length
        val tail = length * 0.33f
        val pieces = 16
        for (i in 0 until pieces) {
            val from = head - tail + tail * i / pieces
            val to = head - tail + tail * (i + 1) / pieces
            val strength = (i + 1f) / pieces
            for ((s, t) in listOf(from to to, from + length to to + length)) {
                val a = s.coerceIn(0f, length)
                val b = t.coerceIn(0f, length)
                if (b <= a) continue
                val piece = androidx.compose.ui.graphics.Path()
                measure.getSegment(a, b, piece, true)
                // o verde leva um brilho largo por baixo; os dois levam o traço firme por cima (pontas retas: emendam sem bolinhas)
                if (ok) drawPath(piece, color.copy(alpha = alpha * strength * 0.35f), style = androidx.compose.ui.graphics.drawscope.Stroke(width * 2.4f, cap = androidx.compose.ui.graphics.StrokeCap.Butt))
                drawPath(piece, color.copy(alpha = alpha * strength), style = androidx.compose.ui.graphics.drawscope.Stroke(width, cap = androidx.compose.ui.graphics.StrokeCap.Butt))
            }
        }
        // a cabeça da luz, redonda
        val at = (head % length + length) % length
        val tip = measure.getPosition(at)
        if (ok) drawCircle(color.copy(alpha = alpha * 0.35f), width * 1.2f, tip)
        drawCircle(color.copy(alpha = alpha), width * 0.6f, tip)
    }
}
