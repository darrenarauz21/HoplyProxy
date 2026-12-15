package io.relaynest.hoply.receive

import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.os.Build
import io.relaynest.hoply.share.NsdAdvertiser
import java.net.Inet4Address
import java.net.InetSocketAddress
import java.util.concurrent.Executors

/**
 * Busca teléfonos que comparten con Hoply: por mDNS (los anuncia [NsdAdvertiser]) y probando la puerta de enlace del
 * Wi-Fi, que es el teléfono cuando este Android está unido a su zona Wi-Fi. Solo cuenta si la puerta de enlace sirve el
 * PAC de Hoply.
 */
class PhoneFinder(private val nsd: NsdManager, private val connectivity: ConnectivityManager) {
    private val executor = Executors.newSingleThreadExecutor()
    private var discovery: NsdManager.DiscoveryListener? = null
    private val pendingResolves = ArrayDeque<NsdServiceInfo>()
    private var resolving = false

    fun start(port: Int) {
        stop()
        ReceiveStore.update { it.copy(searching = true, found = emptyList()) }
        val listener = object : NsdManager.DiscoveryListener {
            override fun onDiscoveryStarted(serviceType: String) = Unit
            override fun onDiscoveryStopped(serviceType: String) = Unit
            override fun onStartDiscoveryFailed(serviceType: String, errorCode: Int) = Unit
            override fun onStopDiscoveryFailed(serviceType: String, errorCode: Int) = Unit
            override fun onServiceLost(serviceInfo: NsdServiceInfo) = Unit
            override fun onServiceFound(serviceInfo: NsdServiceInfo) = enqueueResolve(serviceInfo)
        }
        discovery = listener
        runCatching { nsd.discoverServices(NsdAdvertiser.SERVICE_TYPE, NsdManager.PROTOCOL_DNS_SD, listener) }
        executor.execute {
            probeGateways(port)
            // mDNS sigue escuchando; tras unos segundos se deja de mostrar «Buscando…».
            Thread.sleep(SEARCH_MILLIS)
            ReceiveStore.update { it.copy(searching = false) }
        }
    }

    fun stop() {
        discovery?.let { runCatching { nsd.stopServiceDiscovery(it) } }
        discovery = null
        synchronized(pendingResolves) {
            pendingResolves.clear()
            resolving = false
        }
        ReceiveStore.update { it.copy(searching = false) }
    }

    // NsdManager solo resuelve un servicio a la vez: se encolan.
    private fun enqueueResolve(info: NsdServiceInfo) {
        synchronized(pendingResolves) {
            pendingResolves.addLast(info)
            if (resolving) return
            resolving = true
        }
        resolveNext()
    }

    @Suppress("DEPRECATION")
    private fun resolveNext() {
        val next = synchronized(pendingResolves) {
            pendingResolves.removeFirstOrNull().also { if (it == null) resolving = false }
        } ?: return
        runCatching {
            nsd.resolveService(next, object : NsdManager.ResolveListener {
                override fun onResolveFailed(serviceInfo: NsdServiceInfo, errorCode: Int) = resolveNext()

                override fun onServiceResolved(serviceInfo: NsdServiceInfo) {
                    val address = if (Build.VERSION.SDK_INT >= 34) {
                        serviceInfo.hostAddresses.firstOrNull { it is Inet4Address } ?: serviceInfo.hostAddresses.firstOrNull()
                    } else {
                        serviceInfo.host
                    }
                    address?.hostAddress?.let { ReceiveStore.addFound(FoundPhone(serviceInfo.serviceName, it, serviceInfo.port)) }
                    resolveNext()
                }
            })
        }.onFailure { resolveNext() }
    }

    private fun probeGateways(port: Int) {
        for (network in wifiNetworks()) {
            val gateway = connectivity.getLinkProperties(network)?.routes
                ?.firstOrNull { it.isDefaultRoute && it.gateway is Inet4Address }
                ?.gateway?.hostAddress ?: continue
            if (servesHoplyPac(network, gateway, port)) {
                ReceiveStore.addFound(FoundPhone(gateway, gateway, port, viaGateway = true))
            }
        }
    }

    private fun wifiNetworks(): List<Network> = connectivity.allNetworks.filter { network ->
        connectivity.getNetworkCapabilities(network)?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true
    }

    companion object {
        private const val SEARCH_MILLIS = 5000L

        /** Pide el PAC por esa red concreta: un router normal no responde así en el puerto de Hoply. */
        fun servesHoplyPac(network: Network?, host: String, port: Int): Boolean = runCatching {
            val socket = network?.socketFactory?.createSocket() ?: java.net.Socket()
            socket.use {
                it.connect(InetSocketAddress(host, port), 2000)
                it.soTimeout = 2000
                it.getOutputStream().write("GET /proxy.pac HTTP/1.1\r\nHost: $host:$port\r\nConnection: close\r\n\r\n".toByteArray())
                val response = it.getInputStream().readNBytesCompat(8192).toString(Charsets.UTF_8)
                response.startsWith("HTTP/1.") && response.contains(" 200 ") && response.contains("FindProxyForURL")
            }
        }.getOrDefault(false)

        private fun java.io.InputStream.readNBytesCompat(limit: Int): ByteArray {
            val output = java.io.ByteArrayOutputStream()
            val buffer = ByteArray(1024)
            while (output.size() < limit) {
                val read = read(buffer, 0, minOf(buffer.size, limit - output.size()))
                if (read < 0) break
                output.write(buffer, 0, read)
            }
            return output.toByteArray()
        }
    }
}
