// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.app.Activity
import android.content.pm.PackageManager
import android.os.Build
import androidx.preference.PreferenceManager
import com.limelight.preferences.*
import com.limelight.preferences.PreferenceConfiguration as P
import com.limelight.utils.HdrCapabilityHelper
import com.limelight.nvstream.http.AdaptiveBitrateService

internal data class DeskParam(
    val key:String, val type:String, val title:Int, val help:Int, val default:String,
    val dependency:String, val min:Int, val max:Int, val step:Int, val divisor:Int,
    val names:Int, val values:Int, val suffix:Int, val unit:String, val persistent:Boolean, val url:String, val keyStep:Int
)

internal class DeskParameters(private val host:Activity) {
    val prefs=PreferenceManager.getDefaultSharedPreferences(host)
    private val resolver=TargetDisplayResolver(host)
    private val legacy=LegacySettingsModeStore(prefs)
    private val touch=host.packageManager.hasSystemFeature(PackageManager.FEATURE_TOUCHSCREEN)
    init {
        P.initializeDeviceDefaults(host)
        legacy.ensureTouchDefaults(touch)
    }
    val display get()=resolver.resolve(P.isExternalDisplayEnabled(host))
    val config get()=P.readPreferences(host,display)
    val preset get()=prefs.getString(P.RESOLUTION_PREF_STRING,P.DEFAULT_RESOLUTION)?:P.DEFAULT_RESOLUTION
    val fps get()=prefs.all[P.FPS_PREF_STRING]?.toString()?:P.DEFAULT_FPS
    val native get()=DisplayChoiceLists.nativeSize(host,display)
    val size get()=ResolutionValidator.parseResolution(preset)?:native?.let{Resolution(it.first,it.second)}
    private val limits=mutableMapOf<Int,DisplayChoiceLimits>()
    val capability get()=display.let { d-> limits.getOrPut(d.displayId){DisplayChoiceLimits.from(host,d)} }
    val hdr get()=if(Build.VERSION.SDK_INT>=24)HdrCapabilityHelper.getDisplayWideHdrTypeSupport(display) else null
    val hdrReady get()=hdr?.run{hasHdr10 || hasHdr10Plus || hasHlg}==true && !P.isShieldAtvFirmwareWithBrokenHdr()
    val recommended get()=prefs.getBoolean(P.AUTO_ADJUST_BITRATE_PREF_STRING,true)
    val metered get()=prefs.getBoolean(P.ENABLE_METERED_BITRATE_PREF_STRING,false)
    val meteredRate get()=config.meteredBitrate
    var nativeVivid:Boolean?=null
    private val hdrLabels get()=linkedMapOf(
        "1" to R.string.hdr_mode_hdr10, "3" to R.string.hdr_mode_hdr10_plus,
        "2" to R.string.hdr_mode_hlg, "6" to R.string.hdr_mode_pyrowave_vivid_pq,
        "7" to R.string.hdr_mode_pyrowave_vivid_hlg, "4" to R.string.hdr_mode_dolby_vision,
        "5" to R.string.hdr_mode_dolby_vision_84
    ).mapValues{host.getString(it.value)}
    fun hdrChoices(codec:String=value("video_format")):List<String> {
        val d=hdr?:return emptyList()
        return DeskQuality.hdrModes(d.hasHdr10,d.hasHdr10Plus,d.hasHlg,d.hasDolbyVision,
            codec=="pyrowave",nativeVivid==true)
    }
    fun hdrReason(id:String):String?=when {
        !hdrReady -> "需要可用的 HDR 屏幕和兼容固件"
        id in hdrChoices() -> null
        id in setOf("6","7") && value("video_format")!="pyrowave" -> "需选择 PyroWave 编码"
        id in setOf("6","7") && nativeVivid!=true -> if(nativeVivid==null)"正在检测 Vulkan" else "设备未报告原生 Vivid 支持"
        id in setOf("4","5") -> "需要杜比视界显示器或兼容的 PyroWave 映射"
        else -> "当前屏幕不支持该传输格式"
    }
    fun restoreQuality(){
        // A per-page reset must not clear unrelated colour, input or pairing keys.
        val edit=prefs.edit()
        deskSections.getValue("串流质量").values.flatten().forEach { edit.remove(it) }
        listOf(P.AUTO_ADJUST_BITRATE_PREF_STRING,P.ENABLE_METERED_BITRATE_PREF_STRING,
            P.METERED_BITRATE_PREF_STRING).forEach { edit.remove(it) }
        edit.apply()
        P.initializeDeviceDefaults(host)
    }
    fun loadSizes()=CustomResolutionsStore.load(host)
    fun saveSizes(sizes:List<Resolution>)=CustomResolutionsStore.save(host,sizes)
    fun favorites()=CustomFrameRatesStore.loadFavorites(host)
    fun saveFavorites(values:Set<String>?)=CustomFrameRatesStore.saveFavorites(host,values)

