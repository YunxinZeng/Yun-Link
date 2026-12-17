// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Typeface
import android.text.TextPaint
import android.text.TextUtils
import android.util.AttributeSet
import android.view.View
import com.limelight.perfhud.*
import com.limelight.perfhud.PerfHudTarget as Metric
import java.util.Locale
import kotlin.math.ceil

/** AndroidDesk session readings. The manager owns sampling, thresholds, gestures and preferences. */
class DeskHud @JvmOverloads constructor(context:Context, attrs:AttributeSet?=null):View(context,attrs) {
    private data class Reading(val target:Metric,val title:String,val value:String,val level:PerfSeverity?)
    private val ink=TextPaint(Paint.ANTI_ALIAS_FLAG)
    private val dp=resources.displayMetrics.density
    private val history=FloatRing(60)
    private var enabledItems=PerfHudVisibility()
    private var labels=PerfHudStrings()
    private var values=listOf<Reading>()
    private var sample:PerfHudSnapshot?=null
    private var pressedMetric:Metric?=null
    private var sizePx=12*dp
    private var opacity=.85f
    private var layout=PerfHudLayout.BAR
    var detailed=false
        private set
    var stickTop=false
        set(value){field=value;invalidate()}
    var accentColor=Color.CYAN
        set(value){field=value;invalidate()}
    fun setBaseTextSizePx(px:Float){sizePx=px.coerceAtLeast(10*dp);requestLayout()}
    fun setStrings(strings:PerfHudStrings){labels=strings;refresh()}
    fun setItemVisibility(visibility:PerfHudVisibility){enabledItems=visibility;refresh()}
    fun setBackgroundOpacity(alpha:Float){opacity=alpha.coerceIn(0f,1f);invalidate()}
    fun setHudLayout(layout:PerfHudLayout,detailed:Boolean){
        this.layout=layout;this.detailed=detailed
        refresh();requestLayout()
    }
    fun clearHistory(){history.clear();invalidate()}
    fun setSnapshot(snapshot:PerfHudSnapshot,recordHistory:Boolean=true){
        sample=snapshot
        if(recordHistory)history.add(snapshot.renderedFps)
        refresh()
    }
    private fun decimal(n:Float)=String.format(Locale.ROOT,"%.1f",n)
    private fun readings(mode:PerfHudLayout,expanded:Boolean):List<Reading>{
        val s=sample?:return listOf(Reading(Metric.DIAGNOSIS,"连接","采样中",null))
        val items=mutableListOf<Reading>()
        val mini=mode==PerfHudLayout.CAPSULE
        fun add(key:Metric,label:String,text:String,level:PerfSeverity?=null){items.add(Reading(key,label,text,level))}
        with(enabledItems){
            if(fps)add(Metric.FPS,"显示 FPS",decimal(s.renderedFps),s.fpsSeverity)
            if(latency&&(mini||expanded))add(Metric.LATENCY,"估算延迟",decimal(s.latency.totalMs)+" ms")
            if(!mini){
                if(fps&&expanded){
                    add(Metric.FPS,"接收 FPS",decimal(s.receivedFps),s.rxSeverity)
                    if(s.framegenFps>0)add(Metric.FPS,"插帧 FPS",decimal(s.framegenFps))
                }
                if(onePercentLow)add(Metric.ONE_PERCENT_LOW,labels.onePercentLow,decimal(s.onePercentLowFps),s.onePercentLowSeverity)
                if(network){
                    add(Metric.NETWORK,"往返时延",s.rttMs.toString()+(if(expanded)"±"+s.rttVarianceMs else "")+" ms",s.rttSeverity)
                    if(s.bandwidth.isNotBlank())add(Metric.NETWORK,"带宽",s.bandwidth)
                }
                if(loss)add(Metric.LOSS,"丢包",String.format(Locale.ROOT,"%.2f%%",s.packetLossPercent),s.lossSeverity)
                if(host)s.latency.hostMs?.let{add(Metric.HOST,"主机",decimal(it)+" ms")}
                if(decode)add(Metric.DECODE,"解码",decimal(s.latency.decodeMs)+" ms",s.decodeSeverity)
                if(expanded&&latency)add(Metric.LATENCY,"渲染",decimal(s.latency.renderMs)+" ms")
                if(resolution)add(Metric.RESOLUTION,"画面","${s.width}×${s.height}")
                if(decoder)add(Metric.DECODER,"编码",listOfNotNull(s.codec,s.hdrLabel).joinToString(" "))
                if(battery&&s.batteryLevel>=0){
                    add(Metric.BATTERY,if(s.charging)"充电中" else "电量",s.batteryLevel.toString()+"%",s.batterySeverity)
                    if(expanded)s.drainPercentPerHour?.let{add(Metric.BATTERY,"耗电",decimal(it)+"%/h")}
                }
                if(clock)s.clock?.let{add(Metric.CLOCK,"时间",it)}
                if(health)add(Metric.DIAGNOSIS,"诊断",when(s.overallSeverity){
                    PerfSeverity.OK->"良好"
                    PerfSeverity.WARN->"留意"
                    PerfSeverity.BAD->"需检查"
                },s.overallSeverity)
            }
        }
        if(items.isEmpty())add(Metric.DIAGNOSIS,"会话","诊断")
        return items
    }
    private fun refresh(){
        val old=values.size
        values=readings(layout,detailed)
        contentDescription=values.joinToString("，"){it.title+" "+it.value}
        if(old!=values.size)requestLayout()
        invalidate()
    }
    private val rowHeight get()=sizePx*2.35f+12*dp
    private fun capacity(mode:PerfHudLayout,n:Int)=minOf(n.coerceAtLeast(1),when(mode){
        PerfHudLayout.CAPSULE->2
        PerfHudLayout.COLUMN->1
        PerfHudLayout.PANEL->3
        else->10
    })
    private fun columns(mode:PerfHudLayout,n:Int,w:Int)=minOf(capacity(mode,n),((w-10*dp)/(sizePx*5.55f)).toInt().coerceAtLeast(1))
    private fun needed(mode:PerfHudLayout,n:Int,w:Int):Int{
        val cols=columns(mode,n,w)
        return ceil(rowHeight*((n.coerceAtLeast(1)+cols-1)/cols)+6*dp).toInt()
    }
    fun measureHeightFor(layout:PerfHudLayout,detailed:Boolean,widthPx:Int)=needed(layout,readings(layout,detailed).size,widthPx)
    override fun onMeasure(ws:Int,hs:Int){
        val ideal=(capacity(layout,values.size)*sizePx*6.6f+12*dp).toInt()
        val limit=if(layout==PerfHudLayout.BAR)(resources.displayMetrics.widthPixels*.76f).toInt() else ideal
        val w=resolveSize(minOf(limit,ideal),ws)
        setMeasuredDimension(w,resolveSize(needed(layout,values.size,w),hs))
    }
    fun targetAt(x:Float,y:Float):Metric?{
        if(x !in 0f..width.toFloat()||y !in 0f..height.toFloat())return null
        val n=columns(layout,values.size,width)
        val col=((x-5*dp)*n/(width-10*dp)).toInt().coerceIn(0,n-1)
        return values.getOrNull(((y-3*dp)/rowHeight).toInt()*n+col)?.target
    }
    fun setPressedAt(x:Float,y:Float){pressedMetric=targetAt(x,y);invalidate()}
    fun clearPressed(){pressedMetric=null;invalidate()}
    override fun onDraw(canvas:Canvas){
        val cols=columns(layout,values.size,width)
        val step=(width-10*dp)/cols
        ink.color=Color.argb((255*opacity).toInt(),11,29,51)
        val radius=if(stickTop)6*dp else 14*dp
        canvas.drawRoundRect(0f,0f,width.toFloat(),height.toFloat(),radius,radius,ink)
        ink.textAlign=Paint.Align.CENTER
        values.forEachIndexed { index,v->
            val left=5*dp+index%cols*step
            val top=3*dp+index/cols*rowHeight
            val center=left+step/2
            if(v.target==pressedMetric){
                ink.color=0x555799FF
                canvas.drawRoundRect(left,top,left+step,top+rowHeight,8*dp,8*dp,ink)
            }
            fun line(text:String,y:Float,scale:Float,color:Int,bold:Boolean){
                ink.color=color;ink.typeface=if(bold)Typeface.DEFAULT_BOLD else Typeface.DEFAULT
                ink.textSize=sizePx*scale
                val room=(step-5*dp).coerceAtLeast(1f)
                if(ink.measureText(text)>room)ink.textSize*=.87f
                canvas.drawText(TextUtils.ellipsize(text,ink,room,TextUtils.TruncateAt.END).toString(),center,y,ink)
            }
            line(v.title,top+rowHeight*.37f,.86f,0xffc2d5ed.toInt(),false)
            val color=when(v.level){
                PerfSeverity.WARN->0xffffdb87.toInt()
                PerfSeverity.BAD->0xffffab9f.toInt()
                else->if(index==0)0xff7bf3dc.toInt() else Color.WHITE
            }
            line(v.value,top+rowHeight*.78f,1.06f,color,true)
            if(detailed&&index==0&&v.target==Metric.FPS&&history.size>1){
                val dx=(step-12*dp)/(history.size-1)
                val scale=6*dp/history.max().coerceAtLeast(1f)
                ink.color=0xff7bf3dc.toInt();ink.strokeWidth=dp
                val y=top+rowHeight
                for(j in 1 until history.size){
                    val x=left+6*dp+dx*j
                    canvas.drawLine(x-dx,y-history[j-1]*scale,x,y-history[j]*scale,ink)
                }
            }
        }
    }
}
