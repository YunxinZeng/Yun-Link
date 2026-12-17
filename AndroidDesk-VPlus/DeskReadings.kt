// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.app.Activity
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.view.View
import android.view.ViewGroup
import com.limelight.perfhud.ChainSegment
import com.limelight.perfhud.PerfHudSheet
import com.limelight.perfhud.SheetBlock

/** Reuse the diagnostic data model and actions in the AndroidDesk task sheet. */
internal fun readingDetails(activity:Activity,spec:PerfHudSheet.Spec):DeskSheet {
    val panel=DeskSheet(activity,spec.title).bounded()
    val summary=listOfNotNull(spec.value,spec.subtitle).joinToString("    ")
    if(summary.isNotBlank())panel.detail(summary)
    spec.header.forEach{
        (it.parent as? ViewGroup)?.removeView(it)
        panel.content(it)
    }
    val body=spec.blocks.joinToString("\n"){block->
        when(block){
            is SheetBlock.Paragraph->block.text
            is SheetBlock.Heading->listOfNotNull(block.text,block.caption).joinToString("   ")
            is SheetBlock.Bullet->"•  "+block.text
            is SheetBlock.Row->block.key+"    "+block.value
            is SheetBlock.Tip->"\n"+block.text
            SheetBlock.Divider,SheetBlock.Gap->""
        }
    }.trim()
    if(body.isNotBlank())panel.detail(body)
    val nav=listOfNotNull(spec.previousAction,spec.nextAction,spec.settingsAction)+spec.actions.filterNot{it.primary}
    if(nav.isNotEmpty())panel.choices(nav.associateWith{it.label},null){it.onClick?.invoke()}
    spec.actions.filter{it.primary}.forEach{action->
        panel.applyButton(action.label){panel.dismiss();action.onClick?.invoke();false}
    }
    return panel
}

open class DeskTiming(context:Context,private val parts:List<ChainSegment>):View(context){
    private val pen=Paint(Paint.ANTI_ALIAS_FLAG)
    private val dp=resources.displayMetrics.density
    override fun onMeasure(w:Int,h:Int)=setMeasuredDimension(MeasureSpec.getSize(w),(22*dp).toInt())
    override fun onDraw(canvas:Canvas){
        val scale=(width-28*dp)/parts.sumOf{it.ms.toDouble()}.toFloat().coerceAtLeast(.01f)
        var x=14*dp
        for(p in parts){
            pen.color=p.color
            val next=x+scale*p.ms
            canvas.drawRect(x,6*dp,next,16*dp,pen)
            x=next
        }
    }
}

internal const val deskFpsGuide =
    "显示 FPS 是平板每秒实际呈现的画面数。接收 FPS 是设备每秒收到的视频帧数。开启插帧后，另列生成帧率。\n\n"+
    "接收偏低时，先检查电脑画面的更新速度和网络。显示持续低于接收时，检查设备刷新率、解码耗时和温度。\n\n"+
    "显示帧率达到目标的 95% 为正常，80% 至不足 95% 为提醒，低于 80% 建议检查。"

internal fun deskJitterControl(context:Context,enabled:Boolean,update:(Boolean)->Unit):View{
    val unit=context.resources.displayMetrics.density
    val frame=android.widget.LinearLayout(context).apply{
        orientation=android.widget.LinearLayout.VERTICAL
        val pad=(14*unit).toInt()
        setPadding(pad,0,pad,pad)
        background=android.graphics.drawable.GradientDrawable().apply{
            setColor(0xffedf4ff.toInt());cornerRadius=16*unit
        }
    }
    frame.addView(android.widget.Switch(context).apply{
        text="监控画面抖动";textSize=16f;typeface=android.graphics.Typeface.DEFAULT_BOLD
        setTextColor(0xff18385c.toInt());isChecked=enabled;minHeight=(52*unit).toInt()
        val states=arrayOf(intArrayOf(android.R.attr.state_checked),intArrayOf())
        trackTintList=android.content.res.ColorStateList(states,intArrayOf(0xff2257e3.toInt(),0xff7a8fae.toInt()))
        thumbTintList=android.content.res.ColorStateList.valueOf(android.graphics.Color.WHITE)
        setOnCheckedChangeListener{_,on->update(on)}
    },-1,-2)
    frame.addView(android.widget.TextView(context).apply{
        text="观察帧间隔和抖动幅度。更改立即生效。"
        textSize=14f;setTextColor(0xff365578.toInt())
    },-1,-2)
    return frame
}
