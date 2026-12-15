package io.relaynest.hoply.proxy

import java.io.IOException
import java.io.InputStream

class HttpProtocolException(message: String) : IOException(message)

/** Cabecera de una petición HTTP al proxy. */
data class HttpHead(
    val method: String,
    val target: String,
    val version: String,
    val headers: List<Pair<String, String>>,
) {
    fun header(name: String): String? = headers.firstOrNull { it.first.equals(name, ignoreCase = true) }?.second

    companion object {
        const val MAX_BYTES = 16 * 1024

        /** Lee hasta la línea en blanco. Lanza [HttpProtocolException] si no es HTTP o es demasiado larga. */
        fun read(input: InputStream): HttpHead {
            val bytes = java.io.ByteArrayOutputStream()
            var matched = 0
            while (true) {
                val value = input.read()
                if (value < 0) throw HttpProtocolException("Conexión cerrada antes de la cabecera")
                bytes.write(value)
                if (bytes.size() > MAX_BYTES) throw HttpProtocolException("Cabecera demasiado larga")
                matched = when {
                    value == '\r'.code && (matched == 0 || matched == 2) -> matched + 1
                    value == '\n'.code && (matched == 1 || matched == 3) -> matched + 1
                    value == '\r'.code -> 1
                    else -> 0
                }
                if (matched == 4) break
            }
            return parse(bytes.toString(Charsets.ISO_8859_1.name()))
        }

        fun parse(text: String): HttpHead {
            val lines = text.split("\r\n").filter { it.isNotEmpty() }
            val requestLine = lines.firstOrNull()?.split(' ') ?: throw HttpProtocolException("Sin línea de petición")
            if (requestLine.size != 3 || !requestLine[2].startsWith("HTTP/")) {
                throw HttpProtocolException("Línea de petición no válida")
            }
            val headers = lines.drop(1).map { line ->
                val colon = line.indexOf(':')
                if (colon <= 0) throw HttpProtocolException("Cabecera no válida")
                line.substring(0, colon).trim() to line.substring(colon + 1).trim()
            }
            return HttpHead(requestLine[0], requestLine[1], requestLine[2], headers)
        }
    }
}

/** Qué hacer con una petición HTTP. */
sealed interface HttpRoute {
    /** El archivo PAC, servido por el propio teléfono. */
    data object Pac : HttpRoute

    /** `CONNECT host:puerto`: túnel para HTTPS. */
    data class Tunnel(val host: String, val port: Int) : HttpRoute

    /** URL absoluta `http://…`: se reenvía al destino reescrita en forma de origen. */
    data class Forward(val host: String, val port: Int, val request: ByteArray) : HttpRoute

    companion object {
        private val hopByHop = setOf("proxy-connection", "proxy-authorization", "connection", "keep-alive")

        fun resolve(head: HttpHead): HttpRoute {
            if (head.method.equals("CONNECT", ignoreCase = true)) {
                val (host, port) = splitAuthority(head.target, defaultPort = null)
                return Tunnel(host, port)
            }
            if (head.target == PacScript.PATH || head.target.startsWith("${PacScript.PATH}?")) {
                return Pac
            }
            if (!head.target.startsWith("http://", ignoreCase = true)) {
                throw HttpProtocolException("Solo se reenvían URL absolutas http://")
            }
            val rest = head.target.substring("http://".length)
            val slash = rest.indexOf('/').let { if (it < 0) rest.length else it }
            val authority = rest.substring(0, slash)
            val path = rest.substring(slash).ifEmpty { "/" }
            val (host, port) = splitAuthority(authority, defaultPort = 80)

            // Cada conexión del cliente va a un solo destino: se pide cerrar al terminar la respuesta.
            val builder = StringBuilder("${head.method} $path ${head.version}\r\n")
            var hasHost = false
            for ((name, value) in head.headers) {
                if (name.lowercase() in hopByHop) continue
                if (name.equals("Host", ignoreCase = true)) hasHost = true
                builder.append(name).append(": ").append(value).append("\r\n")
            }
            if (!hasHost) builder.append("Host: ").append(authority).append("\r\n")
            builder.append("Connection: close\r\n\r\n")
            return Forward(host, port, builder.toString().toByteArray(Charsets.ISO_8859_1))
        }

        /** `host:puerto`, `[ipv6]:puerto` o, si hay puerto por defecto, solo `host`. */
        fun splitAuthority(authority: String, defaultPort: Int?): Pair<String, Int> {
            val host: String
            val portText: String?
            if (authority.startsWith("[")) {
                val end = authority.indexOf(']')
                if (end < 0) throw HttpProtocolException("IPv6 sin cerrar")
                host = authority.substring(1, end)
                portText = authority.substring(end + 1).removePrefix(":").ifEmpty { null }
            } else {
                val colon = authority.lastIndexOf(':')
                host = if (colon < 0) authority else authority.substring(0, colon)
                portText = if (colon < 0) null else authority.substring(colon + 1)
            }
            val port = portText?.toIntOrNull() ?: defaultPort ?: throw HttpProtocolException("Falta el puerto")
            if (host.isEmpty() || port !in 1..65535) throw HttpProtocolException("Destino no válido")
            return host to port
        }
    }
}
