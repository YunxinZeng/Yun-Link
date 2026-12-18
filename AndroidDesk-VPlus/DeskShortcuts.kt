// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.app.Activity
import android.content.Intent
import android.graphics.Color
import android.widget.*
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.*
import com.google.zxing.integration.android.IntentIntegrator
import com.limelight.gamemenu.SpecialKeyShareCodec as Codec
import com.limelight.gamemenu.SpecialKeyLabeler

internal class DeskShortcuts(private val game:Game,private val ui:DeskLive){
    private val editor=DeskKeyCodec(game)
    private val gallery=20721
    private fun list()=CustomKeyRepository.load(game,true)
    private fun save(keys:List<CustomKeyData>){
        if(CustomKeyRepository.save(game,keys))open() else ui.note("快捷键","无法写入配置")
    }
    fun open(){
        val keys=list()
        val actions=linkedMapOf<String,()->Unit>(
            "新建组合键" to {edit(keys,-1)},
            "导入快捷键" to ::load,
            "分享快捷键" to {share(keys)}
        )
        keys.forEachIndexed{i,key->
            actions["${i+1}    "+key.name]={manage(keys,i)}
        }
        ui.menu("快捷键",actions)
    }
    private fun manage(keys:List<CustomKeyData>,i:Int){
        val key=keys[i]
        val actions=linkedMapOf<String,()->Unit>(
            "发送至主机" to {StreamActionExecutor(game,{game.conn}).sendKeys(key.keys)},
            "编辑" to {edit(keys,i)},
            "删除" to {ui.show(DeskSheet(game,"删除快捷键").detail(key.name).applyButton("删除"){
                save(keys.toMutableList().apply{removeAt(i)});true
            })}
        )
        if(i>0)actions["向上移动"]={save(keys.toMutableList().apply{add(i-1,removeAt(i))})}
        if(i<keys.lastIndex)actions["向下移动"]={save(keys.toMutableList().apply{add(i+1,removeAt(i))})}
        ui.menu(key.name+"    "+key.keys.joinToString(" + "){SpecialKeyLabeler.windowsHex(it)},actions)
    }
    private fun input(h:String,v:String="")=EditText(game).apply{
        hint=h;setText(v);setTextColor(Color.DKGRAY);setHintTextColor(Color.GRAY)
    }
    private fun edit(keys:List<CustomKeyData>,i:Int){
        val key=keys.getOrNull(i)
        val name=input("名称",key?.name.orEmpty())
        val short=input("简称（可选）",key?.shortLabel.orEmpty())
        val codes=input("Windows 键码，例如 0x11 0x43",key?.keys?.joinToString(" "){SpecialKeyLabeler.windowsHex(it)}.orEmpty())
        ui.show(DeskSheet(game,"组合键").content(name).content(short).content(codes).applyButton("保存"){
            val item=Codec.ShareItem(name.text.toString(),short.text.toString().ifBlank{null},codes.text.toString().trim().split(Regex("[ ,+]+")))
            when(val result=Codec.decode(Codec.encodeJson(Codec.SharePack(game.getString(R.string.app_label),listOf(item))))){
                is Codec.DecodeResult.Failure->{codes.error=game.getString(result.errorMessageRes);false}
                is Codec.DecodeResult.Success->{
                    val new=editor.merged(result.pack,DeskKeyCodec.SPECIAL_KEY_IMPORT_DUPLICATE_ID).last()
                    save(keys.toMutableList().apply{if(i<0)add(new) else set(i,new)});true
                }
            }
        })
    }
    private fun load(){
        ui.menu("导入方式",linkedMapOf(
            "扫描二维码" to {
                runCatching{IntentIntegrator(game).setDesiredBarcodeFormats(IntentIntegrator.QR_CODE)
                    .setBeepEnabled(false).setOrientationLocked(false).initiateScan()}
                    .onFailure{ui.note("扫码","请检查相机权限")}
            },
            "从相册选择" to {
                game.startActivityForResult(Intent(Intent.ACTION_GET_CONTENT).apply{
                    addCategory(Intent.CATEGORY_OPENABLE);type="image/*"
                },gallery)
            },
            "粘贴配置" to {
                val text=input("粘贴配置文本或二维码内容")
                ui.show(DeskSheet(game,"导入快捷键").content(text).applyButton("预览"){preview(text.text.toString());true})
            }
        ))
    }
    fun result(code:Int,result:Int,data:Intent?){
        if(result!=Activity.RESULT_OK)return
        if(code==IntentIntegrator.REQUEST_CODE)IntentIntegrator.parseActivityResult(code,result,data)?.contents?.let(::preview)
        if(code==gallery)data?.data?.let{uri->
            game.lifecycleScope.launch{
                val raw=withContext(Dispatchers.IO){runCatching{editor.decodeQrTextFromUri(uri)}.getOrNull()}
                if(raw!=null)preview(raw) else ui.note("导入快捷键","未识别到二维码")
            }
        }
    }
    private fun preview(raw:String){
        when(val result=Codec.decode(raw)){
            is Codec.DecodeResult.Failure->ui.note("无法导入",game.getString(result.errorMessageRes))
            is Codec.DecodeResult.Success->{
                val pack=result.pack
                val strategies=linkedMapOf(DeskKeyCodec.SPECIAL_KEY_IMPORT_MERGE_ID to "合并并跳过重复",
                    DeskKeyCodec.SPECIAL_KEY_IMPORT_UPDATE_ID to "更新匹配项", DeskKeyCodec.SPECIAL_KEY_IMPORT_DUPLICATE_ID to "追加全部",
                    DeskKeyCodec.SPECIAL_KEY_IMPORT_REPLACE_ID to "替换全部")
                ui.show(DeskSheet(game,"导入 ${pack.items.size} 项").detail(pack.items.joinToString("、"){it.name}).choices(strategies,null){id->
                    if(id==DeskKeyCodec.SPECIAL_KEY_IMPORT_REPLACE_ID)
                        ui.show(DeskSheet(game,"覆盖当前快捷键？").applyButton("替换"){save(editor.merged(pack,id));true})
                    else save(editor.merged(pack,id))
                })
            }
        }
    }
    private fun share(keys:List<CustomKeyData>){
        ui.show(DeskSheet(game,"选择分享项").checks(keys.map{it.name},BooleanArray(keys.size){true}){flags->
            val selected=keys.filterIndexed{i,_->flags[i]}
            if(selected.isNotEmpty()){
                val pack=editor.specialKeyPackFor(selected)
                val view=DeskSheet(game,"快捷键包")
                Codec.toQrUri(pack)?.let{uri->
                    val bitmap=runCatching{editor.createSpecialKeyQrBitmap(uri)}.getOrNull()
                    if(bitmap!=null)view.content(ImageView(game).apply{setImageBitmap(bitmap);adjustViewBounds=true})
                }
                ui.show(view.detail(Codec.encodeJson(pack)))
            }
        })
    }
}
