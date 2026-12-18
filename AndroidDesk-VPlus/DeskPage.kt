// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk, 2026-12-16. Navigation and local documents, leaving the V+ stream stack intact.
package com.limelight

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.res.Configuration
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.hardware.Sensor
import android.hardware.SensorManager
import android.media.MediaCodecList
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.DocumentsContract as Docs
import android.view.*
import android.widget.*
import androidx.preference.PreferenceManager
import com.limelight.preferences.PreferenceConfiguration

import java.util.concurrent.Executors
import kotlin.math.roundToInt

abstract class DeskPage : Activity() {
    protected val ink = "#152A49"
    protected val muted = "#516988"
    protected val blue = "#2257E3"
    protected val white = "#FFFFFF"
    protected val wide get() = resources.configuration.screenWidthDp >= 680
    protected val dp get() = resources.displayMetrics.density
    protected fun px(n:Int) = (dp*n).roundToInt()
    protected fun toast(s:String) = Toast.makeText(this,s,Toast.LENGTH_LONG).show()
    protected fun box(vararg colors:String, radius:Int=20) =
        GradientDrawable(GradientDrawable.Orientation.TL_BR,colors.map {Color.parseColor(it)}.toIntArray().let { if(it.size==1) intArrayOf(it[0],it[0]) else it }).apply {cornerRadius=px(radius).toFloat()}
    // Measure against the parent's post-inset width. Using the display width
    // clips pages on landscape devices with a left or right camera cutout.
    protected fun pageColumn(pad:Int,maxDp:Int):LinearLayout =
        object:LinearLayout(this@DeskPage){
            override fun onMeasure(widthMeasureSpec:Int,heightMeasureSpec:Int){
                val limit=px(maxDp)
                val bounded=if(View.MeasureSpec.getSize(widthMeasureSpec)>limit)
                    View.MeasureSpec.makeMeasureSpec(limit,View.MeasureSpec.EXACTLY) else widthMeasureSpec
                super.onMeasure(bounded,heightMeasureSpec)
            }
        }.apply{orientation=LinearLayout.VERTICAL;setPadding(px(pad),px(pad),px(pad),px(pad))}
    protected fun col(p:Int=0) = LinearLayout(this).apply {orientation=LinearLayout.VERTICAL; setPadding(px(p),px(p),px(p),px(p))}
    protected fun LinearLayout.add(v:View, gap:Int=0, weight:Float=0f) {
        val row=orientation==LinearLayout.HORIZONTAL
        addView(v,LinearLayout.LayoutParams(if(weight>0) 0 else -1,if(row) -1 else -2,weight).apply{
            if(row) marginStart=px(gap) else topMargin=px(gap)
        })
    }
    protected fun LinearLayout.label(s:String,size:Int=15,color:String=ink,bold:Boolean=false,gap:Int=0):TextView =
        TextView(this@DeskPage).also { t ->
            t.text=s;t.textSize=size.toFloat();t.setTextColor(Color.parseColor(color));t.setLineSpacing(0f,1.13f)
            if(bold) t.setTypeface(Typeface.DEFAULT,Typeface.BOLD)
            add(t,gap)
        }
    protected fun LinearLayout.action(s:String,primary:Boolean=false,gap:Int=10, click:()->Unit){
        val t=label(s,15,if(primary)white else blue,true,gap)
        t.gravity=Gravity.CENTER;t.minHeight=px(49);t.setPadding(px(10),px(10),px(10),px(10))
        t.background=android.graphics.drawable.RippleDrawable(android.content.res.ColorStateList.valueOf(0x274163F4),
            if(primary)box("#2465F8","#304BE0",radius=14) else box("#EAF1FF",radius=14),null)
        t.setOnClickListener{click()}; t.isFocusable=true
    }
    protected fun LinearLayout.pair(left:LinearLayout,right:LinearLayout) {
        val row=col()
        if(wide) row.orientation=LinearLayout.HORIZONTAL
        val w=if(wide) 1f else 0f
        row.add(left,0,w);row.add(right,14,w);add(row,14)
    }
}
