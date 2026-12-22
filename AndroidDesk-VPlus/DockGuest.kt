// SPDX-License-Identifier: GPL-3.0-only
// Local x86 guest. Never give the WebView a file/content URI, a JS bridge or a network relay.
package com.limelight

import android.annotation.SuppressLint
import android.app.AlertDialog
import android.content.Intent
import android.graphics.Color
import android.graphics.Typeface
import android.os.Build
import android.os.Bundle
import android.os.ParcelFileDescriptor
import android.text.InputFilter
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.webkit.RenderProcessGoneDetail
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import org.json.JSONObject
import java.io.ByteArrayInputStream
import java.io.Closeable
import java.io.IOException
import java.io.InputStream
import java.nio.ByteBuffer
import java.util.concurrent.Executors

class DockGuest : DockPage() {
    private val io = Executors.newSingleThreadExecutor()
    private var guest: WebView? = null
    private var media: DockDisk? = null
    private var ram = 256

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        immersiveDock()
        window.statusBarColor = Color.TRANSPARENT
        ram = state?.getInt("ram", 256) ?: 256
        when {
            state?.getBoolean("live") == true ->
                interrupted("Android 已回收上次会话，不能恢复内存中的改动。")
            intent.data?.scheme=="content" -> onActivityResult(
                if(intent.getBooleanExtra("iso",false))ISO else HDD, RESULT_OK,intent)
            intent.getBooleanExtra("custom", false) -> chooseDisk()
            else -> startGuest(null)
        }
    }

    override fun onSaveInstanceState(out: Bundle) {
        out.putInt("ram", ram)
        out.putBoolean("live", guest != null)
        super.onSaveInstanceState(out)
    }

    private fun showPage(child: View, light: Boolean = true) {
        if (Build.VERSION.SDK_INT >= 23) {
            window.decorView.systemUiVisibility = if (light) View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR else 0
        }
        child.setOnApplyWindowInsetsListener { v, i ->
            v.setPadding(i.systemWindowInsetLeft, i.systemWindowInsetTop,
                i.systemWindowInsetRight, i.systemWindowInsetBottom)
            i
        }
        showDock(child)
        child.requestApplyInsets()
    }

    private fun page(): LinearLayout {
        val scroll = ScrollView(this).apply { setBackgroundColor(Color.parseColor("#F1F5FC")) }
        val panel = pageColumn(if (wide) 28 else 16, 680)
        scroll.addView(panel, FrameLayout.LayoutParams(-1, -2, Gravity.CENTER_HORIZONTAL))
        showPage(scroll)
        return panel
    }

    private fun chooseDisk(message: String? = null) {
        val panel = page()
        panel.action("‹  返回桌面", gap = 0) { finish() }
        panel.label("自定义虚拟机", 26, ink, true, 24)
        panel.label("选择本机的 32 位 x86 启动盘。镜像按需只读，改动仅在本次会话中保留。", 15, muted, gap = 8)
        if (message != null) panel.label(message, 15, "#A5312A", true, 16)
        val card = col(18).apply { background = box(white) }
        panel.add(card, 18)
        card.label("启动设置", 18, ink, true)
        card.action("内存   $ram MiB") {
            val sizes = listOf(64, 128, 256, 512)
            dockDialog().setTitle("虚拟机内存")
                .setSingleChoiceItems(sizes.map { "$it MiB" }.toTypedArray(), sizes.indexOf(ram)) { d, i ->
                    ram = sizes[i]
                    d.dismiss()
                    chooseDisk()
                }.setNegativeButton("取消", null).show()
        }
        card.action("选择 ISO 光盘并启动", true) { pick(ISO) }
        card.action("选择 RAW 硬盘并启动") { pick(HDD) }
        panel.label("兼容范围", 18, ink, true, 24)
        panel.label("使用 SeaBIOS 启动，适合轻量 Linux 或 DOS。需要支持随机读取的本地文件。请先解压压缩包，不支持 ARM、64 位、UEFI 专用镜像、macOS 或 QCOW2。", 15, muted, gap = 8)
        panel.label("只使用可信镜像。虚拟机不接入网络，不共享安卓文件夹。退出或系统回收后不会保存文件与安装结果。", 15, muted, gap = 12)
        panel.action("查看开源许可") { licenses() }
    }

    private fun pick(kind: Int) {
        val pick = Intent(Intent.ACTION_OPEN_DOCUMENT).apply {
            addCategory(Intent.CATEGORY_OPENABLE)
            type = "*/*"
            putExtra(Intent.EXTRA_LOCAL_ONLY, true)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        try {
            startActivityForResult(pick, kind)
        } catch (_: RuntimeException) {
            chooseDisk("无法打开系统文件选择器，请启用系统文件应用后重试。")
        }
    }

    override fun onActivityResult(code: Int, result: Int, data: Intent?) {
        super.onActivityResult(code, result, data)
        if (code != ISO && code != HDD || result != RESULT_OK) return
        val uri = data?.data ?: return
        if (uri.scheme != "content") {
            chooseDisk("请通过系统选择器选择本机镜像。")
            return
        }
        page().label("正在读取启动盘…", 18, ink, true, 20)
        io.execute {
            val disk = runCatching {
                val fd = requireNotNull(contentResolver.openFileDescriptor(uri, "r"))
                DockDisk.open(fd, code == ISO)
            }.getOrNull()
            runOnUiThread {
                when {
                    isDestroyed || isFinishing -> disk?.close()
                    disk != null -> startGuest(disk)
                    else -> chooseDisk(if (code == ISO)
                        "无法读取 ISO 9660 光盘，请核对镜像格式并将文件保存到本机。"
                    else "未找到可读的 RAW 硬盘启动扇区，请核对镜像格式并将文件保存到本机。")
                }
            }
        }
    }

    @SuppressLint("SetJavaScriptEnabled")
    private fun startGuest(disk: DockDisk?) {
        media = disk
        val w = runCatching { WebView(this) }.getOrNull()
        if (w == null) {
            releaseGuest()
            interrupted("无法初始化虚拟机。请启用并更新 Android System WebView。")
            return
        }
        guest = w
        val memory = if (disk == null) 192 else ram
        val root = col().apply { setBackgroundColor(Color.parseColor("#101C30")) }
        val title = if (disk == null) "Tiny Core Linux" else "x86  " + if (disk.iso) "ISO" else "RAW"
        root.add(fullScreenBar(toolbar("$title  ·  $memory MiB")), 0)
        root.addView(w, LinearLayout.LayoutParams(-1, 0, 1f))
        w.setBackgroundColor(Color.BLACK)
        w.isLongClickable = false
        w.setOnLongClickListener { true }
        w.keepScreenOn = true
        w.settings.apply {
            javaScriptEnabled = true
            allowFileAccess = false
            allowContentAccess = false
            cacheMode = WebSettings.LOAD_NO_CACHE
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            setSupportMultipleWindows(false)
            javaScriptCanOpenWindowsAutomatically = false
        }
        w.webViewClient = object : WebViewClient() {
            override fun shouldOverrideUrlLoading(view: WebView, url: String) = true
            override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): WebResourceResponse {
                return try {
                    localResponse(request, disk)
                } catch (_: Exception) {
                    view.post {
                        if (guest === view && !isFinishing) view.evaluateJavascript("window.fail && fail()", null)
                    }
                    denied()
                }
            }

            override fun onRenderProcessGone(view: WebView, detail: RenderProcessGoneDetail): Boolean {
                if (guest === view) {
                    releaseGuest()
                    if (!isFinishing) interrupted("虚拟机进程已退出。请尝试减少内存或换用兼容的镜像。")
                }
                return true
            }
        }
        showPage(root, false)
        w.requestFocus()
        val mode = when { disk == null -> "tiny"; disk.iso -> "cdrom"; else -> "hda" }
        w.loadUrl(ORIGIN + "index.html?mode=$mode&ram=$memory&size=" + (disk?.size ?: 0))
    }

    private fun localResponse(request: WebResourceRequest, disk: DockDisk?): WebResourceResponse {
        val url = request.url.toString()
        if (request.method != "GET" || !url.startsWith(ORIGIN)) return denied()
        val name = url.removePrefix(ORIGIN).substringBefore('?')
        if (name == "disk" && disk != null) {
            val range = request.requestHeaders.entries.firstOrNull { it.key.equals("range", true) }?.value
            return disk.response(range)
        }
        val mime = when (name) {
            "index.html" -> "text/html"
            "guest.js", "libv86.js" -> "text/javascript"
            "v86.wasm", "v86-fallback.wasm" -> "application/wasm"
            "seabios.bin", "vgabios.bin", "tiny.iso" -> "application/octet-stream"
            else -> return denied()
        }
        val encoding = if (mime.startsWith("text/")) "UTF-8" else null
        return WebResourceResponse(mime, encoding, 200, "OK", mapOf(
            "Cache-Control" to "no-store", "X-Content-Type-Options" to "nosniff"
        ), assets.open("dockguest/$name"))
    }

    private fun denied() = WebResourceResponse("text/plain", "UTF-8", 403, "Forbidden",
        emptyMap(), ByteArrayInputStream(ByteArray(0)))
    private fun toolbar(title: String): HorizontalScrollView {
        val row = LinearLayout(this).apply { gravity = Gravity.CENTER_VERTICAL }
        fun button(label: String, action: () -> Unit) {
            val t = TextView(this).apply {
                text = label
                isFocusable = true
                gravity = Gravity.CENTER
                textSize = 14f
                minHeight = px(48)
                minWidth = px(48)
                setTextColor(Color.WHITE)
                setPadding(px(12), px(6), px(12), px(6))
                val attrs = obtainStyledAttributes(intArrayOf(android.R.attr.selectableItemBackground))
                background = attrs.getDrawable(0)
                attrs.recycle()
                setOnClickListener { action() }
            }
            row.addView(t)
        }
        button("‹  退出") { onBackPressed() }
        if (media == null) button("终端") {
            guest?.requestFocus()
            guest?.evaluateJavascript("typeof terminal === 'function' && terminal()") {
                if (it != "true") toast("请等 Tiny Core 图形桌面底部出现图标后再打开终端。")
            }
        }
        button("输入") { textInput() }
        button("回车") { js("keys([13])") }
        button("右键") { js("clickMouse(2)") }
        button("帮助") { help() }
        button("Esc") { js("keys([27])") }
        button("Tab") { js("keys([9])") }
        button("退格") { js("keys([8])") }
        for ((name, code) in listOf("←" to 37, "↑" to 38, "↓" to 40, "→" to 39)) {
            button(name) { js("keys([$code])") }
        }
        button("Ctrl+C") { js("vm.keyboard_send_scancodes([29,46,174,157])") }
        button("Alt+Tab") { js("vm.keyboard_send_scancodes([56,15,143,184])") }
        row.addView(TextView(this).apply {
            text = "$title   ·   离线临时会话"
            textSize = 13f
            setPadding(px(14), 0, px(14), 0)
            setTextColor(Color.parseColor("#B3C8E0"))
        })
        return HorizontalScrollView(this).apply { addView(row); isHorizontalScrollBarEnabled = false }
    }

    private fun js(code: String) {
        guest?.run {
            requestFocus()
            evaluateJavascript("if (typeof vm !== 'undefined' && vm && vm.is_running()) { $code; }", null)
        }
    }

    internal override fun insertText(value:String):Boolean {
        if(guest==null || inputTarget()==null || value.length>256 || value.any { it.code !in 32..126 })return false
        js("sendText(" + JSONObject.quote(value) + ",false)")
        return true
    }
    private fun textInput() {
        val entry = EditText(this).apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
            setSingleLine()
            filters = arrayOf(InputFilter.LengthFilter(256))
            typeface = Typeface.MONOSPACE
            hint = "美式键盘，最多 256 个字符"
        }
        val dialog = dockDialog().setTitle("发送到虚拟机").setView(entry)
            .setMessage("请先在虚拟机内选中输入位置。只支持英文、数字与常用半角符号。")
            .setNegativeButton("取消", null)
            .setNeutralButton("发送", null)
            .setPositiveButton("发送并回车", null)
            .create()
        dialog.setOnShowListener {
            for (button in listOf(AlertDialog.BUTTON_NEUTRAL, AlertDialog.BUTTON_POSITIVE)) {
                dialog.getButton(button).setOnClickListener {
                    val s = entry.text.toString()
                    if (s.any { it.code !in 32..126 }) {
                        entry.error = "请改用英文、数字或半角符号"
                    } else {
                        dialog.dismiss()
                        js("sendText(" + JSONObject.quote(s) + "," + (button == AlertDialog.BUTTON_POSITIVE) + ")")
                    }
                }
            }
            entry.requestFocus()
        }
        dialog.show()
    }

    private fun help() {
        val instructions = if (media == null) {
            "Tiny Core Linux 11 将自动引导到图形桌面，请等待底部图标出现。在桌面上点工具栏的「终端」，或把指针移到最后一个黑色小屏幕上再轻点。\n\n"
        } else ""
        dockDialog().setTitle("操作虚拟机")
            .setMessage(instructions + "用手指滑动移动指针，轻点在指针处单击。可外接键鼠。左右滑动工具栏可找到方向键和快捷键。\n\n虚拟机仅在本机离线运行，原盘只读。退出或进程被系统回收会丢失所有修改。")
            .setNeutralButton("开源许可") { _, _ -> licenses() }
            .setPositiveButton("知道了", null).show()
    }

    private fun licenses() {
        val notice = assets.open("dockguest/notices.txt").bufferedReader().use { it.readText() }
        dockDialog().setTitle("开源许可与来源").setMessage(notice)
            .setPositiveButton("关闭", null).show()
    }

    private fun interrupted(message: String) {
        val panel = page()
        panel.label(message, 17, ink, true, 16)
        panel.action("重新启动", true) {
            if (intent.getBooleanExtra("custom", false)) chooseDisk() else startGuest(null)
        }
        panel.action("返回桌面") { finish() }
    }

    override fun onBackPressed() {
        if(isFinishing || isDestroyed || handleNativeBack()) return
        if (guest == null) return finish()
        dockDialog().setTitle("关闭虚拟机？")
            .setMessage("原始镜像保持不变。本次会话的改动将全部丢失。")
            .setNegativeButton("继续使用", null)
            .setPositiveButton("退出") { _, _ -> finish() }.show()
    }

    private fun releaseGuest() {
        guest?.run {
            (parent as? ViewGroup)?.removeView(this)
            destroy()
        }
        guest = null
        media?.close()
        media = null
    }

    override fun onStop() { guest?.onPause(); super.onStop() }
    override fun onStart() { super.onStart(); guest?.onResume() }
    override fun onDestroy() {
        releaseGuest()
        io.shutdownNow()
        super.onDestroy()
    }

    private companion object {
        const val ISO = 741
        const val HDD = 742
        const val ORIGIN = "https://appassets.androidplatform.net/dockguest/"
    }
}

