// SPDX-License-Identifier: GPL-3.0-only
@file:Suppress("DEPRECATION")
package com.limelight

import android.app.ActivityOptions
import android.content.Intent
import android.app.Activity
import android.app.AlertDialog
import android.app.Presentation
import android.graphics.Color
import android.os.Build
import android.os.Bundle
import android.util.Log
import android.view.*
import android.widget.*

/**
 * Own the task on the tablet. Android 17 disallows a Presentation on the same
 * display as its app's top task. Hand off the actual monitor to native apps.
 */
abstract class DockPage : DeskPage() {
    // The shell owns one physical window per task. Linux/VM activities change
    // only its content, never create a second public Presentation.
    companion object {
        private val sessions=mutableMapOf<Int,java.lang.ref.WeakReference<DockPage>>()
    }
    private var presentation:Presentation?=null
    private var active:DockPage?=null
    private var viewport: FrameLayout?=null
    private var ownsWindow=false
    private var content:View?=null
    private var resumed=false
    private var nativeOnMonitor=false
    private var toolbar:View?=null
    private var ctrlConsumed=false
    private fun owner()=sessions[taskId]?.get() ?: this
    internal fun openNative(request:Intent):Boolean {
        val display=monitor
        if(monitorId==0) return openOnScreen(request,Display.DEFAULT_DISPLAY,null)
        if(display==null || Build.VERSION.SDK_INT<26 || !display.isValid) {
            toast("外屏已断开或系统不支持外屏应用。未在内屏启动。")
            return false
        }
        val session=owner()
        val target=Intent(request).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        return try {
            val options=ActivityOptions.makeBasic().setLaunchDisplayId(display.displayId)
            // Do not set launch bounds: these imply a freeform desktop window.
            // AOSP ActivityOptions.KEY_LAUNCH_WINDOWING_MODE · WINDOWING_MODE_FULLSCREEN.
            // The optional hint is not SDK-stable and the system retains the final decision.
            // While a presentation owns the monitor Android can park a new task
            // invisibly. Release the presentation before the launch transaction.
            session.nativeOnMonitor=true
            session.presentation?.dismiss()
            val launchOptions=options.toBundle().apply { putInt("android.activity.windowingMode",1) }
            window.decorView.postDelayed({
                if(isFinishing || isDestroyed || !session.nativeOnMonitor) return@postDelayed
                try {
                    check(monitor?.displayId==display.displayId)
                    // ZUI reparents a reused desktop task to its source Activity's display
                    // even when launchDisplayId points outside. A display context has
                    // no inner-screen activity token and keeps the hardware destination.
                    check(openOnScreen(target,display.displayId,launchOptions))
                    DockWindowRequests.offer(display.displayId,target.component?.packageName ?: target.`package`)
                    Log.i("YunDock","External app requested on display "+display.displayId)
                } catch(e:RuntimeException) {
                    session.nativeOnMonitor=false
                    present()
                    Log.w("YunDock","External app refused: "+e.javaClass.simpleName)
                    toast("系统拒绝外屏启动。请检查应用和外屏权限。")
                }
            },120)
            true
        } catch (_:RuntimeException) {
            session.nativeOnMonitor=false
            present()
            toast("外屏不可用，请重新连接。")
            false
        }
    }
    // Launch only real launcher components for the current user. VIEW/SEND
    // (e.g. the iDroid IPA importer) must retain URI grants and go through Android.
    private fun openOnScreen(request:Intent,id:Int,options:Bundle?):Boolean {
        val component=request.component
        if(component!=null && request.action==Intent.ACTION_MAIN && request.data==null &&
            (request.hasCategory(Intent.CATEGORY_LAUNCHER)||request.hasCategory(Intent.CATEGORY_LEANBACK_LAUNCHER))) {
            val service=getSystemService(LAUNCHER_APPS_SERVICE) as android.content.pm.LauncherApps
            val user=android.os.Process.myUserHandle()
            try {
                val entry=service.getActivityList(component.packageName,user).firstOrNull { it.componentName==component }
                if(entry!=null){
                    val opts=options ?: if(Build.VERSION.SDK_INT>=26)
                        ActivityOptions.makeBasic().setLaunchDisplayId(id).toBundle() else null
                    service.startMainActivity(entry.componentName,user,null,opts)
                    Log.i("YunDock","LauncherApps start requested on display "+id)
                    return true
                }
            } catch(e:RuntimeException) {
                Log.w("YunDock","Launcher refused: "+e.javaClass.simpleName)
                if(id==0)toast("系统未允许启动该应用，请检查应用状态。")
                return false
            }
        }
        if(id==0)return launchHere(request)
        val output=monitor?.takeIf{ it.displayId==id && it.isValid }?:return false
        applicationContext.createDisplayContext(output).startActivity(request,options)
        return true
    }
    protected fun fullScreenBar(bar:View):View {
        toolbar=bar
        if(monitorId!=0) bar.visibility=View.GONE
        return bar
    }
    private fun reveal():Boolean {
        val session=owner()
        if(session.nativeOnMonitor) {
            session.nativeOnMonitor=false
            if(!isFinishing && !isDestroyed) present()
            return true
        }
        val bar=toolbar ?:return false
        bar.visibility=if(bar.visibility==View.VISIBLE)View.GONE else View.VISIBLE
        return true
    }
    protected fun returnFromApplication() {
        if(owner().nativeOnMonitor) { reveal();return }
        if (this is DockDesktop) {
            dockDialog().setTitle("底座模式").setMessage("三指轻点或 Ctrl + Alt + Q 返回桌面。F11 显示或收起工具栏。")
                .setPositiveButton("继续",null)
                .setNeutralButton("手机模式"){_,_->openFromPad("phone")}.show()
        } else onBackPressed()
    }
    protected fun handleNativeBack():Boolean {
        if(!owner().nativeOnMonitor)return false
        return reveal()
    }
    private fun shortcut(e:KeyEvent):Boolean {
        val activePage=owner().active?:this
        val home=e.keyCode==KeyEvent.KEYCODE_BUTTON_MODE ||
            (e.keyCode==KeyEvent.KEYCODE_HOME && e.isFromSource(InputDevice.SOURCE_GAMEPAD))
        val quit=e.keyCode==KeyEvent.KEYCODE_Q && (e.isCtrlPressed && e.isAltPressed || ctrlConsumed)
        if (e.keyCode!=KeyEvent.KEYCODE_F11 && !home && !quit) return false
        if(quit)ctrlConsumed=e.action==KeyEvent.ACTION_DOWN
        if(e.action==KeyEvent.ACTION_DOWN && e.repeatCount==0) {
            if(e.keyCode==KeyEvent.KEYCODE_F11) activePage.reveal() else activePage.returnFromApplication()
        }
        return true
    }
    override fun dispatchKeyEvent(event:KeyEvent):Boolean = shortcut(event) || super.dispatchKeyEvent(event)
    override fun onBackPressed() {
        if(!handleNativeBack())super.onBackPressed()
    }
    internal fun restoreForLaunch(){owner().nativeOnMonitor=false}

