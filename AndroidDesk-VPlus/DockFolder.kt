// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.Context
import android.net.Uri
import android.provider.DocumentsContract as Docs
import android.provider.OpenableColumns
import java.io.File
import java.io.InterruptedIOException
import java.util.UUID

/** A selected program can have adjacent DLLs and assets. Import a bounded snapshot;
 * never expose a storage mount to a Windows guest or write to the original tree. */
internal object DockFolder {
    fun import(ctx:Context,root:File,folder:Uri,exe:Uri,kind:DockKind,progress:(String)->Unit):String {
        check(folder.scheme=="content" && Docs.isTreeUri(folder) && exe.authority==folder.authority)
        val home=File(root,"root/Applications")
        require(home.canonicalFile==File(root.canonicalFile,"root/Applications"))
        val tag=UUID.randomUUID().toString().replace("-","")
        val local=File(home,tag)
        require(local.mkdir())
        var count=0
        var bytes=0L
        var entry:String?=null
        val seen=hashSetOf<String>()
        val buffer=ByteArray(262144)
        val resolver=ctx.contentResolver
        fun visit(parent:Uri,dest:File,depth:Int) {
            require(depth<40 && seen.add(Docs.getDocumentId(parent))){"目录太深或目录循环"}
            val children=Docs.buildChildDocumentsUriUsingTree(parent,Docs.getDocumentId(parent))
            val columns=arrayOf(Docs.Document.COLUMN_DOCUMENT_ID,OpenableColumns.DISPLAY_NAME,
                Docs.Document.COLUMN_MIME_TYPE,OpenableColumns.SIZE)
            requireNotNull(resolver.query(children,columns,null,null,null)).use { c->
                while(c.moveToNext()) {
                    if(Thread.currentThread().isInterrupted)throw InterruptedIOException()
                    val uri=Docs.buildDocumentUriUsingTree(parent,c.getString(0))
                    val name=requireNotNull(c.getString(1))
                    require(name.isNotBlank() && name!="." && name!=".." && name.none{ it=='/' || it=='\\' || it.code<32 })
                    require(++count<=50000){"目录文件过多，请选择单个游戏的目录"}
                    val file=File(dest,name)
                    require(file.canonicalFile.parentFile==dest.canonicalFile && !file.exists()){"存在冲突的文件名"}
                    if(c.getString(2)==Docs.Document.MIME_TYPE_DIR) {
                        check(file.mkdir())
                        visit(uri,file,depth+1)
                    } else {
                        check(file.createNewFile())
                        val size=if(c.isNull(3))-1L else c.getLong(3)
                        check(size<=0 || size<file.usableSpace-512*1024*1024L){"本机剩余空间不足"}
                        var read=0L
                        requireNotNull(resolver.openInputStream(uri)).use { input->
                            file.outputStream().use { out->
                                while(true) {
                                    if(Thread.currentThread().isInterrupted)throw InterruptedIOException()
                                    val n=input.read(buffer)
                                    if(n<0)break
                                    val before=bytes
                                    bytes+=n;read+=n
                                    if(bytes.shr(24)!=before.shr(24)) {
                                        check(file.usableSpace>512*1024*1024){"本机剩余空间不足"}
                                        progress("复制程序及资源   ${bytes.shr(20)} MiB")
                                    }
                                    out.write(buffer,0,n)
                                }
                            }
                        }
                        check(size<0 || size==read){"文件长度已变化，请重试"}
                        if(depth==0 && uri==exe) {
                            val head=ByteArray(minOf(65536L,read).toInt())
                            file.inputStream().use{java.io.DataInputStream(it).readFully(head)}
                            check(DockKind.classify(name,head)==kind && name.endsWith(".exe",true))
                            entry=name
                        }
                    }
                }
            }
        }
        try {
            progress("正在准备程序目录…")
            visit(folder,local,0)
            val name=requireNotNull(entry){"启动文件已移动"}
            val marker=File(home,"$tag.entry")
            require(marker.createNewFile())
            marker.writeText(name,Charsets.UTF_8)
            progress("已复制 $count 项   ·   ${bytes.shr(20)} MiB")
            return "folder $tag"
        }catch(e:Exception){
            // Only regular files and directories created above. Never traverse symbolic links.
            fun cleanup(f:File){
                if(android.system.OsConstants.S_ISDIR(android.system.Os.lstat(f.path).st_mode))f.listFiles()?.forEach{cleanup(it)}
                f.delete()
            }
            runCatching { cleanup(local) }
            throw e
        }
    }
}
