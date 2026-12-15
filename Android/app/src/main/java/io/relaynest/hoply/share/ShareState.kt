package io.relaynest.hoply.share

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update

/** Lo que muestra la pestaña Compartir. Lo escribe [ShareService]. */
data class ShareState(
    val running: Boolean = false,
    val port: Int = DEFAULT_PORT,
    val failure: ShareFailure? = null,
    val usesCellular: Boolean = false,
    val addresses: List<LocalAddress> = emptyList(),
    val hotspot: HoplyHotspot.Credentials? = null,
    val hotspotStarting: Boolean = false,
    val hotspotError: Int? = null,
    val connectedDevices: Int = 0,
    val bytesDown: Long = 0,
    val bytesUp: Long = 0,
) {
    companion object {
        const val DEFAULT_PORT = 1080
    }
}

enum class ShareFailure { PortInUse }

object ShareStore {
    private val mutable = MutableStateFlow(ShareState())
    val state: StateFlow<ShareState> = mutable.asStateFlow()

    fun update(transform: (ShareState) -> ShareState) = mutable.update(transform)
}
