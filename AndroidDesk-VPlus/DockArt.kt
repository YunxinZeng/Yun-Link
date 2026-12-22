// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.Context
import android.graphics.*
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.StateListDrawable
import android.view.View
import androidx.core.graphics.PathParser
import kotlin.math.roundToInt

internal const val mint = "#64E7C6"
internal const val bright = "#F1F8FA"
internal const val quiet = "#A5B8C2"
internal fun tone(s:String) = Color.parseColor(s)
internal fun View.d(n:Int)=(resources.displayMetrics.density*n).roundToInt()
internal fun View.shell(fill:String, radius:Int=16, edge:String?=null, end:String=fill) =
    GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM,intArrayOf(tone(fill),tone(end))).apply {
        cornerRadius=d(radius).toFloat()
        if(edge!=null)setStroke((resources.displayMetrics.density*.72f).roundToInt().coerceAtLeast(1),tone(edge))
    }
internal fun View.buttonSurface(radius:Int=16,primary:Boolean=false,selected:Boolean=false) = StateListDrawable().apply {
    addState(intArrayOf(android.R.attr.state_pressed), shell(if(primary)"#42C6A5" else "#285457",radius,"#7EDFC5"))
    addState(intArrayOf(android.R.attr.state_focused), shell(if(primary)"#97F6E0" else "#214041",radius,mint))
    addState(intArrayOf(android.R.attr.state_hovered), shell(if(primary)"#94F2D8" else "#243844",radius,"#526F79"))
    addState(intArrayOf(), when {
        primary->shell("#87F1D3",radius,"#9FF4DF","#5BDBBB")
        selected->shell("#193C39",radius,"#437B6C","#13312F")
        else->shell("#1C282F",radius,"#34434D","#151F26")
    })
}

internal enum class DockSymbol(val path:String) {
    PAD("M5 4H19Q22 4 22 7V17Q22 20 19 20H5Q2 20 2 17V7Q2 4 5 4Z M2 15H22 M12 15V20"),
    GAME("M8 5H16Q19.8 5 21 10L22.5 16Q23 19 20 19Q18.8 19 16 15H8Q5 19 4 19Q1 19 1.5 16L3 10Q4.2 5 8 5Z M6 10H10 M8 8V12 M15 11H15.2 M18 9H18.2"),
    MULTI("M9 14H5Q3 14 3 12V5Q3 3 5 3H15Q17 3 17 5V7 M9 10H20Q22 10 22 12V17Q22 19 20 19H11Q9 19 9 17Z M13 22H18 M15.5 19V22"),
    TV("M4 4H20Q22 4 22 6V16Q22 18 20 18H4Q2 18 2 16V6Q2 4 4 4Z M12 18V21 M8 21H16"),
    CONSOLE("M12 2V11 M6.6 5.5A9 9 0 1 0 17.4 5.5"),
    SETTINGS("M3 6H6 M10 6H21 M3 12H14 M18 12H21 M3 18H8 M12 18H21 M6 6a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M14 12a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M8 18a2 2 0 1 0 4 0a2 2 0 1 0 -4 0"),
    DOWN("M6 9L12 15L18 9"),
    NEXT("M9 6L15 12L9 18"),
    BACK("M10 5L3 12L10 19 M3 12H21"),
    KEY("M4 5H20Q22 5 22 7V17Q22 19 20 19H4Q2 19 2 17V7Q2 5 4 5Z M6 9h.1 M10 9h.1 M14 9h.1 M18 9h.1 M6 12h.1 M10 12h.1 M14 12h.1 M18 12h.1 M8 15H16"),
    WIN("M3 4L11 3V11H3Z M14 2.8L21 2V11H14Z M3 14H11V21L3 20Z M14 14H21V22L14 21.2Z"),
    CHECK("M4 12L10 18L20 6"),
    X("M6 6L18 18 M18 6L6 18"),
    RESET("M4 4V10H10 M4 10A8.5 8.5 0 1 1 5 17"),
    MOVE("M12 3V21 M3 12H21 M9 6L12 3L15 6 M9 18L12 21L15 18 M6 9L3 12L6 15 M18 9L21 12L18 15"),
    MOUSE("M12 2Q20 2 20 10V14Q20 22 12 22Q4 22 4 14V10Q4 2 12 2Z M12 6V10"),
    INFO("M12 2A10 10 0 1 1 11.99 2 M12 11V16 M12 7.5v.1"),
    HELP("M12 2A10 10 0 1 1 11.99 2 M9 9Q9 6.5 12 6.5Q15 6.5 15 9Q15 10.5 13 11.5Q12 12 12 13.5 M12 17v.1"),
    EDIT("M4 16L16 4Q18 2 20 4Q22 6 20 8L8 20L3 21Z M14 6L18 10"),
    ALERT("M10 4Q12 1 14 4L22 18Q23 21 20 21H4Q1 21 2 18Z M12 9V13 M12 17v.1")
}

