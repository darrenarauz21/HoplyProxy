package io.relaynest.hoply.proxy

import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.io.DataInputStream
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import kotlin.concurrent.thread

/** El proxy completo contra un servidor de eco local, como lo usaría Hoply Desktop. */
class ProxyServerTest {
    private lateinit var echo: ServerSocket
    private lateinit var proxy: ProxyServer

    @Before
    fun setUp() {
        echo = ServerSocket(0, 50, InetAddress.getLoopbackAddress())
        thread(isDaemon = true) {
            while (!echo.isClosed) {
                val socket = runCatching { echo.accept() }.getOrNull() ?: break
                thread(isDaemon = true) { socket.use { it.getInputStream().copyTo(it.getOutputStream()) } }
            }
        }
        proxy = ProxyServer(0, DirectOutbound)
        proxy.start()
    }

    @After
    fun tearDown() {
        proxy.stop()
        echo.close()
    }

    private fun connectToProxy() = Socket(InetAddress.getLoopbackAddress(), proxy.localPort).apply { soTimeout = 5000 }

    @Test
    fun socks5ConnectRelaysBytes() {
        connectToProxy().use { socket ->
            val output = socket.getOutputStream()
            val input = DataInputStream(socket.getInputStream())
            output.write(byteArrayOf(5, 1, 0))
            assertArrayEquals(byteArrayOf(5, 0), ByteArray(2).also { input.readFully(it) })

            val port = echo.localPort
            output.write(byteArrayOf(5, 1, 0, 1, 127, 0, 0, 1, (port shr 8).toByte(), port.toByte()))
            val reply = ByteArray(10).also { input.readFully(it) }
            assertEquals(0, reply[1].toInt())

            output.write("hola".toByteArray())
            assertEquals("hola", String(ByteArray(4).also { input.readFully(it) }))
        }
    }

    @Test
    fun httpConnectTunnelRelaysBytes() {
        connectToProxy().use { socket ->
            val output = socket.getOutputStream()
            val input = DataInputStream(socket.getInputStream())
            output.write("CONNECT 127.0.0.1:${echo.localPort} HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n".toByteArray())
            val expected = "HTTP/1.1 200 Connection Established\r\n\r\n"
            assertEquals(expected, String(ByteArray(expected.length).also { input.readFully(it) }))

            output.write("ping".toByteArray())
            assertEquals("ping", String(ByteArray(4).also { input.readFully(it) }))
        }
    }

    @Test
    fun pacUsesAddressFromHostHeader() {
        connectToProxy().use { socket ->
            socket.getOutputStream().write("GET /proxy.pac HTTP/1.1\r\nHost: 127.0.0.1:1186\r\nConnection: close\r\n\r\n".toByteArray())
            val response = socket.getInputStream().readBytes().toString(Charsets.UTF_8)
            assertTrue(response, response.startsWith("HTTP/1.1 200 OK"))
            assertTrue(response, response.contains("PROXY 127.0.0.1:1186; SOCKS5 127.0.0.1:1186"))
        }
    }

    @Test
    fun unreachableDestinationGivesBadGateway() {
        val closed = ServerSocket(0).let { val port = it.localPort; it.close(); port }
        connectToProxy().use { socket ->
            socket.getOutputStream().write("CONNECT 127.0.0.1:$closed HTTP/1.1\r\n\r\n".toByteArray())
            val response = socket.getInputStream().readBytes().toString(Charsets.US_ASCII)
            assertTrue(response, response.startsWith("HTTP/1.1 502"))
        }
    }
}
