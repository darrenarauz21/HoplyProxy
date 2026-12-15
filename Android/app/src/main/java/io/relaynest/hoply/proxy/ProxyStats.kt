package io.relaynest.hoply.proxy

import java.net.InetAddress
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicLong

/** Contadores para la interfaz. Sin destinos: solo bytes y qué equipos tienen conexiones abiertas. */
class ProxyStats {
    val bytesDown = AtomicLong()
    val bytesUp = AtomicLong()
    private val activeByClient = ConcurrentHashMap<InetAddress, AtomicInteger>()

    /** Equipos con al menos una conexión abierta ahora mismo. */
    val connectedDevices: Int get() = activeByClient.size

    val activeConnections: Int get() = activeByClient.values.sumOf { it.get() }

    fun opened(client: InetAddress) {
        activeByClient.computeIfAbsent(client) { AtomicInteger() }.incrementAndGet()
    }

    fun closed(client: InetAddress) {
        activeByClient.computeIfPresent(client) { _, count -> if (count.decrementAndGet() <= 0) null else count }
    }

    fun reset() {
        bytesDown.set(0)
        bytesUp.set(0)
        activeByClient.clear()
    }
}