    protected val monitorId get()=intent.getIntExtra("target",Display.DEFAULT_DISPLAY)
    protected val monitor get()=outputs().firstOrNull {it.displayId==monitorId}

    protected fun showDock(view:View) {
        content=view
        val display=monitor
        if(ownsWindow && display?.displayId!=DockWindowRequests.pcDisplay)DockWindowRequests.pcDisplay=0
        if(presentation?.display?.displayId!=display?.displayId) {
            presentation?.dismiss()
            presentation=null
            viewport=null
            if(ownsWindow) sessions.remove(taskId)
        }
        if (monitorId==0) {
            window.attributes=window.attributes.apply {screenBrightness=-1f}
            setContentView(view)
            return
        }
        if(display==null) {finish();return}
        val owner=sessions[taskId]?.get()
        if(owner!=null && owner!==this && owner.presentation?.display?.displayId==monitorId) {
            setContentView(controller(display))
            if(resumed) present()
            return
        }
        if(presentation==null) {
            ownsWindow=true
            sessions[taskId]=java.lang.ref.WeakReference(this)
            val p=object:Presentation(this,display,android.R.style.Theme_Material_Light_NoActionBar_Fullscreen) {
                override fun dispatchKeyEvent(event:KeyEvent):Boolean = shortcut(event) || super.dispatchKeyEvent(event)
                override fun onBackPressed() { (active?:this@DockPage).onBackPressed() }
                override fun onDisplayRemoved() {
                    super.onDisplayRemoved()
                    if(DockWindowRequests.pcDisplay==display.displayId)DockWindowRequests.pcDisplay=0
                    val child=active?.takeIf { it!==this@DockPage && !it.isFinishing && !it.isDestroyed }
                    if(child!=null) {
                        // Never silently discard a guest or its unsaved work on unplug.
                        child.intent.putExtra("target",0)
                        child.window.attributes=child.window.attributes.apply{screenBrightness=-1f}
                        child.toolbar?.visibility=View.VISIBLE
                        child.content?.let { v->
                            (v.parent as? ViewGroup)?.removeView(v)
                            child.setContentView(v)
                        }
                        Toast.makeText(child,"外屏已断开，当前会话已移回本机",Toast.LENGTH_LONG).show()
                    } else if(!isFinishing) finish()
                }
            }
            presentation=p
            viewport=FrameLayout(p.context).also { p.setContentView(it) }
            p.window?.apply {
                setBackgroundDrawableResource(android.R.color.black)
                addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
                if(Build.VERSION.SDK_INT>=30) setDecorFitsSystemWindows(false)
            }
        }
        setContentView(controller(display))
        if(resumed) present()
    }
    private fun controller(display:Display):View {
        // No bitmap, preview, animation, timers or copies of external frames.
        // Only this Activity is dimmed. System permission windows retain normal brightness.
        window.statusBarColor=Color.BLACK
        window.navigationBarColor=Color.BLACK
        window.setBackgroundDrawableResource(android.R.color.black)
        window.attributes=window.attributes.apply {screenBrightness=0.01f}
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        var gesture=false
        var edge=false
        var downY=0f
        return View(this).apply {
            setBackgroundColor(Color.BLACK)
            contentDescription="底座触控板。三指轻点返回，双指轻点切换工具栏"
            setOnTouchListener { v,event->
                val dest=content ?: return@setOnTouchListener true
                if(event.actionMasked==MotionEvent.ACTION_DOWN) {
                    gesture=false
                    edge=event.y<v.height*.025f
                    downY=event.y
                }
                if(event.actionMasked==MotionEvent.ACTION_POINTER_DOWN && event.pointerCount>=2) {
                    if(!gesture && !owner().nativeOnMonitor) {
                        val cancel=MotionEvent.obtain(event)
                        try { cancel.action=MotionEvent.ACTION_CANCEL;dest.dispatchTouchEvent(cancel) } finally {cancel.recycle()}
                    }
                    gesture=true
                    if(event.pointerCount==3) { edge=false; returnFromApplication() }
                    else if(event.pointerCount==2) edge=true
                    return@setOnTouchListener true
                }
                if(gesture) {
                    if(event.actionMasked==MotionEvent.ACTION_UP && edge)reveal()
                    return@setOnTouchListener true
                }
                if(owner().nativeOnMonitor) {
                    if(edge && event.actionMasked==MotionEvent.ACTION_UP && event.y-downY>v.height*.15f)reveal()
                    return@setOnTouchListener true
                }
                if(dest.width>0 && dest.height>0) {
                    val mapped=MotionEvent.obtain(event)
                    try {
                        mapped.transform(android.graphics.Matrix().apply {
                            setScale(dest.width.toFloat()/v.width,dest.height.toFloat()/v.height)
                        })
                        dest.dispatchTouchEvent(mapped)
                    } finally {mapped.recycle()}
                }
                true
            }
        }
    }
    private fun present() {
        if(isFinishing||isDestroyed || monitorId==0)return
        val owner=sessions[taskId]?.get()?:return
        if(owner.nativeOnMonitor)return
        DockWindowRequests.clear()
        val p=owner.presentation?:return
        val v=content?:return
        owner.active=this
        owner.viewport?.let { frame ->
            if(frame.getChildAt(0)!==v) {
                (v.parent as? ViewGroup)?.removeView(v)
                frame.removeAllViews()
                frame.addView(v,FrameLayout.LayoutParams(-1,-1))
            }
        }
        try {
            if(!p.isShowing) p.show()
            p.window?.apply {
                setLayout(-1,-1)
                decorView.systemUiVisibility=View.SYSTEM_UI_FLAG_FULLSCREEN or
                    View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
            }
            if(p.display.isPcDisplay()) {
                v.postOnAnimation {
                    if(p.isShowing && p.display.isValid && v.isAttachedToWindow)
                        DockWindowRequests.pcDisplay=p.display.displayId
                }
            }
            Log.i("YunDock","Presentation on external display ${p.display.displayId} · ${javaClass.simpleName}")
        } catch(e:RuntimeException) {
            Log.w("YunDock","Monitor presentation unavailable",e)
            p.dismiss()
            presentation=null
            toast("系统拒绝使用外屏，请检查显示模式或重新接线。未打开厂商桌面。")
            finish()
        }
    }
    override fun onResume() {
        super.onResume()
        resumed=true
        present()
    }
    // Handing a native application the monitor dismisses Presentation and its
    // built-in removal listener. Keep the tablet from staying dark on disconnect.
    private val handoffWatcher=object:android.hardware.display.DisplayManager.DisplayListener {
        override fun onDisplayAdded(id:Int) {}
        override fun onDisplayChanged(id:Int) {}
        override fun onDisplayRemoved(id:Int) {
            if(id==monitorId && owner().nativeOnMonitor && !isFinishing) {
                DockWindowRequests.pcDisplay=0
                finishAndRemoveTask()
            }
        }
    }
    override fun onStart() {
        super.onStart()
        displayManager().registerDisplayListener(handoffWatcher,null)
        if(monitorId!=0 && owner().nativeOnMonitor && monitor==null)finishAndRemoveTask()
    }
    override fun onStop() {
        displayManager().unregisterDisplayListener(handoffWatcher)
        super.onStop()
    }
    override fun onPause() { resumed=false;super.onPause() }
    override fun onDestroy() {
        if(ownsWindow && sessions[taskId]?.get()===this) {
            DockWindowRequests.pcDisplay=0
            DockWindowRequests.clear()
            sessions.remove(taskId)
        }
        presentation?.dismiss()
        presentation=null
        viewport=null
        active=null
        content=null
        super.onDestroy()
    }
}

// Permission prompts, pickers and text input stay on the owning physical tablet.
internal fun Activity.dockDialog():AlertDialog.Builder {
    val host=this
    return object:AlertDialog.Builder(host) {
        override fun create():AlertDialog=super.create().apply {
            window?.let { it.attributes=it.attributes.apply{screenBrightness=WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE} }
        }
    }
}
internal fun Activity.launchDockApp(intent:Intent):Boolean =
    if(this is DockPage) openNative(intent) else launchHere(intent)

