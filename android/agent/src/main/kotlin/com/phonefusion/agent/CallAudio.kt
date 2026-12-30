package com.phonefusion.agent

import android.content.AttributionSource
import android.content.Context
import android.content.ContextWrapper
import android.media.AudioDeviceInfo
import android.media.AudioFormat
import android.media.AudioManager
import android.media.AudioRecord
import android.media.AudioTrack
import android.os.Build
import android.os.Looper
import android.os.Process

/**
 * Call audio through the laptop (experiment).
 *
 * The problem: during a phone call the user wants to speak into the laptop's microphone and hear the
 * caller on the laptop, with the phone lying elsewhere. An ordinary app cannot do this: Android does not
 * let apps read a call's audio or play sound into it.
 *
 * What makes it possible here: since Android 13 the system has a pair of functions for exactly this
 * ("call audio interception": one gives a recorder for what the far end says, one gives a player whose
 * sound is sent to the far end), guarded by a permission that only system components hold. The debugging
 * user this agent runs as is one of them. Whether it works also depends on the phone's audio hardware
 * layer exposing the telephony send/receive paths.
 *
 * "call-probe" reports what the phone allows, changing nothing.
 * "call" streams: far-end voice as raw 16-bit mono PCM on standard output, and plays PCM arriving on
 * standard input into the call.
 */
object CallAudio {
    const val RATE = 16_000

    /** A context that names the debugging user's own package, so the audio service accepts the caller. */
    private class ShellContext(base: Context) : ContextWrapper(base) {
        override fun getPackageName() = "com.android.shell"
        override fun getOpPackageName() = "com.android.shell"
        override fun getAttributionSource(): AttributionSource =
            AttributionSource.Builder(Process.SHELL_UID).setPackageName("com.android.shell").build()
        override fun getApplicationContext(): Context = this
        override fun getDeviceId() = 0
    }

    private fun shellContext(): Context {
        try { Looper.prepareMainLooper() } catch (_: Throwable) { }
        val activityThread = Class.forName("android.app.ActivityThread")
        val instance = activityThread.getDeclaredConstructor().apply { isAccessible = true }.newInstance()
        activityThread.getDeclaredField("sCurrentActivityThread").apply { isAccessible = true }.set(null, instance)
        val system = activityThread.getDeclaredMethod("getSystemContext").invoke(instance) as Context
        return ShellContext(system)
    }

    private fun audioManager(context: Context): AudioManager =
        AudioManager::class.java.getDeclaredConstructor(Context::class.java).apply { isAccessible = true }.newInstance(context)

    private val format: AudioFormat = AudioFormat.Builder()
        .setEncoding(AudioFormat.ENCODING_PCM_16BIT).setSampleRate(RATE).setChannelMask(AudioFormat.CHANNEL_OUT_MONO).build()
    private val recordFormat: AudioFormat = AudioFormat.Builder()
        .setEncoding(AudioFormat.ENCODING_PCM_16BIT).setSampleRate(RATE).setChannelMask(AudioFormat.CHANNEL_IN_MONO).build()

    private fun describe(e: Throwable): String {
        val cause = (e as? java.lang.reflect.InvocationTargetException)?.targetException ?: e
        return "${cause.javaClass.simpleName}: ${cause.message}"
    }

    fun probe() {
        println("android ${Build.VERSION.SDK_INT}")
        val manager = try { audioManager(shellContext()) } catch (e: Throwable) { println("NO audio manager: ${describe(e)}"); return }
        try {
            val out = manager.getDevices(AudioManager.GET_DEVICES_OUTPUTS).filter { it.type == AudioDeviceInfo.TYPE_TELEPHONY }.size
            val input = manager.getDevices(AudioManager.GET_DEVICES_INPUTS).filter { it.type == AudioDeviceInfo.TYPE_TELEPHONY }.size
            println("telephony devices: $out out, $input in")
        } catch (e: Throwable) { println("devices: ${describe(e)}") }
        try { println("interceptable: " + AudioManager::class.java.getMethod("isPstnCallAudioInterceptable").invoke(manager)) }
        catch (e: Throwable) { println("interceptable: ${describe(e)}") }
        println("mode: ${manager.mode} (2 means in a call)")
        try {
            val record = AudioManager::class.java.getMethod("getCallDownlinkExtractionAudioRecord", AudioFormat::class.java).invoke(manager, recordFormat) as AudioRecord
            println("downlink recorder: state ${record.state}"); record.release()
        } catch (e: Throwable) { println("downlink recorder: ${describe(e)}") }
        try {
            val track = AudioManager::class.java.getMethod("getCallUplinkInjectionAudioTrack", AudioFormat::class.java).invoke(manager, format) as AudioTrack
            println("uplink player: state ${track.state}"); track.release()
        } catch (e: Throwable) { println("uplink player: ${describe(e)}") }
        System.out.flush()
    }

    /** Runs for the length of one call: far end to standard output, standard input to the far end. */
    fun run() {
        val manager = audioManager(shellContext())
        val record = AudioManager::class.java.getMethod("getCallDownlinkExtractionAudioRecord", AudioFormat::class.java).invoke(manager, recordFormat) as AudioRecord
        val track = AudioManager::class.java.getMethod("getCallUplinkInjectionAudioTrack", AudioFormat::class.java).invoke(manager, format) as AudioTrack
        record.startRecording()
        track.play()
        val up = Thread {
            val buffer = ByteArray(RATE / 50 * 2) // 20 ms
            try {
                while (true) {
                    var filled = 0
                    while (filled < buffer.size) {
                        val n = System.`in`.read(buffer, filled, buffer.size - filled)
                        if (n < 0) return@Thread
                        filled += n
                    }
                    track.write(buffer, 0, filled)
                }
            } catch (_: Throwable) { }
        }.apply { isDaemon = true; start() }
        val out = System.out
        val buffer = ByteArray(RATE / 50 * 2)
        try {
            while (up.isAlive) {
                val n = record.read(buffer, 0, buffer.size)
                if (n < 0) break
                out.write(buffer, 0, n)
                out.flush()
                if (out.checkError()) break
            }
        } finally {
            try { record.stop(); record.release() } catch (_: Throwable) { }
            try { track.stop(); track.release() } catch (_: Throwable) { }
        }
    }
}
