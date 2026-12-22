// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.system.Os
import org.tukaani.xz.XZInputStream
import java.io.*

/**
 * Streaming reader for the pinned Hangover/Bookworm archives only. The caller
 * verifies every download against its lock and owns a new, private staging
 * directory. Never run maintainer scripts or merge into a live Linux root.
 */
internal object DockWineExtract {
    private const val MIB = 1024L * 1024L
    private val bundles = setOf(
        "hangover-wine_11.16~bookworm_arm64.deb",
        "hangover-libwow64fex_11.16_arm64.deb",
        "hangover-libarm64ecfex_11.16_arm64.deb",
        "hangover-wowbox64_11.16_arm64.deb"
    )
    private val prefixes = listOf(
        "usr/lib/wine/", "usr/share/wine/", "lib/aarch64-linux-gnu/",
        "usr/lib/aarch64-linux-gnu/", "usr/share/fonts/", "usr/share/fontconfig/",
        "usr/share/X11/", "usr/share/alsa/", "usr/share/glvnd/",
        "usr/share/libdrm/", "usr/share/drirc.d/"
    )
    private val required = listOf(
        "usr/bin/wine", "usr/bin/wineserver", "usr/lib/wine/aarch64-unix/ntdll.so",
        "usr/lib/wine/aarch64-unix/winex11.so", "usr/lib/wine/aarch64-windows/ntdll.dll",
        "usr/lib/wine/i386-windows/ntdll.dll", "usr/lib/wine/aarch64-windows/libarm64ecfex.dll",
        "usr/lib/wine/aarch64-windows/libwow64fex.dll", "usr/lib/wine/aarch64-windows/wowbox64.dll",
        "usr/share/wine/wine.inf", "lib/aarch64-linux-gnu/ld-linux-aarch64.so.1",
        "lib/aarch64-linux-gnu/libc.so.6", "usr/lib/aarch64-linux-gnu/libX11.so.6",
        "usr/lib/aarch64-linux-gnu/libfontconfig.so.1", "usr/lib/aarch64-linux-gnu/libGL.so.1",
        "usr/lib/aarch64-linux-gnu/dri/swrast_dri.so"
    )

    fun extract(hangoverTar: File, debs: List<File>, target: File, progress: (String) -> Unit) {
        val root = target.canonicalFile
        require(target.isDirectory && target.list()?.isEmpty() == true &&
            root == File(target.absoluteFile.parentFile!!.canonicalFile,target.name)) {
            "兼容环境需要独立的空目录"
        }
        val writer = Stage(root, progress)
        progress("正在展开 Hangover 与 FEX…")
        val missing = bundles.toMutableSet()
        hangoverTar.inputStream().buffered(131072).use { tar ->
            writer.tar(tar) { item, body ->
                if (missing.remove(item.path)) {
                    require(item.kind == '0')
                    writer.deb(body, wine = true)
                } else {
                    // DXVK is a separate archive, not part of this WineD3D installation.
                    require(item.path == "dxvk-v2.7.1.tar.gz" && item.kind == '0') { "兼容包内容与版本不符" }
                }
            }
        }
        check(missing.isEmpty()) { "缺少 Hangover 或模拟器组件" }
        for ((index, file) in debs.withIndex()) {
            if (index % 5 == 0 || index == debs.lastIndex) progress("正在展开运行库  ·  ${index+1}/${debs.size}")
            file.inputStream().buffered(131072).use { writer.deb(it, wine = false) }
        }
        progress("正在核对兼容环境…")
        writer.finish()
    }

    private data class Item(val path:String, val kind:Char, val link:String, val executable:Boolean)

    /** Bound an ar member or tar payload. No nested decoder may consume its neighbour. */
    private class Part(val input:InputStream, var left:Long) : InputStream() {
        override fun read(): Int {
            if (left == 0L) return -1
            val b = input.read()
            if (b < 0) throw EOFException("归档意外中断")
            left--
            return b
        }
        override fun read(b:ByteArray, off:Int, len:Int): Int {
            if (len == 0) return 0
            if (left == 0L) return -1
            val n = input.read(b,off,minOf(len.toLong(),left).toInt())
            if (n <= 0) throw EOFException("归档意外中断")
            left -= n.toLong()
            return n
        }
    }

    private class Stage(val root:File, val progress:(String)->Unit) {
        private val buffer = ByteArray(128*1024)
        private val files = HashSet<String>()
        private val links = LinkedHashMap<String,String>()
        private var written = 0L
        private var next = 96*MIB
        private var entries = 0
        private var expanded = 0L

        private fun transfer(src:InputStream, dest:OutputStream?=null) {
            while (true) {
                if (Thread.currentThread().isInterrupted) throw InterruptedIOException("已停止展开")
                val n = src.read(buffer)
                if (n < 0) return
                if (dest != null) {
                    dest.write(buffer,0,n)
                    written += n
                    if(written>=next) {
                        progress("正在展开 Windows 兼容环境  ·  ${written/MIB} MiB")
                        next=written+96*MIB
                    }
                }
            }
        }

        private fun ByteArray.field(index:Int,len:Int) =
            String(this,index,len,Charsets.US_ASCII).substringBefore('\u0000').trimEnd(' ')

