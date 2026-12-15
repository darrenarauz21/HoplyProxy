package io.relaynest.hoply.proxy

import java.io.BufferedInputStream
import java.io.DataInputStream
import java.io.IOException
import java.io.InputStream
import java.net.ConnectException
import java.net.Inet6Address
import java.net.InetAddress
import java.net.NoRouteToHostException
import java.net.Socket
import java.net.SocketTimeoutException
import java.net.UnknownHostException

/**
 * Atiende una conexión. Según el primer byte negocia SOCKS5 (sin autenticación: solo entran equipos locales) o atiende
 * una petición HTTP: túnel `CONNECT`, reenvío de una URL absoluta o el archivo PAC. Mismo protocolo que el iPhone, así
 * Hoply Desktop y los scripts funcionan igual con los dos teléfonos.
 */
class ProxySession(
    private val client: Socket,
    private val outbound: Outbound,
    private val stats: ProxyStats,
    private val port: Int,
    private val idleTimeoutMillis: Int = 300_000,
    private val connectTimeoutMillis: Int = 15_000,
) : Runnable {

    override fun run() {
        try {
            client.soTimeout = HANDSHAKE_TIMEOUT_MILLIS
            client.tcpNoDelay = true
            val input = BufferedInputStream(client.getInputStream())
            input.mark(1)
            val first = input.read()
            if (first < 0) return
            input.reset()
            if (first == SOCKS_VERSION) handleSocks(DataInputStream(input), input) else handleHttp(input)
        } catch (_: IOException) {
            // El cliente se fue o habló mal: se cierra sin más.
        } finally {
            Relay.closeQuietly(client)
        }
    }

    // region SOCKS5

    private fun handleSocks(data: DataInputStream, raw: InputStream) {
        data.readUnsignedByte() // versión
        val methodCount = data.readUnsignedByte()
        val methods = ByteArray(methodCount).also { data.readFully(it) }
        val output = client.getOutputStream()
        if (methods.none { it.toInt() == 0 }) {
            output.write(byteArrayOf(SOCKS_VERSION.toByte(), 0xFF.toByte()))
            return
        }
        output.write(byteArrayOf(SOCKS_VERSION.toByte(), 0))

        if (data.readUnsignedByte() != SOCKS_VERSION) throw HttpProtocolException("Versión SOCKS no válida")
        val command = data.readUnsignedByte()
        data.readUnsignedByte() // reservado
        val host = when (data.readUnsignedByte()) {
            1 -> InetAddress.getByAddress(ByteArray(4).also { data.readFully(it) }).hostAddress!!
            3 -> String(ByteArray(data.readUnsignedByte()).also { data.readFully(it) }, Charsets.US_ASCII)
            4 -> InetAddress.getByAddress(ByteArray(16).also { data.readFully(it) }).hostAddress!!
            else -> {
                output.write(socksReply(REPLY_ADDRESS_NOT_SUPPORTED))
                return
            }
        }
        val targetPort = data.readUnsignedShort()
        if (command != 1) {
            output.write(socksReply(REPLY_COMMAND_NOT_SUPPORTED))
            return
        }

        val remote = try {
            outbound.connect(host, targetPort, connectTimeoutMillis)
        } catch (exception: IOException) {
            output.write(socksReply(replyFor(exception)))
            return
        }
        output.write(socksReply(0))
        relay(raw, remote)
    }

    private fun socksReply(code: Int) = byteArrayOf(SOCKS_VERSION.toByte(), code.toByte(), 0, 1, 0, 0, 0, 0, 0, 0)

    private fun replyFor(exception: IOException) = when (exception) {
        is UnknownHostException -> REPLY_HOST_UNREACHABLE
        is NoRouteToHostException -> REPLY_NETWORK_UNREACHABLE
        is ConnectException -> REPLY_CONNECTION_REFUSED
        is SocketTimeoutException -> REPLY_TTL_EXPIRED
        else -> REPLY_GENERAL_FAILURE
    }

    // endregion

    // region HTTP

    private fun handleHttp(input: InputStream) {
        val output = client.getOutputStream()
        val head = try {
            HttpHead.read(input)
        } catch (_: HttpProtocolException) {
            output.write(simpleResponse(400, "Bad Request"))
            return
        }
        val route = try {
            HttpRoute.resolve(head)
        } catch (_: HttpProtocolException) {
            output.write(simpleResponse(400, "Bad Request"))
            return
        }

        when (route) {
            HttpRoute.Pac -> {
                val (host, pacPort) = pacAddress(head)
                output.write(PacScript.httpResponse(host, pacPort, includeBody = !head.method.equals("HEAD", true)))
            }
            is HttpRoute.Tunnel -> {
                val remote = connectOrRespond(route.host, route.port) ?: return
                output.write("HTTP/1.1 200 Connection Established\r\n\r\n".toByteArray(Charsets.US_ASCII))
                relay(input, remote)
            }
            is HttpRoute.Forward -> {
                val remote = connectOrRespond(route.host, route.port) ?: return
                remote.getOutputStream().write(route.request)
                relay(input, remote)
            }
        }
    }

    private fun connectOrRespond(host: String, targetPort: Int): Socket? = try {
        outbound.connect(host, targetPort, connectTimeoutMillis)
    } catch (exception: IOException) {
        val response = when (exception) {
            is SocketTimeoutException -> simpleResponse(504, "Gateway Timeout")
            else -> simpleResponse(502, "Bad Gateway")
        }
        client.getOutputStream().write(response)
        null
    }

    /**
     * Dirección del proxy tal como la ve el cliente: la de la cabecera Host (127.0.0.1:puerto si llega reenviada por
     * Hoply Desktop) o, si no viene, la dirección local de la conexión.
     */
    private fun pacAddress(head: HttpHead): Pair<String, Int> {
        head.header("Host")?.let { value ->
            runCatching { HttpRoute.splitAuthority(value, defaultPort = port) }.getOrNull()?.let { (host, hostPort) ->
                return (if (host.contains(':')) "[$host]" else host) to hostPort
            }
        }
        val local = client.localAddress
        val host = if (local is Inet6Address) "[${local.hostAddress}]" else local.hostAddress ?: "127.0.0.1"
        return host to port
    }

    private fun simpleResponse(code: Int, reason: String): ByteArray =
        "HTTP/1.1 $code $reason\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".toByteArray(Charsets.US_ASCII)

    // endregion

    private fun relay(clientInput: InputStream, remote: Socket) {
        try {
            Relay.run(client, clientInput, remote, idleTimeoutMillis, stats.bytesUp, stats.bytesDown)
        } finally {
            Relay.closeQuietly(remote)
        }
    }

    companion object {
        const val SOCKS_VERSION = 5
        private const val HANDSHAKE_TIMEOUT_MILLIS = 10_000
        private const val REPLY_GENERAL_FAILURE = 1
        private const val REPLY_NETWORK_UNREACHABLE = 3
        private const val REPLY_HOST_UNREACHABLE = 4
        private const val REPLY_CONNECTION_REFUSED = 5
        private const val REPLY_TTL_EXPIRED = 6
        private const val REPLY_COMMAND_NOT_SUPPORTED = 7
        private const val REPLY_ADDRESS_NOT_SUPPORTED = 8
    }
}