/** One user-selected file descriptor. Read-only, random access, no persistent grants.
 * v86 uses Range for large disks and keeps changed blocks in its in-memory cache. */
private class DockDisk private constructor(
    val iso: Boolean,
    val size: Long,
    private val input: ParcelFileDescriptor.AutoCloseInputStream
) : Closeable {
    companion object {
        fun open(fd: ParcelFileDescriptor, iso: Boolean): DockDisk {
            val stream = ParcelFileDescriptor.AutoCloseInputStream(fd)
            try {
                val size = stream.channel.size()
                require(size >= 512 && size % (if (iso) 2048 else 512) == 0L)
                val marker = if (iso) "CD001".toByteArray() else byteArrayOf(0x55, 0xAA.toByte())
                val bytes = ByteBuffer.allocate(marker.size)
                require(stream.channel.read(bytes, if (iso) 32769L else 510L) == marker.size)
                require(bytes.array().contentEquals(marker))
                return DockDisk(iso, size, stream)
            } catch (e: Exception) {
                stream.close()
                throw e
            }
        }
    }

    fun response(range: String?): WebResourceResponse {
        val pos: Long
        val end: Long
        if (range != null) {
            val match = requireNotNull(Regex("bytes=([0-9]+)-([0-9]+)").matchEntire(range))
            pos = match.groupValues[1].toLong()
            end = match.groupValues[2].toLong()
            require(pos <= end && end < size)
        } else {
            require(size <= 32L * 1024 * 1024)
            pos = 0
            end = size - 1
        }
        val headers = mutableMapOf(
            "Cache-Control" to "no-store",
            "Accept-Ranges" to "bytes",
            "Content-Length" to (end - pos + 1).toString(),
            "X-Content-Type-Options" to "nosniff"
        )
        if (range != null) headers["Content-Range"] = "bytes $pos-$end/$size"
        val part = object : InputStream() {
            private var next = pos
            override fun read(): Int {
                val b = ByteArray(1)
                return if (read(b, 0, 1) < 0) -1 else b[0].toInt() and 255
            }
            override fun read(dst: ByteArray, off: Int, len: Int): Int {
                if (len == 0) return 0
                if (next > end) return -1
                val count = minOf(len.toLong(), end - next + 1).toInt()
                val n = input.channel.read(ByteBuffer.wrap(dst, off, count), next)
                if (n <= 0) throw IOException("Cannot read disk")
                next += n
                return n
            }
        }
        return WebResourceResponse("application/octet-stream", null,
            if (range == null) 200 else 206, if (range == null) "OK" else "Partial Content", headers, part)
    }

    override fun close() { runCatching { input.close() } }
}

