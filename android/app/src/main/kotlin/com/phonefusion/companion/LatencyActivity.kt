package com.phonefusion.companion

import android.app.Activity
import android.graphics.Color
import android.os.Bundle
import android.view.MotionEvent
import android.view.View
import android.view.WindowManager

/**
 * A measuring target for the delay experiment. The whole screen flips between black and white the
 * instant a touch goes down, doing as little work as an app can. The laptop sends a touch through the
 * mirror window and times how long the flip takes to appear in that window: that is the full round
 * trip (input to phone, draw, capture, encode, transfer, decode, display) with almost no app time in it.
 *
 * Started from the laptop: adb shell am start -n com.phonefusion.companion/.LatencyActivity
 */
class LatencyActivity : Activity() {
    private var white = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        // The test surface shows nothing private, so it may appear over the lock screen: a measurement
        // run then needs nobody to unlock the phone.
        if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.O_MR1) {
            setShowWhenLocked(true)
            setTurnScreenOn(true)
        }
        val surface = object : View(this) {
            override fun onTouchEvent(event: MotionEvent): Boolean {
                if (event.actionMasked == MotionEvent.ACTION_DOWN) {
                    white = !white
                    setBackgroundColor(if (white) Color.WHITE else Color.BLACK)
                }
                return true
            }
        }
        surface.setBackgroundColor(Color.BLACK)
        setContentView(surface)
    }
}
