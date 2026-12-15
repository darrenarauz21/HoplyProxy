package io.relaynest.hoply.ui

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import android.text.format.Formatter
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.relaynest.hoply.R
import io.relaynest.hoply.share.LocalAddress
import io.relaynest.hoply.share.ShareFailure
import io.relaynest.hoply.share.ShareService
import io.relaynest.hoply.share.ShareStore

@Composable
fun ShareScreen() {
    val context = LocalContext.current
    val state by ShareStore.state.collectAsStateWithLifecycle()
    var portText by rememberSaveable { mutableStateOf(state.port.toString()) }
    val port = portText.toIntOrNull()?.takeIf { it in 1024..65535 }

    val notificationPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) {
        port?.let { ShareService.start(context, it) }
    }
    val hotspotPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { granted ->
        if (granted.values.all { it }) ShareService.setHotspot(context, true)
    }

    fun startSharing() {
        val chosen = port ?: return
        if (Build.VERSION.SDK_INT >= 33 &&
            ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            notificationPermission.launch(Manifest.permission.POST_NOTIFICATIONS)
        } else {
            ShareService.start(context, chosen)
        }
    }

    fun setHotspot(enabled: Boolean) {
        if (!enabled) {
            ShareService.setHotspot(context, false)
            return
        }
        val needed = if (Build.VERSION.SDK_INT >= 33) {
            arrayOf(Manifest.permission.NEARBY_WIFI_DEVICES)
        } else {
            arrayOf(Manifest.permission.ACCESS_FINE_LOCATION)
        }
        if (needed.all { ContextCompat.checkSelfPermission(context, it) == PackageManager.PERMISSION_GRANTED }) {
            ShareService.setHotspot(context, true)
        } else {
            hotspotPermission.launch(needed)
        }
    }

    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Section(stringResource(if (state.running) R.string.share_on else R.string.share_off)) {
            Hint(
                stringResource(
                    when {
                        !state.running -> R.string.share_off_detail
                        state.usesCellular -> R.string.share_on_detail
                        else -> R.string.share_no_cellular
                    },
                ),
            )
            if (state.failure == ShareFailure.PortInUse) {
                Text(stringResource(R.string.share_port_in_use, state.port), color = MaterialTheme.colorScheme.error)
            }
            if (!state.running) {
                OutlinedTextField(
                    value = portText,
                    onValueChange = { portText = it.filter(Char::isDigit).take(5) },
                    label = { Text(stringResource(R.string.share_port)) },
                    isError = port == null,
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    modifier = Modifier.fillMaxWidth(),
                )
                Button(onClick = ::startSharing, enabled = port != null, modifier = Modifier.fillMaxWidth()) {
                    Text(stringResource(R.string.share_start))
                }
            } else {
                Text(
                    stringResource(
                        R.string.share_stats,
                        state.connectedDevices,
                        Formatter.formatShortFileSize(context, state.bytesDown),
                        Formatter.formatShortFileSize(context, state.bytesUp),
                    ),
                )
                OutlinedButton(onClick = { ShareService.stop(context) }, modifier = Modifier.fillMaxWidth()) {
                    Text(stringResource(R.string.share_stop))
                }
            }
        }

        Section(stringResource(R.string.share_laptop_title)) {
            Hint(stringResource(R.string.share_laptop_detail))
        }

        Section(stringResource(R.string.share_hotspot_title)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Hint(stringResource(R.string.share_hotspot_detail), Modifier.weight(1f))
                Switch(
                    checked = state.hotspot != null || state.hotspotStarting,
                    onCheckedChange = ::setHotspot,
                    enabled = !state.hotspotStarting,
                    modifier = Modifier.padding(start = 8.dp),
                )
            }
            state.hotspotError?.let {
                Text(stringResource(R.string.share_hotspot_failed), color = MaterialTheme.colorScheme.error)
            }
            state.hotspot?.let { hotspot ->
                SelectionContainer {
                    Text(
                        stringResource(R.string.share_hotspot_credentials, hotspot.ssid, hotspot.passphrase),
                        fontFamily = FontFamily.Monospace,
                    )
                }
                val qr = remember(hotspot) { wifiQrCode(hotspot.ssid, hotspot.passphrase) }
                Image(qr, contentDescription = stringResource(R.string.share_hotspot_qr), modifier = Modifier.size(200.dp))
                Hint(stringResource(R.string.share_hotspot_guests))
            }
        }

        if (state.running && state.addresses.isNotEmpty()) {
            Section(stringResource(R.string.share_addresses_title)) {
                Hint(stringResource(R.string.share_addresses_detail))
                SelectionContainer {
                    Column {
                        state.addresses.forEach { address ->
                            Text("${kindLabel(address.kind)}: ${address.address}:${state.port}", fontFamily = FontFamily.Monospace)
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun kindLabel(kind: LocalAddress.Kind): String = stringResource(
    when (kind) {
        LocalAddress.Kind.Usb -> R.string.kind_usb
        LocalAddress.Kind.Hotspot -> R.string.kind_hotspot
        LocalAddress.Kind.Wifi -> R.string.kind_wifi
        LocalAddress.Kind.WifiDirect -> R.string.kind_wifi_direct
        LocalAddress.Kind.Other -> R.string.kind_other
    },
)
