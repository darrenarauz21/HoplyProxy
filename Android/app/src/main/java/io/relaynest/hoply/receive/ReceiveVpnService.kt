package io.relaynest.hoply.receive

import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.ProxyInfo
import android.net.VpnService
import android.os.ParcelFileDescriptor
import java.net.InetAddress

/**
 * Recibe internet de otro teléfono sin tocar los ajustes de proxy: crea una VPN local que no transporta tráfico, solo
 * publica el proxy de Hoply como proxy del sistema (Android 10+). Las apps que respetan el proxy del sistema (Chrome, la
 * mayoría de apps y WebView) salen por el otro teléfono; el resto sigue por la red normal.
 *
 * La red por debajo de la VPN es la que llega al otro teléfono (su zona Wi-Fi), para que el proxy sea alcanzable aunque
 * esa red no tenga internet propio.
 */
class ReceiveVpnService : VpnService() {
    private var tunnel: ParcelFileDescriptor? = null
    private var networkCallback: ConnectivityManager.NetworkCallback? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            stopSelf()
            return START_NOT_STICKY
        }
        val host = intent?.getStringExtra(EXTRA_HOST)
        val port = intent?.getIntExtra(EXTRA_PORT, 0) ?: 0
        val name = intent?.getStringExtra(EXTRA_NAME) ?: host
        if (host == null || port == 0) {
            stopSelf()
            return START_NOT_STICKY
        }
        connect(FoundPhone(name ?: host, host, port))
        return START_NOT_STICKY
    }

    override fun onRevoke() {
        stopSelf()
    }

    override fun onDestroy() {
        close()
        ReceiveStore.update { it.copy(connectedTo = null) }
        super.onDestroy()
    }

    private fun connect(phone: FoundPhone) {
        close()
        val connectivity = getSystemService(ConnectivityManager::class.java)
        val underlying = networkReaching(connectivity, phone.host)

        val builder = Builder()
            .setSession("Hoply")
            .addAddress(TUNNEL_ADDRESS, 32)
            // Una sola ruta a una dirección que nadie usa: la VPN no captura tráfico, solo aporta el proxy.
            .addRoute(TUNNEL_ROUTE, 32)
            .setHttpProxy(ProxyInfo.buildDirectProxy(phone.host, phone.port, listOf("localhost", "*.local")))
            .setBlocking(false)
            .setMetered(false)
        try {
            builder.addDisallowedApplication(packageName)
        } catch (_: PackageManager.NameNotFoundException) {
        }
        if (underlying != null) {
            builder.setUnderlyingNetworks(arrayOf(underlying))
        }

        val established = try {
            builder.establish()
        } catch (_: RuntimeException) {
            null
        }
        if (established == null) {
            ReceiveStore.update { it.copy(connectedTo = null, failure = ReceiveFailure.VpnFailed) }
            stopSelf()
            return
        }
        tunnel = established
        watch(connectivity, underlying)
        ReceiveStore.update { it.copy(connectedTo = phone, failure = null) }
    }

    /** Si se pierde la red del otro teléfono, se avisa y se quita la VPN para no dejar el proxy apuntando a la nada. */
    private fun watch(connectivity: ConnectivityManager, network: Network?) {
        if (network == null) return
        val callback = object : ConnectivityManager.NetworkCallback() {
            override fun onLost(lost: Network) {
                if (lost == network) {
                    ReceiveStore.update { it.copy(failure = ReceiveFailure.NetworkLost) }
                    stopSelf()
                }
            }
        }
        networkCallback = callback
        runCatching {
            connectivity.registerNetworkCallback(
                android.net.NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_WIFI).build(), callback,
            )
        }
    }

    private fun close() {
        networkCallback?.let { callback ->
            runCatching { getSystemService(ConnectivityManager::class.java).unregisterNetworkCallback(callback) }
        }
        networkCallback = null
        runCatching { tunnel?.close() }
        tunnel = null
    }

    /** La red cuya subred contiene al otro teléfono; si ninguna, la red Wi-Fi. */
    private fun networkReaching(connectivity: ConnectivityManager, host: String): Network? {
        val address = runCatching { InetAddress.getByName(host) }.getOrNull() ?: return null
        val networks = connectivity.allNetworks.filter {
            connectivity.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == false
        }
        return networks.firstOrNull { network ->
            connectivity.getLinkProperties(network)?.routes?.any { !it.isDefaultRoute && it.matches(address) } == true
        } ?: networks.firstOrNull {
            connectivity.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true
        }
    }

    companion object {
        private const val TUNNEL_ADDRESS = "10.111.222.2"
        private const val TUNNEL_ROUTE = "10.111.222.1"
        private const val ACTION_STOP = "io.relaynest.hoply.VPN_STOP"
        private const val EXTRA_HOST = "host"
        private const val EXTRA_PORT = "port"
        private const val EXTRA_NAME = "name"

        fun start(context: Context, phone: FoundPhone) {
            context.startService(
                Intent(context, ReceiveVpnService::class.java)
                    .putExtra(EXTRA_HOST, phone.host)
                    .putExtra(EXTRA_PORT, phone.port)
                    .putExtra(EXTRA_NAME, phone.name),
            )
        }

        fun stop(context: Context) {
            context.startService(Intent(context, ReceiveVpnService::class.java).setAction(ACTION_STOP))
        }
    }
}
