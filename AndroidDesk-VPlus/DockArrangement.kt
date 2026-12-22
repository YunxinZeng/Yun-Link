// SPDX-License-Identifier: GPL-3.0-only
@file:Suppress("DEPRECATION")
package com.limelight

import android.content.Context
import android.graphics.*
import android.view.*
import kotlin.math.min

/** Display the selected pair from system topology. Other outputs are preserved by DockTopology. */
internal class DockArrangement(context:Context, target:Display, private val console:Boolean=false) : View(context) {
    private class Screen(val display:Display, val name:String, val index:Int, val selected:Boolean) {
        val rect=RectF()
        var startX=0f
        var startY=0f
    }
    var onArrange:((Int,Float)->Unit)?=null
    private val screens=if(console)listOf(Screen(target,target.dockName(),2,true)) else
        (listOfNotNull(context.displayManager().getDisplay(0),target))
            .distinctBy{it.displayId}.mapIndexed{i,item->
                Screen(item,if(i==0)"本机屏幕" else item.dockName(),i+1,item.displayId==target.displayId)
            }
    private var side=1
    private var offset=0f
    private val p=Paint(Paint.ANTI_ALIAS_FLAG)
    private var picked:Screen?=null
    private var dx=0f
    private var dy=0f
    private val path=Path()
    init {
        contentDescription=if(console)"目标显示器" else "拖动排列显示器，松开后应用到系统"
        if(!console) {
            isClickable=true
            background=shell("#101B22",22,"#2B3B43")
        }
    }
    fun systemPosition(side:Int,offset:Float) {
        this.side=side
        this.offset=offset.coerceIn(-.38f,.38f)
        if(picked==null)arrange()
    }
    override fun onSizeChanged(w:Int,h:Int,oldw:Int,oldh:Int) { arrange() }
    private fun arrange() {
        if(width<1 || height<1)return
        picked=null
        if(screens.size==2) {
            val a=screens[0].rect
            val b=screens[1].rect
            val stacked=side>=2
            val m=d(10).toFloat()
            val label=d(if(stacked && height<d(185))18 else 28).toFloat()
            val gap=if(stacked)label+d(7) else d(25).toFloat()
            val ratio=screens[1].display.let { (it.height/it.width.coerceAtLeast(1).toFloat()).coerceIn(.41f,.74f) }
            // Fit both panels and their names. Save the relation, not physical pixels.
            val size=if(stacked) min((width-2*m)/(1f+kotlin.math.abs(offset)),
                (height-2*m-gap-label)/(.48f+ratio))
            else min((width-2*m-gap)/1.76f, (height-2*m-label)/(maxOf(.48f,ratio)+kotlin.math.abs(offset)))
            val unit=size.coerceIn(1f,d(284).toFloat())
            val tx=if(stacked)offset*unit else (.88f*unit+gap)*(if(side==0)-1 else 1)
            val ty=if(stacked)((.48f+ratio)*unit/2+gap)*(if(side==2)-1 else 1) else offset*unit
            a.set(-unit*.38f,-unit*.24f,unit*.38f,unit*.24f)
            b.set(tx-unit*.5f,ty-unit*ratio*.5f,tx+unit*.5f,ty+unit*ratio*.5f)
            val box=RectF(a).apply{union(b)}
            for(r in listOf(a,b))r.offset(width*.5f-box.centerX(),(height-label)*.5f-box.centerY())
            invalidate()
            return
        }
        val cell=min(width/(screens.size+.36f),height*1.25f)
        var left=(width-screens.size*cell)/2
        for(s in screens) {
            val w=cell*(if(console) .95f else if(s.index==1).72f else .94f)
            val h=min(w/s.display.width.toFloat().coerceAtLeast(1f)*s.display.height, height*.62f)
                .coerceIn(w*.42f,w*.68f)
            val x=left+(cell-w)/2
            val y=(height-h)/2 - (if(console)0f else d(11).toFloat())
            s.rect.set(x,y,x+w,y+h)
            left+=cell
        }
        invalidate()
    }
    private fun clamp(s:Screen) {
        val r=s.rect
        val m=d(6).toFloat()
        r.offsetTo(r.left.coerceIn(m,maxOf(m,width-r.width()-m)),
            r.top.coerceIn(m,maxOf(m,height-r.height()-d(32))))
    }
    override fun onTouchEvent(e:MotionEvent):Boolean {
        if(console)return false
        when(e.actionMasked) {
            MotionEvent.ACTION_DOWN->{
                val s=screens.lastOrNull{it.rect.contains(e.x,e.y)} ?: return false
                picked=s
                parent.requestDisallowInterceptTouchEvent(true)
                dx=e.x-s.rect.left;dy=e.y-s.rect.top
                s.startX=s.rect.left;s.startY=s.rect.top
            }
            MotionEvent.ACTION_MOVE->picked?.let {s->
                s.rect.offsetTo(e.x-dx,e.y-dy)
                clamp(s)
                for(other in screens)if(other!=s) {
                    val delta=other.rect.centerY()-s.rect.centerY()
                    if(kotlin.math.abs(delta)<d(6))s.rect.offset(0f,delta)
                }
                clamp(s)
            }
            MotionEvent.ACTION_CANCEL,MotionEvent.ACTION_UP->picked?.let {s->
                parent.requestDisallowInterceptTouchEvent(false)
                if(e.actionMasked==MotionEvent.ACTION_CANCEL)s.rect.offsetTo(s.startX,s.startY)
                else if(screens.size==2) {
                    val a=screens[0].rect
                    val b=screens[1].rect
                    val posX=e.x-dx+s.rect.width()/2
                    val posY=e.y-dy+s.rect.height()/2
                    val vx=if(s.index==2)posX-a.centerX() else b.centerX()-posX
                    val vy=if(s.index==2)posY-a.centerY() else b.centerY()-posY
                    val stacked=kotlin.math.abs(vy)*1.55f>kotlin.math.abs(vx)
                    val side=if(stacked) {if(vy<0)2 else 3} else if(vx<0)0 else 1
                    val delta=if(stacked)vx else vy
                    val offset=if(kotlin.math.abs(delta)<d(9))0f else (delta/b.width()).coerceIn(-.38f,.38f)
                    val slop=ViewConfiguration.get(context).scaledTouchSlop
                    if(kotlin.math.hypot(e.x-dx-s.startX,e.y-dy-s.startY)>slop) {
                        onArrange?.invoke(side,offset)
                        performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK)
                    }
                    arrange()
                    performClick()
                }
                picked=null
            }
        }
        invalidate()
        return true
    }
    override fun performClick():Boolean {super.performClick();return true}
    override fun onDraw(c:Canvas) {
        if(!console) {
            p.color=0x293F8390
            val step=d(22).coerceAtLeast(1)
            for(x in (width/2)%step..width step step)
                for(y in (height/2)%step..height step step)c.drawCircle(x.toFloat(),y.toFloat(),d(1)*.88f,p)
        } else {
            p.shader=RadialGradient(width*.5f,height*.50f,height*.5f,0x5038DDB2,0,Shader.TileMode.CLAMP)
            c.drawPaint(p);p.shader=null
        }
        screens.filterNot{it===picked}.forEach{drawScreen(c,it)}
        picked?.let{drawScreen(c,it)}
    }
    private fun drawScreen(c:Canvas,s:Screen) {
        val r=s.rect
        if(r.isEmpty)return
        val w=r.width()
        val h=r.height()
        val dark=s.index==1
        val radius=h*.09f
        val accent=if(s.selected)mint else "#83AFFF"
        p.style=Paint.Style.FILL
        if(console) {
            p.color=tone("#4A6A72")
            c.drawRoundRect(r.centerX()-w*.032f,r.bottom,r.centerX()+w*.032f,r.bottom+h*.13f,3f,3f,p)
            c.drawRoundRect(r.centerX()-w*.15f,r.bottom+h*.1f,r.centerX()+w*.15f,r.bottom+h*.135f,5f,5f,p)
        }
        p.color=if(s===picked)tone("#65E7C6") else tone("#17232D")
        c.drawRoundRect(r,radius,radius,p)
        val frame=RectF(r).apply{inset(h*.038f,h*.038f)}
        path.reset();path.addRoundRect(frame,radius*.7f,radius*.7f,Path.Direction.CW)
        c.save()
        c.clipPath(path)
        p.shader=LinearGradient(r.left,r.top,r.right,r.bottom,
            tone(if(dark)"#30467C" else "#105568"),tone(if(dark)"#172B4C" else "#113339"),Shader.TileMode.CLAMP)
        c.drawPaint(p)
        for(i in 0..2) {
            path.reset();path.moveTo(r.left,r.top+h*(.36f+i*.12f))
            path.cubicTo(r.left+w*.48f,r.top+h*(1.3f+i*.16f),r.left+w*.54f,r.top+h*(.08f+i*.33f),r.right,r.top+h*(.22f+i*.18f))
            path.lineTo(r.right,r.bottom);path.lineTo(r.left,r.bottom);path.close()
            val colors=if(dark)listOf("#8093FF","#536ACC","#273C83") else listOf("#60E6C6","#1DA99A","#12626D")
            p.shader=LinearGradient(r.left,r.top,r.right,r.bottom,tone(colors[i]),tone(if(dark)"#213762" else "#105767"),Shader.TileMode.CLAMP)
            c.drawPath(path,p)
        }
        p.shader=null;c.restore()
        p.color=tone(if(s===picked)bright else accent)
        p.style=Paint.Style.STROKE;p.strokeWidth=h*.011f
        c.drawRoundRect(r,radius,radius,p)
        p.style=Paint.Style.FILL
        p.textAlign=Paint.Align.CENTER;p.color=Color.WHITE
        p.typeface=Typeface.create("sans-serif-medium",Typeface.NORMAL)
        p.textSize=h*(if(console).16f else .4f)
        c.drawText(if(console)"Yun Link" else s.index.toString(),r.centerX(),r.centerY()-(p.ascent()+p.descent())/2,p)
        if(!console) {
            p.textSize=minOf(d(14).toFloat(),w/7)
            p.color=tone(if(s.selected)mint else bright)
            val name=android.text.TextUtils.ellipsize(s.name,android.text.TextPaint(p),w,android.text.TextUtils.TruncateAt.END)
            c.drawText(name.toString(),r.centerX(),r.bottom+d(if(height<d(185))15 else 21),p)
        }
    }
}
