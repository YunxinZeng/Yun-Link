// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk 2026-12-16. LAN host workspace. No upstream activities for hosts or library.
package com.limelight

import android.app.*
import android.content.*
import android.os.*
import android.graphics.*
import android.graphics.drawable.GradientDrawable
import android.view.*
import android.widget.*
import com.limelight.binding.PlatformBinding
import com.limelight.computers.ComputerManagerService
import com.limelight.nvstream.http.*
import com.limelight.utils.ServerHelper
import com.limelight.utils.ShortcutHelper
import com.limelight.utils.AppSettingsManager
import com.limelight.nvstream.wol.WakeOnLanSender
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.collect

class DeskHosts: DeskPage() {
    private val scope=CoroutineScope(SupervisorJob()+Dispatchers.Main.immediate)
    private lateinit var container:LinearLayout
    private lateinit var hint:TextView
    private var binder:ComputerManagerService.ComputerManagerBinder?=null
    private val hosts=linkedMapOf<String,ComputerDetails>()
    private var polling:Job?=null
    private var bound=false
    private var busy=false
    private var hostId:String?=null
    private var renderedHosts:List<List<Any?>>?=null
    private val offlineHelp="在电脑的设备总览点「桌面串流」，开启局域网连接。保持同一网络，电脑上线后会自动出现。"
    private var pendingHost:String?=null
    private var pinDialog:AlertDialog?=null
    private fun label(col:LinearLayout,title:String,size:Int=16,primary:Boolean=false,action:(()->Unit)?=null):TextView{
        val t=TextView(this)
        t.text=title;t.textSize=size.toFloat()
        t.setTextColor(Color.parseColor(if(primary)"#FFFFFF" else if(action!=null)"#2454CA" else "#13305A"))
        if(size>=20||action!=null)t.typeface=Typeface.DEFAULT_BOLD
        t.setPadding(px(18),px(15),px(18),px(15))
        if(action!=null){
            t.background=GradientDrawable().apply{cornerRadius=px(16).toFloat();setColor(if(primary)0xff225af0.toInt() else Color.WHITE)}
            t.isFocusable=true;t.setOnClickListener{if(!busy)action()}
        }
        col.addView(t,LinearLayout.LayoutParams(-1,-2).apply{bottomMargin=px(10)})
        return t
    }
    private val connection=object:ServiceConnection{
        override fun onServiceConnected(name:ComponentName,service:IBinder){
            val b=service as ComputerManagerService.ComputerManagerBinder
            binder=b
            polling?.cancel()
            polling=scope.launch {
                withContext(Dispatchers.IO){b.waitForReady()}
                launch(start=CoroutineStart.UNDISPATCHED){
                    b.computerUpdates.collect{item->
                        val id=item.uuid?:return@collect
                        hosts[id]=item
                        if(!busy && hostId==id && (item.state==ComputerDetails.State.OFFLINE ||
                            (item.pairStateTrusted && item.pairState!=PairingManager.PairState.PAIRED))){
                            list()
                            hint.text=if(item.state==ComputerDetails.State.OFFLINE) "电脑已离线，请在电脑的「桌面串流」中开启局域网连接。"
                                else "授权已失效，重新选择电脑后再配对。"
                        } else if(hostId==null&&!busy)list(onlyChanges=true)
                        if(id==pendingHost && !busy && item.state==ComputerDetails.State.ONLINE){
                            pendingHost=null
                            open(id)
                        }
                    }
                }
                b.startPolling()
            }
        }
        override fun onServiceDisconnected(name:ComponentName){binder=null;hosts.clear();list()}
    }
    override fun onCreate(state:Bundle?){
        super.onCreate(state)
        if(Build.VERSION.SDK_INT>=23)window.decorView.systemUiVisibility=View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR
        pendingHost=intent.getStringExtra(DeskLibrary.UUID_EXTRA)
        val scroll=ScrollView(this).apply {
            setBackgroundColor(Color.parseColor("#F1F5FC"))
            setOnApplyWindowInsetsListener { v,i ->
                v.setPadding(i.systemWindowInsetLeft,i.systemWindowInsetTop,i.systemWindowInsetRight,i.systemWindowInsetBottom); i
            }
        }
        val root=col(if(wide)24 else 16)
        scroll.addView(root,FrameLayout.LayoutParams(if(wide) minOf(px(1080),resources.displayMetrics.widthPixels) else -1,-2,Gravity.CENTER_HORIZONTAL))
        root.label("‹   工作台",16,blue,true).apply {minHeight=px(45);isFocusable=true;setOnClickListener{finish()}}
        root.label("我的电脑",28,ink,true)
        hint=root.label("正在查找电脑…",15,muted,gap=6)
        container=col()
        root.add(container,8)
        setContentView(scroll)
        bound=bindService(Intent(this,ComputerManagerService::class.java),connection,BIND_AUTO_CREATE)
        list()
    }
    private fun list(onlyChanges:Boolean=false){
        // The V+ poller emits unchanged records too. Keep focus and touch targets stable.
        val rows=hosts.map{(id,d)->listOf(id,d.name,d.state,d.serverCert!=null,d.pairState,d.pairStateTrusted)}
        if(onlyChanges&&rows==renderedHosts)return
        renderedHosts=rows
        if(hostId!=null)binder?.setForegroundComputer(null)
        hostId=null;requestLabel=null;container.removeAllViews()
        val count=hosts.values.count{it.state==ComputerDetails.State.ONLINE}
        hint.text=if(count==0)"正在查找在线电脑" else "局域网自动发现   ·   $count 台在线"
        val known=col(20).apply{background=box(white)}
        known.label("设备列表",19,ink,true)
        if(count==0)known.label(offlineHelp,15,muted,gap=10)
        else known.label("选择在线电脑，进入桌面串流和游戏库。",14,muted,gap=8)
        for((id,d) in hosts){
            val online=d.state==ComputerDetails.State.ONLINE
            val status=when{
                !online -> "离线"
                d.serverCert==null -> "首次配对"
                d.pairState==PairingManager.PairState.PAIRED -> "连接"
                else -> "检查授权"
            }
            if(online)known.action(d.name+"    ·    "+status,true){if(!busy)open(id)}
            else known.label(d.name+"    ·    离线",16,ink,true,16)
            val actions=col().apply{orientation=LinearLayout.HORIZONTAL}
            fun option(text:String,gap:Int,fn:()->Unit){
                val group=col()
                group.action(text,false,0){if(!busy)fn()}
                actions.add(group,gap,1f)
            }
            if(!online)option("唤醒电脑",0){wake(id)}
            option("管理设备",if(online)0 else 10){manage(id,d)}
            known.add(actions,10)
        }
        val add=col(20).apply{background=box(white)}
        add.label("添加电脑",19,ink,true)
        add.label("二维码只用于查找地址。首次连接需在电脑输入平板或手机上显示的配对码。",14,muted,gap=8)
        add.action("扫描电脑二维码",true,14){if(!busy)scan()}
        add.action("手动添加"){if(!busy)manual()}
        container.pair(known,add)
        container.action("串流设置"){if(!busy)startActivity(Intent(this,DeskSettings::class.java))}
    }
    private fun manage(id:String,d:ComputerDetails){
        AlertDialog.Builder(this).setTitle(d.name).setMessage("忘记电脑会删除本机的连接记录。下次连接需重新配对。要撤销电脑上的授权，请在 Windows 端操作。")
            .setNegativeButton("返回",null).setPositiveButton("忘记电脑"){_,_->
                val b=binder?:return@setPositiveButton
                busy=true
                scope.launch {
                    try{withContext(Dispatchers.IO){b.removeComputer(d)};hosts.remove(id);list()}
                    catch(_:Exception){hint.text="移除失败，请重试"}
                    finally{busy=false}
                }
            }.show()
    }
    private fun scan(){
        if(Build.VERSION.SDK_INT>=23&&checkSelfPermission(android.Manifest.permission.CAMERA)!=android.content.pm.PackageManager.PERMISSION_GRANTED){
            requestPermissions(arrayOf(android.Manifest.permission.CAMERA),614);return
        }
        val camera=com.journeyapps.barcodescanner.BarcodeView(this)
        camera.decoderFactory=com.journeyapps.barcodescanner.DefaultDecoderFactory(listOf(com.google.zxing.BarcodeFormat.QR_CODE))
        val dlg=AlertDialog.Builder(this).setTitle("扫描电脑二维码").setView(camera)
            .setNegativeButton("取消",null).create()
        dlg.setOnDismissListener{camera.pause();scanner=null}
        scanner=dlg
        dlg.show()
        camera.layoutParams=camera.layoutParams.apply{height=minOf(px(325),resources.displayMetrics.heightPixels/2)}
        camera.decodeSingle { result ->
            if(!dlg.isShowing)return@decodeSingle
            dlg.dismiss()
            val uri=android.net.Uri.parse(result.text)
            val ip=if(uri.isHierarchical&&uri.scheme=="androiddesk"&&uri.host=="connect")uri.getQueryParameter("address") else null
            val ep=ip?.let{parseRouteAddress(it,"48989")}
            val parts=ip?.split('.')?.map{it.toIntOrNull()?:-1}.orEmpty()
            if(ep==null||parts.size!=4||parts.any{it !in 0..255}||
                !(parts[0]==10||parts[0]==172&&parts[1] in 16..31||parts[0]==192&&parts[1]==168)){
                hint.text="无法识别，请扫描「跨端协同」中的二维码";return@decodeSingle
            }
            AlertDialog.Builder(this).setTitle("添加电脑").setMessage("连接同一局域网内的 $ip ？")
                .setNegativeButton("取消",null).setPositiveButton("连接"){_,_->addHost(ep)}.show()
        }
        camera.resume()
    }
    private var scanner:AlertDialog?=null
    override fun onPause(){scanner?.dismiss();super.onPause()}
    override fun onRequestPermissionsResult(code:Int,permissions:Array<out String>,results:IntArray){
        super.onRequestPermissionsResult(code,permissions,results)
        if(code==614){
            if(results.firstOrNull()==android.content.pm.PackageManager.PERMISSION_GRANTED)scan()
            else hint.text="未授权相机，可手动输入电脑地址"
        }
    }
    private fun addHost(endpoint:RouteEndpoint){
        val b=binder?:run{hint.text="正在准备连接，请稍后重试";return}
        if(busy)return
        busy=true;hint.text="正在联系电脑…"
        scope.launch {
            val d=ComputerDetails().apply{manualAddress=endpoint.asTuple()}
            val ok=try {withContext(Dispatchers.IO){b.addComputerBlocking(d)}}
            catch(e:CancellationException){throw e}
            catch(_:Exception){false}
            finally{busy=false}
            val id=d.uuid
            if(ok&&id!=null){hosts[id]=d;open(id)}
            else{list();hint.text="没有收到回应，请核对网络、地址及电脑端的连接状态"}
        }
    }
    private fun manual(){
        val b=binder?:run {hint.text="主机服务尚未连接，请稍后重试";return}
        val fields=LinearLayout(this).apply{orientation=LinearLayout.VERTICAL;setPadding(px(22),px(8),px(22),0)}
        val input=EditText(this).apply{hint="主机名、IPv4 或 IPv6";setSingleLine();inputType=android.text.InputType.TYPE_CLASS_TEXT or android.text.InputType.TYPE_TEXT_VARIATION_URI}
        val port=EditText(this).apply{hint="端口（默认 48989）";setSingleLine();inputType=android.text.InputType.TYPE_CLASS_NUMBER}
        fields.addView(input);fields.addView(port)
        val dialog=AlertDialog.Builder(this).setTitle("手动添加电脑").setView(fields).setNegativeButton("取消",null)
            .setPositiveButton("连接",null).show()
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
            val raw=input.text.toString().trim()
            val separate=port.text.toString().trim()
            val inline=raw.count{it==':'}==1||"]:" in raw
            val endpoint=parseRouteAddress(raw,if(!inline&&separate.isBlank())"48989" else separate)
            if(endpoint==null){
                input.error="请核对地址。端口只能填写一次，范围为 1 至 65535"
                return@setOnClickListener
            }
            dialog.dismiss()
            addHost(endpoint)
        }
    }
    private fun open(id:String){
        val b=binder?:return
        val d=b.getComputerSnapshot(id)?:hosts[id]?:return
        if(d.activeAddress==null||d.state!=ComputerDetails.State.ONLINE){hint.text="请在电脑上开启局域网连接，正在自动刷新";return}
        busy=true;hostId=id;hint.text="正在连接 "+d.name
        scope.launch{
            try{
                val apps=withContext(Dispatchers.IO){
                    fun connection(host:ComputerDetails)=NvHTTP(ServerHelper.getCurrentAddressFromComputer(host),host.httpsPort,b.getUniqueId(),"AndroidDesk "+Build.MODEL,host.serverCert,PlatformBinding.getCryptoProvider(this@DeskHosts))
                    val http=connection(d)
                    if(d.serverCert==null||http.getPairState()!=PairingManager.PairState.PAIRED){
                        val code=PairingManager.generatePinString()
                        withContext(Dispatchers.Main){
                            pinDialog=AlertDialog.Builder(this@DeskHosts).setTitle("配对 "+d.name)
                                .setMessage("在电脑「桌面串流」或「跨端协同」中输入这四位数字\n\n"+code).setCancelable(false)
                                .setNegativeButton("返回"){_,_->finish()}.show()
                        }
                        val result=b.pairComputer(d,http,code)
                        if(result.state==PairingManager.PairState.PIN_WRONG)throw IllegalArgumentException("PIN")
                        check(result.state==PairingManager.PairState.PAIRED)
                        b.invalidateStateForComputer(id)
                    }
                    val verified=requireNotNull(b.getComputerSnapshot(id))
                    check(verified.serverCert!=null)
                    verified to connection(verified).getAppList().filter{it.appId>0}
                }
                displayLibrary(id,apps.first,apps.second,false)
            }catch(e:CancellationException){throw e}
            catch(e:Exception){
                list()
                val problem=if(e.message=="PIN")"配对码不正确，请重新选择电脑" else "连接未获授权或已中断。请核对电脑上的请求，换证后需先忘记电脑。"
                hint.text=problem
                AlertDialog.Builder(this@DeskHosts).setTitle("连接未完成").setMessage(problem).setPositiveButton("知道了",null).show()
            }
            finally{busy=false;pinDialog?.dismiss();pinDialog=null}
        }
    }
    private var requestLabel:TextView?=null
    private fun requestText()=DeskParameters(this).config.run{
        "$width × $height   ·   $fps fps   ·   "+DeskQuality.format(bitrate,1000)+" Mbps"
    }
    override fun onResume(){super.onResume();requestLabel?.text=requestText()}
    private fun wake(id:String){
        val d=binder?.getComputerSnapshot(id)?:hosts[id]?:return
        if(d.state==ComputerDetails.State.ONLINE){hint.text=getString(R.string.wol_pc_online);return}
        if(d.macAddress.isNullOrBlank()){hint.text=getString(R.string.wol_no_mac);return}
        scope.launch {
            try{
                withContext(Dispatchers.IO){WakeOnLanSender.sendWolPacket(d)}
                Toast.makeText(this@DeskHosts,R.string.wol_waking_msg,Toast.LENGTH_SHORT).show()
            }catch(e:CancellationException){throw e}
            catch(_:Exception){Toast.makeText(this@DeskHosts,R.string.wol_fail,Toast.LENGTH_LONG).show()}
        }
    }
    private fun displayLibrary(id:String,verified:ComputerDetails,apps:List<NvApp>,showAll:Boolean){
        val service=binder?:return
        val prefs=getSharedPreferences("HiddenApps",MODE_PRIVATE)
        val hidden=prefs.getStringSet(id,emptySet()).orEmpty().toMutableSet()
        val history=AppSettingsManager(this)
        container.removeAllViews()
        service.setForegroundComputer(id)
        hint.text=verified.name+"   ·   已验证主机证书"
        val desktop=col(20).apply{background=box("#142F5A","#234B8D")}
        desktop.label("桌面串流",22,white,true)
        desktop.label("电脑点「桌面串流」，选中本机并点「允许本次共享」。请在 60 秒内连接。",14,"#D1E2FF",gap=9)
        val settings=col(20).apply{background=box(white)}
        settings.label("画质请求",22,ink,true)
        requestLabel=settings.label(requestText(),16,muted,gap=10)
        settings.action("串流设置",false,14){startActivity(Intent(this,DeskSettings::class.java))}
        container.pair(desktop,settings)
        container.label("游戏库",20,ink,true,20)
        container.action("刷新游戏库"){if(!busy)open(id)}
        if(hidden.isNotEmpty())label(container,if(showAll)"只显示可见应用" else "显示已隐藏应用",15){
            displayLibrary(id,verified,apps,!showAll)
        }
        fun current():ComputerDetails?{
            val d=service.getComputerSnapshot(id)
            if(d==null || d.serverCert!=verified.serverCert || d.activeAddress!=verified.activeAddress ||
                d.httpsPort!=verified.httpsPort || d.state!=ComputerDetails.State.ONLINE){
                hint.text="主机通道已变更，请刷新游戏库"
                return null
            }
            return d
        }
        if(apps.isEmpty())label(container,"已建立可信连接。电脑暂未提供桌面或应用，可返回工作台管理文件。")
        val recent=getSharedPreferences("desk_recent_apps",MODE_PRIVATE)
        val last=recent.getInt(id,-1)
        for(app in apps.sortedWith(compareBy<NvApp>{it.appId!=last}.thenBy{!it.appName.equals("Desktop",true)}.thenBy{it.appName.lowercase()})){
            val key=app.appId.toString()
            if(!showAll&&key in hidden)continue
            val suffix=when{
                key in hidden->"已隐藏"
                app.appId==verified.runningGameId->"继续"
                else->"启动"
            }
            fun start(last:Boolean) {
                val d=current()?:return
                val saved=if(last)history.getAppLastSettings(id,app) else null
                if(last&&saved==null){hint.text="已找不到该应用的上次设置，请重新选择";return}
                recent.edit().putInt(id,app.appId).apply()
                startActivity(ServerHelper.createStartIntent(this,app,d,service,saved,resumeIfRunning=true))
            }
            if(app.appName.equals("Desktop",true)&&key !in hidden){
                desktop.action("连接电脑桌面",true,16){if(!busy)start(false)}
            }else label(container,(if(last==app.appId)"最近   ·   " else "")+app.appName+"     /     "+suffix+"     ›",17,app.appName.equals("Desktop",true)){start(false)}
            label(container,if(app.appName.equals("Desktop",true))"桌面选项" else "应用选项",14){
                val actions=linkedMapOf<String,()->Unit>()
                if(history.hasLastSettings(id,app)){
                    actions["使用上次设置启动"]={start(true)}
                    actions["清除该应用的上次设置"]={
                        AlertDialog.Builder(this).setTitle("清除 "+app.appName+" 的设置？").setNegativeButton("取消",null)
                            .setPositiveButton("清除"){_,_->history.clearAppLastSettings(id,app)}.show()
                    }
                }
                actions[if(key in hidden)"恢复显示" else "在本机隐藏"]={
                    if(!hidden.add(key))hidden.remove(key)
                    prefs.edit().putStringSet(id,hidden.toSet()).apply()
                    displayLibrary(id,verified,apps,showAll)
                }
                if(Build.VERSION.SDK_INT>=26)actions["添加桌面快捷方式"]={
                    current()?.let{host->
                        if(!runCatching{ShortcutHelper(this).createPinnedGameShortcut(host,app,null)}.getOrDefault(false))
                            hint.text="系统桌面未接受快捷方式请求"
                    }
                }
                val labels=actions.keys.toTypedArray()
                AlertDialog.Builder(this).setTitle(app.appName+"  ·  ID "+key+(if(app.isHdrSupported())"  ·  HDR" else ""))
                    .setItems(labels){_,i->actions.getValue(labels[i]).invoke()}.setNegativeButton("返回",null).show()
            }
        }
    }
    override fun onBackPressed(){if(!busy&&hostId!=null)list() else finish()}
    override fun onDestroy(){
        scope.cancel();pinDialog?.dismiss();binder?.setForegroundComputer(null);binder?.stopPolling();if(bound)unbindService(connection)
        super.onDestroy()
    }
}
