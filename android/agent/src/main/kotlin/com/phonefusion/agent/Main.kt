package com.phonefusion.agent

import com.phonefusion.core.StatsSampler
import java.io.BufferedOutputStream
import java.io.File

/**
 * The statistics agent (OS2). Runs as the shell user, samples the kernel's process, CPU, memory and
 * pressure files, and writes one length-delimited StatsSample per interval to standard output, which
 * the laptop reads through ADB.
 *
 * Usage: app_process / com.phonefusion.agent.Main [intervalMs] [--once]
 *
 * It exits when its output pipe closes, so it can never outlive the ADB connection that started it.
 */
object Main {
    @JvmStatic
    fun main(args: Array<String>) {
        // "touch": inject finger touches from commands on standard input (see TouchInjector).
        if (args.firstOrNull() == "touch") { TouchInjector.verbose = args.contains("verbose"); TouchInjector.run(); return }
        // "call-probe" / "call": call audio through the laptop (see CallAudio).
        if (args.firstOrNull() == "call-probe") { CallAudio.probe(); return }
        if (args.firstOrNull() == "call") { CallAudio.run(args.contains("verbose"), args.contains("mute-mic")); return }
        if (args.firstOrNull() == "call-loop") { CallAudio.loop(); return }
        if (args.firstOrNull() == "uplink-test") { CallAudio.uplinkTest(); return }
        if (args.firstOrNull() == "pipe-test") { CallAudio.pipeTest(args.contains("audio")); return }
        val intervalMs = args.firstOrNull { it.toLongOrNull() != null }?.toLong()?.coerceIn(200, 60_000) ?: 1000
        val once = args.contains("--once")

        val sampler = StatsSampler(
            readFile = { path -> try { File(path).readText() } catch (e: Exception) { null } },
            listPids = { File("/proc").list()?.mapNotNull { it.toIntOrNull() } ?: emptyList() },
            run = { command ->
                try {
                    val process = ProcessBuilder(command.split(' ')).redirectErrorStream(true).start()
                    process.inputStream.bufferedReader().use { it.readText() }.also { process.waitFor() }
                } catch (e: Exception) { null }
            },
        )

        val out = BufferedOutputStream(System.out)
        while (true) {
            val started = System.currentTimeMillis()
            try {
                sampler.sample(started).writeDelimitedTo(out)
                out.flush()
            } catch (e: java.io.IOException) {
                return // the laptop has gone
            }
            if (System.out.checkError() || once) return
            val remaining = intervalMs - (System.currentTimeMillis() - started)
            if (remaining > 0) Thread.sleep(remaining)
        }
    }
}
