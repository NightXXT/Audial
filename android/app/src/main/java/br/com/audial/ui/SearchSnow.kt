package br.com.audial.ui

import android.animation.ValueAnimator
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.delay
import kotlin.math.PI
import kotlin.math.sin
import kotlin.random.Random

/** Um floco: onde nasce (frações da caixa), tamanho e velocidade em dp, e o balanço de lado. */
private class Flake(random: Random) {
    /** 0 = longe (pequeno, lento e apagado), 1 = perto. */
    private val near = random.nextFloat()
    val x = random.nextFloat()
    val start = random.nextFloat()
    val radius = 0.8f + near * 1.5f
    val speed = 6f + near * 11f
    val alpha = 0.30f + near * 0.50f
    val sway = 2f + random.nextFloat() * 5f
    val swaySpeed = 0.5f + random.nextFloat() * 0.8f
    val phase = random.nextFloat() * 2f * PI.toFloat()
}

private val SnowColor = Color(0xFFF3F6FF)

/** O montinho é opaco: os flocos somem atrás dele. */
private val BankColor = Color(0xFFDCE1EE)

/**
 * Neve dentro da caixa de pesquisa: flocos caindo atrás do texto e um montinho no fundo. Usar depois do clip e do
 * fundo da caixa. Com as animações do Android desligadas, os flocos ficam parados. O tempo só é lido no desenho:
 * a tela não recompõe a cada quadro, e fora da aba Buscar (ou com o app fechado) nada roda.
 */
@Composable
fun Modifier.searchSnow(): Modifier {
    val flakes = remember { Random(24).let { r -> List(30) { Flake(r) } } }
    var time by remember { mutableFloatStateOf(0f) }
    LaunchedEffect(Unit) {
        if (!ValueAnimator.areAnimatorsEnabled()) return@LaunchedEffect
        var last = withFrameNanos { it }
        while (true) {
            // 30 quadros por segundo bastam para neve e gastam bem menos bateria que os 120 da tela
            delay(28)
            withFrameNanos { now ->
                time += ((now - last) / 1e9f).coerceAtMost(0.1f)
                last = now
            }
        }
    }
    return drawWithCache {
        val bank = Path().apply {
            val step = 4.dp.toPx()
            moveTo(0f, size.height)
            var x = 0f
            while (x <= size.width + step) {
                val d = x / density
                val height = 5f + 1.6f * sin(d / 23f) + 1.1f * sin(d / 9.5f + 1.3f)
                lineTo(x, size.height - height.dp.toPx())
                x += step
            }
            lineTo(size.width + step, size.height)
            close()
        }
        onDrawBehind {
            val t = time
            flakes.forEach { f ->
                val r = f.radius.dp.toPx()
                val travel = size.height + 2 * r
                val y = (f.start * travel + t * f.speed.dp.toPx()) % travel - r
                val x = f.x * size.width + f.sway.dp.toPx() * sin(t * f.swaySpeed + f.phase)
                drawCircle(SnowColor, r, Offset(x, y), alpha = f.alpha)
            }
            drawPath(bank, BankColor)
        }
    }
}
