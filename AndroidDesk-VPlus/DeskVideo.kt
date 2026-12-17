// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.app.*
import android.graphics.*
import android.graphics.drawable.GradientDrawable
import android.media.MediaFormat
import android.util.Log
import android.view.*
import android.widget.*
import com.limelight.preferences.PreferenceConfiguration
import com.limelight.gamemenu.BitrateCardController
import com.limelight.gamemenu.DisplayChoice

internal object DeskVideo {
    @Volatile private var request="—"
    @Volatile private var negotiation="—"
    @Volatile private var output="等待解码器"
    @Volatile private var viewport="—"
    @Volatile private var notification="—"
    @Volatile private var switched="—"
    @Volatile private var goal="—"
    @Volatile private var metrics=""
    private fun trace(value:String){if(BuildConfig.DEBUG)Log.i("DeskVideo",value)}
    fun request(c:PreferenceConfiguration,chosen:Int){
        request="${c.width}×${c.height}"
        negotiation="—";output="等待解码器";viewport="—";notification="—";switched="—";metrics=""
        goal="目标 ${c.fps} fps   ·   引擎 $chosen fps   ·   ${c.resolutionScale}%   ·   "+if(c.reverseResolution)"反转宽高" else "保持宽高"
        trace("request=$request reverse=${c.reverseResolution} scale=${c.resolutionScale} fps=${c.fps}/$chosen kbps=${c.bitrate} fec=${c.fecPercentage}")
    }
    fun negotiated(w:Int,h:Int){negotiation="$w×$h";trace("native=$negotiation")}
    fun decoded(f:MediaFormat){
        fun get(k:String)=runCatching{f.getInteger(k)}.getOrNull()
        val w=get("width")?:return
        val h=get("height")?:return
        val visibleW=(get("crop-right")?: (w-1))-(get("crop-left")?:0)+1
        val visibleH=(get("crop-bottom")?: (h-1))-(get("crop-top")?:0)+1
        if(visibleW<=0 || visibleH<=0)return
        output="$visibleW×$visibleH"
        trace("decoder=$output buffer=${w}x$h")
    }
    fun host(w:Int,h:Int){notification="$w×$h";trace("host=$notification")}
    fun presented(w:Int,h:Int){switched="$w×$h";trace("presented=$switched")}
    fun surface(w:Int,h:Int){
        if(w<=0||h<=0)return
        val next="${w}×$h"
        if(viewport!=next){viewport=next;trace("view=$viewport")}
    }
    fun summary()=buildString {
        append("启动请求  $request    ·    协商（JNI）  $negotiation\n")
        append("实际解码  $output    ·    画面区域  $viewport")
        if(notification!="—")append("\n主机变更通知  $notification")
        if(switched!="—")append("\n已呈现的新尺寸  $switched")
    }
    fun record(game:Game,p:com.limelight.binding.video.PerformanceInfo){
        val detail=String.format(java.util.Locale.US,
            "接收 %.1f fps    ·    渲染 %.1f fps\n解码 %.2f ms    ·    网络丢帧 %.2f%%\n%s    ·    %s",
            p.receivedFps,p.renderedFps,p.decodeTimeMs,p.lostFrameRate,p.decoder?:"未知解码器",p.hdrFormat.displayName)
        game.runOnUiThread {
            if(game.isDestroyed||game.isFinishing)return@runOnUiThread
            game.activeStreamView?.let{surface(it.width,it.height)}
            metrics=detail
            if(output=="等待解码器"||negotiation=="—")return@runOnUiThread
            val whenRead=java.text.SimpleDateFormat("MM-dd HH:mm:ss",java.util.Locale.US).format(java.util.Date())
            game.getSharedPreferences("desk",0).edit().putString("qualityTrace","$whenRead  ·  最近采样\n$goal\n\n"+summary()+"\n\n"+detail).apply()
        }
    }
    fun live()=metrics.ifBlank{"等待首个统计窗口"}
}
