// SPDX-License-Identifier: GPL-3.0-only
@file:Suppress("DEPRECATION")
package com.limelight

import android.bluetooth.BluetoothAdapter
import android.bluetooth.BluetoothManager
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.StateListDrawable
import android.media.AudioManager
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.wifi.WifiManager
import android.os.BatteryManager
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.telephony.TelephonyManager
import android.text.format.DateFormat
import android.view.PointerIcon
import android.widget.LinearLayout
import java.util.concurrent.Executors
import kotlin.math.roundToInt

/** Single focus target for mouse, touch and keyboard. No SSID, address, carrier
 * identity, paired-device names or permission requests are needed here. */
internal class DockStatus(context: Context, val onDetails: (String) -> Unit) : LinearLayout(context) {
    private companion object {
        val worker = Executors.newSingleThreadExecutor { Thread(it, "YunLinkStatus").apply { isDaemon = true } }
        val main = Handler(Looper.getMainLooper())
        val ink = Color.rgb(28, 48, 75)
        val muted = Color.rgb(86, 108, 136)
        val faint = Color.rgb(161, 178, 199)
        val blue = Color.rgb(17, 98, 196)
        val green = Color.rgb(17, 131, 93)
        val red = Color.rgb(187, 54, 56)
    }

    private data class Snapshot(
        val wifi: Boolean?, val rssi: Int?, val cellular: Boolean?, val radio: String,
        val bars: Int?, val volume: Int?, val bluetooth: Int?, val battery: Int?,
        val charging: Boolean, val time: String, val date: String, val details: String
    )

    private val app = context.applicationContext ?: context
    private val density = resources.displayMetrics.density
    private val medium = Typeface.create("sans-serif-medium", Typeface.NORMAL)
    private val p = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val path = Path()
    private var snapshot: Snapshot? = null
    private var generation = 0
    private val update = Runnable { sample(false) }

    init {
        setWillNotDraw(false)
        isFocusable = true
        contentDescription = "查看网络、声音、蓝牙、电量和时间"
        if (Build.VERSION.SDK_INT >= 24) pointerIcon = PointerIcon.getSystemIcon(context, PointerIcon.TYPE_HAND)
        fun box(tint: Int) = GradientDrawable().apply { setColor(tint); cornerRadius = 9 * density }
        background = StateListDrawable().apply {
            addState(intArrayOf(android.R.attr.state_pressed), box(0x403E80C8))
            addState(intArrayOf(android.R.attr.state_focused), box(0x30639FE8))
            addState(intArrayOf(android.R.attr.state_hovered), box(0xD9FFFFFF.toInt()))
            addState(intArrayOf(), box(Color.TRANSPARENT))
        }
        setOnClickListener { sample(true) }
    }

    override fun onAttachedToWindow() {
        super.onAttachedToWindow()
        sample(false)
    }

    override fun onDetachedFromWindow() {
        generation++
        main.removeCallbacks(update)
        super.onDetachedFromWindow()
    }

    private fun sample(show: Boolean) {
        val seq = generation
        worker.execute {
            val next = readState()
            main.post {
                if (generation != seq || !isAttachedToWindow) return@post
                if (next != snapshot) {
                    snapshot = next
                    contentDescription = next.details
                    invalidate()
                }
                if (show) onDetails(next.details)
                else main.postDelayed(update, 1500)
            }
        }
    }

    private inline fun <T> read(block: () -> T): T? =
        try { block() } catch (_: RuntimeException) { null }

