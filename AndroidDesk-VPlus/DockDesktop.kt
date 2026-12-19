// SPDX-License-Identifier: GPL-3.0-only
@file:Suppress("DEPRECATION")
package com.limelight

import android.app.Activity
import android.app.ActivityOptions
import android.app.AlertDialog
import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.hardware.display.DisplayManager
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.*
import android.widget.*

internal fun Context.dockPrefs() = getSharedPreferences("yun_dock", Context.MODE_PRIVATE)
internal fun Context.displayManager() = getSystemService(Context.DISPLAY_SERVICE) as DisplayManager
internal fun Context.outputs() = displayManager().getDisplays(DisplayManager.DISPLAY_CATEGORY_PRESENTATION)
    .filter { it.isValid && it.displayId != Display.DEFAULT_DISPLAY &&
        it.flags and Display.FLAG_PRIVATE == 0 && it.state != Display.STATE_OFF }
// Always start activities on the built-in screen. HDMI has a single independent
// presentation owned by Yun Link, including during app switches.
internal fun Activity.launchHere(intent: Intent): Boolean {
    return try {
        if(Build.VERSION.SDK_INT>=26) startActivity(intent,ActivityOptions.makeBasic()
            .setLaunchDisplayId(Display.DEFAULT_DISPLAY).toBundle())
        else startActivity(intent)
        true
    } catch (_: RuntimeException) {
        Toast.makeText(this,"本机无法打开应用，请检查安装、权限或应用状态",Toast.LENGTH_LONG).show()
        false
    }
}

/** Android doesn't expose a reliable connector type on all supported API levels.
 * Only use public presentation displays. PC sessions are always explicitly selected. */
internal class DockDisplays(private val home: DeskHome) : DisplayManager.DisplayListener {
    var status: TextView? = null
    private val ui = Handler(Looper.getMainLooper())
    private val changes = Runnable { update(); auto() }
    private var active = false
    private var manual = false
    private var requestPage:String?=null
    fun start() {
        active = true
        home.displayManager().registerDisplayListener(this,ui)
        update()
        ui.postDelayed(changes,350)
    }
    fun stop() {
        active = false
        home.displayManager().unregisterDisplayListener(this)
        ui.removeCallbacks(changes)
    }
    fun handle(i: Intent) {
        if(i.action in listOf("dev.androiddesk.action.DOCK","dev.androiddesk.action.DOCK_MARKET","dev.androiddesk.action.DOCK_FILES")){
            requestPage=when(i.action){
                "dev.androiddesk.action.DOCK_MARKET" -> "market"
                "dev.androiddesk.action.DOCK_FILES" -> "files"
                else -> null
            }
            manual = true
            home.window.decorView.post { if(!home.isFinishing && !home.isDestroyed) open() }
        }
    }
    fun update() {
        val list = home.outputs()
        val prefs = home.dockPrefs()
        if (list.none { it.displayId == prefs.getInt("seen",-1) }) prefs.edit().remove("seen").apply()
        status?.text = when {
            list.isEmpty() -> "手机模式  ·  也可从电脑端启动无线桌面"
            list.size==1 && prefs.getBoolean("auto",true) -> "底座模式  ·  ${list.first().dockName()}  ·  可打开独立桌面"
            else -> "已检测到 ${list.size} 块外屏  ·  点击选择底座桌面"
        }
    }
    private fun auto() {
        if (manual) { manual = false; return }
        val next = home.autoOutputs().singleOrNull() ?: return
        val prefs = home.dockPrefs()
        if (active && home.hasWindowFocus() && prefs.getBoolean("auto",true) &&
            prefs.getInt("seen",-1) != next.displayId) openOn(next.displayId)
    }
    fun open() {
        val displays = home.outputs()
        if (displays.size==1 && home.dockPrefs().getBoolean("auto",true)) {
            openOn(displays.single().displayId)
            return
        }
        if (displays.isEmpty()) { openOn(0); return }
        val names = displays.map { "${it.dockName()}   ·   ${it.width} × ${it.height}" } + "在本机打开"
        AlertDialog.Builder(home).setTitle("选择底座桌面的位置")
            .setItems(names.toTypedArray()) { _, n -> openOn(displays.getOrNull(n)?.displayId ?: 0) }
            .setNegativeButton("取消",null).show()
    }
    private fun openOn(id: Int) {
        if (id != 0) home.dockPrefs().edit().putInt("seen",id).apply()
        val intent = Intent(home,DockDesktop::class.java).putExtra("target",id)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        intent.putExtra("page",requestPage)
        requestPage=null
        if (!home.launchHere(intent) && id != 0) {
            AlertDialog.Builder(home).setMessage("外屏可能处于镜像模式。要改用本机桌面吗？")
                .setPositiveButton("本机打开"){_,_->openOn(0)}.setNegativeButton("取消",null).show()
        }
    }
    private fun refresh() {
        ui.removeCallbacks(changes)
        ui.postDelayed(changes,350)
    }
    override fun onDisplayAdded(id:Int) = refresh()
    override fun onDisplayChanged(id:Int) = refresh()
    override fun onDisplayRemoved(id:Int) { update(); refresh() }
}

