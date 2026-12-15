package io.relaynest.hoply.proxy

import java.io.IOException
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger

/**
 * Servidor del proxy. Escucha en todas las interfaces (cable con adb llega por 127.0.0.1, el anclaje USB y las zonas
 * Wi-Fi por sus propias redes), pero solo atiende a equipos locales: ver [AddressPolicy].
 */
class ProxyServer(
    val port: Int,
    private val outbound: Outbound,
    val stats: ProxyStats = ProxyStats(),
    private val maxConnections: Int = 256,
) {
    private val active = AtomicInteger()
    private var serverSocket: ServerSocket? = null
    private var executor: ExecutorService? = null

    val isRunning: Boolean get() = serverSocket?.isClosed == false

    /** Puerto en el que escucha de verdad (útil con el puerto 0 en las pruebas). */
    val localPort: Int get() = serverSocket?.localPort ?: port

    /** Lanza [IOException] si el puerto está ocupado. */
    @Synchronized
    fun start() {
        if (isRunning) return
        val socket = ServerSocket()
        socket.reuseAddress = true
        socket.bind(InetSocketAddress(port), 64)
        serverSocket = socket
        val pool = Executors.newCachedThreadPool { runnable -> Thread(runnable, "hoply-proxy").apply { isDaemon = true } }
        executor = pool
        pool.execute { acceptLoop(socket, pool) }
    }

    @Synchronized
    fun stop() {
        runCatching { serverSocket?.close() }
        serverSocket = null
        executor?.shutdownNow()
        executor = null
        stats.reset()
    }

    private fun acceptLoop(server: ServerSocket, pool: ExecutorService) {
        while (!server.isClosed) {
            val client: Socket = try {
                server.accept()
            } catch (_: IOException) {
                return
            }
            val address = client.inetAddress
            if (!AddressPolicy.isLocalClient(address) || active.get() >= maxConnections) {
                Relay.closeQuietly(client)
                continue
            }
            active.incrementAndGet()
            stats.opened(address)
            try {
                pool.execute {
                    try {
                        ProxySession(client, outbound, stats, server.localPort).run()
                    } finally {
                        active.decrementAndGet()
                        stats.closed(address)
                    }
                }
            } catch (_: java.util.concurrent.RejectedExecutionException) {
                active.decrementAndGet()
                stats.closed(address)
                Relay.closeQuietly(client)
            }
        }
    }
}
