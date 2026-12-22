// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.annotation.TargetApi
import android.graphics.Color
import android.graphics.PixelFormat
import android.graphics.PorterDuff
import android.graphics.Rect
import android.os.Looper
import android.view.MotionEvent
import android.view.Surface
import android.view.SurfaceControl
import android.view.WindowManager
import android.util.Log

/**
 * App-owned input child for the visible trackpad only. Some tablet ViewRoots
 * cancel an ordinary View stream as soon as its third finger touches down.
 * A scoped embedded receiver lets the pad read the original pointer IDs.
 * It is never a monitor, overlay window or global input listener.
 */
@TargetApi(35)
internal class DockPadSurface(private val pad:DockTrackpad, private val wm:WindowManager) {
    private var layer:SurfaceControl?=null
    private var registered=false
    private val where=IntArray(2)
    private var region=Rect()
    fun sync(){
        if(!pad.isAttachedToWindow || !pad.isShown || pad.width<2 || pad.height<2)return
        val root=pad.rootSurfaceControl?:return
        val token=root.inputTransferToken?:return
        pad.getLocationInWindow(where)
        val next=Rect(where[0],where[1],where[0]+pad.width,where[1]+pad.height)
        if(next==region && layer!=null)return
        clear()
        runCatching {
            val child=SurfaceControl.Builder().setName("Yun Link Touchpad")
                .setFormat(PixelFormat.RGBA_8888).setOpaque(false).setHidden(true)
                .setBufferSize(next.width(),next.height()).build()
            layer=child
            val buffer=Surface(child)
            try{
                val canvas=buffer.lockCanvas(null)
                try {canvas.drawColor(Color.TRANSPARENT,PorterDuff.Mode.CLEAR)}
                finally {buffer.unlockCanvasAndPost(canvas)}
            }finally{buffer.release()}
            wm.registerUnbatchedSurfaceControlInputReceiver(token,child,Looper.getMainLooper()){ e->
                if(e is MotionEvent && e.isFromSource(android.view.InputDevice.SOURCE_TOUCHSCREEN) && layer===child && pad.isShown)
                    pad.onTouchEvent(e) else false
            }
            registered=true
            val t=checkNotNull(root.buildReparentTransaction(child))
            try {
                t.setLayer(child,1).setPosition(child,next.left.toFloat(),next.top.toFloat())
                    .setCrop(child,Rect(0,0,next.width(),next.height())).setVisibility(child,true).apply()
            } finally {t.close()}
            region=next
        }.onFailure {
            Log.w("YunDock","Embedded pad input unavailable: "+it.javaClass.simpleName)
            clear()
        }
    }
    fun clear() {
        val child=layer?:return
        layer=null
        if(registered)runCatching {wm.unregisterSurfaceControlInputReceiver(child)}
        registered=false
        runCatching {SurfaceControl.Transaction().use{it.setVisibility(child,false).reparent(child,null).apply()}}
        child.release()
    }
}
