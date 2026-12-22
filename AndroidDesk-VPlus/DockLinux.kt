// SPDX-License-Identifier: GPL-3.0-only
@file:Suppress("DEPRECATION")
package com.limelight

import android.annotation.SuppressLint
import android.app.AlertDialog
import android.content.Intent
import android.graphics.Color
import android.net.LocalSocket
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.util.Base64
import android.view.Gravity
import android.view.View
import android.view.WindowManager
import android.webkit.*
import android.widget.*
import java.io.ByteArrayInputStream
import java.io.IOException
import java.util.concurrent.Executors
import java.util.concurrent.Semaphore
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread
import org.json.JSONObject

/** The local viewer has one private port, no file access and no JavascriptInterface.
 * Remote profiles instead use noVNC's own WSS support, without a native port. */
class DockLinux : DockPage() {
    private val importKind get()=intent.getStringExtra("kind")?.let{DockKind.valueOf(it)}
    private val runtime by lazy {
        val mode=if(Build.VERSION.SDK_INT>=23) monitor?.mode else null
        val geometry=if(mode==null)"1280x800" else {
            val w=mode.physicalWidth.coerceAtLeast(1)
            val h=mode.physicalHeight.coerceAtLeast(1)
            val scale=minOf(1.0,1920.0/w,1080.0/h)
            val x=(w*scale).toInt().coerceAtLeast(320) and -2
            val y=(h*scale).toInt().coerceAtLeast(240) and -2
            "${x}x$y"
        }
        DockRuntime(applicationContext,geometry,importKind?.windows==true)
    }
    private val writer=Executors.newSingleThreadExecutor()
    private val origin="https://yun-dock.invalid"
    private val credits=Semaphore(8)
    private var port:WebMessagePort?=null
    private var view:WebView?=null
    private lateinit var title:TextView
    private lateinit var tools:LinearLayout
    private var destination:String?=null
    private var launched=false
    private var worker:Thread?=null
    private var importer:Thread?=null
    @Volatile private var leaving=false
    private val first get()=intent.getStringExtra("app") ?: "shell"
    private val remote get()= first=="remote"

