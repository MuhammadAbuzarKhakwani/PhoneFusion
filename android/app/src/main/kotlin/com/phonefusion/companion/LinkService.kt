package com.phonefusion.companion

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import java.util.UUID

/**
 * Foreground service that keeps the control channel alive. Its notification is the persistent notice
 * that tells the phone's owner a laptop can reach this phone.
 *
 * The laptop starts it over ADB:
 *   adb shell am start-foreground-service com.phonefusion.companion/.LinkService
 */
class LinkService : Service() {
    companion object {
        private const val CHANNEL_ID = "link"
        private const val NOTIFICATION_ID = 1
        @Volatile var status: String = "Not running"
            private set
        @Volatile var onStatusChanged: (() -> Unit)? = null

        /** A random identifier created once per installation; it names this phone to its paired laptop. */
        fun deviceId(context: Context): String {
            val prefs = context.getSharedPreferences("identity", Context.MODE_PRIVATE)
            return prefs.getString("deviceId", null) ?: UUID.randomUUID().toString().replace("-", "").also {
                prefs.edit().putString("deviceId", it).apply()
            }
        }
    }

    private var server: ControlServer? = null

    // Tells the laptop the moment the phone wakes, sleeps or is unlocked, so it never has to poll.
    private val screenEvents = object : android.content.BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) = pushDeviceState()
    }

    private fun pushDeviceState() {
        val power = getSystemService(android.os.PowerManager::class.java)
        val keyguard = getSystemService(android.app.KeyguardManager::class.java)
        val state = com.phonefusion.protocol.v1.DeviceState.newBuilder()
            .setScreenOn(power.isInteractive).setLocked(keyguard.isKeyguardLocked).build()
        server?.sendToAll(com.phonefusion.protocol.v1.MessageType.DEVICE_STATE_VALUE, state.toByteArray())
    }

    override fun onCreate() {
        super.onCreate()
        getSystemService(NotificationManager::class.java)
            .createNotificationChannel(NotificationChannel(CHANNEL_ID, "Connection to laptop", NotificationManager.IMPORTANCE_LOW))
        val filter = android.content.IntentFilter().apply {
            addAction(Intent.ACTION_SCREEN_ON); addAction(Intent.ACTION_SCREEN_OFF); addAction(Intent.ACTION_USER_PRESENT)
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) registerReceiver(screenEvents, filter, Context.RECEIVER_NOT_EXPORTED)
        else registerReceiver(screenEvents, filter)
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        show("Starting")
        if (server == null) {
            val version = packageManager.getPackageInfo(packageName, 0).versionName ?: "0"
            server = ControlServer(deviceId(this), "${Build.MANUFACTURER} ${Build.MODEL}", version,
                onState = { state -> show(state) }, onConnected = { pushDeviceState() }).also { it.start() }
        }
        return START_STICKY
    }

    private fun show(state: String) {
        status = state
        onStatusChanged?.invoke()
        val notification: Notification = Notification.Builder(this, CHANNEL_ID)
            .setContentTitle("PhoneFusion")
            .setContentText(state)
            .setSmallIcon(android.R.drawable.stat_sys_data_bluetooth)
            .setOngoing(true)
            .build()
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            startForeground(NOTIFICATION_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE)
        } else {
            startForeground(NOTIFICATION_ID, notification)
        }
    }

    override fun onDestroy() {
        try { unregisterReceiver(screenEvents) } catch (_: Exception) { }
        server?.stop()
        server = null
        status = "Not running"
        onStatusChanged?.invoke()
        super.onDestroy()
    }

    override fun onBind(intent: Intent?): IBinder? = null
}
