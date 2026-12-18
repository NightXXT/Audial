package br.com.audial.ui

import androidx.compose.material.icons.rounded.Speaker
import androidx.compose.material.icons.rounded.Tv
import androidx.compose.material.icons.rounded.Usb
import androidx.compose.material.icons.rounded.Headset
import androidx.compose.material.icons.rounded.DirectionsCar
import androidx.compose.material.icons.rounded.Headphones
import androidx.compose.material.icons.rounded.PhoneAndroid
import androidx.compose.ui.draw.drawBehind
import androidx.compose.runtime.remember
import androidx.compose.runtime.collectAsState
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.rounded.Equalizer
import androidx.compose.material.icons.rounded.MoreVert
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import br.com.audial.data.Track
import coil3.compose.AsyncImage

/** Capa arredondada; sem imagem, a nota musical num fundo tonal. */
@Composable
fun Cover(url: String?, size: Dp?, radius: Dp, modifier: Modifier = Modifier) {
    val shape = RoundedCornerShape(radius)
    val base = (if (size != null) modifier.size(size) else modifier).clip(shape).background(MaterialTheme.colorScheme.surfaceContainerHighest)
    Box(base, contentAlignment = Alignment.Center) {
        Icon(Icons.Rounded.MusicNote, null, tint = MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.5f))
        if (url != null) {
            // a capa no tamanho em que aparece (a busca manda 60-120 px); enquanto a grande chega, a pequena já em cache
            val px = with(androidx.compose.ui.platform.LocalDensity.current) { (size ?: 360.dp).roundToPx() }
            val context = androidx.compose.ui.platform.LocalContext.current
            val request = remember(url, px) {
                val sized = sizedArtwork(url, px)
                coil3.request.ImageRequest.Builder(context).data(sized)
                    .placeholderMemoryCacheKey(if (sized != url) url else null)
                    .build()
            }
            AsyncImage(model = request, contentDescription = null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize())
        }
    }
}

/**
 * A mesma capa em outro tamanho: as do YouTube Music (googleusercontent) aceitam qualquer tamanho no fim do
 * endereço; as de vídeo (i.ytimg) têm tamanhos fixos. Arredonda para poucos tamanhos, para o cache aproveitar.
 */
fun sizedArtwork(url: String, px: Int): String {
    val want = listOf(120, 226, 544, 1200).firstOrNull { it >= px } ?: 1200
    return when {
        url.contains(".googleusercontent.com/") && Regex("=w\\d+-h\\d+").containsMatchIn(url) ->
            url.replace(Regex("=w\\d+-h\\d+"), "=w$want-h$want")
        url.contains(".googleusercontent.com/") && Regex("=s\\d+").containsMatchIn(url) ->
            url.replace(Regex("=s\\d+"), "=s$want")
        url.contains("i.ytimg.com/vi/") && want > 226 ->
            url.replace(Regex("/(default|mqdefault|hqdefault|sddefault)\\.jpg"), "/hqdefault.jpg")
        else -> url
    }
}

/** Mosaico de até 4 capas (Mix do dia). */
@Composable
fun Mosaic(urls: List<String?>, size: Dp) {
    val half = size / 2
    Box(Modifier.size(size).clip(RoundedCornerShape(16.dp))) {
        if (urls.size < 4) {
            Cover(urls.firstOrNull(), size, 0.dp)
        } else {
            Column {
                Row { Cover(urls[0], half, 0.dp); Cover(urls[1], half, 0.dp) }
                Row { Cover(urls[2], half, 0.dp); Cover(urls[3], half, 0.dp) }
            }
        }
    }
}

/** O brilho rosa/roxo que sai de trás de capas e cartões. */
@Composable
fun Glow(modifier: Modifier = Modifier) {
    val c = MaterialTheme.colorScheme
    Box(
        modifier.background(
            Brush.radialGradient(listOf(c.primary.copy(alpha = 0.28f), c.tertiary.copy(alpha = 0.10f), Color.Transparent)),
        ),
    )
}

/**
 * Brilho de cartão largo: sai do canto de cima à esquerda e se espalha pelo cartão inteiro (um gradiente redondo
 * centralizado, num cartão baixo, virava uma bolinha no meio).
 */
