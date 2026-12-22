// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.app.Presentation
import android.graphics.Color
import android.graphics.Matrix
import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.util.Log
import android.view.*
import android.widget.FrameLayout
import android.widget.Toast
import kotlin.math.roundToInt

/**
 * AOSP VirtualDisplay -> private Presentation -> host SurfaceView.
 * This is a display for our own windows only. No screen capture permissions,
 * vendor launcher, hidden APIs or system input injection.
 */
internal class DockSurface(
    private val host:DockDesktop,
    private val launch:(String)->Unit
) : FrameLayout(host), SurfaceHolder.Callback {
    private val output=SurfaceView(host)
    private var virtual:VirtualDisplay?=null
    private var window:Presentation?=null
    private var desktop:DockWorkspace?=null
    val windows get()=desktop?.windows
    val workspace get()=desktop
    private var screenWidth=0
    private var screenHeight=0
    private var direct=false
    init {
        isMotionEventSplittingEnabled=false
        setBackgroundColor(Color.rgb(12,40,79))
        // Use a single public Presentation for the desktop chrome and
        // app textures. The local launcher retains its private display.
        val external=host.intent.getIntExtra("target",0).takeIf{it>0}?.let{host.displayManager().getDisplay(it)}
        if(external!=null) {
            direct=true
            val displayContext=host.createDisplayContext(external)
            val config=android.content.res.Configuration(displayContext.resources.configuration)
            val metrics=displayContext.resources.displayMetrics
            config.densityDpi=maxOf(config.densityDpi,(160*minOf(metrics.widthPixels/1830f,metrics.heightPixels/865f)).roundToInt())
            val ctx=android.view.ContextThemeWrapper(displayContext.createConfigurationContext(config),android.R.style.Theme_Material_Light_NoActionBar)
            desktop=DockWorkspace(ctx,launch).also { it.attachWindows(host);addView(it,LayoutParams(-1,-1)) }
        } else {
        addView(output,LayoutParams(-1,-1))
        output.holder.addCallback(this)
        output.isFocusable=true
        output.isFocusableInTouchMode=true
        output.setOnTouchListener {_,e-> deliver(e,false)}
        output.setOnGenericMotionListener {_,e-> deliver(e,true)}
        output.setOnHoverListener {_,e->deliver(e,true)}
        output.requestFocus()
        }
    }
    override fun surfaceCreated(holder:SurfaceHolder) {}
    override fun surfaceChanged(holder:SurfaceHolder, format:Int, w:Int, h:Int) {
        if (direct || w<1 || h<1 || !holder.surface.isValid || host.isFinishing) return
        if (w==screenWidth && h==screenHeight && virtual!=null) return
        release()
        try {
            val density=if (host.intent.getIntExtra("target",0)!=0) 160 else host.resources.displayMetrics.densityDpi
            val scaled=if(w>=h) minOf(w/1830f,h/865f) else 0f
            val dpi=maxOf(density,(160*scaled).roundToInt())
            val flags=DisplayManager.VIRTUAL_DISPLAY_FLAG_OWN_CONTENT_ONLY or
                DisplayManager.VIRTUAL_DISPLAY_FLAG_PRESENTATION
            val vd=checkNotNull(host.displayManager().createVirtualDisplay("Yun Link Desktop",w,h,dpi,holder.surface,flags))
            virtual=vd
            check(vd.display.flags and Display.FLAG_PRIVATE != 0)
            val p=Presentation(host,vd.display,android.R.style.Theme_Material_NoActionBar_Fullscreen)
            window=p
            val shell=DockWorkspace(p.context,launch)
            desktop=shell
            p.setContentView(shell)
            p.window?.apply {
                setBackgroundDrawableResource(android.R.color.black)
                setLayout(-1,-1)
            }
            p.show()
            screenWidth=w
            screenHeight=h
            Log.i("YunDock","Private AOSP display ${w}x${h} / $dpi dpi ready")
        } catch(e:RuntimeException) {
            Log.w("YunDock","Cannot allocate private display",e)
            release()
            // Stay on Yun Link's own surface. Never route to a system desktop.
            direct=true
            output.post {
                if(host.isFinishing || host.isDestroyed) return@post
                output.visibility=GONE
                desktop=DockWorkspace(host,launch).also { addView(it,LayoutParams(-1,-1)) }
                Toast.makeText(host,"系统未提供私有虚拟屏，已直接绘制 Yun Link 桌面", Toast.LENGTH_LONG).show()
            }
        }
    }
    private fun deliver(e:MotionEvent,generic:Boolean):Boolean {
        val v=desktop ?:return false
        if(output.width<=0 || output.height<=0 || v.width==0 || v.height==0) return false
        val mapped=MotionEvent.obtain(e)
        return try {
            mapped.transform(Matrix().apply {setScale(v.width.toFloat()/output.width,v.height.toFloat()/output.height)})
            if(generic) v.dispatchGenericMotionEvent(mapped) else v.dispatchTouchEvent(mapped)
        } finally {mapped.recycle()}
    }
    override fun dispatchKeyEvent(event:KeyEvent):Boolean {
        if(!direct && event.keyCode!=KeyEvent.KEYCODE_BACK && desktop?.dispatchKeyEvent(event)==true) return true
        return super.dispatchKeyEvent(event)
    }
    fun back()=desktop?.back()==true
    override fun surfaceDestroyed(holder:SurfaceHolder) { if(!direct)release() }
    fun release() {
        desktop?.windows?.dispose()
        desktop=null
        window?.dismiss();window=null
        virtual?.release();virtual=null
        screenWidth=0;screenHeight=0
    }
}

internal fun android.app.Activity.immersiveDock() {
    if (android.os.Build.VERSION.SDK_INT>=30) {
        // PhoneWindow.getInsetsController can dereference a null DecorView during onCreate.
        val decor=window.decorView
        decor.post {
            if (!isDestroyed && !isFinishing && decor.isAttachedToWindow) {
                decor.windowInsetsController?.apply {
                    systemBarsBehavior=WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
                    hide(WindowInsets.Type.systemBars())
                }
            }
        }
    } else {
        @Suppress("DEPRECATION")
        window.decorView.systemUiVisibility = View.SYSTEM_UI_FLAG_FULLSCREEN or
            View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
    }
}

