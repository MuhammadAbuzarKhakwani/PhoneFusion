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
        System.exit(0)
    }

    /**
     * During a call, tries several ways of playing sound into it, one after another, each marked by its
     * own number of beeps (way 1 = single beeps, way 2 = double beeps, ...). The far end reports which
     * patterns were heard. Needed because the plain way was accepted by the phone and heard by nobody.
     */
    fun uplinkTest() {
        val manager = audioManager(shellContext())
        System.err.println("mode ${manager.mode}, mic muted ${manager.isMicrophoneMute}, call volume ${manager.getStreamVolume(AudioManager.STREAM_VOICE_CALL)}/${manager.getStreamMaxVolume(AudioManager.STREAM_VOICE_CALL)}")
        fun out(rate: Int) = AudioFormat.Builder().setEncoding(AudioFormat.ENCODING_PCM_16BIT).setSampleRate(rate).setChannelMask(AudioFormat.CHANNEL_OUT_MONO).build()
        fun api(rate: Int) = AudioManager::class.java.getMethod("getCallUplinkInjectionAudioTrack", AudioFormat::class.java).invoke(manager, out(rate)) as AudioTrack
        fun manual(rate: Int, usage: Int): AudioTrack {
            val track = AudioTrack.Builder()
                .setAudioAttributes(android.media.AudioAttributes.Builder().setUsage(usage).setContentType(android.media.AudioAttributes.CONTENT_TYPE_SPEECH).build())
                .setAudioFormat(out(rate)).setTransferMode(AudioTrack.MODE_STREAM)
                .setBufferSizeInBytes(AudioTrack.getMinBufferSize(rate, AudioFormat.CHANNEL_OUT_MONO, AudioFormat.ENCODING_PCM_16BIT) * 2).build()
            val telephony = manager.getDevices(AudioManager.GET_DEVICES_OUTPUTS).firstOrNull { it.type == AudioDeviceInfo.TYPE_TELEPHONY }
            System.err.println("   preferred device set: " + track.setPreferredDevice(telephony))
            return track
        }
        fun beeps(track: AudioTrack, rate: Int, count: Int, seconds: Int) {
            track.setVolume(1f)
            track.play()
            val frame = ShortArray(rate / 50)
            var sample = 0L
            val cycle = (count * 0.3 + 0.9) * rate // "count" beeps of 0.15 s, 0.15 s apart, then a pause
            val end = seconds.toLong() * rate
            while (sample < end) {
                for (i in frame.indices) {
                    val inCycle = (sample % cycle.toLong()) / rate.toDouble()
                    val beeping = inCycle < count * 0.3 && (inCycle % 0.3) < 0.15
                    frame[i] = if (beeping) (Math.sin(2 * Math.PI * 800 * sample / rate) * 12000).toInt().toShort() else 0
                    sample++
                }
                track.write(frame, 0, frame.size)
            }
            System.err.println("   routed to device type ${track.routedDevice?.type}, underruns ${track.underrunCount}")
            track.stop(); track.release()
        }
        val ways = listOf<Triple<String, Int, () -> AudioTrack>>(
            Triple("1 beep : the system's own way, 16 kHz", 16000) { api(16000) },
            Triple("2 beeps: the same, with the chip maker's in-call switch on", 16000) { manager.setParameters("incall_music_enabled=true"); api(16000) },
            Triple("3 beeps: the same at 48 kHz", 48000) { api(48000) },
            Triple("4 beeps: the same at 8 kHz", 8000) { api(8000) },
            Triple("5 beeps: hand-made player, voice-call usage, sent to the telephony device, 48 kHz", 48000) { manual(48000, android.media.AudioAttributes.USAGE_VOICE_COMMUNICATION) },
            Triple("6 beeps: hand-made player, media usage, sent to the telephony device, 48 kHz", 48000) { manual(48000, android.media.AudioAttributes.USAGE_MEDIA) },
        )
        for ((index, way) in ways.withIndex()) {
            System.err.println(way.first); System.err.flush()
            try { beeps(way.third(), way.second, index + 1, 7) } catch (e: Throwable) { System.err.println("   FAILED ${describe(e)}") }
            System.err.flush()
            Thread.sleep(600)
        }
        manager.setParameters("incall_music_enabled=false")
        System.err.println("done"); System.err.flush()
        System.exit(0)
    }
    /**
     * A self-test that needs no call: sound arriving from the laptop goes through the same decoding and
     * the same 16-to-48 kHz step as in a call, is brought back to 16 kHz and returned to the laptop through
     * the same queue and pipe. The laptop compares what comes back with what it sent. Everything is
     * exercised except the phone's telephony hardware itself.
     */
    fun loop() {
        val queue = java.util.concurrent.ArrayBlockingQueue<ByteArray>(100)
        val up = Thread {
            val lines = System.`in`.bufferedReader()
            var last = 0
            try {
                while (true) {
                    val line = lines.readLine() ?: break
                    val bytes = try { android.util.Base64.decode(line, android.util.Base64.DEFAULT) } catch (_: IllegalArgumentException) { continue }
                    val wide = upsample(bytes, last)
                    if (bytes.size >= 2) last = (bytes[bytes.size - 2].toInt() and 0xFF) or (bytes[bytes.size - 1].toInt() shl 8)
                    val back = ByteArray(wide.size / 3 * 2)
                    var o = 0
                    var i = 2
                    while (i < wide.size) { back[o++] = wide[i].toByte(); back[o++] = (wide[i].toInt() shr 8).toByte(); i += 3 }
                    while (!queue.offer(back)) queue.poll()
                }
            } catch (_: Throwable) { }
            queue.offer(ByteArray(0))
        }.apply { isDaemon = true; start() }
        val out = System.out
        while (true) {
            val piece = queue.poll(2, java.util.concurrent.TimeUnit.SECONDS) ?: if (up.isAlive) continue else break
            if (piece.isEmpty()) break
            out.write(android.util.Base64.encode(piece, android.util.Base64.NO_WRAP))
            out.write('\n'.code)
            if (queue.isEmpty()) out.flush()
            if (out.checkError()) break
        }
        System.exit(0)
    }

    /** 16 kHz to 48 kHz: two samples are placed evenly between each pair. "last" is the sample before this piece. */
    private fun upsample(bytes: ByteArray, lastSample: Int): ShortArray {
        var last = lastSample
        val out = ShortArray(bytes.size / 2 * 3)
        var o = 0
        var i = 0
        while (i + 1 < bytes.size) {
            val sample = (bytes[i].toInt() and 0xFF) or (bytes[i + 1].toInt() shl 8)
            out[o++] = ((last * 2 + sample) / 3).toShort()
            out[o++] = ((last + sample * 2) / 3).toShort()
            out[o++] = sample.toShort()
            last = sample
            i += 2
        }
        return out
    }
    /** Counts the bytes arriving on standard input, optionally after the audio set-up: to test the pipe without a call. */
    fun pipeTest(withAudioSetup: Boolean) {
        if (withAudioSetup) try { audioManager(shellContext()).mode } catch (e: Throwable) { System.err.println("setup: ${describe(e)}") }
        val buffer = ByteArray(640)
        var total = 0L
        while (true) {
            val n = try { System.`in`.read(buffer) } catch (e: Throwable) { System.err.println("read failed: ${describe(e)}"); -2 }
            if (n < 0) break
            total += n
        }
        System.err.println("pipe test (audio setup $withAudioSetup): $total bytes arrived before the end")
        System.err.flush()
        System.exit(0)
    }
    /**
     * Runs for the length of one call: the far end's voice goes to standard output as raw 16 kHz mono
     * PCM; sound for the far end arrives on standard input as one Base64 line per 20 ms of 16 kHz PCM.
     *
     * Found by trying six ways during a real call, each marked with its own beep pattern: the system's
     * own "play into the call" function was accepted by the phone and heard by nobody. What the far end
     * did hear was an ordinary player, 48 kHz, explicitly sent to the phone's telephony device, with the
     * chip maker's in-call switch on. So that is what is used; the laptop's 16 kHz is brought up to 48.
     * The far end's voice is read with the system's own function, which did work.
     *
     * Nothing is printed unless "verbose" is given: errors would travel in the same pipe as the sound.
     */
    fun run(verbose: Boolean, mutePhoneMic: Boolean = false) {
        fun say(text: String) { if (verbose) { System.err.println(text); System.err.flush() } }
        var manager: AudioManager? = null
        var wasMuted: Boolean? = null
        try {
            manager = audioManager(shellContext())
            // The phone's own microphone stays live during a call. With the laptop's microphone in use
            // as well, the far end hears the speaker twice, a moment apart, and hears the laptop's
            // speakers through the phone. On request it is switched off for the call and put back after.
            if (mutePhoneMic) { wasMuted = manager.isMicrophoneMute; manager.isMicrophoneMute = true }
            stream(manager, ::say)
        } catch (e: Throwable) { say("FAILED ${describe(e)}") }
        try { if (wasMuted == false) manager?.isMicrophoneMute = false } catch (_: Throwable) { }
        try { manager?.setParameters("incall_music_enabled=false") } catch (_: Throwable) { }
        System.exit(0) // the audio service keeps helper threads alive; leave explicitly
    }

    private const val OUT_RATE = 48_000

    private fun stream(manager: AudioManager, say: (String) -> Unit) {
        val record = AudioManager::class.java.getMethod("getCallDownlinkExtractionAudioRecord", AudioFormat::class.java).invoke(manager, recordFormat) as AudioRecord
        manager.setParameters("incall_music_enabled=true")
        val outFormat = AudioFormat.Builder().setEncoding(AudioFormat.ENCODING_PCM_16BIT).setSampleRate(OUT_RATE).setChannelMask(AudioFormat.CHANNEL_OUT_MONO).build()
        val track = AudioTrack.Builder()
            .setAudioAttributes(android.media.AudioAttributes.Builder().setUsage(android.media.AudioAttributes.USAGE_VOICE_COMMUNICATION).setContentType(android.media.AudioAttributes.CONTENT_TYPE_SPEECH).build())
            .setAudioFormat(outFormat).setTransferMode(AudioTrack.MODE_STREAM)
            .setBufferSizeInBytes(OUT_RATE * 2 * 160 / 1000).build() // 160 ms: room for uneven arrival; more only adds delay (300 was felt as lag)
        val telephony = manager.getDevices(AudioManager.GET_DEVICES_OUTPUTS).firstOrNull { it.type == AudioDeviceInfo.TYPE_TELEPHONY }
        track.setPreferredDevice(telephony)
        track.setVolume(1f)
        record.startRecording()
        track.play()
        say("recorder ${record.recordingState} routed ${record.routedDevice?.type}; player ${track.playState} routed ${track.routedDevice?.type}")

        val up = Thread {
            val lines = System.`in`.bufferedReader()
            var last = 0
            try {
                while (true) {
                    val line = lines.readLine() ?: break
                    val bytes = try { android.util.Base64.decode(line, android.util.Base64.DEFAULT) } catch (_: IllegalArgumentException) { continue }
                    // 16 kHz to 48 kHz: two samples are placed evenly between each pair.
                    val out = ShortArray(bytes.size / 2 * 3)
                    var o = 0
                    var i = 0
                    while (i + 1 < bytes.size) {
                        val sample = (bytes[i].toInt() and 0xFF) or (bytes[i + 1].toInt() shl 8)
                        out[o++] = ((last * 2 + sample) / 3).toShort()
                        out[o++] = ((last + sample * 2) / 3).toShort()
                        out[o++] = sample.toShort()
                        last = sample
                        i += 2
                    }
                    if (track.write(out, 0, o) < 0) Thread.sleep(100)
                }
            } catch (e: Throwable) { say("into-call side stopped: ${describe(e)}") }
        }.apply { isDaemon = true; start() }

        // Reading the caller's voice must never wait for the network. If it did, a stall on Wi-Fi of a
        // tenth of a second would overflow the recorder's small store and sound would be lost, which is
        // heard as crackling. So one thread only reads, into a queue that can hold two seconds, and
        // another sends. If the queue is ever full the oldest sound is dropped, so delay cannot build up.
        val queue = java.util.concurrent.ArrayBlockingQueue<ByteArray>(100)
        var dropped = 0
        val reader = Thread {
            try { Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO) } catch (_: Throwable) { }
            var faults = 0
            while (up.isAlive) {
                val piece = ByteArray(RATE / 50 * 2)
                val n = record.read(piece, 0, piece.size)
                if (n < 0) { if (faults++ > 50) break; Thread.sleep(100); continue } // the call has probably ended
                if (n == 0) { Thread.sleep(5); continue }
                faults = 0
                val whole = if (n == piece.size) piece else piece.copyOf(n)
                while (!queue.offer(whole)) { queue.poll(); dropped++ }
            }
            queue.offer(ByteArray(0)) // the end
        }.apply { isDaemon = true; start() }

        val out = System.out
        try {
            while (true) {
                val piece = queue.poll(2, java.util.concurrent.TimeUnit.SECONDS) ?: if (reader.isAlive) continue else break
                if (piece.isEmpty()) break
                // As text, one Base64 line per piece: on Windows the debugging tool inserts a byte after every
                // line-feed byte in raw output (measured: 0.67% extra bytes, every later sample shifted, speech
                // turned to noise).
                out.write(android.util.Base64.encode(piece, android.util.Base64.NO_WRAP))
                out.write('\n'.code)
                if (queue.isEmpty()) out.flush()
                if (out.checkError()) break
            }
            say("from-call side ended, $dropped pieces dropped")
        } finally {
            try { record.stop(); record.release() } catch (_: Throwable) { }
            try { track.stop(); track.release() } catch (_: Throwable) { }
        }
    }
}