    val range get()=AdaptiveBitrateService.bitrateRange(config.bitrate,value("list_abr_mode"))
    val modes get()=DisplayChoiceLists.resolutionValues(DisplayChoiceLists.resolutionStoreValues(host),preset,
        host.resources.getStringArray(R.array.resolution_values).toList()+listOf("1920x1200","2560x1600","3440x1440"))
    val rates get()=DisplayChoiceLists.frameRateValues(host.resources.getStringArray(R.array.fps_values).toList(),
        capability.maxRefreshRate,listOf(fps)+CustomFrameRatesStore.loadFavorites(host).orEmpty())
    fun value(key:String):String=when(key){
        "list_native_mouse_mode_preset"->TouchModePreferencePolicy.exactPresetFor(legacy.touchState(touch))?.preferenceValue?:"custom"
        "list_mic_volume_processing_mode"->legacy.microphoneMode()
        "list_background_stream_behavior"->legacy.backgroundMode().preferenceValue
        "list_quit_behavior"->legacy.quitMode().preferenceValue
        "list_dualsense_output_mode"->legacy.dualSenseMode().preferenceValue
        "seekbar_bitrate_kbps"->config.bitrate.toString()
        else->prefs.all[key]?.toString()?:deskParameters[key]?.default.orEmpty()
    }
    fun enabled(key:String)=value(key)=="true"
    fun options(p:DeskParam):Map<String,String>{
        if(p.key=="list_hdr_mode")return hdrLabels
        if(p.key=="list_perf_overlay_position"){
            val vertical=value("list_perf_overlay_orientation")=="vertical"
            return DisplayChoiceLists.labelLookup(host.resources,
                if(vertical) R.array.perf_overlay_position_vertical_names else R.array.perf_overlay_position_horizontal_names,
                if(vertical) R.array.perf_overlay_position_vertical_values else R.array.perf_overlay_position_horizontal_values)
        }
        return if(p.values==0)emptyMap() else DisplayChoiceLists.labelLookup(host.resources,p.names,p.values)
    }
    fun dependency(p:DeskParam):String? {
        val key=p.key
        if(key=="seekbar_fec_percentage" && value("list_fec_mode")!="fixed") return "先选择固定纠错比例"
        if(key=="checkbox_enable_hdr" && !hdrReady) return "目标显示器未报告可用的 HDR10、HDR10+ 或 HLG，或系统固件不兼容"
        if(key in setOf("checkbox_enable_audiofx","checkbox_enable_spatializer") && enabled("checkbox_enable_audio_passthrough"))return "请先关闭音频直通"
        if(key=="seekbar_framegen_internal_width" && value("list_framegen_quality_preset")!="custom")return "先选择自定义帧生成档位"
        if(key=="checkbox_framegen_enabled" && !FramegenSettings.isLosslessDllReady(prefs))return "先选择已授权的 Lossless.dll"
        if(key=="checkbox_framegen_adaptive_enabled" && !DeveloperUnlockSettings.isUnlocked(prefs))return "需要开发者授权和可用的帧生成组件"
        val parent=deskParameters[p.dependency]?:return null
        if(!enabled(parent.key))return "请先开启「"+host.getString(parent.title)+"」"
        return dependency(parent)
    }
    fun setDisplay(res:String=preset, rate:String=fps){
        require(rate.toIntOrNull()?.let{it>0}==true)
        require(res==P.RES_NATIVE || res in modes || ResolutionValidator.parseResolution(res)?.let {
            validateResolutionInput(it.width,it.height,emptyList())==null
        }==true)
        val edit=prefs.edit().putString(P.RESOLUTION_PREF_STRING,res).putString(P.FPS_PREF_STRING,rate)
        if(recommended) edit.putInt(P.BITRATE_PREF_STRING,DisplayChoiceLists.recommendedBitrate(res,rate,native).coerceIn(500,800000))
        edit.apply()
    }
    fun custom(w:Int?,h:Int?):ResolutionInputError? {
        val error=validateResolutionInput(w,h,CustomResolutionsStore.load(host))
        if(error!=null && error.reason!=ResolutionInputReason.DUPLICATE)return error
        val item=Resolution(requireNotNull(w),requireNotNull(h))
        CustomResolutionsStore.add(host,item)
        setDisplay(item.toString())
        return null
    }
    fun rate(kbps:Int,secondary:Boolean=false,auto:Boolean=false){
        require(kbps in 500..800000)
        val edit=prefs.edit()
        if(secondary)edit.putInt(P.METERED_BITRATE_PREF_STRING,kbps)
        else edit.putInt(P.BITRATE_PREF_STRING,kbps).putBoolean(P.AUTO_ADJUST_BITRATE_PREF_STRING,auto)
        edit.apply()
    }
    fun useRecommended(on:Boolean){
        if(on)rate(DisplayChoiceLists.recommendedBitrate(preset,fps,native).coerceIn(500,800000),auto=true)
        else rate(config.bitrate)
    }
    fun setMetered(on:Boolean){prefs.edit().putBoolean(P.ENABLE_METERED_BITRATE_PREF_STRING,on).apply()}
    fun set(p:DeskParam,s:String){
        require(dependency(p)==null || s=="false")
        if(p.type=="enum")require(s in options(p))
        if(p.key=="list_hdr_mode")require(hdrReason(s)==null)
        when(p.key){
            "list_native_mouse_mode_preset"->legacy.setTouchPreset(requireNotNull(TouchModePreset.fromPreferenceValue(s)))
            "list_mic_volume_processing_mode"->legacy.setMicrophoneMode(s)
            "list_background_stream_behavior"->legacy.setBackgroundMode(BackgroundStreamBehaviorPolicy.fromPreferenceValue(s))
            "list_quit_behavior"->legacy.setQuitMode(QuitBehavior.fromPreferenceValue(s))
            "list_dualsense_output_mode"->legacy.setDualSenseMode(DualSenseOutputMode.fromPreferenceValue(s))
            else->{
                val edit=prefs.edit()
                when(p.type){
                    "boolean"->edit.putBoolean(p.key,s.toBooleanStrict())
                    "integer"->edit.putInt(p.key,s.toInt().also{require(it in p.min..p.max)})
                    "enum","text"->edit.putString(p.key,s)
                    else->error("Not a stored parameter")
                }
                if(p.key=="video_format" || (p.key=="checkbox_enable_hdr" && s=="true")){
                    val codec=if(p.key=="video_format")s else value("video_format")
                    val current=value("list_hdr_mode")
                    val modes=hdrChoices(codec)
                    val waiting=codec=="pyrowave" && nativeVivid==null && current in setOf("6","7")
                    if(!waiting && current !in modes && modes.isNotEmpty()){
                        edit.putString("list_hdr_mode",modes.first())
                    }
                }
                if(p.key=="list_perf_overlay_orientation")edit.putString("list_perf_overlay_position",if(s=="vertical")"top_left" else "top")
                edit.apply()
                if(p.key in setOf("checkbox_enable_enhanced_touch","checkbox_touchscreen_trackpad"))
                    legacy.reconcileTouchModeMirror(legacy.touchState(touch))
            }
        }
    }
}
