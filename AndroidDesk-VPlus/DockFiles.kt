// SPDX-License-Identifier: GPL-3.0-only
@file:Suppress("DEPRECATION")
package com.limelight

import android.content.ClipData
import android.content.Intent
import android.graphics.Color
import android.graphics.Typeface
import android.net.Uri
import android.os.Bundle
import android.provider.DocumentsContract as Docs
import android.provider.OpenableColumns
import android.text.format.Formatter
import android.view.Gravity
import android.view.View
import android.widget.*
import java.io.File
import java.util.concurrent.Executors

/** SAF only. A tree grant is made to this app, never to a guest or another application. */
class DockFiles : DockPage() {
    private data class Item(val uri:Uri,val name:String,val mime:String,val size:Long,val flags:Int=0) {
        val dir get()=mime==Docs.Document.MIME_TYPE_DIR
        fun supports(flag:Int)=flags and flag!=0
    }
    private val work=Executors.newSingleThreadExecutor()
    private val path=mutableListOf<Item>()
    private var copy:Item?=null
    private var data=listOf<Item>()
    private var term=""
    private var generation=0
    private var selected:Uri?=null
    private var clicked=0L
    private lateinit var list:LinearLayout
    private lateinit var location:TextView
    private lateinit var info:TextView
    private val prefs by lazy{dockPrefs()}

