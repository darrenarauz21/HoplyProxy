package io.relaynest.hoply.proxy

import java.net.Inet4Address
import java.net.Inet6Address
import java.net.InetAddress

/**
 * Quién puede usar el proxy: solo equipos de redes locales (cable, anclaje, zona Wi-Fi) y el propio teléfono. Así el
 * puerto abierto no queda expuesto en la red del operador aunque el servidor escuche en todas las interfaces.
 */
object AddressPolicy {
    fun isLocalClient(address: InetAddress): Boolean {
        if (address.isLoopbackAddress || address.isLinkLocalAddress || address.isSiteLocalAddress) {
            return true
        }
        return when (address) {
            is Inet4Address -> {
                val bytes = address.address
                val first = bytes[0].toInt() and 0xFF
                val second = bytes[1].toInt() and 0xFF
                // 100.64.0.0/10: algunos anclajes de Android usan direcciones CGNAT.
                first == 100 && second in 64..127
            }
            is Inet6Address -> {
                // fc00::/7 (direcciones locales únicas) y direcciones IPv4 mapeadas que sean locales.
                val first = address.address[0].toInt() and 0xFE
                first == 0xFC || (address.isIPv4CompatibleAddress && isLocalClient(InetAddress.getByAddress(address.address.copyOfRange(12, 16))))
            }
            else -> false
        }
    }
}
