package com.phonefusion.agent

import android.os.SystemClock
import android.view.InputDevice
import android.view.InputEvent
import android.view.MotionEvent
import java.lang.reflect.Method

/**
 * Injects finger touches on the phone, as the shell user, from commands on standard input.
 *
 * Why it exists: the laptop's two-finger touchpad movement reaches the mirroring engine as mouse-wheel
 * steps, and apps do not treat a wheel step like a finger (the home screen jumped two pages, video
 * feeds stopped between items). Here the laptop sends the movement as a finger going down, moving and
 * lifting, and the phone handles it exactly as it handles a real swipe.
 *
 * Injecting input into other apps is a privileged operation: an ordinary app may not. The shell user
 * may, which is why this runs under app_process like the statistics agent.
 *
 * Protocol, one command per line, coordinates as fractions of the screen (0 to 1):
 *   D x y   finger down        M x y   finger moved        U x y   finger lifted
 * On start it prints "READY width height" (the screen in its current orientation).
 */
object TouchInjector {
    private const val ASYNC = 0 // InputManager.INJECT_INPUT_EVENT_MODE_ASYNC

    private lateinit var manager: Any
    private lateinit var inject: Method
    private var downTime = 0L
    private var isDown = false

    fun run() {
        try { android.os.Looper.prepareMainLooper() } catch (_: Throwable) { }
        // The class that holds injectInputEvent moved in Android 14; try the new place, then the old.
        manager = try {
            Class.forName("android.hardware.input.InputManagerGlobal").getDeclaredMethod("getInstance").invoke(null)!!
        } catch (_: Throwable) {
            Class.forName("android.hardware.input.InputManager").getDeclaredMethod("getInstance").invoke(null)!!
        }
        inject = manager.javaClass.getMethod("injectInputEvent", InputEvent::class.java, Int::class.javaPrimitiveType)

        var (width, height) = screenSize()
        println("READY $width $height")
        System.out.flush()

        val input = System.`in`.bufferedReader()
        while (true) {
            val line = input.readLine() ?: break // the laptop has gone
            val parts = line.trim().split(' ')
            // "P n": answer at once, so the laptop can time the command path on its own.
            if (parts.size == 2 && parts[0] == "P") { println("PONG ${parts[1]}"); System.out.flush(); continue }
            // "K code": press and release one key (used to wake the phone and to type the PIN at its pad).
            if (parts.size == 2 && parts[0] == "K") {
                val code = parts[1].toIntOrNull() ?: continue
                try {
                    val now = SystemClock.uptimeMillis()
                    for (action in intArrayOf(android.view.KeyEvent.ACTION_DOWN, android.view.KeyEvent.ACTION_UP)) {
                        val key = android.view.KeyEvent(now, now, action, code, 0, 0, android.view.KeyCharacterMap.VIRTUAL_KEYBOARD, 0, 0, InputDevice.SOURCE_KEYBOARD)
                        if (inject.invoke(manager, key, ASYNC) == false) { println("REFUSED key $code"); System.out.flush() }
                    }
                } catch (e: Throwable) { println("ERROR key ${e.javaClass.simpleName}: ${e.cause?.message ?: e.message}"); System.out.flush() }
                continue
            }
            if (parts.size != 3 && parts.size != 4) continue
            // Optional 4th field: milliseconds since the finger went down, as timed on the laptop.
            // Commands can arrive in bunches; stamping events with their arrival time would then squash
            // a stroke into an instant and the phone would misjudge its speed.
            val offset = parts.getOrNull(3)?.toLongOrNull()
            val x = parts[1].toFloatOrNull() ?: continue
            val y = parts[2].toFloatOrNull() ?: continue
            try {
                when (parts[0]) {
                    "D" -> {
                        // The phone may have been rotated since the last gesture.
                        screenSize().let { width = it.first; height = it.second }
                        downTime = SystemClock.uptimeMillis()
                        isDown = true
                        moves = 0; refused = 0; lastTime = downTime; arrivals.clear()
                        send(MotionEvent.ACTION_DOWN, x * width, y * height, downTime)
                    }
                    "M" -> if (isDown) { moves++; arrivals.add(SystemClock.uptimeMillis() - downTime); send(MotionEvent.ACTION_MOVE, x * width, y * height, stamp(offset)) }
                    "U" -> if (isDown) {
                        send(MotionEvent.ACTION_UP, x * width, y * height, stamp(offset)); isDown = false
                        if (verbose || refused > 0) {
                            println("STROKE moves $moves refused $refused span ${lastTime - downTime} arrived ${arrivals.joinToString(",")} up ${SystemClock.uptimeMillis() - downTime}")
                            System.out.flush()
                        }
                    }
                    // Abandon the touch without it counting as a tap or a swipe.
                    "C" -> if (isDown) { send(MotionEvent.ACTION_CANCEL, x * width, y * height, stamp(offset)); isDown = false }
                }
            } catch (e: Throwable) {
                println("ERROR ${e.javaClass.simpleName}: ${e.cause?.message ?: e.message}")
                System.out.flush()
            }
        }
        if (isDown) try { send(MotionEvent.ACTION_CANCEL, 0f, 0f, SystemClock.uptimeMillis()) } catch (_: Throwable) { }
    }

    private var moves = 0
    private var refused = 0
    private var lastTime = 0L
    private val arrivals = ArrayList<Long>()

    /** Event time: the laptop's timing when given, never earlier than the previous event. */
    private fun stamp(offset: Long?): Long {
        val time = if (offset != null) downTime + offset else SystemClock.uptimeMillis()
        lastTime = maxOf(lastTime, time)
        return lastTime
    }

    private fun send(action: Int, x: Float, y: Float, time: Long) {
        val properties = arrayOf(MotionEvent.PointerProperties().apply { id = 0; toolType = MotionEvent.TOOL_TYPE_FINGER })
        val coordinates = arrayOf(MotionEvent.PointerCoords().apply {
            this.x = x; this.y = y; pressure = if (action == MotionEvent.ACTION_UP) 0f else 1f; size = 1f
        })
        val event = MotionEvent.obtain(downTime, time, action, 1, properties, coordinates,
            0, 0, 1f, 1f, 0, 0, InputDevice.SOURCE_TOUCHSCREEN, 0)
        try {
            val accepted = inject.invoke(manager, event, ASYNC)
            if (accepted == false) refused++
            // A refusal is silent unless reported; report it for presses and lifts (not every move).
            if (accepted == false && action != MotionEvent.ACTION_MOVE) {
                println("REFUSED action $action at ${x.toInt()},${y.toInt()}")
                System.out.flush()
            } else if (verbose && action != MotionEvent.ACTION_MOVE) {
                println("OK action $action at ${x.toInt()},${y.toInt()} via ${manager.javaClass.simpleName}")
                System.out.flush()
            }
        } finally { event.recycle() }
    }

    var verbose = false

    /** The main screen's size in its current orientation, read the way the system's own tools do. */
    private fun screenSize(): Pair<Int, Int> = try {
        val global = Class.forName("android.hardware.display.DisplayManagerGlobal").getMethod("getInstance").invoke(null)
        val info = global.javaClass.getMethod("getDisplayInfo", Int::class.javaPrimitiveType).invoke(global, 0)!!
        info.javaClass.getField("logicalWidth").getInt(info) to info.javaClass.getField("logicalHeight").getInt(info)
    } catch (_: Throwable) { 1080 to 2400 }
}
