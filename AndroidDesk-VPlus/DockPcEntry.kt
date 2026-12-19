// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.Display
import android.util.Log
import android.widget.Toast

/**
 * DUMP-gated ADB entry. A cold/frozen app can resume before Android delivers
 * the display list. Wait for this player's exact ID, never select another screen.
 */
class DockPcEntry : Activity() {
    private val ui=Handler(Looper.getMainLooper())
    private var attempts=0
    private val probe=Runnable { attach() }
    override fun onCreate(state:Bundle?) {
        super.onCreate(state)
        window.setBackgroundDrawableResource(android.R.color.black)
    }
    override fun onResume() {
        super.onResume()
        ui.post(probe)
    }
    override fun onPause() {
        ui.removeCallbacks(probe)
        super.onPause()
    }
    private fun attach() {
        if(isFinishing || isDestroyed)return
        val id=intent.getIntExtra("monitor",-1)
        val display=if(id>0) displayManager().getDisplay(id) else null
        val available=display!=null && display.isValid && display.isPcDisplay() &&
            display.flags and Display.FLAG_PRESENTATION!=0 && display.flags and Display.FLAG_PRIVATE==0 &&
            display.state!=Display.STATE_OFF && outputs().any{ it.displayId==id }
        if(available) {
            launchHere(Intent(this,DockDesktop::class.java).putExtra("target",id)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        } else if(id>0 && attempts++<30) {
            ui.postDelayed(probe,100)
            return
        } else {
            Log.w("YunDock","PC screen unavailable: id=$id after $attempts checks")
            Toast.makeText(this,"电脑虚拟屏不可用，请解锁设备后重试",Toast.LENGTH_LONG).show()
        }
        finish()
    }
}

internal fun Display.isPcDisplay()=displayId!=Display.DEFAULT_DISPLAY && name=="scrcpy"
internal fun Display.dockName()=if(isPcDisplay())"Yun Link 无线桌面" else name
internal fun android.content.Context.autoOutputs()=outputs().filterNot { it.isPcDisplay() }

