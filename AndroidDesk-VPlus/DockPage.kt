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
        internal fun usesMonitor(id:Int)=sessions.values.any{ ref->
            val page=ref.get()
            page!=null && !page.isDestroyed && page.monitorId==id && (page.presentation!=null || page.nativeOnMonitor)
        }
        private val sessions=mutableMapOf<Int,java.lang.ref.WeakReference<DockPage>>()
    }
    private var presentation:DockFrame?=null
    private var active:DockPage?=null
    private var viewport: FrameLayout?=null
    private var ownsWindow=false
    private var content:View?=null
    private var resumed=false
    private var nativeOnMonitor=false
    private var toolbar:View?=null
    private var ctrlConsumed=false
    private var direct=false
    private var position:android.graphics.PointF?=null
    internal var directMode:Boolean
        get()=owner().direct
        set(value){owner().direct=value}
    internal var padPosition:android.graphics.PointF?
        get()=owner().position
        set(value){owner().position=value}
    protected val framed get()=monitorId!=0 && owner()!==this && (owner() as? DockDesktop)?.windows!=null
    private fun owner()=sessions[taskId]?.get() ?: this
    internal fun openNative(request:Intent):Boolean {
        val display=monitor
        if(monitorId==0) return openOnScreen(request,Display.DEFAULT_DISPLAY,null)
        if(display==null || Build.VERSION.SDK_INT<26 || !display.isValid) {
            toast("外屏已断开或系统不支持外屏应用。未在内屏启动。")
            return false
        }
        val session=owner()
        val manager=(session as? DockDesktop)?.windows
        if(manager!=null && !session.nativeOnMonitor) {
            if(DockLink.ready) {
                if(manager.open(request))return true
                toast("找不到可在窗口中打开的应用")
                return false
            }
            dockDialog().setTitle("需要启用应用窗口")
                .setMessage("在 Windows 底座菜单启用平板外屏控制后，可使用 Yun Link 任务栏和窗口。也可以单独使用系统外屏，需准备实体外设。")
                .setPositiveButton("用系统外屏打开"){_,_->openDirect(request,display)}
                .setNegativeButton("取消",null).show()
            return true
        }
        return openDirect(request,display)
    }
    private fun openDirect(request:Intent,display:Display):Boolean {
        val session=owner()
        val target=Intent(request).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        return try {
            val options=ActivityOptions.makeBasic().setLaunchDisplayId(display.displayId)
            // Do not set launch bounds: these imply a freeform desktop window.
            // AOSP ActivityOptions.KEY_LAUNCH_WINDOWING_MODE · WINDOWING_MODE_FULLSCREEN.
            // The optional hint is not SDK-stable and the system retains the final decision.
            // Preserve the physical desktop until the external launch is accepted.
            // scrcpy still requires the old explicit release before launching.
            controls?.cancelInput()
            session.nativeOnMonitor=true
            val launchOptions=options.toBundle().apply { putInt("android.activity.windowingMode",1) }
            window.decorView.post {
                if(isFinishing || isDestroyed || !session.nativeOnMonitor) return@post
                // Keep the workspace opaque up to the launch transaction. Do
                // not leave the vendor home visible during a fixed delay.
                try {
                    check(monitor?.displayId==display.displayId)
                    // ZUI reparents a reused desktop task to its source Activity's display
                    // even when launchDisplayId points outside. A display context has
                    // no inner-screen activity token and keeps the hardware destination.
                    val pc=display.isPcDisplay()
                    if(pc)session.presentation?.dismiss()
                    check(openOnScreen(target,display.displayId,launchOptions))
                    if(pc)controls?.nativeChanged()
                    if(!pc){
                        val frame=session.presentation
                        // A reused task may be moved to the tablet. A pause on
                        // the source cancels this hand-off before the window goes away.
                        window.decorView.postDelayed({
                            if(session.nativeOnMonitor && session.presentation===frame &&
                                !isDestroyed && !isFinishing && display.isValid && resumed)
                                frame?.dismiss()
                            controls?.nativeChanged()
                        },210)
                    }
                    DockWindowRequests.offer(display.displayId,target.component?.packageName ?: target.`package`)
                    Log.i("YunDock","External app requested on display "+display.displayId)
                } catch(e:RuntimeException) {
                    session.nativeOnMonitor=false
                    present()
                    Log.w("YunDock","External app refused: "+e.javaClass.simpleName)
                    toast("系统拒绝外屏启动。请检查应用和外屏权限。")
                }
            }
            true
        } catch (_:RuntimeException) {
            session.nativeOnMonitor=false
            present()
            toast("外屏不可用，请重新连接。")
            false
        }
    }
    internal fun launchInWindow(request:Intent,display:Display):Boolean {
        if(isDestroyed || isFinishing || !DockLink.ready || !display.isValid ||
            display.displayId<=0 || display.name!="Yun Link App Window" || Build.VERSION.SDK_INT<26)return false
        return try {
            val intent=Intent(request).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            val opts=ActivityOptions.makeBasic().setLaunchDisplayId(display.displayId).toBundle().apply{
                putInt("android.activity.windowingMode",1)
            }
            applicationContext.createDisplayContext(display).startActivity(intent,opts)
            Log.i("YunDock","App requested in desktop window "+display.displayId)
            true
        } catch(e:RuntimeException) {
            Log.w("YunDock","Window launch denied: "+e.javaClass.simpleName)
            toast("系统拒绝在独立窗口打开此应用，原桌面已保留")
            false
        }
    }
    // Launch only real launcher components for the current user. VIEW/SEND
    // (e.g. the iDroid IPA importer) must retain URI grants and go through Android.
    private fun openOnScreen(request:Intent,id:Int,options:Bundle?):Boolean {
        val component=request.component
        if((id==0 || monitor?.isPcDisplay()==true) && component!=null && request.action==Intent.ACTION_MAIN && request.data==null &&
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
            hideExternalPointer()
            session.nativeOnMonitor=false
            controls?.nativeChanged()
            if(!isFinishing && !isDestroyed) present()
            return true
        }
        val bar=toolbar ?:return false
        bar.visibility=if(bar.visibility==View.VISIBLE)View.GONE else View.VISIBLE
        return true
    }
    protected fun returnFromApplication() {
        if(owner().nativeOnMonitor) { reveal();return }
        if((owner() as? DockDesktop)?.windows?.minimizeActive()==true)return
        if (this is DockDesktop) {
            dockDialog().setTitle("底座模式").setMessage("三指轻点或 Ctrl + Alt + Q 返回桌面。F11 显示或收起工具栏。")
                .setPositiveButton("继续",null)
                .setNeutralButton("手机模式"){_,_->openFromPad("phone")}.show()
        } else onBackPressed()
    }
    protected fun handleNativeBack():Boolean {
        if(controls?.back()==true)return true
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
    override fun dispatchKeyEvent(event:KeyEvent):Boolean =
        controls?.wakeKey(event)==true || shortcut(event) ||
            (windowDisplay()!=null && windows()?.key(event)==true) || super.dispatchKeyEvent(event)
    override fun onBackPressed() {
        if(!handleNativeBack())super.onBackPressed()
    }
    internal fun restoreForLaunch(){owner().nativeOnMonitor=false}

    protected val monitorId get()=intent.getIntExtra("target",Display.DEFAULT_DISPLAY)
    protected val monitor get()=outputs().firstOrNull {it.displayId==monitorId}

    protected fun showDock(view:View) {
        controls?.release()
        controls=null
        content=view
        val display=monitor
        if(ownsWindow && display?.displayId!=DockWindowRequests.pcDisplay)DockWindowRequests.pcDisplay=0
        if(presentation?.display?.displayId!=display?.displayId) {
            presentation?.let{if(!DockLauncher.returnHome(it))it.dismiss()}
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
            val p=DockLauncher.claim(monitorId)?:DockFrame(this,display)
            p.onKey={e->shortcut(e) || (desktop()?.covering!=true && windows()?.key(e)==true)}
            p.backAction={ (active?:this@DockPage).onBackPressed() }
            p.removed={
                    if(DockWindowRequests.pcDisplay==display.displayId)DockWindowRequests.pcDisplay=0
                    val child=active?.takeIf { it!==this@DockPage && !it.isFinishing && !it.isDestroyed }
                    if(child!=null) {
                        // Never silently discard a guest or its unsaved work on unplug.
                        child.controls?.release()
                        child.controls=null
                        child.intent.putExtra("target",0)
                        child.window.attributes=child.window.attributes.apply{screenBrightness=-1f}
                        child.toolbar?.visibility=View.VISIBLE
                        child.content?.let { v->
                            (v.parent as? ViewGroup)?.removeView(v)
                            v.scaleX=1f;v.scaleY=1f
                            child.setContentView(v)
                        }
                        Toast.makeText(child,"外屏已断开，当前会话已移回本机",Toast.LENGTH_LONG).show()
                    } else if(!isFinishing) finish()
            }
            presentation=p
            viewport=p.root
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
    private var controls: DockControls? = null
    private val pointer by lazy { DockPointer(this) }
    private fun controller(display:Display):View {
        window.statusBarColor=Color.BLACK
        window.navigationBarColor=Color.BLACK
        window.setBackgroundDrawableResource(android.R.color.black)
        window.attributes=window.attributes.apply {screenBrightness=-1f}
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        immersiveDock()
        return DockControls(this,display,::returnFromApplication,::reveal).also { controls=it }
    }
    internal fun targetChanged(){owner().active?.controls?.windowChanged()}
    private fun desktop()=(owner() as? DockDesktop)?.workspace
    internal fun showRunningApps() {
        if(owner().nativeOnMonitor)reveal()
        desktop()?.post {desktop()?.showTasks()}
    }
    internal fun padGestureBounds(x:Float,y:Float):android.graphics.RectF? =
        desktop()?.takeUnless{it.covering}?.windows?.clientBounds(x,y)
    internal fun padContextMenu(x:Float,y:Float){desktop()?.contextMenu(x,y)}
    internal fun pinSearch()=desktop()?.pinField()
    private fun windows()=(owner() as? DockDesktop)?.windows
    internal fun windowDisplay():Display? {
        if(desktop()?.covering==true)return null
        val id=windows()?.displayId ?:0
        if(id<=0 || owner().nativeOnMonitor)return null
        return displayManager().getDisplay(id)?.takeIf{it.isValid && it.name=="Yun Link App Window"}
    }
    internal fun inputTarget():View? = (if(windows()?.hasTool(this)==true)owner().content else content)?.takeIf {
        monitorId!=0 && resumed && owner().active===this && !owner().nativeOnMonitor &&
            it.isAttachedToWindow && it.width>0 && it.height>0
    }
    private var pointerTarget=0
    private fun hideExternalPointer() {
        if(pointerTarget!=0)DockLink.command(pointerTarget,"hide")
        pointerTarget=0
    }
    internal fun externalInput():Display? {
        val s=owner()
        if(!resumed || !s.nativeOnMonitor || s.active!==this || s.presentation?.isShowing==true)return null
        return monitor
    }
    internal fun handoff() {
        if(!resumed || monitor==null)return
        val s=owner()
        if(s.nativeOnMonitor) {reveal();return}
        if(windows()?.hasApps==true){toast("请先关闭桌面中的应用窗口，再切换到系统外屏");return}
        controls?.cancelInput()
        s.nativeOnMonitor=true
        s.presentation?.dismiss()
        controls?.nativeChanged()
    }
    private fun nativeCursor(display:Display,x:Float,y:Float) {
        pointerTarget=display.displayId
        DockLink.command(pointerTarget,"cursor",(x*(display.width-1)).toInt(),y*(display.height-1))
    }
    internal fun cursor(x:Float, y:Float, visible:Boolean) {
        val ext=if(visible && DockLink.ready)externalInput() else null
        if(ext!=null){nativeCursor(ext,x,y);return}
        hideExternalPointer()
        val frame=owner().viewport ?: return
        if(!visible || inputTarget()==null) { pointer.visibility=View.GONE; return }
        if(pointer.parent!==frame) {
            (pointer.parent as? ViewGroup)?.removeView(pointer)
            val size=(32*frame.resources.displayMetrics.density).toInt()
            frame.addView(pointer,FrameLayout.LayoutParams(size,size))
        }
        pointer.visibility=View.VISIBLE
        pointer.translationX=x*(frame.width-1)
        pointer.translationY=y*(frame.height-1)
    }
    private var winAlone=false
    internal fun virtualKey(event:KeyEvent) {
        if(desktop()?.covering==true){desktop()?.dispatchKeyEvent(event);return}
        if(windowDisplay()!=null && windows()?.key(event)==true)return
        externalInput()?.let { display->
            if(event.keyCode==KeyEvent.KEYCODE_Q && event.isCtrlPressed && event.isAltPressed) {
                shortcut(event)
            }else DockLink.key(this,display.displayId,event)
            return
        }
        val target=inputTarget() ?: return
        if(this is DockDesktop && event.keyCode==KeyEvent.KEYCODE_META_LEFT) {
            if(event.action==KeyEvent.ACTION_DOWN)winAlone=true
            else if(winAlone && !event.isCanceled) {
                winAlone=false
                target.dispatchKeyEvent(KeyEvent(KeyEvent.ACTION_DOWN,KeyEvent.KEYCODE_MENU))
                target.dispatchKeyEvent(KeyEvent(KeyEvent.ACTION_UP,KeyEvent.KEYCODE_MENU))
            }
            return
        }
        winAlone=false
        if(!shortcut(event))target.dispatchKeyEvent(event)
    }
    internal open fun insertText(value:String):Boolean {
        val field=inputTarget()?.findFocus() as? EditText ?: return false
        val start=field.selectionStart.coerceAtLeast(0)
        val end=field.selectionEnd.coerceAtLeast(0)
        field.text.replace(minOf(start,end),maxOf(start,end),value)
        return true
    }
    internal fun showArrangement() { controls?.arrange() }
    internal fun resumePresentation()=present()
    private fun present() {
        if(isFinishing||isDestroyed || monitorId==0)return
        val owner=sessions[taskId]?.get()?:return
        if(owner.nativeOnMonitor)return
        DockWindowRequests.clear()
        val p=owner.presentation?:return
        val v=content?:return
        owner.active=this
        val desktop=(owner as? DockDesktop)?.windows
        if(desktop!=null && this!==owner) {
            val title=when(this) {
                is DockApps->"安卓应用" to "apps"
                is DockFiles->"文件管理器" to "files"
                is DockMarket->"应用市场" to "market"
                is DockGuest->"虚拟机" to "vm"
                else->"Linux 会话" to "shell"
            }
            desktop.tool(this,v,title.first,title.second)
        }
        val root=if(desktop!=null)owner.content?:return else v
        owner.viewport?.let { frame ->
            if(frame.getChildAt(0)!==root) {
                (root.parent as? ViewGroup)?.removeView(root)
                frame.removeAllViews()
                frame.addView(root,FrameLayout.LayoutParams(-1,-1))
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
                root.postOnAnimation {
                    if(p.isShowing && p.display.isValid && root.isAttachedToWindow)
                        DockWindowRequests.pcDisplay=p.display.displayId
                }
            }
            Log.i("YunDock","Presentation on external display ${p.display.displayId} · ${javaClass.simpleName}")
        } catch(e:RuntimeException) {
            Log.w("YunDock","Monitor presentation unavailable",e)
            p.dismiss()
            presentation=null
            DockLauncher.refreshMonitor()
            toast("系统拒绝使用外屏，请检查显示模式或重新接线。未打开厂商桌面。")
            finish()
        }
    }
    override fun onResume() {
        super.onResume()
        resumed=true
        present()
        controls?.resumeControls()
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
    override fun onPause() {
        controls?.pauseControls()
        hideExternalPointer()
        val session=owner()
        if(session.nativeOnMonitor && controls?.inConsole!=true && monitor?.isPcDisplay()==false && !isFinishing && !isChangingConfigurations){
            session.nativeOnMonitor=false
            if(session.presentation?.isShowing==false)present()
            android.util.Log.i("YunDock","Local task paused; retained physical desktop")
        }
        controls?.cancelInput()
        resumed=false
        super.onPause()
    }
    override fun onDestroy() {
        if(!ownsWindow)windows()?.forget(this)
        hideExternalPointer()
        controls?.release()
        controls=null
        if(ownsWindow && sessions[taskId]?.get()===this) {
            DockWindowRequests.pcDisplay=0
            DockWindowRequests.clear()
            sessions.remove(taskId)
        }
        presentation?.let{if(!DockLauncher.returnHome(it))it.dismiss()}
        presentation=null
        DockLauncher.refreshMonitor()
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

