// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.os.*
import android.view.*
import android.widget.Toast
import dev.yunlink.dock.IDockControl
import java.util.UUID

/** Local Binder only. The shell registers it via the DUMP-protected provider.
 * The Windows program may disconnect after registration. No keystroke logging. */
internal object DockLink {
    private val client=Binder()
    private val main=Handler(Looper.getMainLooper())
    private val io=Handler(HandlerThread("YunDockEvents").apply{start()}.looper)
    private val listeners=mutableSetOf<()->Unit>()
    @Volatile private var service:IDockControl?=null
    private var errorTime=0L
    val ready get()=service?.asBinder()?.isBinderAlive==true
    const val OFFLINE="请在 Windows 底座菜单启用「平板外屏控制」"
    fun listen(f:()->Unit){listeners.add(f)}
    fun remove(f:()->Unit){listeners.remove(f)}
    private fun changed()=main.post { listeners.toList().forEach{it()} }

    @Synchronized fun registration(method:String,extras:Bundle?):Bundle {
        val result=Bundle()
        when(method) {
            "dock.attach"->if(!ready) {
                val binder=checkNotNull(extras?.getBinder("control"))
                binder.linkToDeath({synchronized(this){if(service?.asBinder()===binder) {
                    service=null
                    changed()
                }}},0)
                service=IDockControl.Stub.asInterface(binder)
                result.putBinder("client",client)
                changed()
            }
            "dock.stop"-> {
                val identity=Binder.clearCallingIdentity()
                try {if(service?.command(0,"stop",0,0f)=="OK") {
                    service=null;changed()
                }} catch(_:DeadObjectException){service=null;changed()}
                finally{Binder.restoreCallingIdentity(identity)}
            }
            "dock.status"->Unit
            else->throw IllegalArgumentException("Invalid command")
        }
        result.putBoolean("ready",ready)
        return result
    }
    fun command(id:Int,action:String,arg:Int=0,offset:Float=0f,done:(String)->Unit={}) {
        val remote=service
        io.post {
            val result=try { remote?.command(id,action,arg,offset) ?: OFFLINE }
                catch(_:Exception) {"外屏控制已断开，请重新启用"}
            main.post {done(result)}
        }
    }
    fun openWindow(surface:Surface,w:Int,h:Int,dpi:Int,done:(Int)->Unit) {
        val remote=service
        io.post {
            val id=try { remote?.openDisplay(surface,w,h,dpi) ?: -1 }
                catch(_:Exception){-1}
                finally {surface.release()}
            main.post {done(if(service===remote)id else -1)}
        }
    }
    fun resizeWindow(id:Int,w:Int,h:Int,dpi:Int,done:(Boolean)->Unit) {
        val remote=service
        io.post {
            val ok=runCatching{remote?.resizeDisplay(id,w,h,dpi)==true}.getOrDefault(false)
            main.post{done(ok && remote===service)}
        }
    }
    fun closeWindow(id:Int) {
        val remote=service ?:return
        if(id>0)io.post {runCatching {remote.closeDisplay(id)}}
    }
    private fun rejected(ctx:Context) {
        val app=ctx.applicationContext
        main.post {
            val now=SystemClock.elapsedRealtime()
            if(now-errorTime>3500) {
                errorTime=now
                Toast.makeText(app,if(ready)"外屏未接受输入，请检查外屏焦点和权限" else OFFLINE,Toast.LENGTH_SHORT).show()
            }
        }
    }
    fun touch(ctx:Context,id:Int,event:MotionEvent) {
        val remote=service ?:return rejected(ctx)
        val copy=MotionEvent.obtainNoHistory(event)
        io.post {
            try {if(!remote.touch(id,copy))rejected(ctx)}
            catch(_:Exception){rejected(ctx)}
            finally {copy.recycle()}
        }
    }
    fun key(ctx:Context,id:Int,event:KeyEvent) {
        val remote=service ?:return rejected(ctx)
        val copy=KeyEvent(event)
        io.post {
            try {if(!remote.key(id,copy))rejected(ctx)}
            catch(_:Exception){rejected(ctx)}
        }
    }
    fun report(ctx:Context,id:Int,values:IntArray) {
        val remote=service ?: return
        io.post {
            try { if(!remote.pad(id,values))rejected(ctx) }
            catch(_:Exception){rejected(ctx)}
        }
    }
    // Physical key events where possible. The UI discloses the short-lived
    // clipboard fallback for IME text without a hardware key sequence.
    fun text(host:DockPage,id:Int,value:String):Boolean {
        val remote=service ?:return false
        if(value.isEmpty() || value.length>1024)return false
        val keys=KeyCharacterMap.load(KeyCharacterMap.VIRTUAL_KEYBOARD).getEvents(value.toCharArray())
        if(keys!=null) {
            io.post {
                try {for(k in keys)if(!remote.key(id,k)) {rejected(host);break}}
                catch(_:Exception){rejected(host)}
            }
            return true
        }
        // Mirror's DeskText handling: never overwrite a later user copy or a
        // clip whose URI/intent access cannot be restored.
        val clips=host.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        return try {
            val old=clips.primaryClip
            if(old==null && clips.hasPrimaryClip())return false
            if(old!=null && (0 until old.itemCount).any{old.getItemAt(it).let{x->x.uri!=null||x.intent!=null}})return false
            val tag="YunLink-"+UUID.randomUUID()
            val temp=ClipData.newPlainText(tag,value)
            if(Build.VERSION.SDK_INT>=24)temp.description.extras=PersistableBundle().apply{putBoolean("android.content.extra.IS_SENSITIVE",true)}
            clips.setPrimaryClip(temp)
            if(clips.primaryClipDescription?.label!=tag)return false
            io.post {
                try {
                    val stamp=SystemClock.uptimeMillis()
                    for(action in 0..1)if(!remote.key(id,KeyEvent(stamp,stamp,action,KeyEvent.KEYCODE_PASTE,
                            0,0,KeyCharacterMap.VIRTUAL_KEYBOARD,0,0,InputDevice.SOURCE_KEYBOARD)))rejected(host)
                }catch(_:Exception){rejected(host)}
                finally {
                    main.postDelayed({
                        runCatching {
                            if(clips.primaryClipDescription?.label==tag) {
                                if(old!=null)clips.setPrimaryClip(old)
                                else if(Build.VERSION.SDK_INT>=28)clips.clearPrimaryClip()
                            }
                        }
                    },160)
                }
            }
            true
        }catch(_:SecurityException){false}
    }
}