        fun deb(input:InputStream, wine:Boolean) {
            val ar=DataInputStream(input)
            val magic=ByteArray(8).also { ar.readFully(it) }
            require(magic.contentEquals("!<arch>\n".toByteArray())) { "不是 Debian 软件包" }
            val header=ByteArray(60)
            for (expected in listOf("debian-binary","control.tar.xz","data.tar.xz")) {
                ar.readFully(header)
                val size=header.field(48,10).trim().toLong()
                val member=header.field(0,16).removeSuffix("/")
                require((member==expected || expected=="control.tar.xz" && member=="control.tar.gz") &&
                    header.field(58,2)=="`\n" && size in 1..320*MIB) { "不支持此 Debian 包格式" }
                val part=Part(ar,size)
                when (expected) {
                    "debian-binary" -> require(size==4L && part.readBytes().contentEquals("2.0\n".toByteArray()))
                    "control.tar.xz" -> transfer(part)
                    else -> XZInputStream(part,96*1024).buffered(128*1024).use { data ->
                        tar(data) { entry, payload -> store(entry,payload,wine) }
                    }
                }
                check(part.left==0L)
                if (size%2==1L) require(ar.read()==10)
            }
            check(ar.read()==-1) { "Debian 包包含额外数据" }
        }

        // All verified inputs use plain 512-byte ustar/GNU headers, no pax,
        // sparse or long-name extensions. Reject unknown formats explicitly.
        fun tar(input:InputStream, visitor:(Item,Part)->Unit) {
            val tar=DataInputStream(input)
            val header=ByteArray(512)
            while (true) {
                tar.readFully(header)
                if (header.all { it==0.toByte() }) {
                    tar.readFully(header)
                    require(header.all { it==0.toByte() })
                    // Read through the XZ footer to verify the stream checksum.
                    var pad=0
                    while (true) {
                        val n=tar.read(buffer)
                        if(n<0)return
                        pad+=n
                        require(pad<=1024*1024 && (0 until n).all { buffer[it]==0.toByte() })
                    }
                }
                val sum=header.indices.sumOf { if (it in 148..155) 32 else header[it].toInt() and 255 }
                val kind=header[156].toInt().toChar()
                require(header.field(257,6)=="ustar" && header.field(148,8).trim().toInt(8)==sum &&
                    kind in "0125" && ++entries<=30000) { "tar 文件头无效" }
                val name=header.field(0,100)
                val path=if(name=="./" && kind=='5') "" else clean(name)
                val size=header.field(124,12).trim().toLong(8)
                require(size in 0..320*MIB && (kind=='0' || size==0L))
                expanded+=size
                require(expanded<=4096*MIB) { "归档内容超出限制" }
                val executable=header.field(100,8).trim().toInt(8) and 64 != 0
                val part=Part(tar,size)
                if(kind!='5') visitor(Item(path,kind,header.field(157,100),executable),part)
                transfer(part)
                transfer(Part(tar,(512L-size%512L)%512L))
            }
        }

        private fun clean(raw:String):String {
            val path=raw.removePrefix("./").removeSuffix("/")
            require(path.isNotEmpty() && path.all { it in '!'..'~' && it!='\\' && it!=':' } &&
                path.split('/').none { it.isEmpty() || it=="." || it==".." }) { "拒绝不安全的归档路径" }
            return path
        }

        private fun inside(path:String):File {
            val file=File(root,path)
            require(file.canonicalFile==file && file.path.startsWith(root.path+File.separator)) {
                "目标路径包含链接或指向应用安装目录外"
            }
            return file
        }

        private fun store(item:Item, data:Part, wine:Boolean) {
            val path=item.path
            val license=path.startsWith("usr/share/doc/") && path.endsWith("/copyright")
            if (!license && !(wine && path.startsWith("usr/bin/")) &&
                path!="lib/ld-linux-aarch64.so.1" && prefixes.none { path.startsWith(it) }) return

            require(path !in links && path !in files) { "兼容包内有重名文件" }
            val f=inside(path)
            val dir=f.parentFile!!
            check(dir.isDirectory || dir.mkdirs()) { "无法创建兼容环境目录，请检查空间" }
            if (item.kind=='0') {
                check(f.createNewFile()) { "安装目录内存在同名文件" }
                f.outputStream().use { transfer(data,it) }
                // Owner rw(x) only, irrespective of any archive uid, gid or special bits.
                Os.chmod(f.path,if(item.executable) 448 else 384)
                files.add(path)
            } else {
                // Tar hard link targets are archive-root relative. All symlink
                // targets in the selected runtime trees are child paths or siblings.
                val dest=clean(item.link)
                links[path]=if(item.kind=='1') dest else path.substringBeforeLast('/')+"/"+dest
            }
        }

        fun finish() {
            // Resolve chains against our inventory, never against host files.
            // Materialize only relative links, AFTER every regular file is closed.
            val plan=links.map { (path,ref) ->
                val f=inside(path)
                require(!f.exists())
                var target=ref
                var hops=0
                while(target !in files) {
                    require(++hops<=16) { "归档存在循环链接" }
                    target=requireNotNull(links[target]) { "归档缺少链接目标" }
                }
                val relative=inside(target).relativeTo(f.parentFile!!).invariantSeparatorsPath
                require(relative.isNotEmpty() && ".." !in relative.split('/'))
                f to relative
            }
            check(required.all { it in files || it in links }) { "缺少 Wine 或图形运行库" }
            for ((file,relative) in plan) Os.symlink(relative,file.path)
        }
    }
}

