package io.relaynest.hoply.proxy

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.InetAddress

class HttpRouteTest {
    private fun head(text: String) = HttpHead.parse(text.replace("\n", "\r\n"))

    @Test
    fun connectBecomesTunnel() {
        val route = HttpRoute.resolve(head("CONNECT example.com:443 HTTP/1.1\nHost: example.com:443\n\n"))
        assertEquals(HttpRoute.Tunnel("example.com", 443), route)
    }

    @Test
    fun connectToIpv6() {
        val route = HttpRoute.resolve(head("CONNECT [2001:db8::1]:443 HTTP/1.1\n\n"))
        assertEquals(HttpRoute.Tunnel("2001:db8::1", 443), route)
    }

    @Test
    fun pacIsServedLocally() {
        assertEquals(HttpRoute.Pac, HttpRoute.resolve(head("GET /proxy.pac HTTP/1.1\nHost: 127.0.0.1:1080\n\n")))
    }

    @Test
    fun absoluteUrlIsRewrittenToOriginForm() {
        val route = HttpRoute.resolve(
            head("GET http://example.com:8080/a?b=1 HTTP/1.1\nHost: example.com:8080\nProxy-Connection: keep-alive\nAccept: */*\n\n"),
        ) as HttpRoute.Forward
        val request = String(route.request, Charsets.ISO_8859_1)

        assertEquals("example.com", route.host)
        assertEquals(8080, route.port)
        assertTrue(request.startsWith("GET /a?b=1 HTTP/1.1\r\n"))
        assertTrue(request.contains("Accept: */*\r\n"))
        assertFalse(request.contains("Proxy-Connection"))
        assertTrue(request.endsWith("Connection: close\r\n\r\n"))
    }

    @Test(expected = HttpProtocolException::class)
    fun originFormOtherThanPacIsRejected() {
        HttpRoute.resolve(head("GET /index.html HTTP/1.1\nHost: x\n\n"))
    }

    @Test
    fun onlyLocalClientsAreAllowed() {
        listOf("127.0.0.1", "192.168.42.10", "10.0.0.2", "172.20.10.3", "100.64.1.1", "fe80::1", "fd00::5").forEach {
            assertTrue(it, AddressPolicy.isLocalClient(InetAddress.getByName(it)))
        }
        listOf("8.8.8.8", "100.128.0.1", "2001:4860::8888").forEach {
            assertFalse(it, AddressPolicy.isLocalClient(InetAddress.getByName(it)))
        }
    }
}