    override fun onCreate(state:Bundle?) {
        super.onCreate(state)
        immersiveDock()
        val main=col().apply {
            setBackgroundColor(Color.parseColor("#F4F8FF"))
            setOnApplyWindowInsetsListener {v,i->
                v.setPadding(i.systemWindowInsetLeft,i.systemWindowInsetTop,i.systemWindowInsetRight,i.systemWindowInsetBottom);i
            }
        }
        val banner=line().apply{
            setPadding(px(16),px(10),px(16),px(10))
            setBackgroundColor(Color.parseColor("#DCEAFE"))
            addView(WorkspaceMark(this@DockFiles,"files"),px(30),px(30))
            addView(text("  文件管理器",18,true),LinearLayout.LayoutParams(0,-2,1f))
            button("返回桌面"){finish()}
        }
        if(!framed)main.add(banner)
        val commands=line().apply {
            setPadding(px(12),px(10),px(12),px(10))
            button("打开文件",true){pick(false)}
            button("选择文件夹"){pick(true)}
            button("上一级"){if(path.size>1)up() else roots()}
            button("新建文件夹"){folder()}
            button("粘贴副本"){paste()}
            button("刷新"){refresh()}
            button("搜索"){ask("在当前目录中搜索",term,"搜索"){term=it;populate()}}
        }
        main.add(HorizontalScrollView(this).apply{addView(commands)})
        location=main.label("已授权的文件夹",18,ink,true).apply{setPadding(px(22),px(7),px(22),px(4))}
        info=main.label("",13,muted).apply{setPadding(px(22),0,px(22),px(12))}
        list=col(8).apply{background=box(white,radius=16)}
        main.addView(ScrollView(this).apply{
            addView(list)
            setPadding(px(14),0,px(14),px(12))
        },LinearLayout.LayoutParams(-1,0,1f))
        val foot=main.label("Linux  ·  ARM64 与 sh      Windows  ·  EXE 与 MSI      Apple  ·  iDroid      虚拟机  ·  ISO 与 RAW",13,muted)
        foot.setPadding(px(20),px(4),px(20),px(14))
        showDock(main)
        val saved=prefs.getString("lastTree",null)
        val uri=contentResolver.persistedUriPermissions.firstOrNull {it.isReadPermission && it.uri.toString()==saved}?.uri
        if(uri!=null)enterTree(uri) else roots()
        if(intent.getBooleanExtra("pick",false) && state==null)pick(false)
    }
    private fun text(label:String,sp:Int=15,strong:Boolean=false,fg:String=ink)=TextView(this).apply {
        text=label;textSize=sp.toFloat();setTextColor(Color.parseColor(fg))
        if(strong)typeface=Typeface.DEFAULT_BOLD
        gravity=Gravity.CENTER_VERTICAL
    }
    private fun line()=LinearLayout(this).apply {gravity=Gravity.CENTER_VERTICAL}
    private fun LinearLayout.button(label:String,primary:Boolean=false,fn:()->Unit) {
        val control=text(label,14,true,if(primary)white else blue).apply {
            background=box(if(primary)blue else "#E6F0FD",radius=10)
            gravity=Gravity.CENTER;isFocusable=true;minHeight=px(45)
            setPadding(px(15),px(7),px(15),px(7));setOnClickListener{fn()}
        }
        addView(control,LinearLayout.LayoutParams(-2,-2).apply {marginStart=px(6)})
    }
    private fun pick(tree:Boolean) {
        val req=Intent(if(tree) Intent.ACTION_OPEN_DOCUMENT_TREE else Intent.ACTION_OPEN_DOCUMENT)
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        if(tree)req.addFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION or Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION)
        else {req.addCategory(Intent.CATEGORY_OPENABLE);req.type="*/*"}
        runCatching{startActivityForResult(req,if(tree)41 else 42)}
            .onFailure{info.text="系统文件选择器不可用，请在系统设置中检查文件应用。"}
    }
    override fun onActivityResult(code:Int,result:Int,reply:Intent?){
        super.onActivityResult(code,result,reply)
        if(result!=RESULT_OK)return
        val uri=reply?.data?:return
        if(uri.scheme!="content")return
        if(code==41) {
            val flags=reply.flags and (Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION)
            runCatching {contentResolver.takePersistableUriPermission(uri,flags)}
                .onSuccess{prefs.edit().putString("lastTree",uri.toString()).apply()}
            enterTree(uri)
        } else if(code==42) task("读取文件…",{describe(uri)}){open(it)}
    }
    private fun <T> task(label:String,job:()->T,done:(T)->Unit) {
        val ticket=++generation
        info.text=label
        work.execute {
            val result=runCatching(job)
            runOnUiThread {
                if(!isDestroyed && !isFinishing && generation==ticket) result
                    .onSuccess(done)
                    .onFailure {info.text=if(it is SecurityException)"文件权限已失效，请重新选择目录" else "操作未完成，请检查格式、可用空间或目录权限"}
            }
        }
    }
    private fun describe(uri:Uri):Item {
        val mime=contentResolver.getType(uri)?:"application/octet-stream"
        var name="所选文件";var size=-1L
        contentResolver.query(uri,arrayOf(OpenableColumns.DISPLAY_NAME,OpenableColumns.SIZE),null,null,null)?.use{
            if(it.moveToFirst()){name=it.getString(0)?:name;if(!it.isNull(1))size=it.getLong(1)}
        }
        return Item(uri,name,mime,size)
    }
    private fun root(uri:Uri)=Docs.buildDocumentUriUsingTree(uri,Docs.getTreeDocumentId(uri))
    private fun enterTree(uri:Uri) {
        path.clear();term=""
        task("读取目录…",{describe(root(uri)).copy(mime=Docs.Document.MIME_TYPE_DIR)}){path.add(it);refresh()}
    }
    private fun roots() {
        path.clear();term=""
        val granted=contentResolver.persistedUriPermissions.filter{it.isReadPermission && Docs.isTreeUri(it.uri)}
        task("查找已授权目录…",{
            granted.mapNotNull {g->runCatching {describe(root(g.uri)).copy(mime=Docs.Document.MIME_TYPE_DIR)}.getOrNull()}
        }) {data=it;populate()}
    }
    private fun refresh() {
        val parent=path.lastOrNull()?:return roots()
        task("读取目录…",{
            val children=Docs.buildChildDocumentsUriUsingTree(parent.uri,Docs.getDocumentId(parent.uri))
            val found=mutableListOf<Item>()
            val cols=arrayOf(Docs.Document.COLUMN_DOCUMENT_ID,OpenableColumns.DISPLAY_NAME,Docs.Document.COLUMN_MIME_TYPE,
                OpenableColumns.SIZE,Docs.Document.COLUMN_FLAGS)
            requireNotNull(contentResolver.query(children,cols,null,null,null)).use{c->
                while(c.moveToNext())found+=Item(Docs.buildDocumentUriUsingTree(parent.uri,c.getString(0)),c.getString(1)?:"未命名",
                    c.getString(2)?:"application/octet-stream",if(c.isNull(3))-1L else c.getLong(3),c.getInt(4))
            }
            found.sortedWith(compareBy<Item>{!it.dir}.thenBy{it.name.lowercase()})
        }) {data=it;populate()}
    }
    private fun populate() {
        list.removeAllViews()
        selected=null
        clicked=0
        location.text=path.joinToString("   ›   "){it.name}.ifEmpty{"已授权的文件夹"}
        val rows=data.filter{term.isEmpty() || it.name.contains(term,true)}
        info.text="共 ${rows.size} 项  ·  双击名称或点击右侧按钮打开"+(if(term.isEmpty())"" else "   搜索「$term」  ·  清除")+
            (copy?.let{"    已复制  ${it.name}"}?:"")
        info.setOnClickListener {term="";populate()}
        if(rows.isEmpty()) {
            list.label(when{
                term.isNotEmpty()->"没有匹配的文件，点击上方清除搜索。"
                path.isEmpty()->"选择文件夹后可以在这里直接浏览、搜索和管理内容。系统选择器显示在本机。"
                else->"文件夹为空"
            },16,muted,gap=16).setPadding(px(24),px(19),px(24),px(40))
            list.action("选择文件夹"){pick(true)}
        }
        fun more(start:Int) {
            val end=minOf(rows.size,start+70)
            for (index in start until end) {
                val item=rows[index]
                val mac=item.name.endsWith(".app",true) || item.name.endsWith(".pkg",true) || item.name.endsWith(".dmg",true)
                val row=line().apply {
                    minimumHeight=px(66);isFocusable=true
                    setPadding(px(12),px(8),px(12),px(8))
                    if(index%2==1)background=box("#F4F8FF",radius=8)
                    addView(WorkspaceMark(this@DockFiles,if(item.dir)"files" else "pick"),px(33),px(33))
                    val names=col()
                    names.label(item.name,15,ink,true)
                    names.label(if(mac)"Mac 应用  ·  iDroid" else if(item.dir)"文件夹" else (if(item.size>=0) Formatter.formatShortFileSize(this@DockFiles,item.size)+"    " else "")+item.name.substringAfterLast('.',"文件").take(20).uppercase(),12,muted, gap=3)
                    addView(names,LinearLayout.LayoutParams(0,-2,1f).apply{marginStart=px(13)})
                    if(path.isNotEmpty())button("更多"){actions(item)}
                    button(when {mac->"iDroid";item.dir->"进入";else->"打开"}){open(item)}
                    setOnClickListener {
                        val now=android.os.SystemClock.uptimeMillis()
                        if(selected==item.uri && now-clicked in 1..android.view.ViewConfiguration.getDoubleTapTimeout().toLong().coerceAtLeast(450)) {
                            selected=null;clicked=0
                            android.util.Log.i("YunDock","File double click")
                            open(item)
                        } else {
                            selected=item.uri;clicked=now
                            for(i in 0 until list.childCount){
                                list.getChildAt(i).background=box(if(i==index)"#DCEAFF" else if(i%2==1)"#F4F8FF" else white,radius=8)
                            }
                            info.text=if(mac)"双击打开 iDroid  ·  macOS 程序需在虚拟机内导入" else "已选中  ·  再次双击或点击右侧按钮打开"
                        }
                    }
                    setOnKeyListener { _,code,event->
                        if (code==android.view.KeyEvent.KEYCODE_ENTER || code==android.view.KeyEvent.KEYCODE_DPAD_CENTER) {
                            if(event.action==android.view.KeyEvent.ACTION_UP)open(item)
                            true
                        }else false
                    }
                }
                list.add(row,2)
            }
            if(end<rows.size)list.action("显示更多"){list.removeViewAt(list.childCount-1);more(end)}
        }
        more(0)
    }
    private fun ask(title:String,initial:String,label:String,done:(String)->Unit){
        val input=EditText(this).apply{isSingleLine=true;setText(initial);selectAll()}
        dockDialog().setTitle(title).setView(input).setPositiveButton(label){_,_->
            val s=input.text.toString().trim()
            if(s.isEmpty() || s=="." || s==".." || s.any{it=='/'||it=='\\'||it=='\u0000'}) {
                if(label=="搜索"){term="";populate()}else toast("请填写有效名称")
            } else done(s)
        }.setNegativeButton("取消",null).show()
    }
    private fun folder(){
        val parent=path.lastOrNull()?:return pick(true)
        ask("新建文件夹","","创建"){name->
            task("创建中…",{requireNotNull(Docs.createDocument(contentResolver,parent.uri,Docs.Document.MIME_TYPE_DIR,name))}){refresh()}
        }
    }
    private fun actions(item:Item){
        val ops=mutableListOf<Pair<String,()->Unit>>()
        if(!item.dir) ops+=("复制" to {copy=item;populate()})
        if(item.supports(Docs.Document.FLAG_SUPPORTS_RENAME))ops+=("重命名" to {
            ask("重命名",item.name,"保存"){s->task("重命名中…",{requireNotNull(Docs.renameDocument(contentResolver,item.uri,s))}){refresh()}}
        })
        if(!item.dir && item.supports(Docs.Document.FLAG_SUPPORTS_DELETE))ops+=("删除" to {
            dockDialog().setTitle("删除「${item.name}」？").setMessage("文件提供程序可能会永久删除此文件。")
                .setNegativeButton("取消",null).setPositiveButton("删除"){_,_->
                    task("删除中…",{check(Docs.deleteDocument(contentResolver,item.uri))}){refresh()}
                }.show()
            Unit
        })
        if(ops.isEmpty()){toast("目录提供方未允许编辑");return}
        dockDialog().setTitle(item.name).setItems(ops.map{it.first}.toTypedArray()){_,i->ops[i].second()}.show()
    }
    private fun paste(){
        val source=copy?:return toast("请先从「更多」里选择复制")
        val dir=path.lastOrNull()?:return toast("请先进入要粘贴的目录")
        task("复制副本中…",{
            val name=if(data.any{it.name==source.name})"副本-"+source.name else source.name
            val dest=requireNotNull(Docs.createDocument(contentResolver,dir.uri,source.mime,name))
            check(dest!=source.uri)
            try {
                val count=requireNotNull(contentResolver.openInputStream(source.uri)).use { input->
                    requireNotNull(contentResolver.openOutputStream(dest,"w")).use {output->input.copyTo(output,65536)}
                }
                if(source.size>=0)check(count==source.size)
            }catch(e:Exception){runCatching{Docs.deleteDocument(contentResolver,dest)};throw e}
        }){copy=null;refresh()}
    }
    internal override fun insertText(value:String):Boolean {
        if(inputTarget()==null)return false
        term=value
        populate()
        return true
    }
    private fun up(){if(path.isNotEmpty())path.removeAt(path.lastIndex);term="";refresh()}
    override fun onBackPressed(){
        if(handleNativeBack())return
        if(path.isNotEmpty())up() else finish()
    }
    private fun open(item:Item) {
        if(item.dir && !item.name.endsWith(".app",true)) {
            path.add(item);term="";refresh();return
        }
        task("识别文件类型…",{
            if(item.dir)DockKind.MAC else requireNotNull(contentResolver.openInputStream(item.uri)).use { input->
                val head=ByteArray(65536);var n=0
                while(n<head.size){
                    val count=input.read(head,n,head.size-n)
                    if(count<=0)break
                    n+=count
                }
                DockKind.classify(item.name,head.copyOf(n))
            }
        }){kind->
            info.text=item.name+"   ·   "+kind.label
            when {
                kind.linux || kind.windows -> confirm(item,kind)
                kind==DockKind.MAC || kind==DockKind.IOS -> apple(item,kind)
                kind==DockKind.ISO || kind==DockKind.DISK -> launchHere(Intent(this,DockGuest::class.java)
                    .putExtra("target",monitorId).putExtra("iso",kind==DockKind.ISO).setData(item.uri))
                kind==DockKind.FOREIGN_ELF -> info.text="该 ELF 不是 ARM64 程序。请使用兼容的 Linux 构建。"
                kind==DockKind.INVALID -> info.text="文件内容与可运行格式不符，未启动。"
                kind==DockKind.ANDROID -> launchHere(view(item,"application/vnd.android.package-archive").setAction(Intent.ACTION_INSTALL_PACKAGE))
                else -> launchDockApp(view(item,item.mime))
            }
        }
    }
    private fun view(item:Item,mime:String)=Intent(Intent.ACTION_VIEW).setDataAndType(item.uri,mime)
        .setClipDataCompat(item.uri).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
    private fun Intent.setClipDataCompat(uri:Uri)=apply {clipData=ClipData.newRawUri("file",uri)}
    private fun apple(item:Item,kind:DockKind) {
        val idroid=DockCatalog.entries.firstOrNull{it.id=="idroid"}?:return toast("未找到已核验的 iDroid 版本")
        if(!DockCatalog.installed(this,idroid)){DockCatalog.install(this,idroid);return}
        if(kind==DockKind.IOS){
            val request=view(item,"application/x-itunes-ipa").setClassName(idroid.packageName,"dev.idroid.panel.InstallActivity")
            info.text="请在 iDroid 确认安装未加密的 IPA，需先配置 iOS 或 iPadOS。"
            launchDockApp(request)
        }else {
            // iDroid exposes a guest launcher, not a macOS document provider.
            // Never send an untrusted Mac package to the iOS-only IPA installer.
            val format=if(item.dir)"app-bundle" else "mac-file"
            android.util.Log.i("YunDock","Mac $format → iDroid guest launcher")
            info.text="Mac 程序  ·  默认打开 iDroid。请在 iDroid 中选用 Mac，程序文件需要在客体内导入。"
            DockCatalog.open(this,idroid)
        }
    }
    private fun confirm(item:Item,kind:DockKind){
        val win=kind.windows
        val note=if(win)"使用 Hangover Wine 和 FEX 运行。首次运行将按需校验并展开桌面兼容组件，需约 340 MiB 下载，建议预留 7 GiB 空间。首次配置可能需要几分钟。图形采用软件渲染，未安装系统驱动。" else "使用 ARM64 Alpine 容器运行。动态程序需要兼容的库和解释器。"
        val folder=path.lastOrNull()?.takeIf { win && item.name.endsWith(".exe",true) }
        fun execute(withFolder:Boolean) {
            val launch=Intent(this,DockLinux::class.java).setData(item.uri).putExtra("target",monitorId)
                .putExtra("kind",kind.name).putExtra("app","import")
            if(withFolder && folder!=null)launch.putExtra("folder",folder.uri.toString())
            launchHere(launch)
        }
        val bundle=if(folder!=null)"\n需要 DLL 或游戏数据时，选「连同目录运行」会复制「${folder.name}」全部文件和子目录到应用私有空间。原件不会被写入。" else ""
        val dlg=dockDialog().setTitle("运行「${item.name}」？")
            .setMessage(kind.label+"\n"+note+bundle+"\n\n程序与 Yun Link 共用应用权限，可能访问应用数据和网络。仅运行可信文件。")
            .setPositiveButton(if(folder!=null)"连同目录运行" else if(win)"准备并运行" else "信任并运行"){_,_-> execute(folder!=null)}
            .setNegativeButton("取消",null)
        if(folder!=null)dlg.setNeutralButton("仅运行文件"){_,_->execute(false)}
        dlg.show()
    }
    override fun onDestroy(){generation++;work.shutdownNow();super.onDestroy()}
}
