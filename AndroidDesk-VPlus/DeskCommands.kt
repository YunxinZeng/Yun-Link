// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.app.AlertDialog
import android.content.*
import android.net.Uri
import android.text.InputType
import android.view.*
import android.widget.*
import android.media.*
import com.limelight.preferences.*
import com.limelight.perfhud.PerfOverlayGestures
import com.limelight.binding.input.advance_setting.share.CrownProfileShareManager as Crown
import com.limelight.binding.input.advance_setting.config.PageConfigController
import com.limelight.binding.input.advance_setting.sqlite.SuperConfigDatabaseHelper
import com.limelight.binding.input.StickCenterStore
import com.limelight.framegen.FramegenInterceptor
import com.limelight.utils.ConfigurationSyncManager as Sync
import com.limelight.services.KeyboardAccessibilityEnabler
import kotlinx.coroutines.*
import java.io.File
import java.net.URL

internal object DeskProduct {
    const val repository="https://github.com/YunxinZeng/Yun-Link"
    const val description="在电脑和手机、平板之间投屏、传文件、共享剪贴板，也能用安卓设备远程操作 Windows 桌面。"
    const val credit="串流功能基于 qiin2333 / Moonlight V+ 12.18.11 和 Moonlight Android，保留原作者版权，遵循 GPL v3。"
}

