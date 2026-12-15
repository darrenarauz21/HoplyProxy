package io.relaynest.hoply.ui

import android.app.Activity
import android.net.ConnectivityManager
import android.net.VpnService
import android.net.nsd.NsdManager
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import io.relaynest.hoply.R
import io.relaynest.hoply.receive.FoundPhone
import io.relaynest.hoply.receive.PhoneFinder
import io.relaynest.hoply.receive.ReceiveFailure
import io.relaynest.hoply.receive.ReceiveStore
import io.relaynest.hoply.receive.ReceiveVpnService
import io.relaynest.hoply.share.ShareState

@Composable
fun ReceiveScreen() {
    val context = LocalContext.current
    val state by ReceiveStore.state.collectAsStateWithLifecycle()
    val finder = remember {
        PhoneFinder(context.getSystemService(NsdManager::class.java), context.getSystemService(ConnectivityManager::class.java))
    }
    var pending by remember { mutableStateOf<FoundPhone?>(null) }
    var manualHost by rememberSaveable { mutableStateOf("") }
    var manualPort by rememberSaveable { mutableStateOf(ShareState.DEFAULT_PORT.toString()) }

    val vpnPermission = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        val phone = pending
        pending = null
        if (result.resultCode == Activity.RESULT_OK && phone != null) {
            ReceiveVpnService.start(context, phone)
        } else {
            ReceiveStore.update { it.copy(failure = ReceiveFailure.VpnRefused) }
        }
    }

    fun connect(phone: FoundPhone) {
        ReceiveStore.update { it.copy(failure = null) }
        val request = VpnService.prepare(context)
        if (request == null) {
            ReceiveVpnService.start(context, phone)
        } else {
            pending = phone
            vpnPermission.launch(request)
        }
    }

    DisposableEffect(Unit) {
        if (ReceiveStore.state.value.connectedTo == null) finder.start(ShareState.DEFAULT_PORT)
        onDispose { finder.stop() }
    }

    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        state.failure?.let { failure ->
            Text(
                stringResource(
                    when (failure) {
                        ReceiveFailure.VpnRefused -> R.string.receive_vpn_refused
                        ReceiveFailure.VpnFailed -> R.string.receive_vpn_failed
                        ReceiveFailure.NetworkLost -> R.string.receive_network_lost
                    },
                ),
                color = MaterialTheme.colorScheme.error,
            )
        }

        val connected = state.connectedTo
        if (connected != null) {
            Section(stringResource(R.string.receive_on, connected.name)) {
                Text("${connected.host}:${connected.port}")
                Hint(stringResource(R.string.receive_on_detail))
                OutlinedButton(onClick = { ReceiveVpnService.stop(context) }, modifier = Modifier.fillMaxWidth()) {
                    Text(stringResource(R.string.receive_stop))
                }
            }
            return@Column
        }

        Section(stringResource(R.string.receive_title)) {
            Hint(stringResource(R.string.receive_detail))
            Row(verticalAlignment = Alignment.CenterVertically) {
                if (state.searching) {
                    CircularProgressIndicator(Modifier.size(16.dp), strokeWidth = 2.dp)
                    Text(stringResource(R.string.receive_searching), Modifier.padding(start = 8.dp))
                }
                TextButton(onClick = { finder.start(ShareState.DEFAULT_PORT) }) {
                    Text(stringResource(R.string.receive_search_again))
                }
            }
            if (state.found.isEmpty() && !state.searching) {
                Hint(stringResource(R.string.receive_none))
            }
            state.found.forEach { phone ->
                Button(onClick = { connect(phone) }, modifier = Modifier.fillMaxWidth()) {
                    Text(if (phone.viaGateway) stringResource(R.string.receive_gateway, phone.host) else phone.name)
                }
            }
        }

        Section(stringResource(R.string.receive_manual_title)) {
            OutlinedTextField(
                value = manualHost,
                onValueChange = { manualHost = it.trim() },
                label = { Text(stringResource(R.string.receive_manual_host)) },
                singleLine = true,
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri),
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = manualPort,
                onValueChange = { manualPort = it.filter(Char::isDigit).take(5) },
                label = { Text(stringResource(R.string.share_port)) },
                singleLine = true,
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                modifier = Modifier.fillMaxWidth(),
            )
            val port = manualPort.toIntOrNull()?.takeIf { it in 1..65535 }
            Button(
                onClick = { connect(FoundPhone(manualHost, manualHost, port!!)) },
                enabled = manualHost.isNotEmpty() && port != null,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text(stringResource(R.string.receive_connect))
            }
        }
    }
}
