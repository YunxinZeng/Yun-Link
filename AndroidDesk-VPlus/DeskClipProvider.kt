// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.*
import android.database.Cursor
import android.database.MatrixCursor
import android.net.Uri
import android.os.Binder
import android.os.ParcelFileDescriptor
import android.provider.OpenableColumns
import java.io.File
import java.io.FileNotFoundException

/** ADB advanced mode. Only the authorized shell may deposit an image. Other apps
 * need an OS-issued read grant for an individual opaque clipboard URI. */
class DeskClipProvider:ContentProvider(){
    override fun onCreate()=true
    private fun file(uri:Uri):File {
        val leaf=uri.lastPathSegment ?: throw FileNotFoundException()
        if(uri.pathSegments.size!=1 || !Regex("[a-f0-9]{32}\\.png").matches(leaf)) throw FileNotFoundException()
        return File(File(requireNotNull(context).cacheDir,"desktop-clipboard"),leaf)
    }
    override fun getType(uri:Uri):String { file(uri);return "image/png" }
    override fun openFile(uri:Uri,mode:String):ParcelFileDescriptor {
        val target=file(uri)
        if(mode=="r"){
            if(System.currentTimeMillis()-target.lastModified()>3600000L || target.length() !in 1L..8388608L)throw FileNotFoundException()
            return ParcelFileDescriptor.open(target,ParcelFileDescriptor.MODE_READ_ONLY)
        }
        if(mode!="w" || Binder.getCallingUid()!=2000) throw SecurityException()
        val folder=requireNotNull(target.parentFile)
        folder.mkdirs()
        folder.listFiles()?.sortedByDescending{it.lastModified()}?.forEachIndexed{i,f->
            if(i>=3 || System.currentTimeMillis()-f.lastModified()>3600000L) f.delete()
        }
        if(!target.createNewFile()) throw FileNotFoundException()
        return ParcelFileDescriptor.open(target,ParcelFileDescriptor.MODE_WRITE_ONLY)
    }
    override fun query(uri:Uri,projection:Array<out String>?,selection:String?,args:Array<out String>?,sort:String?):Cursor {
        val f=file(uri)
        if(!f.isFile||System.currentTimeMillis()-f.lastModified()>3600000L)throw FileNotFoundException()
        val cols=(projection?.toList()?:listOf(OpenableColumns.DISPLAY_NAME,OpenableColumns.SIZE)).toTypedArray()
        return MatrixCursor(cols).apply{
            addRow(cols.map{when(it){OpenableColumns.SIZE->f.length();OpenableColumns.DISPLAY_NAME->"Yun-Link.png";else->null}})
        }
    }
    override fun insert(uri:Uri,values:ContentValues?):Uri?=throw UnsupportedOperationException()
    override fun delete(uri:Uri,selection:String?,args:Array<out String>?)=0
    override fun update(uri:Uri,values:ContentValues?,selection:String?,args:Array<out String>?)=0
}
