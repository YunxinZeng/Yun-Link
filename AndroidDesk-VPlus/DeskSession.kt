// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk 2026-12-16. Statistics only. Never persist host, session ID, app or input.
package com.limelight

import android.app.Activity
import android.content.Context
import android.hardware.Sensor
import android.os.Build
import android.os.SystemClock
import android.view.InputDevice
import android.view.MotionEvent
import android.view.KeyEvent
import android.widget.TextView
import com.limelight.binding.video.PerformanceInfo
import java.util.Locale

internal class DeskSession {
    private var first = -1L
    private var count = 0
    private var received = 0.0
    private var rendered = 0.0
    private var decode = 0.0
    private var loss = 0.0
    @Synchronized fun observe(context:Context, p:PerformanceInfo) {
        if(!p.renderedFps.isFinite() || !p.receivedFps.isFinite() ||
            !p.lostFrameRate.isFinite() || !p.decodeTimeMs.isFinite() || p.receivedFps<=0) return
        if(context is Game)DeskVideo.record(context,p)
        val now=SystemClock.elapsedRealtime()
        if(first<0)first=now
        count++
        received+=p.receivedFps
        rendered+=p.renderedFps
        decode+=p.decodeTimeMs
        loss+=p.lostFrameRate
        if(count>3 && count%5!=0)return
        val text=String.format(Locale.US,"%d × %d  ·  %s  ·  %s\n%d 个采样窗口  ·  跨度 %d 秒\n接收 %.1f fps  ·  渲染 %.1f fps\n解码 %.2f ms  ·  网络丢帧 %.2f%%",
            p.initialWidth,p.initialHeight,p.decoder?:"未知",p.hdrFormat.displayName,count,(now-first)/1000,
            received/count,rendered/count,decode/count,loss/count)
        context.getSharedPreferences("desk",Context.MODE_PRIVATE).edit().putString("session",text).apply()
        if(BuildConfig.DEBUG)android.util.Log.i("AndroidDeskMetrics",text.replace('\n',' '))
    }
}

internal object DeskPad {
    fun isPad(d:InputDevice)=!d.isVirtual && (d.supportsSource(InputDevice.SOURCE_GAMEPAD)||d.supportsSource(InputDevice.SOURCE_JOYSTICK))
    fun name(d:InputDevice)=if(d.vendorId==0x3537 && d.productId==0x1161)"联想 G9 无极" else d.name
    fun connected()=InputDevice.getDeviceIds().asList().mapNotNull{InputDevice.getDevice(it)}.filter(::isPad)
    fun explain(p:InputDevice):String {
        val rumble=runCatching{p.vibrator.hasVibrator()}.getOrDefault(false)
        val gyro=Build.VERSION.SDK_INT>=31 && runCatching{p.sensorManager.getDefaultSensor(Sensor.TYPE_GYROSCOPE)!=null}.getOrDefault(false)
        return name(p)+"  ·  标准震动 "+(if(rumble)"可用" else "未报告")+"  ·  手柄体感 "+(if(gyro)"可用" else "未报告")
    }
    fun values(event:MotionEvent):String {
        fun axis(n:Int)=String.format(Locale.US,"%+.2f",event.getAxisValue(n))
        return "左摇杆   "+axis(MotionEvent.AXIS_X)+"   "+axis(MotionEvent.AXIS_Y)+
            "\n右摇杆   "+axis(MotionEvent.AXIS_Z)+"   "+axis(MotionEvent.AXIS_RZ)+
            "\n扳   机   "+axis(MotionEvent.AXIS_LTRIGGER)+"   "+axis(MotionEvent.AXIS_RTRIGGER)+
            "\n方向键   "+axis(MotionEvent.AXIS_HAT_X)+"   "+axis(MotionEvent.AXIS_HAT_Y)
    }
}
