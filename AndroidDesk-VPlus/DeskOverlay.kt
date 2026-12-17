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

internal enum class DeskPanel { MAIN, PERFORMANCE, CROWN }

internal class DeskOverlay(private val game:Game){
    private var dialog:Dialog?=null
    private var controls:DeskLive?=null
    private val axes=mutableMapOf<Int,com.limelight.binding.input.MenuAxisNavigationState>()
    private fun target()=controls?.child?.takeIf{it.isShowing}?:dialog?.takeIf{it.isShowing}
    fun release(id:Int){axes.remove(id)}
    fun key(event:KeyEvent):Boolean{
        val owner=target()?:return false
        val mapped=when(event.keyCode){
            KeyEvent.KEYCODE_BUTTON_A->KeyEvent.KEYCODE_DPAD_CENTER
            KeyEvent.KEYCODE_BUTTON_B->KeyEvent.KEYCODE_BACK
            else->event.keyCode
        }
        owner.dispatchKeyEvent(if(mapped==event.keyCode)event else KeyEvent(event.action,mapped))
        return true
    }
    fun axes(id:Int,pairs:List<Pair<Float,Float>>):Boolean{
        if(target()==null)return false
        val transition=axes.getOrPut(id){com.limelight.binding.input.MenuAxisNavigationState()}.update(pairs)
        if(transition.changed)transition.pressedKeyCode?.let{code->
            key(KeyEvent(KeyEvent.ACTION_DOWN,code));key(KeyEvent(KeyEvent.ACTION_UP,code))
        }
        return true
    }
    fun route(page:DeskPanel){
        when(page){
            DeskPanel.PERFORMANCE->controls?.performance()
            DeskPanel.CROWN->controls?.crown()
            DeskPanel.MAIN->Unit
        }
    }
    fun onResult(code:Int,result:Int,data:android.content.Intent?){controls?.result(code,result,data)}

