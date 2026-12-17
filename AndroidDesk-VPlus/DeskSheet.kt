// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.app.Activity
import android.app.Dialog
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.view.*
import android.widget.*
import kotlin.math.roundToInt

/** AndroidDesk chooser/editor shared by the settings workspace and live sessions. */
internal class DeskSheet(private val host:Activity, title:String) :
    Dialog(host, android.R.style.Theme_Material_Light_Dialog_NoActionBar) {
    private fun dp(n:Int)=(host.resources.displayMetrics.density*n).roundToInt()
    private fun shape(hex:String,r:Int=14)=GradientDrawable().apply {
        cornerRadius=dp(r).toFloat()
        setColor(Color.parseColor(hex))
    }
    private fun column()=LinearLayout(host).apply{orientation=LinearLayout.VERTICAL}
    private fun text(value:String,bold:Boolean=false)=TextView(host).apply {
        text=value
        textSize=16f
        if(bold)typeface=Typeface.DEFAULT_BOLD
        setTextColor(Color.parseColor("#152A49"))
        gravity=Gravity.CENTER_VERTICAL
        setPadding(dp(14),dp(10),dp(14),dp(10))
    }
    private val root=column()
    private val body=column()
    private val buttons=LinearLayout(host)
    private val scroll=ScrollView(host).apply{addView(body)}
    private var primary:View?=null
    private var preferred:View?=null
    private var maxHeightFraction:Float?=null
    fun bounded()=apply{maxHeightFraction=.84f}
    init {
        root.setPadding(dp(12),dp(10),dp(12),dp(12))
        root.addView(text(title,true).apply{textSize=20f},-1,-2)
        root.addView(scroll,LinearLayout.LayoutParams(-1,-2,1f))
        root.addView(buttons,-1,-2)
        setContentView(root)
        window?.setBackgroundDrawable(shape("#FFFFFF",22))
        window?.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        setCanceledOnTouchOutside(true)
        button("取消",false){cancel()}
    }
    private fun button(label:String,accent:Boolean,fn:()->Unit){
        val btn=text(label,true).apply{
            minHeight=dp(46)
            gravity=Gravity.CENTER
            background=shape(if(accent)"#2257E3" else "#EAF1FF")
            setTextColor(Color.parseColor(if(accent)"#FFFFFF" else "#2257E3"))
            isFocusable=true
            setOnClickListener{fn()}
        }
        buttons.addView(btn,LinearLayout.LayoutParams(0,-2,1f).apply{setMargins(dp(4),dp(10),dp(4),0)})
        if(accent)primary=btn
    }
    fun content(view:View)=apply {body.addView(view,-1,-2)}
    fun detail(message:String)=apply{content(text(message).apply{setTextIsSelectable(true)})}
    fun applyButton(label:String,fn:()->Boolean)=apply{button(label,true){if(fn())dismiss()}}
    fun <T> choices(items:Map<T,String>,current:T?,why:(T)->String?={null},choose:(T)->Unit)=apply{
        for((id,label) in items){
            val reason=why(id)
            val selected=current==id
            val choice=text((if(selected)"✓    " else "")+label+(reason?.let{"\n$it"}?:""),selected).apply {
                minHeight=dp(50)
                isSelected=selected
                setTextColor(Color.parseColor(when{reason!=null->"#62758F";selected->"#2257E3";else->"#152A49"}))
                background=android.graphics.drawable.RippleDrawable(android.content.res.ColorStateList.valueOf(0x242457E3),
                    shape(if(selected)"#E6EFFF" else "#F5F8FD"),null)
                isEnabled=reason==null
                isFocusable=isEnabled
                setOnClickListener {dismiss();choose(id)}
            }
            if(selected)preferred=choice
            body.addView(choice,LinearLayout.LayoutParams(-1,-2).apply{topMargin=dp(5)})
        }
    }
    fun checks(labels:List<String>,flags:BooleanArray,save:(BooleanArray)->Unit)=apply{
        labels.forEachIndexed {i,label->
            val choice=CheckBox(host).apply{
                text=label;textSize=16f;minHeight=dp(48);isChecked=flags[i]
                buttonTintList=android.content.res.ColorStateList.valueOf(Color.parseColor("#2257E3"))
                setTextColor(Color.parseColor("#152A49"))
                setOnCheckedChangeListener { _,on->flags[i]=on }
            }
            content(choice)
        }
        applyButton("保存"){save(flags);true}
    }
    override fun show(){
        if(host.isFinishing || host.isDestroyed)return
        super.show()
        val screen=host.resources.displayMetrics
        window?.setLayout(minOf(dp(508),screen.widthPixels-dp(28)),maxHeightFraction?.let{(screen.heightPixels*it).toInt()}?:-2)
        root.alpha=0f;root.translationY=dp(10).toFloat()
        root.animate().alpha(1f).translationY(0f).setDuration(155).start()
        preferred?.let{v->scroll.post{scroll.scrollTo(0,(v.top-(scroll.height-v.height)/2).coerceAtLeast(0))}}
    }
}