    private fun readState(): Snapshot {
        val networks = read {
            val cm = app.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
            cm.allNetworks.mapNotNull { cm.getNetworkCapabilities(it) }
        }
        val wlan = networks?.any { it.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) }
        val wifi = read { app.getSystemService(Context.WIFI_SERVICE) as WifiManager }
        val rssi = if (wlan == true) read { wifi?.connectionInfo?.rssi }?.takeIf { it in -126..-1 } else null
        val wifiText = when {
            wlan == true -> "已连接" + (rssi?.let { "  ·  $it dBm" } ?: "")
            read { wifi?.isWifiEnabled } == false -> "已关闭"
            wlan == false -> "未连接"
            else -> "状态不可用"
        }
        val hasCell = read {
            val feature = if (Build.VERSION.SDK_INT >= 33) PackageManager.FEATURE_TELEPHONY_DATA
                else PackageManager.FEATURE_TELEPHONY
            app.packageManager.hasSystemFeature(feature)
        }
        val cell = networks?.any { it.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) &&
            it.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET) }
        val phone = if (hasCell != false) read { app.getSystemService(Context.TELEPHONY_SERVICE) as TelephonyManager } else null
        val radio = when (if (cell == true && Build.VERSION.SDK_INT >= 24) read { phone?.dataNetworkType } else null) {
            TelephonyManager.NETWORK_TYPE_NR -> "5G"
            TelephonyManager.NETWORK_TYPE_LTE -> "4G"
            else -> ""
        }
        val bars = if (cell == true && Build.VERSION.SDK_INT >= 28) read { phone?.signalStrength?.level } else null
        val cellText = when {
            cell == true -> "已连接  ·  " + radio.ifEmpty { "制式不可用" }
            hasCell == false -> "设备不支持"
            Build.VERSION.SDK_INT >= 26 && read { phone?.isDataEnabled } == false -> "已关闭"
            cell == false -> "未连接"
            else -> "状态不可用"
        }
        val volume = read {
            val audio = app.getSystemService(Context.AUDIO_SERVICE) as AudioManager
            val stream = AudioManager.STREAM_MUSIC
            val max = audio.getStreamMaxVolume(stream)
            if (Build.VERSION.SDK_INT >= 23 && audio.isStreamMute(stream)) 0
            else if (max > 0) (audio.getStreamVolume(stream) * 100f / max).roundToInt().coerceIn(0, 100)
            else null
        }
        val sound = when (volume) { null -> "不可用"; 0 -> "已静音"; else -> "$volume%" }
        val bt = read { (app.getSystemService(Context.BLUETOOTH_SERVICE) as BluetoothManager).adapter?.state }
        val btText = when (bt) {
            BluetoothAdapter.STATE_ON -> "已开启"
            BluetoothAdapter.STATE_OFF -> "已关闭"
            BluetoothAdapter.STATE_TURNING_ON -> "正在开启"
            BluetoothAdapter.STATE_TURNING_OFF -> "正在关闭"
            else -> "状态不可用"
        }
        val power = read { app.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED)) }
        val level = power?.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) ?: -1
        val scale = power?.getIntExtra(BatteryManager.EXTRA_SCALE, 0) ?: 0
        val percent = if (scale > 0 && level in 0..scale && power?.getBooleanExtra(BatteryManager.EXTRA_PRESENT, true) == true)
            (100f * level / scale).roundToInt() else null
        val batteryState = power?.getIntExtra(BatteryManager.EXTRA_STATUS, -1)
        val charging = batteryState == BatteryManager.BATTERY_STATUS_CHARGING
        val batteryText = when {
            percent == null -> "不可用"
            charging -> "$percent%  ·  正在充电"
            batteryState == BatteryManager.BATTERY_STATUS_FULL -> "$percent%  ·  已充满"
            else -> "$percent%"
        }
        val now = System.currentTimeMillis()
        val time = DateFormat.format("HH:mm", now).toString()
        val date = DateFormat.format("yyyy/M/d", now).toString()
        val details = "Wi-Fi　$wifiText\n蜂窝数据　$cellText\n媒体音量　$sound\n蓝牙　$btText\n电量　$batteryText\n本地时间　$date  $time"
        return Snapshot(wlan, rssi, cell, radio, bars, volume, bt, percent, charging, time, date, details)
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        setMeasuredDimension(resolveSize((268 * density).roundToInt(), widthMeasureSpec),
            resolveSize((48 * density).roundToInt(), heightMeasureSpec))
    }

    override fun onDraw(c: Canvas) {
        super.onDraw(c)
        val s = snapshot ?: return
        if (width <= 0 || height <= 0) return
        c.save()
        c.scale(density, density)
        val w = width / density
        val cy = height / density / 2f
        val compact = w < 200 || cy < 17
        val size = if (w < 165) 11f else 12f
        val value = s.battery?.let { "$it%" }
        val percent = if (w >= 220 && value != null) 36f else 0f
        val right = w - 6f
        p.textAlign = Paint.Align.RIGHT
        p.style = Paint.Style.FILL
        p.typeface = medium
        p.textSize = size
        p.color = ink
        val clock = if (compact) p.measureText(s.time) else 66f
        val baseline = cy - (p.ascent() + p.descent()) / 2
        c.drawText(s.time, right, baseline - if (compact) 0f else 8f, p)
        if (!compact) {
            p.typeface = Typeface.DEFAULT
            p.textSize = 11.5f
            p.color = muted
            c.drawText(s.date, right, baseline + 8f, p)
        }
        val edge = right - clock - if (compact) 7f else 10f
        if (percent > 0f && value != null) {
            p.typeface = Typeface.DEFAULT
            p.textSize = size
            p.color = ink
            c.drawText(value, edge, baseline, p)
        }
        val slot = ((edge - percent - 4f) / 5f).coerceIn(0f, 31f)
        val factor = minOf(1f, slot / 24f, cy / 15f)
        if (factor > 0f) for (i in 0..4) {
            c.save()
            c.translate(edge - percent - (4.5f - i) * slot, cy)
            c.scale(factor, factor)
            p.style = Paint.Style.STROKE
            p.strokeWidth = 1.65f
            p.color = ink
            when (i) {
                0 -> wifi(c, s)
                1 -> cellular(c, s)
                2 -> speaker(c, s.volume)
                3 -> bluetooth(c, s.bluetooth)
                4 -> battery(c, s)
            }
            c.restore()
        }
        c.restore()
    }

    private fun wifi(c: Canvas, s: Snapshot) {
        val level = s.rssi?.let { WifiManager.calculateSignalLevel(it, 5) } ?: 0
        for (i in 1..3) {
            p.color = if (s.wifi == true && level >= i) ink else faint
            val radius = 2f + i * 3.6f
            c.drawArc(-radius, 6 - radius, radius, 6 + radius, 222f, 96f, false, p)
        }
        p.style = Paint.Style.FILL
        p.color = if (s.wifi == true) ink else muted
        c.drawCircle(0f, 6f, 1.5f, p)
        if (s.wifi != true) c.drawLine(-7f, -7f, 7f, 7f, p)
    }

    private fun cellular(c: Canvas, s: Snapshot) {
        p.style = Paint.Style.FILL
        val total = s.bars ?: 0
        val label = s.radio.isNotEmpty()
        for (i in 0..3) {
            val x = -8.4f + i * 4.55f
            p.color = if (i < total) ink else faint
            c.drawRoundRect(x, if (label) 7f - 2.6f * i else 4f - 4f * i,
                x + 3f, if (label) 10f else 7.5f, 1f, 1f, p)
        }
        p.color = if (s.cellular == true) ink else muted
        if (label) {
            p.textAlign = Paint.Align.CENTER
            p.typeface = medium
            p.textSize = 10.5f
            c.drawText(s.radio, 0f, -2.2f, p)
        } else if (s.cellular != true) {
            c.drawLine(-8f, -7f, -3f, -2f, p)
            c.drawLine(-8f, -2f, -3f, -7f, p)
        }
    }

    private fun speaker(c: Canvas, volume: Int?) {
        path.reset()
        path.moveTo(-9f, -3f); path.lineTo(-5f, -3f); path.lineTo(0f, -7f)
        path.lineTo(0f, 7f); path.lineTo(-5f, 3f); path.lineTo(-9f, 3f); path.close()
        c.drawPath(path, p)
        if (volume == null || volume == 0) {
            p.color = muted
            c.drawLine(4f, -2.5f, 9f, 2.5f, p)
            c.drawLine(4f, 2.5f, 9f, -2.5f, p)
        } else {
            c.drawArc(-1f, -4.5f, 5f, 4.5f, -53f, 106f, false, p)
            if (volume >= 45) c.drawArc(-3f, -8f, 9f, 8f, -53f, 106f, false, p)
        }
    }

    private fun bluetooth(c: Canvas, state: Int?) {
        p.color = if (state == BluetoothAdapter.STATE_ON) blue else muted
        path.reset()
        path.moveTo(-5f, -5f); path.lineTo(5f, 4f); path.lineTo(-.8f, 9f)
        path.lineTo(-.8f, -9f); path.lineTo(5f, -4f); path.lineTo(-5f, 5f)
        c.drawPath(path, p)
        if (state != BluetoothAdapter.STATE_ON) c.drawLine(-7f, -7f, 7f, 7f, p)
    }

    private fun battery(c: Canvas, s: Snapshot) {
        val level = s.battery
        p.strokeWidth = 1.5f
        p.color = if (s.charging) green else if (level != null && level <= 15) red else ink
        c.drawRoundRect(-10f, -5.5f, 8f, 5.5f, 2.1f, 2.1f, p)
        c.drawLine(10.5f, -1.6f, 10.5f, 1.6f, p)
        p.style = Paint.Style.FILL
        if (level != null) c.drawRoundRect(-8f, -3.5f, -8f + .14f * level, 3.5f, .8f, .8f, p)
        if (s.charging) {
            path.reset()
            path.moveTo(.4f, -6f); path.lineTo(-5f, .8f); path.lineTo(-1.5f, .8f)
            path.lineTo(-2.6f, 6f); path.lineTo(3f, -.9f); path.lineTo(-.5f, -.9f); path.close()
            p.style = Paint.Style.STROKE
            p.color = Color.WHITE
            p.strokeWidth = 2f
            c.drawPath(path, p)
            p.style = Paint.Style.FILL
            p.color = green
            c.drawPath(path, p)
        }
    }
}