internal class DeskCommands(val page:DeskSettings){
    private val prefs get()=page.store.prefs
    private val sync by lazy{Sync(page)}
    private val db by lazy{SuperConfigDatabaseHelper(page.applicationContext)}
    private var exportId:Long?=null
    private fun pick(code:Int,action:String=Intent.ACTION_OPEN_DOCUMENT,type:String="*/*",file:String?=null){
        page.startActivityForResult(Intent(action).apply{
            if(action!=Intent.ACTION_OPEN_DOCUMENT_TREE){this.type=type;addCategory(Intent.CATEGORY_OPENABLE)}
            if(file!=null)putExtra(Intent.EXTRA_TITLE,file)
        },code)
    }
    private fun work(t:String,load:()->String){
        page.jobs.launch {
            val result=try{withContext(Dispatchers.IO){load()}}
            catch(e:CancellationException){throw e}
            catch(e:Exception){"操作失败（"+e.javaClass.simpleName+"），请检查文件、设备支持及授权。"}
            page.refresh();page.message(t,result)
        }
    }
    private fun url(s:String){
        runCatching{page.startActivity(Intent(Intent.ACTION_VIEW,Uri.parse(s)))}.onFailure{page.message("地址",s)}
    }
    private fun multi(t:String,names:List<String>,flags:BooleanArray,save:(BooleanArray)->Unit){
        DeskSheet(page,t).checks(names,flags,save).show()
    }
    fun run(p:DeskParam,t:String){
        val key=p.key
        when(key){
            "capability_diagnostic"->work(t){
                val modes=if(android.os.Build.VERSION.SDK_INT>=23)page.store.display.supportedModes.map{"${it.physicalWidth} × ${it.physicalHeight}   ${it.refreshRate} Hz"}.distinct() else emptyList()
                val decoders=MediaCodecList(MediaCodecList.ALL_CODECS).codecInfos.filter{!it.isEncoder && it.supportedTypes.any {mime->mime.startsWith("video/")}}
                (modes+listOf(if(page.store.hdrReady)"支持 HDR" else "未报告 HDR 支持","视频解码器")+decoders.map{it.name}).joinToString("\n")
            }
            "pyrowave_capability_diagnostic"->page.jobs.launch{
                val r=PyrowaveCapabilityProbe.collect()
                page.message(t,"运行库  ${r.runtimeAvailable}\nVulkan  ${vulkanVersionString(r.loaderVersion)}\nGPU 前端  ${r.gpuFrontendAvailable}\n可用设备  ${r.devices.count{r.hasSurfacePrerequisites(it)}} / ${r.devices.size}\n"+(r.failure?.toString()?:""))
            }
            "pref_framegen_pick_lossless_dll"->pick(321)
            "pref_framegen_selftest"->work(t){if(FramegenInterceptor.isAvailable())FramegenInterceptor().selfTest().toString() else page.getString(R.string.toast_framegen_unavailable)}
            "controller_diagnostic"->page.message(t,DeskPad.connected().joinToString("\n",transform=DeskPad::explain).ifEmpty{"未发现控制器，连接后重试。"}+"\n动态轴与按键可在工作台的手柄检测中查看。")
            "controller_mouse_settings"->mouse()
            "stick_calibration"->calibrate()
            "preference_mic_test"->mic()
            "shizuku_keyboard_authorization"->page.confirm(t,"当前状态  "+KeyboardAccessibilityEnabler.authorizationState()+"\n请求 Shizuku 授权以支持键盘辅助功能？"){KeyboardAccessibilityEnabler.requestAuthorization()}
            "reset_osc"->page.confirm(t,"清除屏幕手柄自定义布局并恢复默认？"){
                page.getSharedPreferences(com.limelight.binding.input.virtual_controller.VirtualControllerConfigurationLoader.OSC_PREFERENCE,0).edit().clear().apply()
            }
            "crown_config_management"->profiles()
            "crown_import_package"->pick(322)
            "crown_store_view"->market()
            "local_image_picker"->pick(323,type="image/*")
            "reset_background_image"->page.confirm(t,"恢复自动背景？"){BackgroundSource.setActive(page,BackgroundSource.Auto);page.refresh()}
            "perf_overlay_display_items"->{
                val choices=DisplayChoiceLists.labelLookup(page.resources,R.array.perf_overlay_display_items_names,R.array.perf_overlay_display_items_values)
                val selected=PerfOverlayDisplayItemsPreference.getSelectedItems(page)?:PerfOverlayDisplayItemsPreference.getDefaultDisplayItems(page)
                val keys=choices.keys.toList()
                multi(t,choices.values.toList(),BooleanArray(keys.size){keys[it] in selected}){f->
                    PerfOverlayDisplayItemsPreference.setDisplayItems(page,keys.filterIndexed{i,_->f[i]}.toSet())
                }
            }
            "perf_overlay_gesture_mode"->page.choose(t,mapOf(PerfOverlayGestures.FULL to "全部手势",PerfOverlayGestures.LONG_ONLY to "仅长按"),PerfOverlayGestures.read(page).mode){PerfOverlayGestures.write(page,it)}
            "game_menu_cards"->{
                val c=page.store.config
                val keys=listOf("bitrate","display_settings","audio_haptics","gyro","QuickKey","waveform_haptics")
                multi(t,listOf("传输码率","显示设置","音频触觉","陀螺仪","快捷键","波形触觉"),
                    booleanArrayOf(c.showBitrateCard,c.showDisplaySettingsCard,c.showAudioHapticsCard,c.showGyroCard,c.showQuickKeyCard,c.showWaveformHapticsCard)){flags->
                    if(!flags.any{it})page.message(t,"至少保留一项，选择未写入。")
                    else prefs.edit().apply{keys.forEachIndexed{i,k->putBoolean(if(i==4)"checkbox_show_QuickKeyCard" else "checkbox_show_${k}_card",flags[i])}}.apply()
                }
            }
            "reset_all_settings"->page.confirm(t,"恢复受管设置的默认值？保留配对、凭据和个人配置库。"){
                page.jobs.launch{
                    try{SettingsResetManager.reset(page);page.refresh(true)}
                    catch(e:java.io.IOException){page.message(t,"写入失败，请检查可用存储并重试。")}
                }
            }
            "config_sync_export"->pick(324,Intent.ACTION_CREATE_DOCUMENT,"application/json","Yun-Link.json")
            "config_sync_import"->pick(325)
            "config_sync_select_directory"->pick(326,Intent.ACTION_OPEN_DOCUMENT_TREE)
            "config_sync_import_external_snapshot"->readPackage{sync.readExternalSnapshot()}
            "open_source_notices"->{
                val names=page.assets.list("open_source_notices").orEmpty().associateWith{it}
                page.choose(t,names,""){file->work(file){page.assets.open("open_source_notices/$file").bufferedReader().use{it.readText()}}}
            }
            "about_us"->page.message(page.getString(R.string.app_label),BuildConfig.VERSION_NAME+"\n"+DeskProduct.description+"\n\n"+DeskProduct.credit)
            "documentation_handbook"->AlertDialog.Builder(page).setTitle(t)
                .setItems(arrayOf(page.getString(R.string.app_label)+" 使用说明","上游 Moonlight V+ 文档")){_,index->
                    url(if(index==0)DeskProduct.repository+"/blob/main/使用说明.md"
                        else "https://github.com/qiin2333/moonlight-vplus/tree/v12.18.11/docs")
                }.show()
            "sponsor_panel"->url(DeveloperUnlockSettings.GITHUB_REPO_URL+"#sponsor")
            "check_for_updates"->url(DeskProduct.repository+"/releases/latest")
            "pref_developer_unlock"->page.message(t,when{
                DeveloperUnlockSettings.isUnlocked(prefs)->"授权有效"
                !GitHubStarVerifier.isConfigured()->"构建未提供 GitHub OAuth 客户端 ID。请在构建时配置 githubOAuthClientId。"
                else->"尚未验证 GitHub 账号授权。"
            })
            else->if(p.url.startsWith("https://"))url(p.url) else page.message(t,"无法识别该参数")
        }
    }
    private fun mouse(){
        val keys=mapOf("speed" to "指针速度","analog_scrolling" to "滚动摇杆",PreferenceConfiguration.CONTROLLER_MOUSE_DPAD_PREF_STRING to "方向键")
        page.choose("手柄鼠标",keys,""){k->
            if(k=="speed"){
                val speedKey=PreferenceConfiguration.CONTROLLER_MOUSE_SPEED_PREF_STRING
                page.edit("指针速度 50–200%",prefs.getInt(speedKey,100).toString(),InputType.TYPE_CLASS_NUMBER){
                    val x=it.toIntOrNull()
                    if(x==null||x !in 50..200)"范围为 50–200" else {prefs.edit().putInt(speedKey,x).apply();null}
                }
            }else{
                val options=if(k=="analog_scrolling")mapOf("right" to "右摇杆","left" to "左摇杆","none" to "关闭") else mapOf("scroll" to "滚动","arrows" to "方向键")
                page.choose(keys.getValue(k),options,prefs.getString(k,options.keys.first()).orEmpty()){prefs.edit().putString(k,it).apply()}
            }
        }
    }
    private fun calibrate(){
        val store=StickCenterStore(page)
        var dev:InputDevice?=null
        var values=emptyMap<Int,Float>()
        val d=object:AlertDialog(page){
            override fun dispatchGenericMotionEvent(e:MotionEvent):Boolean{
                if(e.isFromSource(InputDevice.SOURCE_JOYSTICK)&&e.action==MotionEvent.ACTION_MOVE){
                    val device=e.device?:return false
                    val axes=intArrayOf(MotionEvent.AXIS_X,MotionEvent.AXIS_Y,MotionEvent.AXIS_Z,MotionEvent.AXIS_RZ,MotionEvent.AXIS_RX,MotionEvent.AXIS_RY)
                    values=axes.filter{device.getMotionRange(it,InputDevice.SOURCE_JOYSTICK)?.let{r->r.min<0f&&r.max>0f}==true}.associateWith{e.getAxisValue(it)}
                    dev=device
                    setMessage(device.name+"\n"+values.entries.joinToString("\n"){(axis,n)->MotionEvent.axisToString(axis)+"    "+n+" → "+store.correct(device,axis,n)})
                    getButton(-1).isEnabled=values.isNotEmpty()&&values.values.all{it.isFinite()&&it in -0.9f..0.9f}
                    return true
                }
                return super.dispatchGenericMotionEvent(e)
            }
        }
        fun current()=dev?.let { old->InputDevice.getDevice(old.id)?.takeIf{it.descriptor==old.descriptor} }
        d.setTitle("摇杆中心校准");d.setMessage("移动摇杆后松手，在自然回中时保存。")
        d.setButton(-1,"保存"){_,_->current()?.let{store.save(it,values)}}
        d.setButton(-2,"取消"){_,_->}
        d.setButton(-3,"复位"){_,_->current()?.let{store.reset(it)}}
        d.show();d.getButton(-1).isEnabled=false
    }
    private fun mic(){
        page.confirm("本机麦克风测试","测试采集峰值 3 秒，不保存或发送声音。"){
            if(android.os.Build.VERSION.SDK_INT>=23 && page.checkSelfPermission(android.Manifest.permission.RECORD_AUDIO)!=android.content.pm.PackageManager.PERMISSION_GRANTED){
                page.requestPermissions(arrayOf(android.Manifest.permission.RECORD_AUDIO),380)
            }else work("麦克风峰值"){
                val min=AudioRecord.getMinBufferSize(48000,AudioFormat.CHANNEL_IN_MONO,AudioFormat.ENCODING_PCM_16BIT)
                require(min>0)
                val recorder=AudioRecord(MediaRecorder.AudioSource.MIC,48000,AudioFormat.CHANNEL_IN_MONO,AudioFormat.ENCODING_PCM_16BIT,maxOf(min,4096))
                try{
                    val samples=ShortArray(960)
                    recorder.startRecording();var peak=0
                    repeat(150){
                        val read=recorder.read(samples,0,samples.size)
                        check(read>0)
                        for(i in 0 until read)peak=maxOf(peak,kotlin.math.abs(samples[i].toInt()))
                    }
                    "单声道 48 kHz    ·    峰值 ${peak*100/32768}%"
                }finally{recorder.release()}
            }
        }
    }
    private fun profiles(){
        val choices=db.queryAllConfigIds().associate{it.toString() to (db.queryConfigAttribute(it,PageConfigController.COLUMN_STRING_CONFIG_NAME,"default") as String)}
        if(choices.isEmpty()){page.message("王冠","尚无配置，可从本地导入。");return}
        page.choose("王冠配置",choices,prefs.getLong("current_config_id",0L).toString()){id->
            page.choose(choices.getValue(id),mapOf("use" to "切换到此配置","export" to "导出布局"),""){cmd->
                if(cmd=="use")prefs.edit().putLong("current_config_id",id.toLong()).apply()
                else{exportId=id.toLong();pick(327,Intent.ACTION_CREATE_DOCUMENT,"application/json","Crown.json")}
            }
        }
    }
    private fun importCrown(raw:String){
        val profile=Crown.parseImportText(raw)
        page.confirm("导入为新配置",profile.name+"\n"+profile.summary){
            work("王冠配置"){check(db.importConfig(Crown.payloadForInstallAsNew(profile))==0);"已导入"}
        }
    }
    private fun market(){
        val index="https://raw.githubusercontent.com/qiin2333/crown-profiles/main/index/v1.json"
        fun read(s:String,limit:Int):String{
            val net=URL(s).openConnection().apply{connectTimeout=10000;readTimeout=10000}
            return net.getInputStream().bufferedReader().use{reader->
                val buf=CharArray(8192);val result=StringBuilder()
                while(true){val n=reader.read(buf);if(n<0)break;require(result.length+n<=limit);result.append(buf,0,n)}
                result.toString()
            }
        }
        page.jobs.launch{
            try{
                val items=withContext(Dispatchers.IO){Crown.parseStoreIndex(read(index,262144))}
                page.choose("王冠配置库",items.associate{it.url to (it.name+"  ·  "+it.author)},""){rel->
                    page.jobs.launch{
                        try{importCrown(withContext(Dispatchers.IO){read(Crown.resolveStoreProfileUrl(index,rel),8388608)})}
                        catch(e:Exception){if(isActive)page.message("王冠","无法下载或校验该配置。")}
                    }
                }
            }catch(e:Exception){if(isActive)page.message("王冠","无法读取公开索引，请检查网络。")}
        }
    }
    private fun readPackage(load:()->String){
        page.jobs.launch{
            try{
                val raw=withContext(Dispatchers.IO){load()}
                fun preview(password:String?){
                    page.jobs.launch{
                        try{
                            val info=withContext(Dispatchers.IO){sync.previewSyncPackage(raw,password)}
                            page.confirm("导入配置","${info.totalItems} 项，含 ${info.pairedComputersCount} 台主机。将覆盖相应的本地设置，确认来源可信？"){
                                work("导入配置"){val result=sync.importSyncPackage(raw,password);"导入结束，王冠失败 ${result.crownProfilesFailed} 项，配对失败 ${result.pairingItemsFailed} 项"}
                            }
                        }catch(e:Exception){
                            if(password==null)password("如为加密配置，请输入密码"){preview(it)}
                            else page.message("无法导入","密码错误或文件格式无效。")
                        }
                    }
                }
                preview(null)
            }catch(e:Exception){if(isActive)page.message("无法读取","请重新授予文件访问权限。")}
        }
    }
    private fun password(title:String,fn:(String)->Unit){
        page.edit(title,"",InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD){
            if(it.isEmpty())"密码不能为空" else{fn(it);null}
        }
    }
    fun result(code:Int,uri:Uri){
        val resolver=page.contentResolver
        fun read()=requireNotNull(resolver.openInputStream(uri)).bufferedReader().use{it.readText()}
        fun write(text:String){requireNotNull(resolver.openOutputStream(uri,"wt")).bufferedWriter().use{it.write(text)}}
        when(code){
            321->work("帧生成组件"){
                val file=File(page.filesDir,"framegen/Lossless.dll")
                file.parentFile?.mkdirs()
                val staged=File.createTempFile("probe",".dll",file.parentFile)
                try{
                    requireNotNull(resolver.openInputStream(uri)).use{src->staged.outputStream().use{src.copyTo(it)}}
                    check(staged.length()>0)
                    val probe=FramegenInterceptor().probeLosslessDll(staged.absolutePath)
                    check(staged.renameTo(file))
                    prefs.edit().putString(FramegenSettings.PREF_LOSSLESS_DLL_STAGED_PATH,file.absolutePath).apply()
                    probe.toString()
                }finally{staged.delete()}
            }
            322->page.jobs.launch{try{importCrown(withContext(Dispatchers.IO){read()})}catch(e:Exception){if(isActive)page.message("王冠","未能校验布局文件")}}
            323->work("本地背景"){
                val image=File(page.filesDir,"desk_background")
                requireNotNull(resolver.openInputStream(uri)).use{src->image.outputStream().use{src.copyTo(it)}}
                prefs.edit().putString(BackgroundSource.KEY_LOCAL_PATH,image.absolutePath).apply()
                BackgroundSource.setActive(page,BackgroundSource.Local);"已保存本地背景"
            }
            324->password("设置导出密码"){pass->work("配置备份"){write(sync.exportEncryptedSyncPackage(pass));"已写入加密备份"}}
            325->readPackage{read()}
            326->work("同步目录"){
                resolver.takePersistableUriPermission(uri,Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION)
                prefs.edit().putString(Sync.PREF_EXTERNAL_SYNC_TREE_URI,uri.toString()).putBoolean(Sync.PREF_EXTERNAL_SNAPSHOT_ENABLED,true).apply()
                "已授权同步目录"
            }
            327->exportId?.let{id->work("王冠"){write(db.exportConfig(id));"已保存布局"}}
        }
    }
}
