// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.ContentProvider
import android.content.ContentValues
import android.database.Cursor
import android.database.MatrixCursor
import android.net.Uri
import android.os.Binder
import android.os.Process
import android.os.SystemClock
import java.util.UUID

/**
 * Optional Windows ADB session. Only the Android shell can read one ephemeral
 * routing hint. Never return the app inventory, activities, file URIs or private extras.
 * The desktop client must independently confirm the foreground task and its screen.
 */
class DockWindowRequests : ContentProvider() {
    companion object {
        @Volatile internal var pcDisplay=0
        private data class Request(val until:Long,val value:String)
        @Volatile private var pending:Request?=null
        internal fun offer(display:Int, pkg:String?) {
            pending=null
            if(display<=0 || pkg==null || !pkg.matches(Regex("[A-Za-z][A-Za-z0-9_]*(?:[.][A-Za-z][A-Za-z0-9_]*)+")))return
            val nonce=UUID.randomUUID().toString().replace("-","")
            pending=Request(SystemClock.elapsedRealtime()+20000,"${nonce}-$display-$pkg")
        }
        internal fun clear() {pending=null}
    }
    override fun call(method:String,arg:String?,extras:android.os.Bundle?):android.os.Bundle? {
        if(Binder.getCallingUid()!=2000 || context?.packageName!="dev.androiddesk.client.parity")
            throw SecurityException()
        if(method=="dock.pc") {
            val id=arg?.toIntOrNull()?:-1
            val c=context!!
            val accepted=id>0 && c.outputs().any{it.displayId==id && it.isPcDisplay()}
            if(accepted) {
                android.os.Handler(android.os.Looper.getMainLooper()).post {
                    if(c.outputs().any{it.displayId==id && it.isPcDisplay()})runCatching {
                        val i=android.content.Intent(c,DockDesktop::class.java).putExtra("target",id)
                            .addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK)
                        c.startActivity(i,android.app.ActivityOptions.makeBasic().setLaunchDisplayId(0).toBundle())
                    }
                }
            }
            return android.os.Bundle().apply{putBoolean("accepted",accepted)}
        }
        return DockLink.registration(method,extras)
    }
    override fun onCreate()=true
    override fun getType(uri:Uri):String?=null
    override fun query(uri:Uri,projection:Array<out String>?,selection:String?,args:Array<out String>?,sort:String?):Cursor {
        if(Binder.getCallingUid()!=2000 && Binder.getCallingUid()!=Process.myUid())throw SecurityException()
        if(uri.path=="/pc")return MatrixCursor(arrayOf("display")).apply {
            addRow(arrayOf<Any>(pcDisplay))
        }
        require(uri.path=="/pending")
        val result=pending?.takeIf{it.until>SystemClock.elapsedRealtime()}?.value?:"none"
        return MatrixCursor(arrayOf("request")).apply{addRow(arrayOf<Any>(result))}
    }
    override fun insert(uri:Uri,v:ContentValues?):Uri?=throw UnsupportedOperationException()
    override fun delete(uri:Uri,selection:String?,args:Array<out String>?):Int=throw UnsupportedOperationException()
    override fun update(uri:Uri,v:ContentValues?,selection:String?,args:Array<out String>?):Int=throw UnsupportedOperationException()
}