    val showing get()=dialog?.isShowing==true
    fun dismiss(){dialog?.dismiss()}
    fun open(controller:BitrateCardController,page:DeskPanel,device:com.limelight.binding.input.GameInputDevice?,closed:()->Unit):Boolean{
        if(game.isDestroyed||game.isFinishing)return false
        val d=Dialog(game,android.R.style.Theme_Material_Light_Dialog_NoActionBar)
        dialog=d
        val live=DeskLive(game,d,device)
        controls=live
        fun px(n:Int)=(game.resources.displayMetrics.density*n).toInt()
        fun shape(c:String)=GradientDrawable().apply{cornerRadius=px(18).toFloat();setColor(Color.parseColor(c))}
        val box=LinearLayout(game).apply{orientation=LinearLayout.VERTICAL;setPadding(px(20),px(12),px(20),px(16))}
        val content=LinearLayout(game).apply{orientation=LinearLayout.VERTICAL;setPadding(0,px(8),0,px(14))}
        fun line(s:String,heading:Boolean=false)=TextView(game).apply{
            text=s;textSize=if(heading)21f else 15f
            setTextColor(Color.parseColor("#152A49"));if(heading)typeface=Typeface.DEFAULT_BOLD
            setPadding(0,px(7),0,px(7));content.addView(this,-1,-2)
        }
        fun actions(vararg items:Pair<String,()->Unit>){
            val row=LinearLayout(game)
            items.forEach{(s,fn)->
                val t=TextView(game).apply{
                    text=s;gravity=Gravity.CENTER;minHeight=px(48);textSize=15f
                    val primary=s=="继续观看"
                    val stop=s=="停止串流"
                    setTextColor(Color.parseColor(when{primary->"#FFFFFF";stop->"#A52B37";else->"#2257E3"}))
                    val fill=shape(when{primary->"#2257E3";stop->"#FFECEE";else->"#EAF1FF"})
                    background=android.graphics.drawable.RippleDrawable(android.content.res.ColorStateList.valueOf(0x24113888),fill,null)
                    isFocusable=true;setOnClickListener{fn()}
                }
                row.addView(t,LinearLayout.LayoutParams(0,-2,1f).apply{setMargins(px(3),px(4),px(3),px(4))})
            }
            content.addView(row,-1,-2)
        }
        line("桌面串流",true)
        actions("继续观看" to {d.dismiss()},"停止串流" to {d.dismiss();game.disconnect()})
        // Keep the session exit reachable while scrolling display and input controls.
        repeat(2){val item=content.getChildAt(0);content.removeView(item);box.addView(item,-1,-2)}
        val surface=game.activeStreamView
        surface?.let{DeskVideo.surface(it.width,it.height)}
        val info=line(DeskVideo.summary()).apply{
            background=shape("#F1F5FC");textSize=14f
            setLineSpacing(px(3).toFloat(),1f)
            setPadding(px(14),px(12),px(14),px(12))
        }
        val monitor=object:Runnable{
            override fun run(){
                if(!d.isShowing)return
                info.text=DeskVideo.summary()+"\n"+DeskVideo.live()
                info.postDelayed(this,1000)
            }
        }
        val status=line("")
        val rateVisibility=if(game.prefConfig.showBitrateCard)View.VISIBLE else View.GONE
        status.visibility=rateVisibility
        val slider=SeekBar(game).apply{contentDescription="会话码率";minimumHeight=px(44)}
        slider.visibility=rateVisibility
        val draft=line("")
        val scale=line("")
        val screenVisibility=if(game.prefConfig.showDisplaySettingsCard)View.VISIBLE else View.GONE
        draft.visibility=screenVisibility;scale.visibility=screenVisibility
        fun sync(){
            val state=controller.snapshot()
            slider.max=state.maxProgress
            slider.progress=state.progress.toInt()
            status.text="${if(state.adaptiveBitrate)"智能码率" else "码率"}    ${state.selectedBitrateKbps/1000.0} Mbps"+if(state.bitrateUpdating)"    调整中" else ""
            val display=state.displayScale
            scale.text=when{
                display.loading->"正在查询桌面缩放…"
                display.available->"桌面缩放   ${display.currentPercent?:"—"}%"
                else->"桌面缩放   主机未提供可用档位"
            }
            draft.text=state.resolutionLabel+"    ·    "+state.fpsLabel+"    ·    "+state.screenModeLabel
        }
        val generation=controller.start{sync()}
        sync()
        slider.setOnSeekBarChangeListener(object:SeekBar.OnSeekBarChangeListener{
            override fun onProgressChanged(v:SeekBar,p:Int,user:Boolean){if(user){controller.previewProgress(p.toFloat());if(!v.isPressed)controller.applySelectedBitrate()}}
            override fun onStartTrackingTouch(v:SeekBar){}
            override fun onStopTrackingTouch(v:SeekBar){controller.applySelectedBitrate()}
        })
        content.addView(slider,-1,-2)
        fun pick(title:String,choices:List<DisplayChoice>,save:(String)->Unit){
            live.show(DeskSheet(game,title).choices(choices.associate{it.value to it.label},
                choices.firstOrNull{it.selected}?.value,{id->
                    choices.first{it.value==id}.let{if(it.enabled)null else it.subLabel?:"目标显示器不支持"}
                }){save(it);sync()})
        }
        if(game.prefConfig.showDisplaySettingsCard){
            actions("分辨率" to {pick("分辨率",controller.snapshot().resolutions,controller::stageResolution)},
                "帧率" to {pick("帧率",controller.snapshot().frameRates,controller::stageFrameRate)},
                "多屏" to {pick("屏幕组合",controller.snapshot().screenModes,controller::stageScreenMode)})
            actions("桌面缩放" to {
                val state=controller.snapshot().displayScale
                if(state.supportedPercents.isEmpty()){
                    controller.refreshDisplayScale()
                    live.note("桌面缩放","正在重新查询。需要支持桌面缩放的主机和可识别的目标显示器。")
                }else live.show(DeskSheet(game,"桌面缩放").choices(state.supportedPercents.associateWith{"$it%"},
                    state.currentPercent,choose=controller::setDisplayScale))
            },"应用显示更改" to {if(controller.applyDisplayDraft())d.dismiss()})
        }
        if(game.prefConfig.showBitrateCard)actions("智能码率" to {controller.setAdaptiveBitrate(!controller.snapshot().adaptiveBitrate);sync()},
            "码率策略" to {live.options("list_abr_mode",controller.snapshot().abrMode,controller::setAbrMode)},
            "触感反馈" to {controller.cycleHapticMode();live.note("触感反馈",controller.snapshot().hapticMode.label(game))})
        actions("键盘" to {d.dismiss();game.toggleKeyboard()},"手柄" to {d.dismiss();game.toggleVirtualController()},
            "性能统计" to live::performance)
        actions("王冠" to live::crown,"会话工具" to live::tools,"快捷键" to live::keys)
        val extra=mutableListOf<Pair<String,()->Unit>>()
        if(game.prefConfig.showAudioHapticsCard)extra.add("音频触觉" to live::audio)
        if(game.prefConfig.showGyroCard)extra.add("陀螺仪" to live::gyro)
        if(game.prefConfig.showWaveformHapticsCard)extra.add("波形触觉" to live::wave)
        if(extra.isNotEmpty())actions(*extra.toTypedArray())
        if(game.prefConfig.showQuickKeyCard)actions("Win" to {live.execute("send_win")},"Esc" to {live.execute("send_esc")},"切换窗口" to {live.execute("send_alt_tab")})
        actions("结束主机应用" to {live.show(DeskSheet(game,"结束主机应用").detail("未保存的内容可能丢失。")
                .applyButton("结束"){d.dismiss();game.disconnectAndQuitHost();true})})
        box.addView(ScrollView(game).apply{addView(content);isVerticalFadingEdgeEnabled=true},LinearLayout.LayoutParams(-1,0,1f))
        d.setContentView(box)
        d.setOnDismissListener{
            info.removeCallbacks(monitor);live.dispose()
            controller.stop(generation)
            if(dialog===d){dialog=null;controls=null;axes.clear();closed()}
        }
        d.show()
        d.window?.apply{
            setBackgroundDrawable(shape("#FFFFFF"))
            setLayout(minOf(px(600),game.resources.displayMetrics.widthPixels-px(28)),(game.resources.displayMetrics.heightPixels*.86f).toInt())
        }
        info.post(monitor)
        route(page)
        return d.isShowing
    }
}
