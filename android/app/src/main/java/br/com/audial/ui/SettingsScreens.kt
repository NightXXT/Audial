package br.com.audial.ui

import androidx.compose.material.icons.rounded.Contrast
import kotlinx.coroutines.launch
import androidx.compose.material3.Button
import androidx.compose.material.icons.rounded.SystemUpdate
import android.os.Build
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ReceiptLong
import androidx.compose.material.icons.rounded.DataSaverOn
import androidx.compose.material.icons.rounded.GraphicEq
import androidx.compose.material.icons.rounded.Headphones
import androidx.compose.material.icons.rounded.LibraryMusic
import androidx.compose.material.icons.rounded.Palette
import androidx.compose.material.icons.rounded.Radio
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.layout
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import br.com.audial.BuildConfig
import br.com.audial.R
import androidx.compose.ui.res.stringResource
import androidx.compose.material.icons.rounded.AcUnit
import androidx.compose.material.icons.rounded.DirectionsCar
import br.com.audial.Log
import br.com.audial.playback.Library
import br.com.audial.playback.Settings
import br.com.audial.playback.Sound
import kotlin.math.roundToInt

@Composable
private fun SettingRow(icon: ImageVector, title: String, subtitle: String, onClick: (() -> Unit)? = null, trailing: @Composable (() -> Unit)? = null) {
    Surface(
        shape = RoundedCornerShape(24.dp), color = MaterialTheme.colorScheme.surfaceContainer,
        modifier = Modifier.fillMaxWidth().clip(RoundedCornerShape(24.dp)).then(if (onClick != null) Modifier.clickable(onClick = onClick) else Modifier),
    ) {
        Row(Modifier.padding(16.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(44.dp).clip(RoundedCornerShape(16.dp)).background(MaterialTheme.colorScheme.primaryContainer), contentAlignment = Alignment.Center) {
                Icon(icon, null, tint = MaterialTheme.colorScheme.onPrimaryContainer)
            }
            Spacer(Modifier.width(16.dp))
            Column(Modifier.weight(1f)) {
                Text(title, style = MaterialTheme.typography.titleMedium)
                Text(subtitle, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            trailing?.let { Spacer(Modifier.width(12.dp)); it() }
        }
    }
}

/** Configurações: versão, som, cores, continuar tocando, economia de dados, dados do aparelho e o log. */
@Composable
fun SettingsScreen() {
    val changes by Settings.changes.collectAsState()
    Column(Modifier.fillMaxSize()) {
        BackBar("Configurações")
        Column(Modifier.verticalScroll(rememberScrollState()).padding(horizontal = 16.dp).padding(bottom = 24.dp + LocalBottomBar.current), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            SettingRow(Icons.Rounded.Headphones, "Sobre o Audial", "Versão ${BuildConfig.VERSION_NAME} para Android")
            UpdateSettings(changes)
            SettingRow(Icons.Rounded.GraphicEq, "Som e efeitos", "Equalizador e som espacial, os mesmos do Audial do PC", { Nav.push(Screen.Sound) })
            val colors = changes.let { Settings.colorSource }
            Surface(shape = RoundedCornerShape(24.dp), color = MaterialTheme.colorScheme.surfaceContainer) {
                Column(Modifier.padding(16.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Box(Modifier.size(44.dp).clip(RoundedCornerShape(16.dp)).background(MaterialTheme.colorScheme.primaryContainer), contentAlignment = Alignment.Center) {
                            Icon(Icons.Rounded.Palette, null, tint = MaterialTheme.colorScheme.onPrimaryContainer)
                        }
                        Spacer(Modifier.width(16.dp))
                        Text("Cores do app", style = MaterialTheme.typography.titleMedium)
                    }
                    Spacer(Modifier.height(8.dp))
                    buildList {
                        add("cover" to "Da capa da música que está tocando")
                        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) add("wallpaper" to "Do papel de parede")
                        add("audial" to "Rosa do Audial")
                    }.forEach { (id, name) ->
                        Row(
                            Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).clickable { Settings.colorSource = id },
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            RadioButton(colors == id, { Settings.colorSource = id })
                            Text(name, style = MaterialTheme.typography.bodyLarge)
                        }
                    }
                }
            }
            BlackBackgroundSetting(changes)
            val snow = changes.let { Settings.searchSnow }
            SettingRow(Icons.Rounded.AcUnit, "Neve na busca", "Flocos caindo dentro da caixa de pesquisa.", { Settings.searchSnow = !snow }) {
                Switch(snow, { Settings.searchSnow = it })
            }
            val cont = changes.let { Settings.continuePlaying }
            SettingRow(Icons.Rounded.Radio, "Continuar tocando", "Quando a fila acaba, entram músicas parecidas.", { Settings.continuePlaying = !cont }) {
                Switch(cont, { Settings.continuePlaying = it })
            }
            val saver = changes.let { Settings.dataSaver }
            SettingRow(Icons.Rounded.DataSaverOn, "Economia de dados", "Áudio mais leve (cerca de 50–70 kbps) para gastar menos internet.", { Settings.dataSaver = !saver }) {
                Switch(saver, { Settings.dataSaver = it })
            }
            RoadModeSetting(changes)
            SettingRow(Icons.Rounded.LibraryMusic, "Seus dados", "Curtidas, playlists e histórico ficam só neste aparelho.")
            SettingRow(Icons.AutoMirrored.Rounded.ReceiptLong, "Log do app", "Para enviar quando algo falha.", { Nav.push(Screen.Log) })
            TextButton(onClick = { Library.clearHistory(); Nav.message = "Histórico apagado" }, modifier = Modifier.align(Alignment.CenterHorizontally)) {
                Text("Apagar histórico de músicas tocadas")
            }
            Text(
                "Não é afiliado ao YouTube nem ao Google", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.outline,
                modifier = Modifier.align(Alignment.CenterHorizontally),
            )
        }
    }
}