    override fun onCreate(state:Bundle?) {
        super.onCreate(state)
        immersiveDock()
        if(Build.VERSION.SDK_INT<26){ toast("需要 Android 8 或更高版本"); finish();return }
        if(state!=null){toast("上次会话已由系统回收，请重新启动");finish();return}
        window.statusBarColor=Color.TRANSPARENT
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        val root=col().apply {
            setBackgroundColor(Color.parseColor("#081931"))
            setOnApplyWindowInsetsListener {v,i->
                v.setPadding(i.systemWindowInsetLeft,i.systemWindowInsetTop,i.systemWindowInsetRight,i.systemWindowInsetBottom)
                i
            }
        }
        tools=LinearLayout(this).apply {gravity=Gravity.CENTER_VERTICAL;setPadding(px(8),px(4),px(8),px(4))}
        root.add(fullScreenBar(HorizontalScrollView(this).apply { addView(tools) }))
        tool("‹ 桌面"){onBackPressed()}
        title=TextView(this).apply {setTextColor(Color.parseColor("#A1EAD7"));textSize=15f;setPadding(px(12),0,px(10),0)}
        tools.addView(title)
        if(first=="import" && importKind?.windows==true) (tools.parent as View).visibility=View.VISIBLE
        showDock(root)
        title.text=if(remote)"远程虚拟机" else "准备 Linux 容器…"
        if(remote) profile(root) else open(root)
    }
    private fun tool(text:String,click:()->Unit){
        tools.addView(TextView(this).apply {
            this.text=text;textSize=15f; isFocusable=true; minHeight=px(46);gravity=Gravity.CENTER
            setTextColor(Color.WHITE);background=box("#1F3C5D",radius=13)
            setPadding(px(14),px(6),px(14),px(6));setOnClickListener {click()}
        }, LinearLayout.LayoutParams(-2,-2).apply { marginEnd=px(7) })
    }
    private fun profile(root:LinearLayout) {
        val frame=ScrollView(this)
        val form=pageColumn(22,760)
        frame.addView(form,FrameLayout.LayoutParams(-1,-2,Gravity.CENTER_HORIZONTAL))
        form.label("连接已有虚拟机",24,white,true)
        form.label("用于 Mac 主机上的 macOS 或其他系统。先在自己的主机准备好带可信证书的 VNC WebSocket 网关。此入口不在安卓上安装 macOS。",15,"#CDE3FC",gap=9)
        val input=EditText(this).apply {
            hint="wss://主机地址/websockify"
            setHintTextColor(Color.LTGRAY);setTextColor(Color.WHITE);isSingleLine=true
            setText(dockPrefs().getString("wss",""))
        }
        form.add(input,14)
        form.label("仅保存服务器地址。请勿在地址里填写密码或令牌。",14,"#ABC4DF",gap=8)
        form.action("连接",true){
            val raw=input.text.toString().trim()
            val url=runCatching { java.net.URI(raw) }.getOrNull()
            if(url?.scheme!="wss" || url.host.isNullOrEmpty() || url.rawUserInfo!=null ||
                url.rawQuery!=null || url.rawFragment!=null || url.port>65535 || url.port==0) {
                input.error="请输入有效的 wss:// 地址，不含凭据、查询参数和片段";return@action
            }
            dockPrefs().edit().putString("wss",raw).apply()
            destination=raw;root.removeView(frame);open(root)
        }
        form.action("忘记地址"){dockPrefs().edit().remove("wss").apply();input.setText("")}
        root.addView(frame,LinearLayout.LayoutParams(-1,0,1f))
    }
    @SuppressLint("SetJavaScriptEnabled")
    private fun open(root:LinearLayout) {
        val web=WebView(this)
        view=web
        web.settings.apply {
            allowFileAccess=false;allowContentAccess=false
            javaScriptEnabled=true;domStorageEnabled=false
            mixedContentMode=WebSettings.MIXED_CONTENT_NEVER_ALLOW
            // Serve ES modules from the same synthetic origin on every supported WebView.
            // The client below serves the allowlist from the APK and rejects every other URL.
        }
        web.webViewClient=object:WebViewClient(){
            override fun onPageFinished(v:WebView, url:String) {
                if(url!="$origin/desktop.html" || leaving)return
                v.evaluateJavascript("document.title") { value ->
                    if(value=="\"ready\"") begin(v)
                    else if(BuildConfig.DEBUG && !remote) android.util.Log.d("YunLinux","HTML loaded, waiting for modules")
                }
            }
            override fun shouldOverrideUrlLoading(v:WebView,request:WebResourceRequest)=true
            override fun shouldInterceptRequest(v:WebView,r:WebResourceRequest):WebResourceResponse {
                val u=r.url
                val path=u.path.orEmpty()
                if(u.scheme=="https" && u.authority=="yun-dock.invalid" && !path.contains("..") &&
                    (path=="/desktop.html" || path=="/desktop.js" || path.startsWith("/novnc/") && path.endsWith(".js"))) {
                    try {
                        return WebResourceResponse(if(path.endsWith(".js")) "text/javascript" else "text/html","UTF-8",
                            assets.open("dock$path"))
                    } catch(_:IOException){}
                }
                return WebResourceResponse("text/plain","UTF-8",403,"Blocked",emptyMap(),ByteArrayInputStream(byteArrayOf()))
            }
            override fun onRenderProcessGone(v:WebView,detail:RenderProcessGoneDetail):Boolean {
                toast("桌面渲染已停止，请重新打开"); finish(); return true
            }
        }
        web.webChromeClient=object:WebChromeClient(){
            override fun onReceivedTitle(v:WebView,value:String) {
                if(leaving)return
                when(value){
                    "ready"-> begin(v)
                    "connected"-> {
                        title.text=when {remote->"远程桌面";importKind?.windows==true->"Windows 兼容";else->"Alpine Linux"}
                        if(monitorId!=0) (tools.parent as View).visibility=View.GONE
                        if(!remote) {
                            DockApp.values().forEach { app -> tool(app.title){runtime.send(app.command)} }
                            tool("打开脚本或 ELF"){pick()}
                            when(first) {
                                "pick" -> pick()
                                "import" -> intent.data?.let { importFile(it) }
                                else -> runtime.send(first)
                            }
                        }
                        tool("键盘"){type()}
                        web.requestFocus()
                    }
                    "disconnected"-> title.text="连接已断开"
                }
            }
            override fun onConsoleMessage(m:ConsoleMessage):Boolean {
                if(!remote && BuildConfig.DEBUG && m.messageLevel()==ConsoleMessage.MessageLevel.ERROR)
                    android.util.Log.e("YunLinux","Viewer error at "+m.sourceId().substringAfterLast('/')+":"+m.lineNumber()+" "+m.message().take(120))
                return true
            }
        }
        root.addView(web,LinearLayout.LayoutParams(-1,0,1f))
        web.loadUrl("$origin/desktop.html")
        web.postDelayed({ if(!launched && !leaving) title.text="加载失败，请检查 Android WebView" },12000)
    }
    private fun begin(v:WebView) {
        if (launched || leaving)return
        launched=true
        if(remote) v.evaluateJavascript("window.remote("+JSONObject.quote(destination)+")",null)
        else start()
    }
    private fun start() {
        worker=thread(isDaemon=true,name="YunLinux") {
            try {
                runtime.run({ s->runOnUiThread { if(!leaving)title.text=s } },::viewSocket)
            } catch(e:Exception) {
                if(!leaving)runOnUiThread {
                    if(!isDestroyed && !isFinishing) {
                        title.text="Linux 已停止"
                        dockDialog().setTitle("无法继续 Linux 会话")
                            .setMessage((e.message?:"运行环境不可用").take(160)+"\n可返回安卓桌面并重试，文件保留在当前测试包内。")
                            .setPositiveButton("返回桌面"){_,_->finish()}.show()
                    }
                }
            }
        }
    }
    private fun viewSocket(s:LocalSocket) {
        runOnUiThread {
            if(leaving)return@runOnUiThread
            val v=view?:return@runOnUiThread
            val channel=v.createWebMessageChannel()
            val client=channel[0]
            port=client
            client.setWebMessageCallback(object:WebMessagePort.WebMessageCallback(){
                override fun onMessage(p:WebMessagePort,m:WebMessage) {
                    val data=m.data?:return
                    if(leaving)return
                    if(data=="ack"){credits.release();return}
                    if(data.length>65536)return
                    writer.execute {
                        runCatching { s.outputStream.write(Base64.decode(data,Base64.NO_WRAP)) }
                            .onFailure { runCatching { s.close() } }
                    }
                }
            })
            v.postWebMessage(WebMessage("socket",arrayOf(channel[1])),Uri.parse(origin))
        }
        val buffer=ByteArray(49152)
        while(!leaving) {
            if(!credits.tryAcquire(1,TimeUnit.SECONDS))continue
            val n=s.inputStream.read(buffer)
            if(n<0)break
            val message=Base64.encodeToString(buffer,0,n,Base64.NO_WRAP)
            runOnUiThread { if(!leaving) port?.postMessage(WebMessage(message)) }
        }
    }
    internal override fun insertText(value:String):Boolean {
        if(view==null || inputTarget()==null)return super.insertText(value)
        send(value)
        return true
    }
    private fun type() {
        val text=EditText(this).apply { hint="发送到当前焦点，请勿输入密码";isSingleLine=true }
        dockDialog().setTitle("键盘输入").setView(text)
            .setPositiveButton("发送并回车"){_,_->send(text.text.toString()+"\n")}
            .setNeutralButton("仅发送"){_,_->send(text.text.toString())}.setNegativeButton("取消",null).show()
    }
    private fun send(s:String) { view?.evaluateJavascript("window.sendKeys("+JSONObject.quote(s)+")",null) }
    private fun pick(){
        val req=Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*")
        runCatching { startActivityForResult(req,328) }.onFailure { toast("系统文件选择器不可用") }
    }
    private fun importFile(uri:Uri){
        val tree=intent.getStringExtra("folder")?.takeIf {uri==intent.data}
        val bar=tools.parent as View
        if(tree!=null)bar.visibility=View.VISIBLE
        importer=thread(isDaemon=true,name="YunImport") {
            try {
                val key=if(tree!=null)runtime.importTree(Uri.parse(tree),uri,requireNotNull(importKind)) { m->
                    runOnUiThread {if(!leaving)title.text=m}
                } else requireNotNull(contentResolver.openInputStream(uri)).use { runtime.install(it,if(uri==intent.data)importKind else null) }
                if(!leaving) {
                    runtime.send(key)
                    if(tree!=null)runOnUiThread{if(!leaving && monitorId!=0)bar.visibility=View.GONE}
                }
            } catch(e:Exception) {
                runOnUiThread { if(!leaving) toast(if(e is IllegalArgumentException)e.message.orEmpty() else "文件不可读，请重新选择") }
            }
        }
    }
    override fun onActivityResult(code:Int,result:Int,data:Intent?) {
        super.onActivityResult(code,result,data)
        val uri=data?.data?:return
        if(code!=328 || result!=RESULT_OK || uri.scheme!="content")return
        dockDialog().setTitle("在 Linux 容器中运行？")
            .setMessage("将复制并执行选中的 ARM64 Linux 程序或 sh 脚本。PRoot 与 Yun Link 共用应用权限，程序可以读取应用数据并访问网络。仅运行你信任的文件。")
            .setPositiveButton("信任并运行"){_,_->importFile(uri)}.setNegativeButton("取消",null).show()
    }
    override fun onBackPressed() {
        if(isFinishing || isDestroyed || handleNativeBack())return
        if(remote || port==null) { finish();return }
        dockDialog().setTitle("退出 Linux 桌面？").setMessage("容器中的程序将停止，未保存的内容会丢失。已保存的文件保留在应用内。")
            .setPositiveButton("停止并退出"){_,_->finish()}.setNegativeButton("继续使用",null).show()
    }
    override fun onDestroy() {
        leaving=true
        port?.close()
        if(!remote && Build.VERSION.SDK_INT>=26)runtime.close()
        if(port==null)worker?.interrupt()
        importer?.interrupt()
        writer.shutdownNow()
        view?.let { (it.parent as? android.view.ViewGroup)?.removeView(it);it.destroy() }
        super.onDestroy()
    }
}
