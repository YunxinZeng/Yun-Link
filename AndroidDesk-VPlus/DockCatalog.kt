// SPDX-License-Identifier: GPL-3.0-only
// Explicit, reviewed third-party downloads. No discovery endpoint or bundled APK.
@file:Suppress("DEPRECATION")

package com.limelight

import android.app.Activity
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.view.View
import android.widget.ProgressBar
import android.widget.Toast
import androidx.core.content.FileProvider
import java.io.File
import java.security.MessageDigest
import java.util.Locale
import java.util.concurrent.atomic.AtomicBoolean
import java.util.zip.ZipFile
import kotlin.concurrent.thread

internal data class DockListing(
    val id: String,
    val name: String,
    val category: String,
    val summary: String,
    val packageName: String,
    val version: String,
    val page: String,
    val url: String,
    val size: Long,
    val sha256: String,
    val versionCode: Long,
    val signer: String,
    val minSdk: Int,
    val launcher: String,
    val note: String,
    val arm64: Boolean = true,
    val legacySigner: String = signer
) {
    val source: String get() = url.substringAfter("https://").substringBefore('/')
    val sizeText: String get() = String.format(Locale.ROOT, "%.1f MiB", size / 1048576.0)
    val fileName: String get() = if (id == "droiddeck") DockRelease.FILE else "$id-$versionCode.apk"
    fun expectedSigner(sdk: Int) = if (sdk >= 28) signer else legacySigner
    fun eligible(sdk: Int, abis: Array<String>) = sdk >= minSdk && (!arm64 || "arm64-v8a" in abis)
    fun matchesPackage(name: String?, cert: String?, sdk: Int) = name == packageName && cert == expectedSigner(sdk)
}

internal object DockCatalog {
    val entries: List<DockListing> = dockCatalogEntries
    private val busy = AtomicBoolean()
    private val sdk get() = Build.VERSION.SDK_INT
    private val flags get() = if (sdk >= 28) PackageManager.GET_SIGNING_CERTIFICATES else PackageManager.GET_SIGNATURES

    private fun PackageInfo.code() = if (sdk >= 28) longVersionCode else versionCode.toLong()
    private fun PackageInfo.signer(): String? {
        val signatures = if (sdk >= 28) signingInfo?.apkContentsSigners else this.signatures
        val cert = signatures?.singleOrNull() ?: return null
        return DockRelease.hex(MessageDigest.getInstance("SHA-256").digest(cert.toByteArray()))
    }

    private fun lookup(pm: PackageManager, item: DockListing) = try {
        pm.getPackageInfo(item.packageName, flags)
    } catch (_: PackageManager.NameNotFoundException) { null }
      catch (_: SecurityException) { null }

    fun installed(activity: Activity, item: DockListing): Boolean {
        if (item !in entries) return false
        val info = lookup(activity.packageManager, item) ?: return false
        return item.matchesPackage(info.packageName, info.signer(), sdk)
    }

    fun open(activity: Activity, item: DockListing) {
        if (!installed(activity, item)) {
            install(activity, item)
            return
        }
        DockInstaller.launch(activity, item)
    }

    private fun Activity.releasePage(item: DockListing) {
        launchDockApp(Intent(Intent.ACTION_VIEW, Uri.parse(item.page)))
    }

    fun install(activity: Activity, item: DockListing): Unit = with(activity) {
        if (item !in entries) return@with
        val old = lookup(packageManager, item)
        val mismatch = old != null && !item.matchesPackage(old.packageName, old.signer(), sdk)
        val block = when {
            mismatch -> "已安装的同名应用签名不同。为保护原有数据，已停止更新。请在原安装渠道更新。"
            old != null && old.code() >= item.versionCode -> "已安装 ${old.versionName}，无需重复安装。"
            sdk < item.minSdk -> "此版本至少需要 Android API ${item.minSdk}。"
            !item.eligible(sdk, Build.SUPPORTED_ABIS) -> "此版本需要 64 位 ARM 系统。"
            else -> null
        }
        val intro = if (old == null) "" else "已安装 ${old.versionName}。\n"
        val permission = if (block == null && sdk >= 26 &&
            !runCatching { packageManager.canRequestPackageInstalls() }.getOrDefault(false))
            "系统可能要求允许 Yun Link 请求安装应用。" else ""
        val detail = block ?: intro + "从 ${item.source} 直连下载 ${item.version}（${item.sizeText}）。\n\n" +
            item.note + "\n\n" + permission + "校验安装包和签名后，由你在 Android 中确认安装。"
        val dialog = dockDialog().setTitle(item.name).setMessage(detail)
            .setNeutralButton("发布页") { _, _ -> releasePage(item) }
        if (old != null && !mismatch) dialog.setPositiveButton("打开") { _, _ -> open(this, item) }
        if (block == null) {
            if (old == null) dialog.setPositiveButton("下载安装") { _, _ -> download(this, item) }
            else dialog.setNegativeButton("下载更新") { _, _ -> download(this, item) }
        } else dialog.setNegativeButton("关闭", null)
        dialog.show()
    }

