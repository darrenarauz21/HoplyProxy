package io.relaynest.hoply.proxy

import java.io.IOException
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket

/** Abre las conexiones hacia internet. En Android las abre por los datos móviles. */
fun interface Outbound {
    /** Lanza [IOException] si no se pudo conectar; el mensaje no se muestra al usuario. */
    fun connect(host: String, port: Int, timeoutMillis: Int): Socket
}

/** Salida directa por la red por defecto: para las pruebas y como respaldo. */
object DirectOutbound : Outbound {
    override fun connect(host: String, port: Int, timeoutMillis: Int): Socket =
        connectAny(InetAddress.getAllByName(host).toList(), port, timeoutMillis) { Socket() }
}

/** Prueba cada dirección del destino hasta que una acepta. */
fun connectAny(addresses: List<InetAddress>, port: Int, timeoutMillis: Int, newSocket: () -> Socket): Socket {
    var last: IOException? = null
    for (address in addresses) {
        val socket = newSocket()
        try {
            socket.tcpNoDelay = true
            socket.keepAlive = true
            socket.connect(InetSocketAddress(address, port), timeoutMillis)
            return socket
        } catch (exception: IOException) {
            last = exception
            runCatching { socket.close() }
        }
    }
    throw last ?: IOException("Sin direcciones para el destino")
}
