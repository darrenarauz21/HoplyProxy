package io.relaynest.hoply.share

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.nsd.NsdManager
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.PowerManager
import io.relaynest.hoply.MainActivity
import io.relaynest.hoply.R
import io.relaynest.hoply.proxy.ProxyServer
import java.io.IOException

/**
 * Comparte los datos móviles: mantiene el proxy, la salida por datos móviles, el anuncio en la red local y, si se pide,
 * la zona Wi-Fi de Hoply. Es un servicio en primer plano con bloqueo de CPU y de Wi-Fi, para seguir funcionando con la
 * pantalla apagada.
 */
class ShareService : Service() {
    private var server: ProxyServer? = null
    private var outbound: CellularOutbound? = null
    private var advertiser: NsdAdvertiser? = null
    private var hotspot: HoplyHotspot? = null
    private var wakeLock: PowerManager.WakeLock? = null
    private var wifiLock: WifiManager.WifiLock? = null
    private val handler = Handler(Looper.getMainLooper())
    private val refresh = object : Runnable {
        override fun run() {
            publishStats()
            handler.postDelayed(this, REFRESH_MILLIS)
        }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_STOP -> {
                stopSelf()
                return START_NOT_STICKY
            }
            ACTION_HOTSPOT_ON -> startHotspot()
            ACTION_HOTSPOT_OFF -> {
                // Cada startForegroundService exige volver a llamar a startForeground.
                startInForeground()
                stopHotspot()
            }
            else -> startSharing(intent?.getIntExtra(EXTRA_PORT, ShareState.DEFAULT_PORT) ?: ShareState.DEFAULT_PORT)
        }
        return START_STICKY
    }

    override fun onDestroy() {
        handler.removeCallbacks(refresh)
        stopHotspot()
        advertiser?.stop()
        server?.stop()
        outbound?.stop()
        runCatching { wakeLock?.release() }
        runCatching { wifiLock?.release() }
        server = null
        ShareStore.update { ShareState(port = it.port) }
        super.onDestroy()
    }

    private fun startSharing(port: Int) {
        startInForeground()
        if (server?.isRunning == true && server?.port == port) return
        server?.stop()

        val connectivity = getSystemService(ConnectivityManager::class.java)
        val cellular = outbound ?: CellularOutbound(connectivity).also {
            it.start()
            outbound = it
        }
        val proxy = ProxyServer(port, cellular)
        try {
            proxy.start()
        } catch (_: IOException) {
            ShareStore.update { it.copy(running = false, port = port, failure = ShareFailure.PortInUse) }
            stopSelf()
            return
        }
        server = proxy
        acquireLocks()
        advertiser = (advertiser ?: NsdAdvertiser(getSystemService(NsdManager::class.java))).also {
            it.start("Hoply ${Build.MODEL}", port)
        }
        ShareStore.update { it.copy(running = true, port = port, failure = null) }
        handler.removeCallbacks(refresh)
        handler.post(refresh)
    }

    private fun startHotspot() {
        if (server == null) startSharing(ShareStore.state.value.port)
        val wifi = applicationContext.getSystemService(WifiManager::class.java)
        val zone = hotspot ?: HoplyHotspot(wifi).also { hotspot = it }
        ShareStore.update { it.copy(hotspotStarting = true, hotspotError = null) }
        zone.start { credentials, error ->
            ShareStore.update { it.copy(hotspot = credentials, hotspotStarting = false, hotspotError = error) }
        }
    }

    private fun stopHotspot() {
        hotspot?.stop()
        ShareStore.update { it.copy(hotspot = null, hotspotStarting = false) }
    }

    private fun publishStats() {
        val proxy = server ?: return
        ShareStore.update {
            it.copy(
                usesCellular = outbound?.usesCellular() == true,
                addresses = LocalAddresses.current(),
                connectedDevices = proxy.stats.connectedDevices,
                bytesDown = proxy.stats.bytesDown.get(),
                bytesUp = proxy.stats.bytesUp.get(),
            )
        }
    }

    @Suppress("DEPRECATION")
    private fun acquireLocks() {
        if (wakeLock == null) {
            wakeLock = getSystemService(PowerManager::class.java)
                .newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "Hoply:share")
                .apply { setReferenceCounted(false); acquire() }
        }
        if (wifiLock == null) {
            val mode = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                WifiManager.WIFI_MODE_FULL_LOW_LATENCY
            } else {
                WifiManager.WIFI_MODE_FULL_HIGH_PERF
            }
            wifiLock = applicationContext.getSystemService(WifiManager::class.java)
                .createWifiLock(mode, "Hoply:share")
                .apply { setReferenceCounted(false); acquire() }
        }
    }

    private fun startInForeground() {
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(
            NotificationChannel(CHANNEL_ID, getString(R.string.notification_channel), NotificationManager.IMPORTANCE_LOW),
        )
        val open = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val stop = PendingIntent.getService(
            this, 1, Intent(this, ShareService::class.java).setAction(ACTION_STOP), PendingIntent.FLAG_IMMUTABLE,
        )
        val notification = Notification.Builder(this, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(getString(R.string.notification_sharing_title))
            .setContentText(getString(R.string.notification_sharing_text))
            .setContentIntent(open)
            .addAction(Notification.Action.Builder(null, getString(R.string.action_stop), stop).build())
            .setOngoing(true)
            .build()
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            startForeground(NOTIFICATION_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        } else {
            startForeground(NOTIFICATION_ID, notification)
        }
    }

    companion object {
        private const val CHANNEL_ID = "share"
        private const val NOTIFICATION_ID = 1
        private const val REFRESH_MILLIS = 1000L
        private const val ACTION_STOP = "io.relaynest.hoply.STOP"
        private const val ACTION_HOTSPOT_ON = "io.relaynest.hoply.HOTSPOT_ON"
        private const val ACTION_HOTSPOT_OFF = "io.relaynest.hoply.HOTSPOT_OFF"
        private const val EXTRA_PORT = "port"

        fun start(context: Context, port: Int) {
            context.startForegroundService(Intent(context, ShareService::class.java).putExtra(EXTRA_PORT, port))
        }

        fun stop(context: Context) {
            context.stopService(Intent(context, ShareService::class.java))
        }

        fun setHotspot(context: Context, enabled: Boolean) {
            val action = if (enabled) ACTION_HOTSPOT_ON else ACTION_HOTSPOT_OFF
            context.startForegroundService(Intent(context, ShareService::class.java).setAction(action))
        }
    }
}
