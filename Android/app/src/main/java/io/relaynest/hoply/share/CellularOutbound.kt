package io.relaynest.hoply.share

import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import io.relaynest.hoply.proxy.Outbound
import io.relaynest.hoply.proxy.connectAny
import java.net.Socket

/**
 * Abre las conexiones por los datos móviles aunque el teléfono tenga Wi-Fi, y resuelve el DNS por esa misma red. Si no
 * hay datos móviles (o el usuario lo permite), usa la red por defecto del teléfono.
 */
class CellularOutbound(private val connectivity: ConnectivityManager) : Outbound {
    @Volatile
    var cellular: Network? = null
        private set

    @Volatile
    var allowOtherNetworks: Boolean = true

    private val callback = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) {
            cellular = network
        }

        override fun onLost(network: Network) {
            if (cellular == network) cellular = null
        }
    }

    fun start() {
        val request = NetworkRequest.Builder()
            .addTransportType(NetworkCapabilities.TRANSPORT_CELLULAR)
            .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            .build()
        // requestNetwork mantiene los datos móviles encendidos aunque el teléfono esté en Wi-Fi.
        connectivity.requestNetwork(request, callback)
    }

    fun stop() {
        runCatching { connectivity.unregisterNetworkCallback(callback) }
        cellular = null
    }

    override fun connect(host: String, port: Int, timeoutMillis: Int): Socket {
        val network = cellular ?: if (allowOtherNetworks) connectivity.activeNetwork else null
        if (network == null) throw java.net.NoRouteToHostException("Sin datos móviles")
        val addresses = network.getAllByName(host).toList().sortedBy { if (it is java.net.Inet4Address) 0 else 1 }
        return connectAny(addresses, port, timeoutMillis) { network.socketFactory.createSocket() }
    }

    fun usesCellular(): Boolean = cellular != null
}
