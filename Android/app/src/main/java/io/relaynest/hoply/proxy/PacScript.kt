package io.relaynest.hoply.proxy

/** Script de configuración automática (PAC), igual que el del iPhone: todo al proxy salvo los nombres locales. */
object PacScript {
    const val PATH = "/proxy.pac"

    fun generate(proxyHost: String, port: Int): String = """
        function FindProxyForURL(url, host) {
          if (isPlainHostName(host) || host === "localhost" || host === "127.0.0.1" || dnsDomainIs(host, ".local")) {
            return "DIRECT";
          }
          return "PROXY $proxyHost:$port; SOCKS5 $proxyHost:$port";
        }

    """.trimIndent()

    fun httpResponse(proxyHost: String, port: Int, includeBody: Boolean): ByteArray {
        val body = generate(proxyHost, port).toByteArray(Charsets.UTF_8)
        val head = "HTTP/1.1 200 OK\r\n" +
            "Content-Type: application/x-ns-proxy-autoconfig\r\n" +
            "Content-Length: ${body.size}\r\n" +
            "Cache-Control: no-store\r\n" +
            "Connection: close\r\n\r\n"
        return if (includeBody) head.toByteArray(Charsets.US_ASCII) + body else head.toByteArray(Charsets.US_ASCII)
    }
}
