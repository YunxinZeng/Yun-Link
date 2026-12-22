// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.Context
import android.system.Os
import android.system.OsConstants
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONArray
import java.io.File
import java.io.IOException
import java.io.InterruptedIOException
import java.security.MessageDigest
import java.util.UUID
import java.util.concurrent.TimeUnit

/** Optional, signed-APK-pinned user-space loader. Does not install a device driver. */
internal object DockWine {
    private const val revision="11.16-bookworm-1"
    private val client by lazy {
        OkHttpClient.Builder().connectTimeout(20,TimeUnit.SECONDS)
            .readTimeout(60,TimeUnit.SECONDS).followSslRedirects(false)
            .addNetworkInterceptor { chain->
                val u=chain.request().url
                if(!u.isHttps || u.port!=443 || u.host !in setOf("deb.debian.org","github.com",
                    "release-assets.githubusercontent.com","objects.githubusercontent.com"))
                    throw IOException("下载地址不在发行源清单内")
                chain.proceed(chain.request())
            }.build()
    }
    private fun validate(f:File,n:Long,hash:String):Boolean {
        if(!f.isFile || f.length()!=n)return false
        val digest=MessageDigest.getInstance("SHA-256")
        f.inputStream().use { input->
            val buf=ByteArray(256*1024)
            while(true) {
                val len=input.read(buf)
                if(len<0)break
                digest.update(buf,0,len)
            }
        }
        return digest.digest().joinToString(""){"%02x".format(it)}==hash
    }
    private fun obtain(dir:File, url:String, bytes:Long, hash:String, cb:(Long)->Unit):File {
        require(hash.matches(Regex("[0-9a-f]{64}")) && bytes>0)
        val ready=File(dir,hash)
        if(validate(ready,bytes,hash))return ready
        val part=File(dir,"$hash.part")
        if(part.length()>=bytes)part.delete()
        val start=part.length()
        val req=Request.Builder().url(url).header("Accept-Encoding","identity").apply {
            if(start>0)header("Range","bytes=$start-")
        }.build()
        client.newCall(req).execute().use { response->
            val append=response.code==206
            if(append) check(response.header("Content-Range")=="bytes $start-${bytes-1}/$bytes"){"下载断点无效"}
            else check(response.code==200){"下载源不可用（${response.code}），请重试"}
            var count=if(append)start else 0L
            response.body.byteStream().use { input->
                java.io.FileOutputStream(part,append).use { out->
                    val buf=ByteArray(131072)
                    while(true){
                        if(Thread.currentThread().isInterrupted)throw InterruptedIOException()
                        val n=input.read(buf)
                        if(n<0)break
                        count+=n
                        check(count<=bytes){"下载超出预期大小"}
                        out.write(buf,0,n)
                        cb(count)
                    }
                }
            }
        }
        if(!validate(part,bytes,hash)){
            if(part.length()>=bytes)part.delete()
            error("兼容组件校验失败，请重新打开文件")
        }
        check(part.renameTo(ready)){"兼容组件缓存写入失败"}
        return ready
    }
    fun prepare(ctx:Context,root:File,progress:(String)->Unit) {
        val target=File(root,"opt/hangover")
        check(target.canonicalFile==File(root.canonicalFile,"opt/hangover")){"运行库位置异常"}
        if(!File(target,".yun-$revision").isFile) {
            check(root.usableSpace>6500L*1024*1024){"Windows 兼容环境首次准备需要约 6.4 GiB 可用空间"}
            val dir=File(ctx.cacheDir,"wine-pack").apply {mkdirs()}
            val items=JSONArray(ctx.assets.open("dock/wine.json").bufferedReader().use {it.readText()})
            val files=ArrayList<File>()
            var got=0L
            val total=(0 until items.length()).sumOf {items.getJSONObject(it).getLong("size")}
            var last=-1
            fun show(value:Long){
                val percent=(value*100/total).toInt()
                if(percent!=last){last=percent;progress("校验和下载 Windows 兼容组件   $percent%")}
            }
            show(0)
            for(i in 0 until items.length()){
                if(Thread.currentThread().isInterrupted)throw InterruptedIOException()
                val spec=items.getJSONObject(i)
                val size=spec.getLong("size")
                files+=obtain(dir,spec.getString("url"),size,spec.getString("sha256")){show(got+it)}
                got+=size;show(got)
            }
            val stage=File(ctx.noBackupFilesDir,".wine-"+UUID.randomUUID())
            check(stage.mkdir())
            try{
                DockWineExtract.extract(files.first(),files.drop(1),stage,progress)
                File(stage,".yun-$revision").writeText("Hangover $revision")
                target.parentFile!!.mkdirs()
                check(!target.exists() && stage.renameTo(target)){"未覆盖已有兼容目录，请检查安装状态"}
            } finally {
                if(stage.exists())discard(stage)
            }
        }
        graphics(root,ctx,"graphics")
        fun link(path:String,to:String) {
            val dest=File(root,path)
            check(dest.parentFile!!.canonicalFile==File(root.canonicalFile,path.substringBeforeLast('/')))
            if(runCatching{Os.readlink(dest.path)}.getOrNull()==to)return
            check(!dest.exists()){"兼容链接冲突，已保留原文件"}
            Os.symlink(to,dest.path)
        }
        link("lib/ld-linux-aarch64.so.1","../opt/hangover/lib/aarch64-linux-gnu/ld-linux-aarch64.so.1")
        link("usr/lib/wine","../../opt/hangover/usr/lib/wine")
        link("usr/share/wine","../../opt/hangover/usr/share/wine")
    }
    // This small dependency delta is inside the signed APK. It never replaces
    // user files or existing distro libraries. Stage writes before publication.
    fun graphics(root:File,ctx:Context,pack:String){
        val marker=File(root,".yun-$pack-v1")
        if(marker.isFile)return
        val canonical=root.canonicalFile
        java.util.zip.ZipInputStream(ctx.assets.open("dock/$pack.pack").buffered()).use { zip->
            while(true) {
                val e=zip.nextEntry?:break
                val path=e.name
                require(!e.isDirectory && !path.startsWith("/") && path.split('/').none {it.isEmpty()||it=="."||it==".."})
                require(path.startsWith("usr/") || path.startsWith("opt/hangover/usr/"))
                val out=File(root,path)
                require(out.canonicalFile==File(canonical,path))
                out.parentFile!!.mkdirs()
                val part=File.createTempFile("yun-dri-",".part",out.parentFile)
                try {
                    part.outputStream().buffered(131072).use {zip.copyTo(it,131072)}
                    Os.chmod(part.path,if("/bin/" in path)448 else 384)
                    if(out.exists()){
                        val hash=MessageDigest.getInstance("SHA-256").digest(part.readBytes()).joinToString(""){"%02x".format(it)}
                        check(validate(out,part.length(),hash)){"现有图形组件与发布版本冲突"}
                    }else check(part.renameTo(out))
                }finally{part.delete()}
            }
        }
        check(marker.createNewFile())
    }
    private fun discard(f:File) {
        if(OsConstants.S_ISDIR(Os.lstat(f.path).st_mode))f.listFiles()?.forEach{discard(it)}
        f.delete()
    }
}

