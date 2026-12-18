// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.app.Dialog
import android.view.Window
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.view.Gravity
import android.view.ViewGroup
import android.widget.*

/** In-window progress, dismissed by the V+ first-frame callback or a failure. */
class DeskConnection(private val game:Game) {
    private val dp=game.resources.displayMetrics.density
    private fun px(n:Int)=(n*dp).toInt()
    private val root=FrameLayout(game)
    private val status=TextView(game)
    fun show(){
        root.setBackgroundColor(Color.rgb(13,33,63))
        root.isClickable=true
        val body=LinearLayout(game).apply{
            orientation=LinearLayout.VERTICAL
            setPadding(px(24),px(22),px(24),px(22))
            background=GradientDrawable().apply{cornerRadius=px(22).toFloat();setColor(Color.rgb(245,248,255))}
        }
        body.addView(TextView(game).apply{
            text=game.getString(R.string.app_label)+"   /   我的电脑";textSize=14f;setTextColor(Color.rgb(39,85,190))
        })
        body.addView(TextView(game).apply{
            text="正在建立串流连接";typeface=Typeface.DEFAULT_BOLD;textSize=23f
            setTextColor(Color.rgb(18,44,81));setPadding(0,px(9),0,px(10))
        })
        body.addView(ProgressBar(game,null,android.R.attr.progressBarStyleHorizontal).apply{isIndeterminate=true})
        status.apply{
            setTextColor(Color.rgb(65,89,122));textSize=15f;text="正在核对电脑身份"
            setPadding(0,px(9),0,px(9))
        }
        body.addView(status)
        body.addView(Button(game).apply{
            text="取消连接";setTextColor(Color.rgb(22,65,154));background=GradientDrawable().apply{cornerRadius=px(12).toFloat();setColor(Color.rgb(222,234,255))};setOnClickListener{game.finish()}
        })
        root.addView(ScrollView(game).apply{addView(body)},FrameLayout.LayoutParams(
            minOf(px(440),game.resources.displayMetrics.widthPixels-px(32)),-2,Gravity.CENTER))
        game.addContentView(root,ViewGroup.LayoutParams(-1,-1))
    }
    fun setStageName(stage:String){status.text="正在协商会话   ·   $stage"}
    fun markReady(){status.text="正在等待第一帧"}
    fun delayed(){status.text="尚未收到首帧，请检查电脑共享状态。可取消后重新授权。"}
    fun dismiss(){(root.parent as? ViewGroup)?.removeView(root)}

    companion object {
        fun attachControls(game:Game, open:()->Unit){
            val owner=game.findViewById<ViewGroup>(android.R.id.content) ?: return
            if(owner.findViewWithTag<android.view.View>("desk-session")!=null)return
            fun px(n:Int)=(game.resources.displayMetrics.density*n).toInt()
            val chip=TextView(game).apply{
                tag="desk-session"
                text="会话控制"
                textSize=14f
                contentDescription="会话控制与停止串流"
                gravity=Gravity.CENTER
                setTextColor(Color.WHITE)
                background=GradientDrawable().apply{
                    cornerRadius=px(24).toFloat()
                    setColor(Color.argb(215,17,42,77))
                }
                isFocusable=true
                setOnClickListener{open()}
            }
            owner.addView(chip,FrameLayout.LayoutParams(px(100),px(46),Gravity.TOP or Gravity.END).apply{
                topMargin=px(14);marginEnd=px(24)
            })
        }
        fun failed(game:Game,detail:String,code:Int?=null){
            if(game.isFinishing||game.isDestroyed)return
            val dp=game.resources.displayMetrics.density
            fun px(n:Int)=(n*dp).toInt()
            val dialog=Dialog(game)
            dialog.requestWindowFeature(Window.FEATURE_NO_TITLE)
            val waiting=code==403
            val body=LinearLayout(game).apply{
                orientation=LinearLayout.VERTICAL
                setPadding(px(24),px(22),px(24),px(22))
                background=GradientDrawable().apply{
                    cornerRadius=px(20).toFloat()
                    setColor(Color.WHITE)
                }
            }
            fun line(value:String,sp:Float,color:Int,bold:Boolean=false) {
                body.addView(TextView(game).apply{
                    text=value;textSize=sp;setTextColor(color)
                    if(bold)typeface=Typeface.DEFAULT_BOLD
                    setPadding(0,0,0,px(12))
                })
            }
            line("我的电脑   /   桌面串流",14f,Color.rgb(45,83,167))
            line(if(waiting)"请在电脑上允许共享" else "未建立桌面串流",22f,Color.rgb(15,40,73),true)
            val reason=if(waiting) "在电脑点「桌面串流」，确认局域网已开启，选中本机并点「允许本次共享」。请在 60 秒内重试，每次结束后需重新允许。" else when(code){
                415 -> "请核对电脑主屏尺寸与画质请求。当前支持主屏原尺寸、SDR 及 NVIDIA 硬件编码。"
                409 -> "电脑正在与其他设备共享。请先在电脑上停止共享。"
                461 -> "缺少加密媒体或控制通道。请核对双端版本后重试。"
                503 -> "电脑暂时无法建立媒体会话。请检查电脑端版本与编码状态。"
                else -> detail.substringBefore("\n\n")
            }
            line(reason,16f,Color.rgb(51,73,105))
            if(code!=null)line("连接状态   ·   $code",13f,Color.rgb(76,98,126))
            body.addView(Button(game).apply{
                text="返回我的电脑";setTextColor(Color.WHITE);textSize=16f
                background=GradientDrawable().apply{cornerRadius=px(13).toFloat();setColor(Color.rgb(35,81,196))}
                setOnClickListener{dialog.dismiss();game.finish()}
            },LinearLayout.LayoutParams(-1,-2).apply{topMargin=px(5)})
            dialog.setContentView(ScrollView(game).apply{addView(body)})
            dialog.setOnCancelListener{game.finish()}
            dialog.setOwnerActivity(game)
            dialog.window?.setBackgroundDrawableResource(android.R.color.transparent)
            dialog.show()
            dialog.window?.setLayout(minOf(px(460),game.resources.displayMetrics.widthPixels-px(32)),-2)
        }
    }
}