@Composable
fun LogScreen() {
    var text by remember { mutableStateOf(Log.read()) }
    Column(Modifier.fillMaxSize()) {
        val context = androidx.compose.ui.platform.LocalContext.current
        BackBar("Log do app") {
            TextButton(onClick = { text = Log.read() }) { Text("Atualizar") }
            // as últimas linhas: um texto grande demais o Android não deixa passar para o outro app
            TextButton(onClick = {
                val send = android.content.Intent(android.content.Intent.ACTION_SEND).setType("text/plain")
                    .putExtra(android.content.Intent.EXTRA_TEXT, Log.read().takeLast(60_000))
                context.startActivity(android.content.Intent.createChooser(send, "Enviar o log"))
            }) { Text("Enviar") }
        }
        SelectionContainer(Modifier.verticalScroll(rememberScrollState()).padding(horizontal = 16.dp).padding(bottom = 24.dp + LocalBottomBar.current)) {
            Text(text.lines().reversed().joinToString("\n"), fontFamily = FontFamily.Monospace, fontSize = 12.sp, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

/** Som e efeitos: equalizador de 10 bandas e som espacial do PC. Cada mudança vale na hora, sem parar a música. */
@Composable
fun SoundScreen() {
    val s by Sound.current.collectAsState()
    Column(Modifier.fillMaxSize()) {
        BackBar("Som e efeitos")
        Column(Modifier.verticalScroll(rememberScrollState()).padding(horizontal = 16.dp).padding(bottom = 24.dp + LocalBottomBar.current), verticalArrangement = Arrangement.spacedBy(16.dp)) {
            Surface(shape = RoundedCornerShape(28.dp), color = MaterialTheme.colorScheme.surfaceContainer) {
                Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(16.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Text("Equalizador", style = MaterialTheme.typography.titleMedium)
                            Text("10 bandas, como no Audial do PC", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                        Switch(s.equalizerEnabled, { on -> Sound.update { it.copy(equalizerEnabled = on) } })
                    }
                    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        Sound.presets.filter { it.id != "custom" || s.preset == "custom" }.forEach { preset ->
                            Chip(preset.name, s.equalizerEnabled && s.preset == preset.id, {
                                Sound.update { it.copy(equalizerEnabled = true, preset = preset.id, bands = if (preset.id == "custom") it.bands else preset.gains) }
                            })
                        }
                    }
                    Row(Modifier.fillMaxWidth().alpha(if (s.equalizerEnabled) 1f else 0.45f)) {
                        for (band in 0 until 10) {
                            Column(Modifier.weight(1f), horizontalAlignment = Alignment.CenterHorizontally) {
                                BandSlider(s.bands[band].toFloat()) { value ->
                                    Sound.update { cur ->
                                        cur.copy(equalizerEnabled = true, preset = "custom", bands = cur.bands.toMutableList().also { it[band] = value.toDouble() })
                                    }
                                }
                                Text(Sound.bandLabels[band], style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                    }
                    Text(
                        "De -12 a +12 dB. O Audial segura os picos sozinho, então dá para subir o grave sem distorcer.",
                        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.outline,
                    )
                }
            }
            Surface(shape = RoundedCornerShape(28.dp), color = MaterialTheme.colorScheme.surfaceContainer) {
                Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text("Som espacial", style = MaterialTheme.typography.titleMedium)
                    Text(
                        "O mesmo do PC. A Voz colada (fone) põe o cantor dentro da cabeça e o grave apertando o ouvido.",
                        style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    Sound.spatialModes.forEach { (id, name) ->
                        val selected = s.spatial == id
                        Row(
                            Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp))
                                .background(if (selected) MaterialTheme.colorScheme.secondaryContainer else Color.Transparent)
                                .clickable { Sound.update { it.copy(spatial = id) } }.padding(horizontal = 4.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            RadioButton(selected, { Sound.update { it.copy(spatial = id) } })
                            Text(name, style = MaterialTheme.typography.bodyLarge)
                        }
                    }
                    Row {
                        Text("Intensidade", style = MaterialTheme.typography.labelLarge, modifier = Modifier.weight(1f))
                        Text("${s.intensity.roundToInt()}%", style = MaterialTheme.typography.labelLarge, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                    Slider(
                        value = s.intensity.toFloat(), onValueChange = { v -> Sound.update { it.copy(intensity = (v / 5).roundToInt() * 5.0) } },
                        valueRange = 0f..100f, enabled = s.spatial != "off",
                    )
                }
            }
            Text(
                "Se o seu celular tem Dolby Atmos ou outro efeito de som do sistema, ele continua valendo junto com o do Audial. Deixe o equalizador do sistema neutro para o grave não ficar reforçado duas vezes.",
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.outline,
            )
        }
    }
}

/** Barra vertical de uma banda (-12 a +12 dB, de meio em meio): um Slider comum girado 90°. */
@Composable
private fun BandSlider(value: Float, onChange: (Float) -> Unit) {
    Slider(
        value = value,
        onValueChange = { v -> onChange((v * 2).roundToInt() / 2f) },
        valueRange = -12f..12f,
        modifier = Modifier
            .graphicsLayer { rotationZ = -90f }
            .layout { measurable, constraints ->
                // mede deitado (170 dp de comprimento) e ocupa o espaço em pé
                val length = 170.dp.roundToPx()
                val placeable = measurable.measure(Constraints.fixed(length, constraints.maxWidth.coerceAtMost(48.dp.roundToPx())))
                layout(placeable.height, placeable.width) {
                    placeable.place(-(placeable.width - placeable.height) / 2, (placeable.width - placeable.height) / 2)
                }
            },
    )
}


/** Atualizações: ligar/desligar o automático e procurar agora, com o andamento. */
@Composable
private fun UpdateSettings(changes: Int) {
    val state by br.com.audial.update.Updater.state.collectAsState()
    val context = androidx.compose.ui.platform.LocalContext.current
    val scope = androidx.compose.runtime.rememberCoroutineScope()
    val auto = changes.let { Settings.autoUpdate }
    val status = when (val s = state) {
        br.com.audial.update.Updater.State.Checking -> "Procurando…"
        br.com.audial.update.Updater.State.UpToDate -> "Você está na versão mais nova"
        is br.com.audial.update.Updater.State.Downloading -> "Baixando a ${s.update.version}… ${(s.progress * 100).toInt()}%"
        is br.com.audial.update.Updater.State.Ready -> "Versão ${s.update.version} pronta para instalar"
        is br.com.audial.update.Updater.State.Failed -> s.message
        else -> "Procura versões novas sozinho e avisa quando uma estiver pronta."
    }
    SettingRow(Icons.Rounded.SystemUpdate, "Atualizar automaticamente", status, { Settings.autoUpdate = !auto }) {
        Switch(auto, { Settings.autoUpdate = it })
    }
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
        when (state) {
            is br.com.audial.update.Updater.State.Ready -> Button(onClick = {
                if (!br.com.audial.update.Updater.install(context)) Nav.message = "Libere \"instalar apps\" para o Audial e toque em Atualizar de novo"
            }) { Text("Atualizar agora") }
            br.com.audial.update.Updater.State.Checking, is br.com.audial.update.Updater.State.Downloading -> Unit
            else -> TextButton(onClick = { scope.launch { br.com.audial.update.Updater.checkNow(context.applicationContext) } }) { Text("Procurar atualização") }
        }
    }
}


/** Fundo preto puro: automático (pela tela), sempre ou nunca. */
@Composable
private fun BlackBackgroundSetting(changes: Int) {
    val context = androidx.compose.ui.platform.LocalContext.current
    val mode = changes.let { Settings.blackBackground }
    val oled = remember { Panel.looksOled(context) }
    Surface(shape = RoundedCornerShape(24.dp), color = MaterialTheme.colorScheme.surfaceContainer) {
        Column(Modifier.padding(16.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(44.dp).clip(RoundedCornerShape(16.dp)).background(MaterialTheme.colorScheme.primaryContainer), contentAlignment = Alignment.Center) {
                    Icon(Icons.Rounded.Contrast, null, tint = MaterialTheme.colorScheme.onPrimaryContainer)
                }
                Spacer(Modifier.width(16.dp))
                Column {
                    Text("Fundo preto puro", style = MaterialTheme.typography.titleMedium)
                    Text(
                        "Em tela AMOLED o preto apaga o pixel: fica mais bonito e gasta menos bateria.",
                        style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
            Spacer(Modifier.height(8.dp))
            listOf(
                "auto" to "Automático (${if (oled) "esta tela parece AMOLED: ligado" else "esta tela parece LCD: desligado"})",
                "on" to "Sempre",
                "off" to "Nunca",
            ).forEach { (id, name) ->
                Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).clickable { Settings.blackBackground = id }, verticalAlignment = Alignment.CenterVertically) {
                    RadioButton(mode == id, { Settings.blackBackground = id })
                    Text(name, style = MaterialTheme.typography.bodyLarge)
                }
            }
        }
    }
}

/** Modo estrada: liga, quantas da fila (10, 30 ou 100) e se pode usar os dados móveis. */
@Composable
private fun RoadModeSetting(changes: Int) {
    val on = changes.let { Settings.roadMode }
    val count = changes.let { Settings.roadCount }
    val mobile = changes.let { Settings.roadMobile }
    Surface(shape = RoundedCornerShape(24.dp), color = MaterialTheme.colorScheme.surfaceContainer) {
        Column(Modifier.padding(16.dp)) {
            Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(16.dp)).clickable { Settings.roadMode = !on }, verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(44.dp).clip(RoundedCornerShape(16.dp)).background(MaterialTheme.colorScheme.primaryContainer), contentAlignment = Alignment.Center) {
                    Icon(Icons.Rounded.DirectionsCar, null, tint = MaterialTheme.colorScheme.onPrimaryContainer)
                }
                Spacer(Modifier.width(16.dp))
                Column(Modifier.weight(1f)) {
                    Text(stringResource(R.string.road_title), style = MaterialTheme.typography.titleMedium)
                    Text(stringResource(R.string.road_subtitle), style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                Spacer(Modifier.width(12.dp))
                Switch(on, { Settings.roadMode = it })
            }
            if (on) {
                Spacer(Modifier.height(12.dp))
                Text(stringResource(R.string.road_count), style = MaterialTheme.typography.labelLarge)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    listOf(10, 30, 100).forEach { n -> Chip(n.toString(), count == n, { Settings.roadCount = n }) }
                }
                Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(8.dp)).clickable { Settings.roadMobile = !mobile }.padding(vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text(stringResource(R.string.road_mobile), style = MaterialTheme.typography.bodyLarge)
                        Text(stringResource(R.string.road_mobile_hint, count, br.com.audial.playback.RoadMode.estimatedMb(count, changes.let { Settings.dataSaver })), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                    Switch(mobile, { Settings.roadMobile = it }, Modifier.padding(start = 12.dp))
                }
            }
        }
    }
}