internal class DockIcon(ctx:Context, val id:DockSymbol, tint:String=bright) : View(ctx) {
    private val art=PathParser.createPathFromPathData(id.path)!!
    private val p=Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color=tone(tint)
        style=if(id==DockSymbol.WIN)Paint.Style.FILL else Paint.Style.STROKE
        strokeCap=Paint.Cap.ROUND;strokeJoin=Paint.Join.ROUND;strokeWidth=1.8f
    }
    override fun onDraw(c:Canvas) {
        val s=minOf(width,height)/25f
        c.translate((width-24*s)/2,(height-24*s)/2)
        c.scale(s,s)
        c.drawPath(art,p)
    }
}

// Hotspot is the tip. This overlay never receives accessibility or touch focus.
internal class DockPointer(ctx:Context) : View(ctx) {
    private val mark=PathParser.createPathFromPathData("M1 1L4 24L10.5 18L15 28L20 25.5L15 16L24 15Z")!!
    private val paint=Paint(Paint.ANTI_ALIAS_FLAG).apply {strokeJoin=Paint.Join.ROUND}
    init { importantForAccessibility=IMPORTANT_FOR_ACCESSIBILITY_NO }
    override fun onDraw(c:Canvas) {
        c.scale(width/32f,height/32f)
        paint.color=0xEA06131C.toInt();paint.style=Paint.Style.STROKE;paint.strokeWidth=3f
        c.drawPath(mark,paint)
        paint.color=Color.WHITE;paint.style=Paint.Style.FILL;c.drawPath(mark,paint)
    }
}

/** Static light, fine dot texture and corner registration marks. No frame loop. */
internal class DockFinish(ctx:Context,private val pad:Boolean=false):View(ctx) {
    private val p=Paint(Paint.ANTI_ALIAS_FLAG)
    private var glow:Shader?=null
    private var dots=FloatArray(0)
    private val corner=Path()
    override fun onSizeChanged(w:Int,h:Int,oldW:Int,oldH:Int) {
        if(w==0||h==0)return
        glow=RadialGradient(w*(if(pad).5f else .18f), h*(if(pad).46f else -.14f),
            maxOf(w,h)*.78f,if(pad)intArrayOf(0xFF1A2A30.toInt(),0xFF121E25.toInt(),0xFF10191F.toInt())
            else intArrayOf(0xFF12252A.toInt(),0xFF0C151C.toInt(),0xFF090F15.toInt()), null,Shader.TileMode.CLAMP)
        if(!pad)return
        val step=d(16).coerceAtLeast(1)
        val nx=((w-d(48))/step).coerceAtLeast(0)
        val ny=((h-d(48))/step).coerceAtLeast(0)
        dots=FloatArray((nx+1)*(ny+1)*2)
        var k=0
        for(i in 0..nx)for(j in 0..ny) {
            dots[k++]=(w-step*nx)/2f+i*step
            dots[k++]=(h-step*ny)/2f+j*step
        }
        val a=d(14).toFloat()
        val b=d(30).toFloat()
        corner.reset()
        corner.moveTo(a,b);corner.quadTo(a,a,a+d(12),a);corner.lineTo(b,a)
    }
    override fun onDraw(c:Canvas) {
        p.shader=glow;p.style=Paint.Style.FILL
        c.drawRect(0f,0f,width.toFloat(),height.toFloat(),p)
        p.shader=null
        if(!pad)return
        p.color=0x42628791;p.strokeCap=Paint.Cap.ROUND;p.strokeWidth=resources.displayMetrics.density*1.5f
        c.drawPoints(dots,p)
        p.color=0x905AAC9E.toInt();p.style=Paint.Style.STROKE
        repeat(4) { n->
            c.save()
            c.scale(if(n%2==0)1f else -1f,if(n<2)1f else -1f,width*.5f,height*.5f)
            c.drawPath(corner,p)
            c.restore()
        }
        p.strokeWidth=resources.displayMetrics.density
        p.color=0xFF31434B.toInt()
        val r=d(26).toFloat()
        c.drawRoundRect(1f,1f,width-1f,height-1f,r,r,p)
    }
}
