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

class DeskHome : DeskPage(), com.limelight.utils.easytier.EasyTierController.VpnPermissionCallback {
    private lateinit var network: com.limelight.utils.easytier.EasyTierController
    override fun onRetainNonConfigurationInstance():Any?=network.ownedSession
    override fun requestVpnPermission(){
        val request=android.net.VpnService.prepare(this)
        if(request==null)network.handleVpnPermissionResult(RESULT_OK)
        else startActivityForResult(request,2404)
    }
    private val dock by lazy { DockDisplays(this) }
    private val io = Executors.newSingleThreadExecutor()
    private val settings by lazy { PreferenceManager.getDefaultSharedPreferences(this) }
    private val local by lazy { getSharedPreferences("desk", MODE_PRIVATE) }
    private var epoch = 0
    private val path = mutableListOf<Pair<String,String>>()
    private val shortWide get() = wide && resources.configuration.screenHeightDp < 540
    private fun page():LinearLayout {
        epoch++
        val root=ScrollView(this).apply {
            setBackgroundColor(Color.parseColor("#F1F5FC"))
            setOnApplyWindowInsetsListener {v,i->
                v.setPadding(i.systemWindowInsetLeft,i.systemWindowInsetTop,i.systemWindowInsetRight,i.systemWindowInsetBottom)
                i
            }
        }
        val content=pageColumn(if(shortWide) 14 else if(wide) 26 else 16,1120)
        root.addView(content,FrameLayout.LayoutParams(-1,-2,Gravity.CENTER_HORIZONTAL))
        setContentView(root)
        return content
    }
    override fun onCreate(state:Bundle?) {
        super.onCreate(state)
        com.limelight.utils.ConfigurationSyncScheduler.runNow(this)
        network=com.limelight.utils.easytier.EasyTierController(this,this,lastNonConfigurationInstance as? Long)
        if(state==null)network.startOnEntry()
        window.statusBarColor=Color.TRANSPARENT
        if(Build.VERSION.SDK_INT>=23) window.decorView.systemUiVisibility=View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR
        home()
        if(state == null) dock.handle(intent)
    }
    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        dock.handle(intent)
    }
    override fun onStart() { super.onStart(); dock.start() }
    override fun onStop() { dock.stop(); super.onStop() }
    override fun onDestroy(){network.onDestroy();epoch++;io.shutdownNow();super.onDestroy()}
    override fun onBackPressed(){
        if(axisView!=null){home();return}
        if(path.size>1){path.removeAt(path.lastIndex);files()}
        else if(path.isNotEmpty())home()
        else super.onBackPressed()
    }
    private var statusView:TextView?=null
    private var wifiView:TextView?=null
    private var lastSession:TextView?=null
    private var axisView:TextView?=null
    private var keyView:TextView?=null
    private var lastMotion=0L
    private fun padPage(){
        val main=page()
        main.action("‹  返回首页"){home()}
        main.label("手柄检测",24,ink,true,22)
        main.label("移动摇杆、按下扳机或操作按键。数据仅在本页显示。",15,muted,gap=6)
        val devices=DeskPad.connected()
        main.label(devices.joinToString("\n", transform=DeskPad::explain).ifEmpty{"请连接手柄后刷新"},16,ink,true,14)
        val panel=col(22).apply {background=box(white)}
        main.add(panel,16)
        axisView=panel.label("等待摇杆输入…",19,blue,true)
        keyView=panel.label("等待按键输入…",18,ink,true,12)
        main.action("刷新手柄"){padPage()}
        main.label("G9 无极使用 X / Y、Z / RZ 双摇杆及独立模拟扳机。若标准接口未报告震动或体感，仍需另行验证厂商通道。",14,muted,gap=12)
    }
    override fun dispatchGenericMotionEvent(e:MotionEvent):Boolean {
        if(axisView!=null && e.isFromSource(InputDevice.SOURCE_JOYSTICK) && e.action==MotionEvent.ACTION_MOVE){
            if(e.eventTime-lastMotion>32){axisView?.text=DeskPad.values(e); lastMotion=e.eventTime}
            return true
        }
        return super.dispatchGenericMotionEvent(e)
    }
    override fun dispatchKeyEvent(e:KeyEvent):Boolean {
        if(keyView!=null && e.keyCode!=KeyEvent.KEYCODE_BACK && e.device?.let{DeskPad.isPad(it)}==true &&
            (KeyEvent.isGamepadButton(e.keyCode)||e.keyCode in KeyEvent.KEYCODE_DPAD_UP..KeyEvent.KEYCODE_DPAD_CENTER)){
            keyView?.text=KeyEvent.keyCodeToString(e.keyCode).removePrefix("KEYCODE_")+"   "+if(e.action==KeyEvent.ACTION_DOWN)"按下" else "松开"
            return true
        }
        return super.dispatchKeyEvent(e)
    }
    private fun sessionText()=local.getString("session",null)?:"尚未采集到完整视频窗口。开始串流后自动记录接收、渲染、解码和网络丢帧。"
    override fun onResume(){
        super.onResume()
        DockLauncher.refreshMonitor()
        if(path.isEmpty()&&axisView==null){
            lastSession?.text=sessionText()
            statusView?.let{diagnose(it,epoch)}
        }
    }
    private fun home(){
        axisView=null;keyView=null
        path.clear()
        val main=page()
        if(shortWide)main.label(getString(R.string.app_label)+"   ·   协同工作台",22,ink,true)
        else {
            main.label(getString(R.string.app_label),16,blue,true)
            main.label("协同工作台",if(wide)31 else 26,ink,true,5)
        }
        val studio=col(if(shortWide)14 else if(wide)24 else 18).apply{background=box("#10294F","#1B4A96",radius=22)}
        studio.label("我的电脑",23,white,true)
        studio.label("连接 Windows 电脑，串流桌面和游戏，或在电脑上打开独立的安卓桌面。",15,"#D5E6FF",gap=8)
        studio.action("连接我的电脑",true,18){startActivity(Intent(this,DeskHosts::class.java))}
        val desks=col(17).apply { background=box(white) }
        desks.label("Yun Link 桌面",20,ink,true)
        dock.status=desks.label("",14,muted,gap=6)
        val targets=col().apply { orientation=android.widget.LinearLayout.HORIZONTAL }
        targets.add(col().apply{action("启动外接桌面",true,0){dock.external()}},0,1f)
        targets.add(col().apply{action("进入本机桌面",false,0){dock.local()}},10,1f)
        desks.add(targets,12)
        desks.action("设为系统桌面 / 恢复原桌面"){chooseYunHome()}
        main.add(desks,14)
        studio.action("无线桌面  ·  投到电脑", false, 10) {
            AlertDialog.Builder(this).setTitle("无线桌面投到电脑")
                .setMessage("电脑和本机连接同一可信网络，在无线调试中配对自己的电脑。\n\n打开 Windows 版 Yun Link，选择这台设备，在底座桌面菜单点「无线桌面到电脑」。电脑会显示独立的应用桌面，不需要 HDMI 线。\n\n本机默认显示触控板，可点顶部按钮切换控制模式。系统授权和文件选择仍在本机完成。使用完毕先保存工作，再关闭电脑上的桌面窗口。")
                .setPositiveButton("知道了",null).setNeutralButton("无线调试说明"){_,_->showDebugGuide()}.show()
        }

        dock.update()
        val documents=col(if(shortWide)14 else if(wide)24 else 18).apply{background=box(white)}
        documents.label("文件管理",23,ink,true)
        documents.label("浏览本机授权目录，或从电脑管理文件。",15,muted,gap=8)
        documents.action("浏览文件",false,if(shortWide)10 else 18){files()}
        documents.action("如何用电脑管理这台设备"){showDebugGuide()}
        val clipboardCard=if(shortWide)studio else documents
        clipboardCard.action("共享剪贴板"){startActivity(Intent(this,DeskClipboard::class.java))}
        main.pair(studio,documents)
        main.label("串流与外设",19,ink,true,24)
        fun card(title:String,detail:String,cta:String,fn:()->Unit)=col(18).apply{
            background=box(white)
            label(title,20,ink,true)
            label(detail,14,muted,gap=5)
            action(cta,true,16,fn)
        }
        main.pair(card("串流设置","设置画质、声音和触控方式，连接前可随时调整。","串流质量与设置"){
            startActivity(Intent(this,DeskSettings::class.java))
        },card("手柄与外设","查看连接的手柄，测试摇杆、扳机和按键。","检测手柄"){padPage()})
        val info=col(18).apply {background=box(white)}
        main.add(info,14)
        info.label("设备与网络",18,ink,true)
        wifiView=info.label("正在读取无线连接…",14,ink,true,gap=7)
        val status=info.label("正在读取显示与解码能力…",14,muted,gap=7)
        info.action("刷新设备信息"){diagnose(status,epoch)}
        info.action("虚拟局域网"){network.showControlDialog()}
        info.getChildAt(info.childCount-1).id=R.id.easyTierControlButton
        info.add(CheckBox(this).apply{
            text="连接失败时允许访问外网检测端口";setTextColor(Color.parseColor(ink))
            isChecked=local.getBoolean("externalNetworkTest",false)
            setOnCheckedChangeListener{_,checked->local.edit().putBoolean("externalNetworkTest",checked).apply()}
        },8)
        statusView=status

        diagnose(status,epoch)
        val stats=col(18).apply{background=box(white)}
        main.label("主机串流记录与预设",19,ink,true,24)
        main.add(stats,14)
        stats.label("串流统计  ·  窗口均值",18,ink,true)
        lastSession=stats.label(sessionText(),15,muted,gap=8)
        stats.action("清除本机统计"){local.edit().remove("session").apply();lastSession?.text=sessionText()}
        if(local.contains("baseline")) info.action("还原切换模式前的设置"){restore()}
        main.pair(card("办公远控","1080p  ·  60 fps  ·  H.264\n适用于兼容主机","办公偏好"){preset(false)},
            card("低延迟游戏","按屏幕选择分辨率和帧率\n适用于兼容主机","游戏偏好"){preset(true)})
        main.action("关于 "+getString(R.string.app_label)+"  ·  开源许可"){
            AlertDialog.Builder(this).setTitle(getString(R.string.app_label)+" "+BuildConfig.VERSION_NAME).setMessage(
                DeskProduct.description+"\n\n请在电脑的「跨端协同」中确认配对。\n\n"+DeskProduct.credit)
                .setPositiveButton("关闭",null).setNeutralButton("许可证"){_,_->
                    AlertDialog.Builder(this).setTitle("GPL v3").setMessage(assets.open("AndroidDesk-GPL.txt").bufferedReader().use{it.readText()}).setPositiveButton("关闭",null).show()
                }.show()
        }
    }
    private fun showDebugGuide(){
        val guide=DeskSheet(this,"电脑管理文件与投屏")
            .detail("ADB 高级模式允许电脑调试这台设备。只授权自己的电脑。普通桌面串流无需调试。")
        if(Build.VERSION.SDK_INT>=30){
            guide.detail("1  两端连到同一可信网络。电脑点「无线连接」→「扫码配对」。")
                .detail("2  在系统「开发者选项」→「无线调试」中选「使用二维码配对设备」，扫描电脑上的码。")
                .detail("扫码一直等待？两端改选「配对码」，在电脑输入手机弹窗里的地址、配对端口和六位码。")
                .detail("已配对但没上线？确认两端连着同一 Wi-Fi，检查「无线调试」是否仍开启。换网或重新开启后，连接端口可能改变。")
                .detail("等电脑自动重连，或在「直接连接」输入无线调试主页当前的 IP 和端口。不要再填配对弹窗的端口。")
        }else guide.detail("此版本请用 USB 数据线连接电脑，打开 USB 调试后核对电脑的调试授权请求。")
        guide.detail("在电脑「我的设备」选中这台设备，打开「投屏外观」选用 iPhone 边框。默认画面适配机身，圆角会遮住边角。要保持安卓原比例，选「边框适配画面」。按住 Alt 可从画面任意位置拖动窗口。")
        guide.detail("在电脑左栏「悬浮球与剪贴板」中为本机显示悬浮球。点击圆球投屏，拖入文件会发送到 Download。剪贴板共享需单独开启。")
        guide.detail("在电脑「我的设备」选中本机。用完先等写回完成、卸载磁盘，再断开调试连接。")
            .detail("若系统没有打开对应页面，请在系统设置里查找「开发者选项」。")
            .applyButton("开发者选项"){
                try { startActivity(Intent(android.provider.Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS)) }
                catch(_:android.content.ActivityNotFoundException){toast("请在系统设置中查找「开发者选项」。")}
                catch(_:SecurityException){toast("系统限制打开此页，请在设置中查找「开发者选项」。")}
                false // Keep these steps visible when the system returns without showing the page.
            }.show()
    }
    private fun rates()=if(Build.VERSION.SDK_INT>=23)windowManager.defaultDisplay.supportedModes.map{it.refreshRate.roundToInt()}.distinct().sorted() else listOf(60)
    @Suppress("DEPRECATION")
    private fun wifiDescription():String {
        val unavailable="未获取到 Wi-Fi 链路信息"
        return runCatching {
            val manager=applicationContext.getSystemService(WIFI_SERVICE) as android.net.wifi.WifiManager
            val wifi=manager.connectionInfo ?: return unavailable
            if(wifi.supplicantState!=android.net.wifi.SupplicantState.COMPLETED) return "Wi-Fi 未连接"
            val standard=if(Build.VERSION.SDK_INT>=30) when(wifi.wifiStandard) {
                android.net.wifi.ScanResult.WIFI_STANDARD_11BE -> "Wi-Fi 7"
                android.net.wifi.ScanResult.WIFI_STANDARD_11AX -> "Wi-Fi 6"
                android.net.wifi.ScanResult.WIFI_STANDARD_11AC -> "Wi-Fi 5"
                android.net.wifi.ScanResult.WIFI_STANDARD_11N -> "Wi-Fi 4"
                else -> "Wi-Fi（制式未知）"
            } else "Wi-Fi（制式未知）"
            val parts=mutableListOf(standard)
            when(wifi.frequency) {
                in 2400..2500 -> parts.add("2.4 GHz")
                in 4900..5924 -> parts.add("5 GHz")
                in 5925..7125 -> parts.add("6 GHz")
            }
            val rates=mutableListOf<String>()
            if(Build.VERSION.SDK_INT>=29){
                if(wifi.rxLinkSpeedMbps>0)rates.add("接收 ${wifi.rxLinkSpeedMbps}\u00a0Mbps")
                if(wifi.txLinkSpeedMbps>0)rates.add("发送 ${wifi.txLinkSpeedMbps}\u00a0Mbps")
            } else if(wifi.linkSpeed>0)rates.add("${wifi.linkSpeed}\u00a0Mbps")
            parts.joinToString("  ·  ")+(if(rates.isEmpty()) "" else "\n链路速率    "+rates.joinToString("  /  "))+
                "\n文件速度请看电脑「文件管理」中的「传输中心」。"
        }.getOrDefault(unavailable)
    }
    private fun diagnose(view:TextView, gen:Int){
        val rate=rates().joinToString(" / ")
        val hdr=Build.VERSION.SDK_INT>=24 && windowManager.defaultDisplay.hdrCapabilities.supportedHdrTypes.isNotEmpty()
        io.execute{
            val connection=wifiDescription()
            val decoders=runCatching {
                val list=MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos.filter { !it.isEncoder && (Build.VERSION.SDK_INT<29||it.isHardwareAccelerated) }
                mapOf("video/avc" to "H.264","video/hevc" to "HEVC","video/av01" to "AV1").filter { (mime,_) -> list.any{mime in it.supportedTypes} }.values.joinToString(" / ")
            }.getOrDefault("未知")
            val pad=DeskPad.connected().joinToString("、",transform=DeskPad::explain).ifEmpty{"未检测到，接入 G9 后刷新"}
            val config=runCatching{PreferenceConfiguration.readPreferences(this)}.getOrNull()
            val mode=config?.run{"${width} × ${height}  ·  $fps fps  ·  ${bitrate/1000.0} Mbps"}?:"读取失败"
            runOnUiThread{if(epoch==gen){
                wifiView?.text=connection
                view.text="${Build.MODEL}   ·   $rate Hz   ·   ${if(hdr)"HDR" else "SDR"}\n解码器    $decoders\n手柄    $pad\n预期请求    $mode"
            }}
        }
    }
    private fun save(k:String,v:Any?,editor:android.content.SharedPreferences.Editor) {
        when(v){is Boolean->editor.putBoolean(k,v); is String->editor.putString(k,v); is Int->editor.putInt(k,v);else->editor.remove(k)}
    }
    private fun restore(){
        val e=settings.edit()
        local.getStringSet("baseline",emptySet())?.forEach{save(it,local.all["prev:$it"],e)}
        e.apply(); local.edit().remove("baseline").apply();home();toast("已还原")
    }
    private fun preset(game:Boolean){
        val display=windowManager.defaultDisplay
        val width=if(game&&Build.VERSION.SDK_INT>=23)maxOf(display.mode.physicalWidth,display.mode.physicalHeight) else 1920
        val height=if(game&&Build.VERSION.SDK_INT>=23)(width.toDouble()*minOf(display.mode.physicalHeight,display.mode.physicalWidth)/maxOf(display.mode.physicalWidth,display.mode.physicalHeight)/2).roundToInt()*2 else 1080
        val fps=if(game)rates().lastOrNull()?:60 else 60
        val mbps=if(game&&fps>60)65 else if(game)35 else 18
        val change=mapOf("list_resolution" to "${width}x$height","list_fps" to fps.toString(),"seekbar_bitrate_kbps" to mbps*1000,
            "video_format" to if(game)"auto" else "neverh265","frame_pacing" to if(game)"latency" else "balanced",
            "checkbox_touchscreen_trackpad" to !game,"checkbox_enable_hdr" to false,"list_hdr_mode" to "0",
            "checkbox_reverse_resolution" to false,"checkbox_enable_perf_overlay" to game)
        AlertDialog.Builder(this).setTitle(if(game)"低延迟游戏" else "办公远控").setMessage(
            "$width × $height  ·  $fps fps  ·  $mbps Mbps\n${if(game)"自动编码，低延迟帧调度，性能监控" else "H.264，均衡帧调度，触控板"}，SDR。\n\n更改本机串流偏好，可在首页还原。主机可能根据自身配置调整显示。")
            .setNegativeButton("取消",null).setPositiveButton("保存偏好"){_,_->
                if(!local.contains("baseline")){
                    val previous=local.edit().putStringSet("baseline",change.keys)
                    val before=settings.all
                    change.keys.forEach{save("prev:$it",before[it],previous)}
                    previous.apply()
                }
                val e=settings.edit();change.forEach{(k,v)->save(k,v,e)};e.apply()
                home();toast("已保存兼容主机串流偏好")
            }.show()
    }
    private fun choose(){
        startActivityForResult(Intent(Intent.ACTION_OPEN_DOCUMENT_TREE).addFlags(
            Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION or Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION),701)
    }
    override fun onActivityResult(requestCode:Int,resultCode:Int,data:Intent?){
        super.onActivityResult(requestCode,resultCode,data)
        if(requestCode==2404){network.handleVpnPermissionResult(resultCode);return}
        if(requestCode!=701||resultCode!=RESULT_OK)return
        val uri=data?.data?:return
        val flags=data.flags and (Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION)
        try {
            contentResolver.takePersistableUriPermission(uri,flags)
            val old=local.getString("uri",null)
            local.edit().putString("uri",uri.toString()).apply()
            if(old!=null&&old!=uri.toString()){
                contentResolver.persistedUriPermissions.firstOrNull{it.uri.toString()==old}?.let{p->
                    runCatching{contentResolver.releasePersistableUriPermission(p.uri,(if(p.isReadPermission)1 else 0) or (if(p.isWritePermission)2 else 0))}
                }
            }
            path.clear();files()
        }catch(e:SecurityException){toast("目录未授权，请重新选择")}
    }
    private data class Doc(val id:String,val name:String,val type:String,val size:Long,val flags:Int)
    private fun files(){
        val key=local.getString("uri",null)
        if(key==null){choose();return}
        val tree=Uri.parse(key)
        if(path.isEmpty())path.add(Docs.getTreeDocumentId(tree) to "共享目录")
        val current=path.last().first
        val parent=Docs.buildDocumentUriUsingTree(tree,current)
        val main=page()
        val gen=epoch
        main.action("‹  "+if(path.size==1)"返回首页" else "上一级"){onBackPressed()}
        main.label(path.joinToString("  /  "){ it.second },21,ink,true,16)
        main.label("Windows 无线磁盘可访问本机公共存储中的同一文件夹。云盘与应用私有目录不在映射范围内。",14,muted,gap=6)
        main.pair(col().apply{action("选择其他目录"){choose()}},col().apply{action("新建文件夹",true){
            prompt("新建文件夹",""){name->mutate(gen){Docs.createDocument(contentResolver,parent,Docs.Document.MIME_TYPE_DIR,name)}}
        }})
        val status=main.label("读取中…",14,muted,gap=14)
        val list=col()
        main.add(list)
        fun show(items:List<Doc>,start:Int){
            for(item in items.drop(start).take(50)){
                val dir=item.type==Docs.Document.MIME_TYPE_DIR
                val url=Docs.buildDocumentUriUsingTree(tree,item.id)
                val row=col(14).apply{
                    background=box(white,radius=14)
                    label(if(dir)"▸  "+item.name else item.name,16,ink,true)
                    val size=if(item.size<0)"大小未知" else android.text.format.Formatter.formatFileSize(this@DeskHome,item.size)
                    label((if(dir)"文件夹" else size)+"    ·    "+(if(dir)"打开" else "预览")+(if(item.flags and Docs.Document.FLAG_SUPPORTS_RENAME!=0)"    ·    长按重命名" else ""),13,muted,gap=3)
                    setOnClickListener{
                        if(dir){path.add(item.id to item.name);files()}else{
                            try{startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(url,item.type).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION))}
                            catch(_:Exception){toast("没有可用的只读预览应用")}
                        }
                    }
                    if(item.flags and Docs.Document.FLAG_SUPPORTS_RENAME!=0)setOnLongClickListener{
                        prompt("重命名",item.name){name->mutate(gen){Docs.renameDocument(contentResolver,url,name)}};true
                    }
                }
                list.add(row,8)
            }
            if(start+50<items.size)list.action("加载更多"){list.removeViewAt(list.childCount-1);show(items,start+50)}
        }
        io.execute{
            val res=runCatching{
                val items=mutableListOf<Doc>()
                val fields=arrayOf(Docs.Document.COLUMN_DOCUMENT_ID,Docs.Document.COLUMN_DISPLAY_NAME,Docs.Document.COLUMN_MIME_TYPE,Docs.Document.COLUMN_SIZE,Docs.Document.COLUMN_FLAGS)
                checkNotNull(contentResolver.query(Docs.buildChildDocumentsUriUsingTree(tree,current),fields,null,null,null)).use{ c->
                    while(c.moveToNext())items.add(Doc(c.getString(0),c.getString(1)?:"未命名",c.getString(2)?:"application/octet-stream",if(c.isNull(3))-1 else c.getLong(3),c.getInt(4)))
                }
                items.sortedWith(compareBy<Doc>{it.type!=Docs.Document.MIME_TYPE_DIR}.thenBy{it.name.lowercase()})
            }
            runOnUiThread{if(epoch==gen)res.fold({status.text="${it.size} 项    ·    点击刷新";status.setOnClickListener{files()};show(it,0)},{status.text="无法读取此目录，请重新选择授权位置。"})}
        }
    }
    private fun prompt(title:String,value:String,block:(String)->Unit){
        val field=EditText(this).apply{setText(value);setSingleLine();selectAll()}
        AlertDialog.Builder(this).setTitle(title).setView(field).setNegativeButton("取消",null).setPositiveButton("确定"){_,_->
            val s=field.text.toString().trim()
            if(s.isBlank()||s=="."||s==".."||s.any{it=='/'||it=='\\'||it.code<32})toast("请输入有效名称")else if(s!=value)block(s)
        }.show()
    }
    private fun mutate(gen:Int,fn:()->Uri?){
        io.execute{
            val ok=runCatching{fn()!=null}.getOrDefault(false)
            runOnUiThread{if(epoch==gen){if(ok)files() else toast("操作失败，请检查权限和名称")}}
        }
    }
}