@Composable
fun CornerGlow(modifier: Modifier = Modifier) {
    val c = MaterialTheme.colorScheme
    val a = c.primary.copy(alpha = 0.20f)
    val b = c.tertiary.copy(alpha = 0.07f)
    Box(
        modifier.drawBehind {
            drawRect(
                Brush.radialGradient(
                    listOf(a, b, Color.Transparent),
                    center = androidx.compose.ui.geometry.Offset(0f, 0f),
                    radius = maxOf(size.width, size.height) * 0.9f,
                ),
            )
        },
    )
}

@Composable
fun SectionTitle(text: String, modifier: Modifier = Modifier) {
    Text(text, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.SemiBold, modifier = modifier)
}

/** Cabeçalho grande de aba ("Buscar", "Biblioteca"), com ações à direita. */
@Composable
fun TabHeader(title: String, actions: @Composable () -> Unit = {}) {
    Row(Modifier.fillMaxWidth().padding(start = 16.dp, end = 8.dp, top = 12.dp, bottom = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(title, style = MaterialTheme.typography.headlineMedium, fontWeight = FontWeight.Bold, modifier = Modifier.weight(1f))
        actions()
    }
}

/** Barra de uma tela empilhada: voltar e título. */
@Composable
fun BackBar(title: String = "", actions: @Composable () -> Unit = {}) {
    Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        IconButton(onClick = { Nav.pop() }) { Icon(Icons.AutoMirrored.Rounded.ArrowBack, "Voltar") }
        Text(title, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
        actions()
    }
}

/** Uma música numa lista: capa, título, artista (ou o equalizador animado se é a que toca) e "⋮". */
@Composable
fun TrackRow(
    track: Track,
    onClick: () -> Unit,
    onMore: (() -> Unit)? = null,
    playing: Boolean = false,
    subtitle: String? = null,
    moreIcon: ImageVector = Icons.Rounded.MoreVert,
) {
    Row(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).clickable(onClick = onClick).padding(horizontal = 4.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Cover(track.artworkUrl, 52.dp, 12.dp)
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(
                track.title, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis,
                color = if (playing) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurface,
            )
            Row(verticalAlignment = Alignment.CenterVertically) {
                if (playing) {
                    PlayingBars()
                    Spacer(Modifier.width(6.dp))
                }
                val sub = subtitle ?: listOf(track.artist, track.durationText).filter { it.isNotBlank() }.joinToString(" • ")
                Text(sub, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
        if (onMore != null) {
            IconButton(onClick = onMore) { Icon(moreIcon, "Mais opções", tint = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
    }
}

/**
 * "Tocando agora": três barrinhas que sobem e descem cada uma no seu ritmo, como um equalizador. Pausado, elas
 * descem e ficam paradas.
 */
@Composable
fun PlayingBars(modifier: Modifier = Modifier, color: androidx.compose.ui.graphics.Color = MaterialTheme.colorScheme.primary) {
    val playing = br.com.audial.playback.PlayerConnection.state.collectAsState().value.let { it.isPlaying || it.isLoading }
    val wave = rememberInfiniteTransition(label = "bars")
    // durações diferentes e fora de fase: as três nunca se alinham, parece música de verdade
    val specs = listOf(Triple(0.30f, 1.00f, 470), Triple(0.55f, 0.85f, 610), Triple(0.25f, 0.95f, 390))
    val heights = specs.mapIndexed { i, (low, high, ms) ->
        val h by wave.animateFloat(
            low, high,
            infiniteRepeatable(tween(ms, easing = androidx.compose.animation.core.FastOutSlowInEasing), RepeatMode.Reverse, androidx.compose.animation.core.StartOffset(i * 140)),
            label = "bar$i",
        )
        val target = if (playing) h else 0.25f + i % 2 * 0.15f
        androidx.compose.animation.core.animateFloatAsState(target, if (playing) androidx.compose.animation.core.snap() else tween(300), label = "rest$i").value
    }
    androidx.compose.foundation.Canvas(modifier.size(14.dp, 14.dp)) {
        val gap = size.width * 0.16f
        val w = (size.width - gap * 2) / 3
        heights.forEachIndexed { i, f ->
            val h = size.height * f
            drawRoundRect(
                color, topLeft = androidx.compose.ui.geometry.Offset(i * (w + gap), size.height - h),
                size = androidx.compose.ui.geometry.Size(w, h), cornerRadius = androidx.compose.ui.geometry.CornerRadius(w / 2),
            )
        }
    }
}

/** Cartão quadrado de carrossel (capa e duas linhas). */
@Composable
fun SquareCard(title: String, subtitle: String, artwork: String?, onClick: () -> Unit, size: Dp = 148.dp) {
    // só a capa é arredondada: arredondar o cartão todo cortava a primeira letra do artista no canto de baixo
    Column(Modifier.width(size).clip(RoundedCornerShape(8.dp)).clickable(onClick = onClick)) {
        Cover(artwork, size, 20.dp)
        Spacer(Modifier.height(8.dp))
        Text(title, style = MaterialTheme.typography.titleSmall, maxLines = 2, overflow = TextOverflow.Ellipsis)
        Text(subtitle, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

/** Aviso de tela vazia ou de erro, com ação. */
@Composable
fun Notice(icon: ImageVector, title: String, text: String, action: String? = null, onAction: (() -> Unit)? = null) {
    Surface(shape = RoundedCornerShape(28.dp), color = MaterialTheme.colorScheme.surfaceContainer, modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(24.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Box(Modifier.size(56.dp).clip(RoundedCornerShape(18.dp)).background(MaterialTheme.colorScheme.primaryContainer), contentAlignment = Alignment.Center) {
                Icon(icon, null, tint = MaterialTheme.colorScheme.onPrimaryContainer)
            }
            Text(title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
            Text(text, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            if (action != null && onAction != null) Button(onClick = onAction) { Text(action) }
        }
    }
}

/** Linhas cinzas que pulsam enquanto a lista carrega. */
@Composable
fun SkeletonRows(count: Int = 6) {
    val alpha by rememberInfiniteTransition(label = "bones").animateFloat(0.35f, 0.8f, infiniteRepeatable(tween(800), RepeatMode.Reverse), label = "a")
    val bone = MaterialTheme.colorScheme.surfaceContainerHigh
    Column(verticalArrangement = Arrangement.spacedBy(12.dp), modifier = Modifier.alpha(alpha)) {
        repeat(count) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(52.dp).clip(RoundedCornerShape(12.dp)).background(bone))
                Spacer(Modifier.width(12.dp))
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Box(Modifier.fillMaxWidth(0.6f).height(14.dp).clip(RoundedCornerShape(7.dp)).background(bone))
                    Box(Modifier.fillMaxWidth(0.35f).height(12.dp).clip(RoundedCornerShape(6.dp)).background(bone))
                }
            }
        }
    }
}

@Composable
fun Chip(label: String, selected: Boolean, onClick: () -> Unit, icon: ImageVector? = null) {
    FilterChip(
        selected = selected,
        onClick = onClick,
        label = { Text(label) },
        leadingIcon = icon?.let { { Icon(it, null, Modifier.size(18.dp)) } },
        shape = RoundedCornerShape(16.dp),
        colors = FilterChipDefaults.filterChipColors(),
    )
}

/** Ícone do lugar onde o som está saindo. */
fun outputIcon(kind: br.com.audial.playback.OutputDevices.Kind): ImageVector = when (kind) {
    br.com.audial.playback.OutputDevices.Kind.Phone -> Icons.Rounded.PhoneAndroid
    br.com.audial.playback.OutputDevices.Kind.Bluetooth -> Icons.Rounded.Headphones
    br.com.audial.playback.OutputDevices.Kind.Car -> Icons.Rounded.DirectionsCar
    br.com.audial.playback.OutputDevices.Kind.Wired -> Icons.Rounded.Headset
    br.com.audial.playback.OutputDevices.Kind.Usb -> Icons.Rounded.Usb
    br.com.audial.playback.OutputDevices.Kind.Hdmi -> Icons.Rounded.Tv
    br.com.audial.playback.OutputDevices.Kind.Other -> Icons.Rounded.Speaker
}

/** "1 música", "12 músicas". */
fun songs(n: Int) = if (n == 1) "1 música" else "$n músicas"
