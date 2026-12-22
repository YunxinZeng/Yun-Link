// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.app.Activity
import android.content.ComponentName
import android.content.Intent
import androidx.core.content.FileProvider
import okhttp3.Call
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import java.util.concurrent.TimeUnit

class DockApkProvider : FileProvider()

// This is a link to an upstream project, never an embedded APK. Keep the old
// launcher and verification contract wired to the same pinned catalog entry.
internal object DockInstaller {
    const val PACKAGE = "com.droiddeck.launcher"

    fun launch(activity: Activity, item: DockListing) = with(activity) {
        // ZUI may suppress launcher discovery even for a signed, visible package.
        val intent = runCatching { packageManager.getLaunchIntentForPackage(item.packageName) }.getOrNull()
            ?: Intent.makeMainActivity(ComponentName(item.packageName, item.launcher))
        launchDockApp(intent)
    }

    fun show(activity: Activity) = DockCatalog.open(activity, DockCatalog.entries.single { it.id == "droiddeck" })
}

internal object DockRelease {
    const val VERSION = "0.8.0085"
    const val CODE = 22L
    const val BYTES = 111581020L
    const val PAGE = "https://github.com/Droid-Deck/DroidDeck/releases"
    const val FILE = "DroidDeck-$VERSION.apk"
    const val URL = "$PAGE/download/$VERSION/$FILE"
    const val HASH = "7bf00c4b61d59dd064e8dc4fc95e0e7c1f5f247d87694dca6154bbf014d65b42"
    const val SIGNER = "b241ea7d77822d39b89d3227e06f3ecf62adec6cbfd38ad06196787991b5d3f0"
    // Public v2 key visible to Android 8. It is not a trust anchor. Always
    // require the immutable standard APK's SHA-256 before requesting install.
    const val V2 = "a40da80a59d170caa950cf15c18c454d47a39b26989d8b640ecd745ba71bf5dc"
    private val item get() = DockCatalog.entries.single { it.id == "droiddeck" }

    fun eligible(sdk: Int, abis: Array<String>) = item.eligible(sdk, abis)
    fun verifiedIdentity(name: String?, version: Long, signer: String?, sdk: Int) =
        version == CODE && item.matchesPackage(name, signer, sdk)
    fun allowed(host: String, https: Boolean, port: Int) = DockDownload.allowed(item, host, https, port)
    fun matches(file: File) = DockDownload.matches(item, file)
    fun hex(bytes: ByteArray) = bytes.joinToString("") { "%02x".format(it) }
}

internal object DockDownload {
    fun allowed(item: DockListing, host: String, https: Boolean, port: Int) =
        https && port == 443 && (host == item.source ||
            (item.source == "github.com" && host == "release-assets.githubusercontent.com"))

    private val client by lazy {
        OkHttpClient.Builder().followSslRedirects(false)
            .connectTimeout(15, TimeUnit.SECONDS).readTimeout(45, TimeUnit.SECONDS)
            .addNetworkInterceptor { chain ->
                val request = chain.request()
                val item = request.tag(DockListing::class.java) ?: throw IOException("Unknown catalog item")
                val url = request.url
                if (!allowed(item, url.host, url.isHttps, url.port)) throw IOException("Unexpected redirect")
                chain.proceed(request)
            }.build()
    }

    private fun partial(cache: File, item: DockListing) = File(cache, "dock-apk/${item.fileName}.part")

    fun newCall(cache: File, item: DockListing): Call {
        require(item in DockCatalog.entries)
        val request = Request.Builder().tag(DockListing::class.java, item)
            .url(item.url).header("Accept-Encoding", "identity")
        val offset = partial(cache, item).length()
        if (offset in 1 until item.size) request.header("Range", "bytes=$offset-")
        return client.newCall(request.build())
    }

    fun matches(item: DockListing, file: File): Boolean {
        if (file.length() != item.size) return false
        val digest = MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input ->
            val buffer = ByteArray(65536)
            while (true) {
                val n = input.read(buffer)
                if (n < 0) break
                digest.update(buffer, 0, n)
            }
        }
        return DockRelease.hex(digest.digest()) == item.sha256
    }

    // Only ready/ is exposed by the provider. Keep an interrupted transfer
    // private for a retry, but clear explicit cancellations and invalid data.
    fun obtain(cache: File, item: DockListing, call: Call, progress: (Int) -> Unit): File {
        val dir = File(cache, "dock-apk/ready")
        check(dir.mkdirs() || dir.isDirectory) { "无法创建缓存目录" }
        val ready = File(dir, item.fileName)
        if (matches(item, ready)) return ready
        check(!ready.exists() || ready.delete()) { "请清理 Yun Link 的应用缓存后重试" }
        val part = partial(cache, item)
        try {
            call.execute().use { response ->
                val offset = if (response.code == 206) part.length() else 0L
                if (response.code == 206) {
                    check(offset in 1 until item.size &&
                        response.header("Content-Range") == "bytes $offset-${item.size - 1}/${item.size}") {
                        "断点与来源文件不一致，请重新下载"
                    }
                } else check(response.code == 200) { "${item.source} 暂时无法下载（HTTP ${response.code}）" }
                val length = response.body.contentLength()
                check(length == -1L || length == item.size - offset) { "安装包大小不符，已停止下载" }
                check(dir.usableSpace + part.length() >= item.size) { "存储空间不足，请腾出 ${item.sizeText} 以上空间后重试" }
                response.body.byteStream().use { input ->
                    java.io.FileOutputStream(part, offset > 0).use { out ->
                        val buffer = ByteArray(65536)
                        var count = offset
                        var lastPercent = -1
                        while (true) {
                            val n = input.read(buffer)
                            if (n < 0) break
                            count += n
                            check(count <= item.size) { "安装包超出预期大小" }
                            out.write(buffer, 0, n)
                            val percent = (count * 100 / item.size).toInt()
                            if (percent != lastPercent) progress(percent)
                            lastPercent = percent
                        }
                    }
                }
            }
            check(matches(item, part)) { "文件不完整或 SHA-256 不符，已丢弃" }
            check(!call.isCanceled() && part.renameTo(ready)) { "无法保存已校验的安装包" }
            return ready
        } catch (e: IOException) {
            if (call.isCanceled() || part.length() >= item.size) part.delete()
            throw e
        } catch (e: RuntimeException) {
            part.delete()
            throw e
        }
    }
}

