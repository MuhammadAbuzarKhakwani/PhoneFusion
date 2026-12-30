package com.phonefusion.companion

import android.app.Activity
import android.os.Bundle
import android.widget.Button
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import java.io.File

/**
 * Status screen, plus the "denied access" demonstration for the OS report: the same kernel files the
 * statistics agent reads as the shell user are refused to this ordinary app.
 */
class MainActivity : Activity() {
    private lateinit var status: TextView

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val padding = (16 * resources.displayMetrics.density).toInt()
        status = TextView(this).apply { textSize = 18f }
        val result = TextView(this).apply { textSize = 13f; typeface = android.graphics.Typeface.MONOSPACE }
        val demo = Button(this).apply {
            text = "Try to read kernel statistics as an app"
            setOnClickListener { result.text = deniedAccessReport() }
        }
        val column = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(padding, padding, padding, padding)
            addView(status); addView(demo); addView(result)
        }
        setContentView(ScrollView(this).apply { addView(column) })
    }

    override fun onResume() {
        super.onResume()
        LinkService.onStatusChanged = { runOnUiThread { render() } }
        render()
    }

    override fun onPause() {
        LinkService.onStatusChanged = null
        super.onPause()
    }

    private fun render() {
        status.text = "Link: ${LinkService.status}\nDevice ID: ${LinkService.deviceId(this).take(8)}…"
    }

    /** Attempts, as an ordinary sandboxed app, the reads the agent performs as the shell user. */
    private fun deniedAccessReport(): String {
        val myPid = android.os.Process.myPid()
        val targets = listOf(
            "/proc/stat" to "per-core CPU counters",
            "/proc/pressure/memory" to "memory pressure",
            "/proc/1/stat" to "another process (init)",
            "/proc/$myPid/stat" to "this app's own process",
            "/proc/meminfo" to "memory totals",
        )
        val visible = File("/proc").list()?.count { it.toIntOrNull() != null } ?: 0
        return buildString {
            append("Running as uid ${android.os.Process.myUid()} (an app sandbox)\n\n")
            for ((path, what) in targets) {
                val outcome = try {
                    val text = File(path).readText()
                    "ALLOWED (${text.length} bytes)"
                } catch (e: Exception) {
                    "DENIED  ${e.javaClass.simpleName}"
                }
                append("$outcome\n  $path  ($what)\n")
            }
            append("\nProcesses visible in /proc: $visible\n")
            append("The statistics agent, started as the shell user, can read all of these and sees every process.")
        }
    }
}
