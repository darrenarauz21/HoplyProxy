package io.relaynest.hoply.share

import android.net.wifi.WifiManager
import android.os.Build
import android.os.Handler
import android.os.Looper

/**
 * Zona Wi-Fi propia de Hoply («local-only hotspot»). No es el anclaje de Android: no la limita el operador ni necesita
 * datos, porque los equipos que se unen no salen a internet por ella sino por el proxy de Hoply.
 */
class HoplyHotspot(private val wifi: WifiManager) {
    data class Credentials(val ssid: String, val passphrase: String)

    private var reservation: WifiManager.LocalOnlyHotspotReservation? = null

    /** [onResult] recibe los datos de la red, o null y un código de error de Android. */
    @Suppress("MissingPermission")
    fun start(onResult: (Credentials?, Int?) -> Unit) {
        stop()
        try {
            wifi.startLocalOnlyHotspot(object : WifiManager.LocalOnlyHotspotCallback() {
                override fun onStarted(started: WifiManager.LocalOnlyHotspotReservation) {
                    reservation = started
                    onResult(credentialsOf(started), null)
                }

                override fun onStopped() {
                    reservation = null
                    onResult(null, null)
                }

                override fun onFailed(reason: Int) {
                    reservation = null
                    onResult(null, reason)
                }
            }, Handler(Looper.getMainLooper()))
        } catch (_: SecurityException) {
            onResult(null, ERROR_PERMISSION)
        } catch (_: IllegalStateException) {
            onResult(null, WifiManager.LocalOnlyHotspotCallback.ERROR_INCOMPATIBLE_MODE)
        }
    }

    fun stop() {
        runCatching { reservation?.close() }
        reservation = null
    }

    @Suppress("DEPRECATION")
    private fun credentialsOf(reservation: WifiManager.LocalOnlyHotspotReservation): Credentials? =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            reservation.softApConfiguration.let { config ->
                val ssid = if (Build.VERSION.SDK_INT >= 33) config.wifiSsid?.toString()?.trim('"') else config.ssid
                ssid?.let { Credentials(it, config.passphrase.orEmpty()) }
            }
        } else {
            reservation.wifiConfiguration?.let { Credentials(it.SSID.trim('"'), it.preSharedKey.orEmpty().trim('"')) }
        }

    companion object {
        const val ERROR_PERMISSION = -1
    }
}
