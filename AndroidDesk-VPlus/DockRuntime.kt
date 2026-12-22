// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.Context
import android.net.LocalSocket
import android.net.LocalSocketAddress
import android.system.Os
import android.util.Log
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.util.UUID
import java.util.concurrent.Executors
import java.util.zip.ZipInputStream
import kotlin.concurrent.thread

/** A single Linux userland per Yun Link installation. No host home/storage mount.
 * PRoot shares the application's uid. Never treat the guest as a security boundary. */
internal class DockRuntime(private val ctx:Context, private val geometry:String="1280x800",private val windows:Boolean=false) {
    companion object {
        private val owner = java.util.concurrent.Semaphore(1)
        private const val VERSION = "alpine-3238-v1"
        private const val TAG = "YunLinux"
    }
    private val root = File(ctx.noBackupFilesDir,VERSION)
    private val output = Executors.newSingleThreadExecutor()
    @Volatile private var process:Process?=null
    @Volatile private var closed=false
    private var socket:LocalSocket?=null

    private fun extract(notify:(String)->Unit) {
        if(File(root,".installed").isFile) return
        val stage = File(ctx.noBackupFilesDir, ".install-"+UUID.randomUUID())
        check(stage.mkdirs() && stage.usableSpace > 380L*1024*1024) { "首次准备需保留 380 MiB 可用空间" }
        try {
            var count=0
            lateinit var links:JSONObject
            ZipInputStream(ctx.assets.open("dock/alpine.zip").buffered(131072)).use { zip ->
                while(true) {
                    if(closed) throw InterruptedException()
                    val entry=zip.nextEntry ?: break
                    if(entry.name=="links") { links=JSONObject(zip.readBytes().toString(Charsets.UTF_8)); continue }
                    val f=File(stage,entry.name.substringAfter('/'))
                    check(f.canonicalPath.startsWith(stage.canonicalPath+"/"))
                    f.parentFile!!.mkdirs()
                    f.outputStream().use { zip.copyTo(it,65536) }
                    if (entry.name.startsWith("x/")) Os.chmod(f.path,448)
                    if (++count%240==0) notify("正在展开 Alpine Linux  ·  $count 个文件")
                }
            }
            for (dir in listOf("root","tmp","dev","proc","sys","run","var/tmp","root/Applications","home","mnt")) File(stage,dir).mkdirs()
            val linksToWrite=links.keys().asSequence().associate { path ->
                val f=File(stage,path)
                check(f.canonicalPath.startsWith(stage.canonicalPath+"/"))
                f.parentFile!!.mkdirs()
                f to links.getString(path)
            }
            // These links belong to the signed guest image; do not walk them from Android.
            File(stage,".installed").writeText(VERSION)
            for ((file,target) in linksToWrite) Os.symlink(target,file.path)
            check(stage.renameTo(root)) { "无法启用 Linux 目录，未覆盖已有数据" }
        } finally {
            // Stage is private and uniquely created. Do not follow guest symbolic links.
            if(stage.exists()) discard(stage)
        }
    }
    private fun discard(f:File) {
        if (android.system.OsConstants.S_ISDIR(Os.lstat(f.path).st_mode))
            f.listFiles()?.forEach { discard(it) }
        f.delete()
    }
    fun run(notify:(String)->Unit, connected:(LocalSocket)->Unit) {
        check(owner.tryAcquire(5,java.util.concurrent.TimeUnit.SECONDS)) { "上一个 Linux 会话还在退出，请稍后重试" }
        try {
            extract(notify)
            DockWine.graphics(root,ctx,"x11tools")
            if(windows)DockWine.prepare(ctx,root,notify)
            if(closed)return
            notify("正在启动 Linux 桌面…")
            // Android disallows creating hard links for xauth's lock. Write a fresh
            // FamilyWild cookie in the private guest directory, never on the command line.
            val auth=File(root,"tmp/.authority")
            check(auth.canonicalFile==File(root.canonicalFile,"tmp/.authority")) { "Linux 临时目录被重定向，已停止启动" }
            val cookie=ByteArray(16).apply { java.security.SecureRandom().nextBytes(this) }
            java.io.DataOutputStream(auth.outputStream()).use { o->
                o.writeShort(65535)
                for(part in listOf(byteArrayOf(),"38".toByteArray(),"MIT-MAGIC-COOKIE-1".toByteArray(),cookie)) {
                    o.writeShort(part.size)
                    o.write(part)
                }
            }
            if(windows) {
                // The verified Wine compatibility library is scoped to the guest Wine loader.
                val compat=File(root,"opt/hangover/libyunwinecompat.so")
                check(compat.canonicalFile==File(root.canonicalFile,"opt/hangover/libyunwinecompat.so"))
                val payload=File.createTempFile("wine-",".so",compat.parentFile)
                try {
                    ctx.assets.open("dock/libyunwinecompat.so").use { input->
                        payload.outputStream().use { input.copyTo(it) }
                    }
                    Os.chmod(payload.path,320)
                    check(payload.renameTo(compat))
                } finally { payload.delete() }
                val runner=File(root,"root/.yun-wine")
                check(runner.canonicalFile==File(root.canonicalFile,"root/.yun-wine"))
                // Pass a fresh file on every app update, never overwrite through a symlink.
                val tmp=File.createTempFile(".wine-app-",".sh",runner.parentFile)
                try {
                    tmp.writeText(ctx.assets.open("dock/wine.sh").bufferedReader().use {it.readText().replace("\r","")})
                    check(tmp.renameTo(runner))
                }finally{tmp.delete()}
            }
            val lib=ctx.applicationInfo.nativeLibraryDir
            val script=ctx.assets.open("dock/boot.sh").bufferedReader().use { it.readText().replace("\r","") }
            val builder=ProcessBuilder("$lib/libyunproot.so","--kill-on-exit","-0","-r",root.path,
                "-w","/root","-b","/dev","-b","/proc","-b","/sys","/bin/sh","-c",script)
                .directory(root).redirectErrorStream(true)
            builder.environment().apply {
                clear()
                put("PATH","/bin:/usr/bin")
                put("YUN_GEOMETRY",geometry)
                put("YUN_WINDOWS",if(windows)"1" else "0")
                put("HOME","/root")
                put("LD_LIBRARY_PATH",lib)
                put("LD_PRELOAD","$lib/libtalloc.so")
                put("PROOT_TMP_DIR",ctx.cacheDir.path)
                put("PROOT_LOADER","$lib/libyunloader.so")
                put("PROOT_NO_SECCOMP","1")
            }
            val p=builder.start()
            process=p
            var ready=false
            var code=0
            // Only expose fixed startup markers; don't log terminal or guest program output.
            thread(isDaemon=true,name="YunLinux-log") {
                runCatching {
                    p.inputStream.bufferedReader().useLines { lines ->
                        for (line in lines) {
                            if(!ready && line=="YUN: X11 ready") { ready=true; Log.i(TAG,line) }
                            else if(!ready && line.startsWith("YUN: ")) Log.i(TAG,line.take(100))
                            else if(!ready && BuildConfig.DEBUG && code++<35)
                                Log.d(TAG,line.take(220).replace(root.path,"<root>").replace(lib,"<native>"))
                        }
                    }
                }
            }
            val endpoint=LocalSocketAddress(File(root,"tmp/dock.sock").path, LocalSocketAddress.Namespace.FILESYSTEM)
            var attempts=0
            while(!closed && p.isAlive) {
                if(++attempts>300) throw IOException("Linux 图形服务在 30 秒内未就绪")
                val s=LocalSocket()
                try { s.connect(endpoint) } catch(_:IOException) { s.close(); Thread.sleep(100); continue }
                socket=s
                connected(s)
                break
            }
            if(!closed) throw IOException(if(p.isAlive) "Linux 画面连接已断开" else "Linux 启动失败，退出码 ${p.exitValue()}")
        } finally {
            runCatching { socket?.close() }
            process?.let { p ->
                runCatching { p.outputStream.close() }
                if(!p.waitFor(2,java.util.concurrent.TimeUnit.SECONDS)) p.destroy()
                if(!p.waitFor(2,java.util.concurrent.TimeUnit.SECONDS)) p.destroyForcibly()
            }
            owner.release()
        }
    }
    fun send(key:String) {
        require(DockApp.values().any { it.command==key } || key.matches(Regex("(binary|script|windows|msi|folder) [a-f0-9]{32}")))
        output.execute {
            if(!closed) runCatching { process?.outputStream?.let { it.write((key+"\n").toByteArray()); it.flush() } }
        }
    }
    fun importTree(parent:android.net.Uri,entry:android.net.Uri,kind:DockKind,notify:(String)->Unit) =
        DockFolder.import(ctx,root,parent,entry,kind,notify)
    fun install(input: InputStream, expected:DockKind?=null):String {
        val id=UUID.randomUUID().toString().replace("-","")
        val dir=File(root,"root/Applications")
        require(dir.canonicalFile==File(root.canonicalFile,"root/Applications")) { "应用目录已更改，请检查 Linux 桌面" }
        val file=File(dir,id)
        check(file.createNewFile())
        try {
            val head=ByteArray(65536)
            var total=0
            file.outputStream().use { out ->
                val buffer=ByteArray(65536)
                while(true) {
                    val n=input.read(buffer)
                    if(n<0)break
                    if(closed)throw InterruptedException()
                    if(total<head.size) buffer.copyInto(head,total,0,minOf(n,head.size-total))
                    total+=n
                    require(total<=1024*1024*1024) { "单个程序不能超过 1 GiB" }
                    out.write(buffer,0,n)
                }
            }
            val kind=DockKind.classify(if(expected==DockKind.MSI)"import.msi" else "import",head.copyOf(minOf(total,head.size)))
            if(expected!=null)require(kind==expected){"选择后文件类型已变化，请重新确认"}
            if(kind.windows) {
                require(windows){"请从文件管理器打开 Windows 软件"}
                val msi=kind==DockKind.MSI
                val suffix=if(msi)".msi" else ".exe"
                check(file.renameTo(File(dir,id+suffix)))
                return (if(msi)"msi " else "windows ")+id
            }
            val cmd=DockFormat.check(head,total)
            Os.chmod(file.path,448)
            return "$cmd $id"
        } catch(e:Exception) { file.delete(); throw e }
    }
    fun close() {
        closed=true
        output.shutdownNow()
        runCatching { socket?.close() }
        runCatching { process?.outputStream?.close() }
    }
}

internal object DockFormat {
    fun check(head:ByteArray, length:Int):String {
        val line=head.toString(Charsets.US_ASCII).substringBefore('\n').trimEnd()
        if(line in setOf("#!/bin/sh","#!/usr/bin/env sh","#!/bin/ash"))return "script"
        require(length>=64 && head.size>=64 && head[0]==127.toByte() && head[1]==69.toByte() &&
            head[2]==76.toByte() && head[3]==70.toByte() && head[4]==2.toByte() && head[5]==1.toByte() &&
            head[16].toInt() in 2..3 && head[17]==0.toByte() && head[18].toInt() and 255==183 && head[19].toInt()==0) {
            "请选择 ARM64 Linux ELF 或以 #!/bin/sh 开头的脚本。安卓应用请用「安卓应用」，ISO / RAW 请用「虚拟机」。"
        }
        return "binary"
    }
}