    private fun verify(pm: PackageManager, file: File, item: DockListing) {
        val apk = checkNotNull(pm.getPackageArchiveInfo(file.path, flags)) { "Android 无法验证安装包" }
        check(item.matchesPackage(apk.packageName, apk.signer(), sdk) && apk.code() == item.versionCode) {
            "包名、版本或签名不符，已停止安装"
        }
        if (sdk >= 24) check(sdk >= (apk.applicationInfo?.minSdkVersion ?: Int.MAX_VALUE)) { "请检查 Android 系统版本" }
        val compatible = ZipFile(file).use { zip ->
            val nativeAbis = zip.entries().asSequence().map { it.name }
                .filter { it.startsWith("lib/") && it.endsWith(".so") }
                .map { it.substringAfter('/').substringBefore('/') }.toSet()
            nativeAbis.isEmpty() || Build.SUPPORTED_ABIS.any { it in nativeAbis }
        }
        check(compatible) { "当前设备与安装包不兼容" }
        val old = lookup(pm, item) ?: return
        check(old.signer() == apk.signer()) { "已安装应用签名不符，已停止更新" }
        check(old.code() < apk.code()) { "已安装相同或更高版本" }
    }

    private fun download(activity: Activity, item: DockListing): Unit = with(activity) {
        if (!busy.compareAndSet(false, true)) {
            Toast.makeText(this, "请先完成或取消正在进行的下载", Toast.LENGTH_SHORT).show()
            return@with
        }
        val call = DockDownload.newCall(cacheDir, item)
        val bar = ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal)
        val progress = dockDialog().setTitle("${item.name} ${item.version}")
            .setMessage("正在检查缓存并连接 ${item.source}…").setView(bar)
            .setNegativeButton("取消", null).show()
        progress.setCanceledOnTouchOutside(false)
        progress.setOnDismissListener { call.cancel() }
        progress.window?.decorView?.addOnAttachStateChangeListener(object : View.OnAttachStateChangeListener {
            override fun onViewDetachedFromWindow(v: View) = call.cancel()
            override fun onViewAttachedToWindow(v: View) = Unit
        })
        thread(name = "YunLinkCatalogDownload") {
            val result = runCatching {
                val file = DockDownload.obtain(cacheDir, item, call) { percent ->
                    runOnUiThread {
                        if (progress.isShowing && !isDestroyed) {
                            bar.progress = percent
                            progress.setMessage(if (percent == 100) "正在校验文件和签名…" else
                                "${item.source}\n下载中  $percent%  ·  ${item.sizeText}")
                        }
                    }
                }
                verify(packageManager, file, item)
                FileProvider.getUriForFile(this, "$packageName.dock_apk", file)
            }
            busy.set(false)
            runOnUiThread {
                if (isDestroyed || isFinishing || !progress.isShowing || call.isCanceled()) return@runOnUiThread
                val foreground = progress.window?.decorView?.hasWindowFocus() == true
                progress.dismiss()
                val uri = result.getOrNull()
                if (uri == null) {
                    val message = (result.exceptionOrNull() as? IllegalStateException)?.message
                    dockDialog().setTitle("未安装 ${item.name}")
                        .setMessage(message ?: "请检查网络、${item.source} 访问及可用空间。重试时会尝试继续下载。")
                        .setPositiveButton("重试") { _, _ -> download(this, item) }
                        .setNeutralButton("发布页") { _, _ -> releasePage(item) }
                        .setNegativeButton("关闭", null).show()
                } else {
                    // Keep source permission and final confirmation in Android's system UI.
                    val intent = Intent(Intent.ACTION_INSTALL_PACKAGE)
                        .setDataAndType(uri, "application/vnd.android.package-archive")
                        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                    if (foreground) launchHere(intent)
                    else dockDialog().setTitle("${item.name} 校验通过")
                        .setMessage("继续后请在系统安装界面核对并确认。")
                        .setPositiveButton("继续安装") { _, _ -> launchHere(intent) }
                        .setNegativeButton("取消", null).show()
                }
            }
        }
    }
}

