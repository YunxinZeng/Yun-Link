// SPDX-License-Identifier: GPL-3.0-only
@file:Suppress("DEPRECATION")
package com.limelight

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.provider.Settings
import android.view.Display
import android.widget.Toast

internal fun Activity.chooseYunHome(){
    val settings=Intent(Settings.ACTION_HOME_SETTINGS)
    if(settings.resolveActivity(packageManager)!=null) launchHere(settings)
    else if(!launchHere(Intent("android.settings.MANAGE_DEFAULT_APPS_SETTINGS")))
        Toast.makeText(this,"请在设置 · 默认应用 · 桌面中选择 Yun Link 或系统桌面",Toast.LENGTH_LONG).show()
}

// One opaque window per physical output. Only the content changes during
// Home / touchpad hand-off. No task changes, settings or overlays on display 0.
internal class DockFrame(host:Activity,output:Display) :
    android.app.Presentation(host.applicationContext,output,android.R.style.Theme_Material_Light_NoActionBar_Fullscreen) {
    val root=android.widget.FrameLayout(context)
    var onKey:((android.view.KeyEvent)->Boolean)?=null
    var backAction:(()->Unit)?=null
    var removed:(()->Unit)?=null
    init {
        setContentView(root)
        window?.setBackgroundDrawable(android.graphics.drawable.ColorDrawable(android.graphics.Color.rgb(10,39,89)))
    }
    fun detachPage(){ onKey=null;backAction=null;removed=null }
    override fun dispatchKeyEvent(event:android.view.KeyEvent)=onKey?.invoke(event)==true || super.dispatchKeyEvent(event)
    override fun onBackPressed(){backAction?.invoke()}
    override fun onDisplayRemoved(){
        super.onDisplayRemoved()
        val callback=removed
        detachPage()
        callback?.invoke()
    }
}

// Both Home components draw the actual launcher on the screen assigned by Android.
// Never trust external intent extras to select a display or launch an app.
open class DockLauncher : Activity(), android.hardware.display.DisplayManager.DisplayListener {
    companion object {
        private var current:java.lang.ref.WeakReference<DockLauncher>?=null
        internal fun claim(id:Int):DockFrame? {
            val home=current?.get()?:return null
            val p=home.fallback?.takeIf{it.isShowing && it.display.isValid && it.display.displayId==id}?:return null
            home.fallback=null
            p.detachPage()
            return p
        }
        internal fun returnHome(p:DockFrame):Boolean {
            p.detachPage()
            val home=current?.get()?:return false
            if(!p.isShowing || !p.display.isValid || !home.listening || home.isFinishing || home.isDestroyed ||
               home.fallback!=null || home.homeOutput()?.displayId!=p.display.displayId)return false
            return try{home.drawHome(p);true}catch(_:RuntimeException){false}
        }
        fun refreshMonitor(){ current?.get()?.schedule() }
    }
    private var fallback:DockFrame?=null
    private var listening=false
    private val ui=android.os.Handler(android.os.Looper.getMainLooper())
    private val refresh=Runnable{ syncDisplay() }
    private fun schedule(){
        if(!listening)return
        ui.removeCallbacks(refresh)
        ui.postDelayed(refresh,180)
    }
    private fun dismissHome(id:Int){
        if(fallback?.display?.displayId!=id)return
        fallback?.dismiss()
        fallback=null
    }
    private fun homeOutput():Display?{
        val selected=if(android.os.Build.VERSION.SDK_INT>=29)
            getSystemService(android.app.role.RoleManager::class.java)?.isRoleHeld(android.app.role.RoleManager.ROLE_HOME)==true
        else packageManager.resolveActivity(Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME),0)?.activityInfo?.packageName==packageName
        return autoOutputs().singleOrNull()?.takeIf{selected && dockPrefs().getBoolean("auto",true)}
    }
    private fun drawHome(p:DockFrame){
        val id=p.display.displayId
        val desk=DockWorkspace(p.context){key->dispatchItem(id,key)}
        p.root.removeAllViews()
        p.root.addView(desk,android.widget.FrameLayout.LayoutParams(-1,-1))
        p.backAction={desk.back()}
        p.window?.clearFlags(android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        if(!p.isShowing)p.show()
        p.window?.setLayout(-1,-1)
        p.window?.decorView?.systemUiVisibility=android.view.View.SYSTEM_UI_FLAG_FULLSCREEN or
            android.view.View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or android.view.View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
        fallback=p
        android.util.Log.i("YunDock","Home presentation on display "+id)
    }
    private fun syncDisplay(){
        if(!listening || isFinishing || isDestroyed)return
        val output=homeOutput()?.takeUnless{DockPage.usesMonitor(it.displayId)}
        val old=fallback
        if(old!=null && old.isShowing && old.display.displayId==output?.displayId)return
        old?.dismiss();fallback=null
        if(output==null)return
        try{
            drawHome(DockFrame(this,output))
        }catch(e:RuntimeException){android.util.Log.w("YunDock","Home output unavailable: "+e.javaClass.simpleName)}
    }
    override fun onDisplayAdded(id:Int){syncDisplay();schedule()}
    override fun onDisplayChanged(id:Int){if(fallback?.isShowing!=true && !DockPage.usesMonitor(id)) syncDisplay()}
    override fun onDisplayRemoved(id:Int){dismissHome(id);schedule()}
    override fun onResume(){super.onResume();if(listening){syncDisplay();schedule()}}
    override fun onDestroy(){
        if(listening)displayManager().unregisterDisplayListener(this)
        listening=false;ui.removeCallbacks(refresh)
        fallback?.dismiss();fallback=null
        if(current?.get()===this)current=null
        super.onDestroy()
    }
    private var workspace:DockWorkspace?=null
    override fun onCreate(savedInstanceState:Bundle?){
        super.onCreate(savedInstanceState)
        val screen=windowManager.defaultDisplay
        val id=screen.displayId
        if(if(this is DockSecondaryHome) id==Display.DEFAULT_DISPLAY || screen.isPcDisplay() else id!=Display.DEFAULT_DISPLAY){
            finish();return
        }
        window.setBackgroundDrawable(android.graphics.drawable.ColorDrawable(android.graphics.Color.rgb(10,39,89)))
        val desk=DockWorkspace(this){key->dispatchItem(id,key)}
        workspace=desk
        setContentView(desk)
        if(id==0){
            current=java.lang.ref.WeakReference(this)
            listening=true
            displayManager().registerDisplayListener(this,ui)
        }
    }
    private fun dispatchItem(id:Int,key:String){
            when(key){
                "phone"->chooseYunHome()
                "display"->launchHere(Intent(this,DeskHome::class.java).setAction("dev.androiddesk.action.PANEL")
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP))
                else->if(id==0 || autoOutputs().any{it.displayId==id}){
                    launchHere(Intent(this,DockDesktop::class.java).putExtra("target",id)
                        .putExtra("fromHome",true).putExtra("page",key).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                }
            }
    }
    override fun onBackPressed(){workspace?.back()}
}
class DockSecondaryHome : DockLauncher()
