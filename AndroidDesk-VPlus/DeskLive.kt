// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.app.Dialog
import android.content.Intent
import android.graphics.Color
import android.view.*
import android.widget.*
import com.limelight.binding.input.GameInputDevice
import com.limelight.gamemenu.*
import com.limelight.preferences.*
import com.limelight.perfhud.*

/** Only create controllers for the tool that was opened. No input escapes into the stream. */
internal class DeskLive(private val game:Game, private val parent:Dialog, private val device:GameInputDevice?){
    var child:Dialog?=null
        private set
    private val executor=StreamActionExecutor(game,{game.conn})
    private val quick=DeskShortcuts(game,this)
    fun result(code:Int,result:Int,data:Intent?)=quick.result(code,result,data)
    fun show(d:Dialog){
        if(!parent.isShowing)return
        child?.dismiss()
        child=d
        d.show()
    }
    fun dispose(){child?.dismiss();child=null}
    fun note(title:String,body:String)=show(DeskSheet(game,title).detail(body))
    fun menu(title:String,actions:Map<String,()->Unit>){
        show(DeskSheet(game,title).choices(actions.keys.associateWith{it},null){actions.getValue(it).invoke()})
    }
    private fun labels(key:String):Map<String,String>{
        val spec=deskParameters.getValue(key)
        return DisplayChoiceLists.labelLookup(game.resources,spec.names,spec.values)
    }
    fun options(key:String,current:String,save:(String)->Unit){
        show(DeskSheet(game,game.getString(deskParameters.getValue(key).title)).choices(labels(key),current,choose=save))
    }
    fun execute(id:String){
        parent.dismiss()
        executor.execute(id)
    }
    fun keys()=quick.open()
    fun tools(){
        val actions=linkedMapOf<String,()->Unit>(
            "音频触觉" to ::audio,"陀螺仪" to ::gyro,"波形触觉" to ::wave,
            "USB 设备与转发" to {parent.dismiss();game.showUsbForwarding()},
            "鼠标桌面模式" to {parent.dismiss();game.toggleExternalMouseDesktopMode()},
            "仅移动鼠标" to {parent.dismiss();game.toggleMouseMoveOnly()}
        )
        StreamActionRegistry.getAllActions(null).values.filter{it.id !in setOf("open_menu","quit")}.forEach { item->
            val title=if(item.labelRes!=0)game.getString(item.labelRes) else item.label
            actions[title]={
                if(item.id in setOf("send_sleep","send_alt_f4","unlock_host"))show(
                    DeskSheet(game,title).detail("将向配对的主机发送此操作。").applyButton("继续"){execute(item.id);true})
                else execute(item.id)
            }
        }
        menu("会话工具",actions)
    }
    fun performance(){
        val modes=linkedMapOf(Game.PerformanceOverlayMode.HIDDEN to "隐藏",
            Game.PerformanceOverlayMode.FLOATING to "浮动",Game.PerformanceOverlayMode.LOCKED to "锁定")
        val actions=linkedMapOf<String,()->Unit>(
            "显示状态    ·    "+modes[game.performanceOverlayMode] to {
                show(DeskSheet(game,"显示状态").choices(modes,game.performanceOverlayMode,choose=game::setPerformanceOverlayMode))
            },
            "统计样式" to {options("list_perf_overlay_style",game.perfOverlayStyle.prefValue){game.setPerfOverlayStyle(PerfHudDensity.fromPreference(it))}},
            "手势" to {show(DeskSheet(game,"手势").choices(linkedMapOf(PerfOverlayGestures.FULL to "全部手势",PerfOverlayGestures.LONG_ONLY to "仅长按"),game.perfOverlayGestureMode,choose=game::setPerfOverlayGestureMode))},
            "统计指标" to {
                val choices=DisplayChoiceLists.labelLookup(game.resources,R.array.perf_overlay_display_items_names,R.array.perf_overlay_display_items_values)
                    .filterKeys{it!="battery"||com.limelight.utils.UiHelper.hasDisplayableBattery(game)}
                val keys=choices.keys.toList()
                val set=PerfOverlayDisplayItemsPreference.getSelectedItems(game)?:PerfOverlayDisplayItemsPreference.getDefaultDisplayItems(game)
                show(DeskSheet(game,"统计指标").checks(choices.values.toList(),BooleanArray(keys.size){keys[it] in set}){flags->
                    game.setPerfOverlayDisplayItems(keys.filterIndexed{i,_->flags[i]}.toSet())
                })
            }
        )
        if(game.hasCustomPerfOverlayPosition)actions["重置浮层位置"]=game::resetPerfOverlayPosition
        menu("性能统计",actions)
    }
    fun crown(){
        val manager=game.controllerManager
        val enabled=game.isCrownFeatureEnabled
        val actions=linkedMapOf<String,()->Unit>()
        actions[if(enabled)"关闭王冠" else "启用王冠"]={game.isCrownFeatureEnabled=!enabled;crown()}
        if(enabled && manager!=null){
            actions["显示或隐藏控件"]={game.toggleVirtualControllerVisibility()}
            actions["触控响应"]={
                val active=manager.pageConfigController?.toggleTouchEnabled()
                note("触控响应",when(active){true->"已开启";false->"已关闭";null->"当前布局未就绪"})
            }
            actions["管理配置"]={manager.pageConfigController?.let{
                parent.dismiss();game.setcurrentBackKeyMenu(Game.BackKeyMenuMode.NO_MENU_LOCKED);it.open()
            }}
            actions["编辑布局"]={manager.elementController?.let{editor->
                parent.dismiss()
                game.toggleBackKeyMenuType()
                game.setcurrentBackKeyMenu(Game.BackKeyMenuMode.NO_MENU)
                editor.enterEditMode{game.reopenCrownGameMenu(device)}
                manager.superPagesController?.let{if(it.pageNow===it.pageNull)it.returnOperation()}
            }}
            actions["智能布局"]={
                val flow=CrownAiLayoutSheet(game,{parent.isShowing},{
                    manager.pageConfigController?.let{parent.dismiss();game.setcurrentBackKeyMenu(Game.BackKeyMenuMode.NO_MENU_LOCKED);it.open()}
                },{name->parent.dismiss();Toast.makeText(game,"已应用 "+name,Toast.LENGTH_SHORT).show()})
                child=flow.show().apply{
                    setOnDismissListener{flow.close()}
                    setOnKeyListener{_,code,e->code==KeyEvent.KEYCODE_BACK && e.action==KeyEvent.ACTION_UP && flow.handleBack()}
                }
                flow.start()
            }
            actions["返回键行为"]={parent.dismiss();game.toggleBackKeyMenuType()}
            if(game.canUndoCrownAiProfile())actions["撤销智能布局"]=game::undoCrownAiProfile
            if(game.hasRememberedCrownAiProfile())actions["取消记住此布局"]=game::forgetCrownAiProfile
            if(CrownAiLayoutSheet.hasFramePermission(game))actions["撤销画面授权"]={CrownAiLayoutSheet.clearFramePermission(game)}
        }
        menu("王冠与布局",actions)
    }
    private fun adjust(title:String,start:Int,low:Int,high:Int,preview:(Int)->Unit,save:()->Unit){
        val label=TextView(game).apply{setTextColor(Color.parseColor("#2257E3"));textSize=18f;text=start.toString()}
        val bar=SeekBar(game).apply{
            contentDescription=title;max=high-low;progress=start-low
            setOnSeekBarChangeListener(object:SeekBar.OnSeekBarChangeListener{
                override fun onStartTrackingTouch(v:SeekBar){}
                override fun onStopTrackingTouch(v:SeekBar){}
                override fun onProgressChanged(v:SeekBar,p:Int,user:Boolean){if(user){label.text=(low+p).toString();preview(low+p)}}
            })
        }
        val sheet=DeskSheet(game,title).content(label).content(bar).applyButton("保存"){save();true}
        sheet.setOnCancelListener{preview(start)}
        show(sheet)
    }
    fun audio(){
        val c=AudioHapticsCardController(game)
        val s=c.snapshot()
        menu("音频触觉"+if(s.pendingRestart)" · 重连后生效" else "",linkedMapOf(
            (if(s.enabled)"关闭触觉" else "开启触觉") to {c.setEnabled(!s.enabled);audio()},
            "震动强度    ·    ${s.strength}" to {adjust("震动强度",s.strength,0,com.limelight.binding.audio.AudioVibrationService.MAX_STRENGTH,{c.previewStrength(it.toFloat())},c::persistStrength)},
            "模式" to {options("list_audio_vibration_mode",s.mode,c::setMode)},
            "场景" to {options("list_audio_vibration_scene",s.scene.toString()){c.setScene(it.toInt())}},
            "重置调节" to {c.resetTuning();audio()}
        ))
    }
    fun gyro(){
        val c=GyroCardController(game)
        val s=c.snapshot()
        menu("陀螺仪",linkedMapOf(
            (if(s.enabled)"关闭陀螺仪" else "开启陀螺仪") to {c.setEnabled(!s.enabled);gyro()},
            (if(s.mouseMode)"改用右摇杆" else "改用鼠标") to {c.setMouseMode(!s.mouseMode);gyro()},
            "激活方式    ·    ${s.activationKeyLabel}" to {show(DeskSheet(game,"激活方式").choices(c.activationChoices(),game.prefConfig.gyroActivationKeyCode,choose=c::selectActivation))},
            "灵敏度    ·    ${s.sensitivity}×" to {adjust("灵敏度（%）",(s.sensitivity*100).toInt(),50,1000,{c.previewSensitivity(it/100f)},c::persistSensitivity)},
            "水平反转    ·    "+(if(s.invertX)"开" else "关") to {c.setInvertX(!s.invertX);gyro()},
            "垂直反转    ·    "+(if(s.invertY)"开" else "关") to {c.setInvertY(!s.invertY);gyro()}
        ))
    }
    fun wave(){
        val c=WaveformHapticsCardController(game)
        val body=LinearLayout(game).apply{orientation=LinearLayout.VERTICAL}
        val sheet=DeskSheet(game,"波形触觉").content(body)
        c.start{state->
            body.removeAllViews()
            if(state.routes.isEmpty())body.addView(TextView(game).apply{text="暂无可测试的触觉设备，请先连接兼容的手柄。";setTextColor(Color.DKGRAY)})
            state.routes.forEach{r->
                body.addView(Button(game).apply{
                    text=r.label+"   ·   "+r.status
                    isEnabled=r.canTest||r.testing
                    setOnClickListener{c.toggleWaveformTest(r.id,r.testing)}
                },-1,-2)
            }
        }
        sheet.setOnDismissListener{c.dispose()}
        show(sheet)
    }
}