internal enum class DockApp(val title:String,val command:String) {
    SHELL("终端","shell"), EDITOR("文本编辑器","editor"),
    CALC("计算器","calc"),
    CLOCK("时钟","clock"), EYES("XEyes","eyes")
}

class DockDesktop : DockPage(), DisplayManager.DisplayListener {
    private val prefs by lazy { dockPrefs() }
    private val screen get() = target
    private var target = 0
    private var received = false
    private var transfer: AlertDialog? = null
    private var surface:DockSurface?=null
    override fun onCreate(state:Bundle?) {
        super.onCreate(state)
        target = intent.getIntExtra("target",0)
        window.statusBarColor = Color.TRANSPARENT
        window.navigationBarColor = Color.parseColor("#0D1F38")
        if(target != 0) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        render()
    }
    override fun onNewIntent(intent:Intent) {
        super.onNewIntent(intent)
        restoreForLaunch()
        setIntent(intent)
        target = intent.getIntExtra("target",0)
        window.decorView.post { if(!isDestroyed && !isFinishing) render() }
    }
    override fun onStart() {
        super.onStart()
        displayManager().registerDisplayListener(this,Handler(Looper.getMainLooper()))
        if(target != 0 && outputs().none { it.displayId==target }) phone()
    }
    override fun onResume() {
        super.onResume()
        if(target==0 && screen==0 && !isFinishing && prefs.getBoolean("auto",true)){
            val out=autoOutputs().singleOrNull()
            if(out!=null && prefs.getInt("seen",-1)!=out.displayId) moveTo(out.displayId)
        }
    }
    override fun onStop() { displayManager().unregisterDisplayListener(this); super.onStop() }
    override fun onDisplayAdded(id:Int) {
        if (target!=0 || !hasWindowFocus()) return
        window.decorView.postDelayed({
            if(!isFinishing && !isDestroyed && hasWindowFocus() && target==0 &&
                autoOutputs().any { it.displayId==id } && transfer?.isShowing!=true) {
                if (prefs.getBoolean("auto",true) && autoOutputs().size==1) moveTo(id)
                else transfer = dockDialog().setTitle("发现外接显示器")
                    .setMessage("将底座桌面移到外屏？").setPositiveButton("切换"){_,_->moveTo(id)}
                    .setNegativeButton("留在本机",null).show()
            }
        },450)
    }
    private fun moveTo(id:Int) {
        prefs.edit().putInt("seen",if(id==0)screen else id).apply()
        launchHere(Intent(this,DockDesktop::class.java).putExtra("target",id)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }
    override fun onDisplayRemoved(id:Int) { if (target==id) phone() }
    override fun onDisplayChanged(id:Int) {}
    private fun phone() {
        if(!received) {
            received=true
            if(target!=0 && outputs().none { it.displayId==target }) prefs.edit().remove("seen").apply()
            finishAndRemoveTask()
        }
    }
    override fun onBackPressed() {
        if (!handleNativeBack() && surface?.back()!=true) phone()
    }
    override fun onDestroy() {
        surface?.release()
        transfer?.dismiss()
        super.onDestroy()
    }
    override fun onWindowFocusChanged(hasFocus:Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if(hasFocus) immersiveDock()
    }
    private fun render() {
        surface?.release()
        val next=DockSurface(this,::launch)
        surface=next
        showDock(next)
        immersiveDock()
        val page=intent.getStringExtra("page")
        intent.removeExtra("page")
        if(page=="files" || page=="market")window.decorView.post {
            if(!isDestroyed && !isFinishing)launch(page)
        }
    }
    internal fun openFromPad(key:String) = launch(key)
    private fun launch(key:String) {
        if(key.startsWith("native:")){
            val component=android.content.ComponentName.unflattenFromString(key.substringAfter(':')) ?: return
            if(component.packageName==packageName){nativeApps();return}
            val details=runCatching { packageManager.getActivityInfo(component,0) }.getOrNull()
            if(details==null || !details.exported || !details.enabled){toast("该应用已不可用，请刷新");return}
            launchDockApp(Intent.makeMainActivity(component).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            return
        }
        when(key) {
            "phone" -> phone()
            "display" -> options()
            "market" -> launchHere(Intent(this,DockMarket::class.java).putExtra("target",target))
            "files","pick" -> launchHere(Intent(this,DockFiles::class.java).putExtra("target",target).putExtra("pick",key=="pick"))
            "apps" -> nativeApps()
            "droiddeck" -> DockInstaller.show(this)
            "tiny", "vm" -> guest(key=="vm")
            "remote","shell","editor","calc","clock","eyes" -> linux(key)
        }
    }
    private fun guest(custom:Boolean) {
        launchHere(Intent(this,DockGuest::class.java).putExtra("target",target).putExtra("custom",custom))
    }
    private fun linux(action:String) {
        if(action!="remote" && (Build.VERSION.SDK_INT<26 || "arm64-v8a" !in Build.SUPPORTED_ABIS)) {
            dockDialog().setTitle("本机不支持 ARM64 容器").setMessage("需要 Android 8 或更高版本和 64 位 ARM。可选择安卓应用或尝试 x86 虚拟机。")
                .setPositiveButton("安卓应用"){_,_->nativeApps()}.setNeutralButton("虚拟机"){_,_->guest(true)}.setNegativeButton("取消",null).show()
            return
        }
        launchHere(Intent(this,DockLinux::class.java).putExtra("target",target).putExtra("app",action))
    }
    private fun options() {
        val items=outputs()
        val auto=CheckBox(this).apply {
            setTextColor(Color.parseColor(ink))
            text="Yun Link 在前台时，自动切到唯一的外屏"
            isChecked=prefs.getBoolean("auto",true)
            setOnCheckedChangeListener {_,value-> prefs.edit().putBoolean("auto",value).apply() }
        }
        val info=col(20)
        info.label(monitor?.let { "外接显示器 · ${it.dockName()}   ${it.width} × ${it.height}" } ?: "内置屏幕",17,ink,true)
        info.add(auto)
        info.label("内屏黑色触控板，三指轻点返回，双指轻点切换工具栏。仅在可信显示器上启用。系统可能也会列出无线或模拟外屏。拔线后返回手机模式，第三方应用的去留由安卓管理。",14,muted,gap=8)
        if(items.isEmpty()) info.label("未检测到独立外屏。请确认数据线支持视频输出，并在系统设置中选择扩展显示。",15,ink,gap=14)
        val dlg=dockDialog().setTitle("外接显示").setView(info).setNegativeButton("关闭",null).create()
        if(screen!=0) info.action("移至本机桌面"){dlg.dismiss();moveTo(0)}
        items.forEach { d-> info.action("切换到 ${d.dockName()}"){ dlg.dismiss(); moveTo(d.displayId) } }
        dlg.show()
    }
    private fun nativeApps(){
        launchHere(Intent(this,DockApps::class.java).putExtra("target",target))
    }
}
