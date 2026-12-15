package io.relaynest.hoply.receive

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update

/** Un teléfono con Hoply compartiendo, encontrado en la red. */
data class FoundPhone(val name: String, val host: String, val port: Int, val viaGateway: Boolean = false)

data class ReceiveState(
    val searching: Boolean = false,
    val found: List<FoundPhone> = emptyList(),
    val connectedTo: FoundPhone? = null,
    val failure: ReceiveFailure? = null,
)

enum class ReceiveFailure { VpnRefused, VpnFailed, NetworkLost }

object ReceiveStore {
    private val mutable = MutableStateFlow(ReceiveState())
    val state: StateFlow<ReceiveState> = mutable.asStateFlow()

    fun update(transform: (ReceiveState) -> ReceiveState) = mutable.update(transform)

    fun addFound(phone: FoundPhone) = update { state ->
        if (state.found.any { it.host == phone.host && it.port == phone.port }) state
        else state.copy(found = state.found + phone)
    }
}
