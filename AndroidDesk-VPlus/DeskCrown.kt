// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.graphics.drawable.ColorDrawable
import androidx.activity.ComponentDialog
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.platform.ComposeView
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.*
import com.limelight.binding.input.advance_setting.ai.CrownAiLayout
import com.limelight.gamemenu.CrownAiLayoutSheet
import com.limelight.gamemenu.CrownAiLayoutSheet.Step

internal object DeskCrown {
    private val blue=Color(0xff2257e3)
    private val ink=Color(0xff152a49)
    fun attach(owner:ComponentDialog,game:Game,model:CrownAiLayoutSheet){
        owner.window?.setBackgroundDrawable(ColorDrawable(android.graphics.Color.TRANSPARENT))
        owner.setContentView(ComposeView(game).apply{setContent{
            MaterialTheme(colorScheme=lightColorScheme(primary=blue,onSurface=ink)){
                Surface(shape=RoundedCornerShape(20.dp),color=Color.White){
                    Column(Modifier.widthIn(max=510.dp).heightIn(max=540.dp).verticalScroll(rememberScrollState()).padding(18.dp),verticalArrangement=Arrangement.spacedBy(10.dp)){
                        Text("王冠  /  智能布局",fontSize=21.sp,color=ink)
                        if(model.error!=0)Text(stringResource(model.error),color=Color(0xffab361b))
                        editor(owner,model)
                        if(model.authorized && model.step in listOf(Step.Name,Step.Preview,Step.Unavailable))
                            TextButton(onClick=model::revokeCapture){Text("撤销此主机的画面授权")}
                        if(model.step!=Step.Save)TextButton(onClick={if(!model.handleBack())owner.cancel()}){Text("返回")}
                    }
                }
            }
        }})
    }
    @Composable private fun action(name:String,fn:()->Unit){
        Button(onClick=fn,modifier=Modifier.fillMaxWidth(),shape=RoundedCornerShape(12.dp)){Text(name)}
    }
    @Composable private fun editor(owner:ComponentDialog,m:CrownAiLayoutSheet){
        when(m.step){
            Step.Check,Step.Generate,Step.Save->{
                Text(when(m.step){Step.Check->"正在检查主机支持";Step.Generate->"主机正在生成布局";else->"正在保存新配置"})
                LinearProgressIndicator(Modifier.fillMaxWidth())
            }
            Step.Consent->{
                m.frame?.let{Image(it.asImageBitmap(),"待授权的会话画面",Modifier.fillMaxWidth().heightIn(max=140.dp))}
                Text(stringResource(R.string.crown_ai_consent))
                if(m.host!=null)Row(verticalAlignment=Alignment.CenterVertically){
                    Checkbox(m.rememberCapture,{m.rememberCapture=it});Text("记住此主机的画面授权")
                }
                action("仅使用游戏名称"){m.step=Step.Name}
                action("允许发送此画面",m::allowCapture)
            }
            Step.Name->{
                OutlinedTextField(m.gameName,{m.gameName=it.take(CrownAiLayout.MAX_GAME_NAME_LENGTH)},
                    label={Text("游戏名称")},singleLine=true)
                if(m.gameName.isNotBlank())action("按名称生成"){m.generate(false)}
            }
            Step.Preview->{
                val draft=m.draft?:return
                Text(draft.gameName?:m.gameName,fontSize=17.sp)
                val area=m.viewport
                if(area!=null)Box(Modifier.fillMaxWidth().aspectRatio(area.width.toFloat()/area.height).background(ink)){
                    val video=area.video
                    if(m.showFrame && video!=null)m.frame?.let{bitmap->
                        Canvas(Modifier.fillMaxSize()){
                            val f=size.width/area.width
                            drawImage(bitmap.asImageBitmap(),dstOffset=IntOffset((video.left*f).toInt(),(video.top*f).toInt()),
                                dstSize=IntSize((video.width()*f).toInt(),(video.height()*f).toInt()))
                        }
                    }
                    Canvas(Modifier.fillMaxSize()){
                        val f=size.width/area.width
                        m.elements.forEach{row->
                            val x=row.getAsInteger(com.limelight.binding.input.advance_setting.element.Element.COLUMN_INT_ELEMENT_CENTRAL_X)?:return@forEach
                            val y=row.getAsInteger(com.limelight.binding.input.advance_setting.element.Element.COLUMN_INT_ELEMENT_CENTRAL_Y)?:return@forEach
                            drawCircle(Color.White,10.dp.toPx(),androidx.compose.ui.geometry.Offset(x*f,y*f))
                            drawCircle(blue,7.dp.toPx(),androidx.compose.ui.geometry.Offset(x*f,y*f))
                        }
                    }
                }
                draft.controls.forEachIndexed{i,c->
                    TextButton(onClick={m.openBinding(i)}){Text(c.label+"    ·    "+c.binding+(c.cue?.let{"   $it"}?:""))}
                }
                Row(verticalAlignment=Alignment.CenterVertically){Checkbox(m.rememberGame,{m.rememberGame=it});Text("为当前游戏记住布局")}
                action("保存并应用",m::save)
                TextButton(onClick={m.editingName=true;m.step=Step.Name}){Text("更改游戏名称")}
            }
            Step.Binding->{
                val controls=m.draft?.controls?:return
                val available=CrownAiLayout.availableBindings(controls,m.bindingIndex)
                Text("修改 "+controls[m.bindingIndex].label+" 的按键")
                available.toList().chunked(3).forEach{group->
                    Row{group.forEach{key->TextButton(onClick={m.editBinding(key)},modifier=Modifier.weight(1f)){Text(key)}}}
                }
            }
            Step.Unavailable->{
                Text(stringResource(R.string.crown_ai_unavailable))
                action("使用已有配置"){owner.dismiss();m.onUseExisting()}
            }
        }
    }
}
