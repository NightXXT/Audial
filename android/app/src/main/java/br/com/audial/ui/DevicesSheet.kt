package br.com.audial.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.SettingsInputComponent
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LoadingIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.material3.Switch
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import br.com.audial.playback.OutputDevices
import br.com.audial.playback.PcRemote
import br.com.audial.playback.PlayerConnection
import kotlinx.coroutines.launch

/**
 * "Tocar em": este celular (com a saída atual: fone, caixa, carro) ou um PC da casa com o Audial. Escolher o PC leva
 * para lá o que está tocando; a primeira vez pede o código que aparece em Dispositivos, no PC.
 */
@Composable
fun DevicesSheet() {
    val context = LocalContext.current
    val output by OutputDevices.current.collectAsState()
    val active by PcRemote.active.collectAsState()
    val found by PcRemote.found.collectAsState()
    val searching by PcRemote.searching.collectAsState()
    val scope = rememberCoroutineScope()
    var asking by remember { mutableStateOf<PcRemote.Pc?>(null) }
    var busy by remember { mutableStateOf<String?>(null) }
    var problem by remember { mutableStateOf<String?>(null) }
    LaunchedEffect(Unit) { PcRemote.discover() }

    fun choose(pc: PcRemote.Pc, code: String?) {
        busy = pc.name
        problem = null
        scope.launch {
            val why = PlayerConnection.moveToPc(pc, code)
            busy = null
            if (why == null) Nav.sheet = null else { problem = why; br.com.audial.playback.ConnectionFlash.fail() }
        }
    }

    Row(Modifier.fillMaxWidth().padding(start = 16.dp, end = 8.dp, bottom = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Text("Tocar em", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
        if (searching) LoadingIndicator(Modifier.size(32.dp))
        else IconButton(onClick = { PcRemote.discover() }) { Icon(Icons.Rounded.Refresh, "Procurar de novo") }
    }
    Device(
        outputIcon(output.kind), "Este celular",
        if (output.kind == OutputDevices.Kind.Phone) "Alto-falante do celular" else "Saindo em ${output.name}",
        selected = active == null,
    ) {
        PlayerConnection.moveToPhone()
        Nav.sheet = null
    }
    Device(Icons.Rounded.SettingsInputComponent, "Fone, caixa ou carro", "Escolher a saída Bluetooth do Android", selected = false) {
        OutputDevices.openSystemPicker(context)
    }
    for (pc in found) {
        val paired = PcRemote.isPaired(pc)
        Device(
            Icons.Rounded.Computer, pc.name,
            when {
                busy == pc.name -> "Conectando…"
                active?.name == pc.name -> "Tocando neste PC"
                paired -> "Audial no PC"
                else -> "Toque para parear com o código do PC"
            },
            selected = active?.name == pc.name,
        ) {
            if (active?.name == pc.name) return@Device
            if (paired) choose(pc, null) else asking = pc
        }
    }
    if (found.isEmpty() && !searching) {
        Text(
            "Nenhum PC achado. No Audial do PC, abra Dispositivos e ligue \"Audial no celular\". Os dois precisam estar no mesmo Wi-Fi.",
            style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant,
            modifier = Modifier.padding(horizontal = 16.dp, vertical = 12.dp),
        )
    }
    if (found.isNotEmpty() || PcRemote.homePc() != null) {
        val changes by br.com.audial.playback.Settings.changes.collectAsState()
        val on = changes.let { br.com.audial.playback.Settings.handoff }
        Row(
            Modifier.fillMaxWidth().clip(RoundedCornerShape(18.dp))
                .clickable { br.com.audial.playback.Settings.handoff = !on }.padding(horizontal = 16.dp, vertical = 12.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Column(Modifier.weight(1f)) {
                Text("Continuar sozinho", style = MaterialTheme.typography.titleMedium)
                Text(
                    "Saiu de casa ou o PC parou: a música vem para o celular. Chegou: ele oferece voltar para o PC.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            Spacer(Modifier.width(12.dp))
            Switch(on, { br.com.audial.playback.Settings.handoff = it })
        }
    }
    problem?.let {
        Text(it, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.error, modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp))
    }

    asking?.let { pc ->
        var code by remember { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { asking = null },
            title = { Text("Parear com ${pc.name}") },
            text = {
                Column {
                    Text("Digite o código que aparece no PC, em Dispositivos → Audial no celular. Só precisa uma vez.")
                    Spacer(Modifier.height(12.dp))
                    OutlinedTextField(
                        code, { code = it.filter(Char::isDigit).take(6) },
                        singleLine = true, label = { Text("Código de 6 números") },
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword),
                    )
                }
            },
            confirmButton = {
                TextButton(enabled = code.length == 6, onClick = { asking = null; choose(pc, code) }) { Text("Parear") }
            },
            dismissButton = { TextButton(onClick = { asking = null }) { Text("Cancelar") } },
        )
    }
}

@Composable
private fun Device(icon: ImageVector, title: String, subtitle: String, selected: Boolean, onClick: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(18.dp))
            .background(if (selected) MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.surfaceContainerLow)
            .clickable(onClick = onClick).padding(horizontal = 16.dp, vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(40.dp).clip(RoundedCornerShape(12.dp)).background(MaterialTheme.colorScheme.surfaceContainerHighest), contentAlignment = Alignment.Center) {
            Icon(icon, null, tint = if (selected) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant)
        }
        Spacer(Modifier.width(14.dp))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(subtitle, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 2)
        }
        if (selected) Icon(Icons.Rounded.Check, null, tint = MaterialTheme.colorScheme.primary)
    }
    Spacer(Modifier.height(6.dp))
}
