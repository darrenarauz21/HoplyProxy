package io.relaynest.hoply.share

import io.relaynest.hoply.proxy.AddressPolicy
import java.net.Inet4Address
import java.net.NetworkInterface

/** Una dirección del teléfono en una red local, para mostrarla en la app. */
data class LocalAddress(val interfaceName: String, val address: String) {
    /** Qué tipo de red es, por el nombre de la interfaz de Android. */
    val kind: Kind
        get() = when {
            interfaceName.startsWith("rndis") || interfaceName.startsWith("usb") || interfaceName.startsWith("ncm") -> Kind.Usb
            interfaceName.startsWith("p2p") -> Kind.WifiDirect
            interfaceName.startsWith("ap") || interfaceName.startsWith("swlan") || interfaceName.startsWith("softap") -> Kind.Hotspot
            interfaceName.startsWith("wlan") -> Kind.Wifi
            else -> Kind.Other
        }

    enum class Kind { Usb, Hotspot, Wifi, WifiDirect, Other }
}

object LocalAddresses {
    /** IPv4 privadas de las interfaces activas, sin la de los datos móviles ni la de bucle local. */
    fun current(): List<LocalAddress> = runCatching {
        NetworkInterface.getNetworkInterfaces().toList()
            .filter { it.isUp && !it.isLoopback && !it.name.startsWith("rmnet") && !it.name.startsWith("ccmni") && !it.name.startsWith("tun") }
            .flatMap { network ->
                network.inetAddresses.toList()
                    .filterIsInstance<Inet4Address>()
                    .filter { !it.isLoopbackAddress && AddressPolicy.isLocalClient(it) }
                    .map { LocalAddress(network.name, it.hostAddress!!) }
            }
    }.getOrDefault(emptyList())
}
