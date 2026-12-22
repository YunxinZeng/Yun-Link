// SPDX-License-Identifier: GPL-3.0-only
@file:Suppress("DEPRECATION")
package com.limelight

import android.content.Context
import android.content.Intent
import android.graphics.*
import android.graphics.drawable.StateListDrawable
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.text.Editable
import android.text.TextUtils
import android.text.TextWatcher
import android.view.*
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.*
import java.util.Locale

/** A local catalogue. Only explicit user actions go to the project or installer. */
class DockMarket : DockPage() {
    private val entries get() = DockCatalog.entries
    private val categories get() = listOf("全部应用") + entries.map { it.category }.distinct() + "已安装"
    private lateinit var root: FrameLayout
    private lateinit var frame: LinearLayout
    private lateinit var pane: LinearLayout
    private lateinit var search: EditText
    private lateinit var scroller: ScrollView
    private var contentDp = 0
    private var columns = 1
    private var rail = false
    private var query = ""
    private var category = "全部应用"
    private var selection: DockListing? = null
    private var installed = emptySet<String>()
    private var listY = 0
    private var drawGeneration = 0
    private var layoutWidth = 0
    private var externalInput = false
    private val accent = "#075DCB"

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        category = state?.getString("category")?.takeIf { it in categories } ?: categories.first()
        query = state?.getString("query").orEmpty()
        selection = state?.getString("app")?.let { id -> entries.find { it.id == id } }
        listY = state?.getInt("scroll") ?: 0
        root = FrameLayout(this).apply {
            setOnApplyWindowInsetsListener { v, i ->
                v.setPadding(i.systemWindowInsetLeft,i.systemWindowInsetTop,i.systemWindowInsetRight,i.systemWindowInsetBottom)
                i
            }
            addView(WorkspaceSky(this@DockMarket),FrameLayout.LayoutParams(-1,-1))
        }
        frame = col().apply { elevation=px(14).toFloat();clipToOutline=true }
        root.addView(frame,FrameLayout.LayoutParams(-1,-1,Gravity.CENTER))
        root.addOnLayoutChangeListener { v,_,_,_,_,_,_,_,_ ->
            val w = v.width - v.paddingLeft - v.paddingRight
            if (w>0 && w!=layoutWidth) {
                layoutWidth=w
                root.post { if(!isFinishing && !isDestroyed) layoutMarket() }
            }
        }
        showDock(root)
    }

    override fun onResume() {
        super.onResume()
        val present = entries.filter { DockCatalog.installed(this,it) }.map { it.id }.toSet()
        if (installed != present) {
            installed = present
            if (::scroller.isInitialized) draw(scroller.scrollY)
        }
    }
    override fun onSaveInstanceState(out: Bundle) {
        super.onSaveInstanceState(out)
        out.putString("category",category)
        out.putString("query",query)
        out.putString("app",selection?.id)
        out.putInt("scroll",if (::scroller.isInitialized && selection==null) scroller.scrollY else listY)
    }
    internal override fun insertText(value:String):Boolean {
        if(!::search.isInitialized || inputTarget()==null)return false
        search.setText(value)
        search.setSelection(search.length())
        return true
    }
    override fun onBackPressed() {
        if(handleNativeBack())return
        if (selection==null) finish()
        else {
            selection=null
            draw(listY)
        }
    }
    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        if (event.keyCode==KeyEvent.KEYCODE_ESCAPE) {
            if (event.action==KeyEvent.ACTION_UP) onBackPressed()
            return true
        }
        if (event.isCtrlPressed && event.keyCode==KeyEvent.KEYCODE_F && ::search.isInitialized) {
            if (event.action==KeyEvent.ACTION_DOWN && event.repeatCount==0) {
                search.requestFocus()
                search.selectAll()
            }
            return true
        }
        return super.dispatchKeyEvent(event)
    }
    private fun row() = LinearLayout(this).apply { gravity=Gravity.CENTER_VERTICAL }
    private fun LinearLayout.put(v:View,w:Int=-1,h:Int=-2,weight:Float=0f,gap:Int=0) {
        addView(v,LinearLayout.LayoutParams(w,h,weight).apply {
            if (orientation==LinearLayout.HORIZONTAL) leftMargin=px(gap) else topMargin=px(gap)
        })
    }
    private fun words(s:String,n:Int=14,tint:String=ink,bold:Boolean=false,lines:Int=1) =
        TextView(this).apply {
            text=s
            textSize=n.toFloat()
            gravity=Gravity.CENTER_VERTICAL
            setTextColor(Color.parseColor(tint))
            if(bold) typeface=Typeface.DEFAULT_BOLD
            maxLines=lines
            ellipsize=TextUtils.TruncateAt.END
            if (Build.VERSION.SDK_INT>=26 && lines==1)
                setAutoSizeTextTypeUniformWithConfiguration(minOf(12,n-1),n,1,android.util.TypedValue.COMPLEX_UNIT_SP)
        }
    private fun View.touch(name:String,fill:String=white,hover:String="#EDF5FF",radius:Int=10,fn:()->Unit) {
        contentDescription=name
        isFocusable=true
        background=StateListDrawable().apply {
            addState(intArrayOf(android.R.attr.state_pressed),box(hover,radius=radius).apply {alpha=214})
            addState(intArrayOf(android.R.attr.state_focused),box(hover,radius=radius).apply {
                setStroke(px(2),Color.parseColor("#61B7FF"))
            })
            addState(intArrayOf(android.R.attr.state_hovered),box(hover,radius=radius))
            addState(intArrayOf(),box(fill,radius=radius))
        }
        if (Build.VERSION.SDK_INT>=24) pointerIcon=PointerIcon.getSystemIcon(context,PointerIcon.TYPE_HAND)
        setOnClickListener { fn() }
    }
    private fun button(label:String,primary:Boolean=false,fn:()->Unit)=words(label,14,if(primary)white else accent,true).apply {
        gravity=Gravity.CENTER
        setPadding(px(7),0,px(7),0)
        if (primary) touch(label,accent,"#114BA2",8,fn)
        else touch(label,"#E7F2FF","#D7E9FF",8,fn)
    }
    private fun layoutMarket() {
        val space = (layoutWidth/dp).toInt()
        val margin = if(!framed && space>=840 && root.height>=px(500)) 18 else 0
        val panelW=if(framed)space else minOf(1230,space-margin*2)
        rail=panelW>=865
        val pad=if(panelW>=625)20 else 12
        val railW=if(rail)152 else 0
        contentDp=(panelW-railW-2*pad).coerceAtLeast(1)
        columns=when {contentDp>=815 -> 3;contentDp>=545 -> 2;else -> 1}
        if (::scroller.isInitialized && selection==null) listY=scroller.scrollY
        frame.removeAllViews()
        frame.layoutParams=FrameLayout.LayoutParams(px(panelW),-1,Gravity.CENTER).apply {
            topMargin=px(margin)
            bottomMargin=px(margin)
        }
        frame.background=box("#F2F6FC",radius=if(margin>0)16 else 0)
        val compact=panelW<555
        val top=row().apply {
            setBackgroundColor(Color.parseColor("#E2EEFD"))
            setPadding(px(16),0,px(6),0)
            put(WorkspaceMark(this@DockMarket,"market"),px(31),px(31))
            put(words("应用市场",17,ink,true),0,-1,1f,10)
        }
        val field=searchBox()
        if (!compact) {
            top.put(field,px(minOf(490,panelW-306)),px(43))
            top.put(Space(this),0,0,1f)
        }
        val close=row().apply {
            gravity=Gravity.CENTER
            put(WorkspaceMark(this@DockMarket,"close"),px(18),px(18))
            touch("关闭应用市场","#00000000","#FFC7CF",6) { finish() }
        }
        if(!framed)top.put(close,px(54),px(44))
        frame.put(top,-1,px(if (compact) 50 else 60))
        if(compact) frame.put(field,-1,px(45))
        pane=if(rail) row() else col()
        scroller=ScrollView(this).apply {
            setPadding(px(pad),0,px(pad),0)
            clipToPadding=false
            isFillViewport=true
        }
        frame.put(pane,-1,0,1f)
        draw(if(selection==null)listY else 0)
    }
    private fun searchBox(): View {
        val field=row().apply {
            background=box(white,radius=9)
            setPadding(px(12),0,px(4),0)
            put(MarketArt(context,"search"),px(20),px(20))
        }
        search=EditText(this).apply {
            background=null
            hint="搜索应用或功能"
            isSingleLine=true
            textSize=15f
            imeOptions=EditorInfo.IME_ACTION_SEARCH
            setPadding(px(8),0,0,0)
            setTextColor(Color.parseColor(ink))
            setHintTextColor(Color.parseColor(muted))
            setText(query)
            setSelection(length())
            isSaveEnabled=false
            if(monitorId!=0) {
                showSoftInputOnFocus=false
                setOnClickListener { if(monitorId!=0) searchFromPad() else showSoftInputOnFocus=true }
            }
            addTextChangedListener(object:TextWatcher {
                override fun beforeTextChanged(s:CharSequence?,start:Int,count:Int,after:Int) {}
                override fun onTextChanged(s:CharSequence?,start:Int,before:Int,count:Int) {}
                override fun afterTextChanged(s:Editable?) {
                    query=s.toString()
                    selection=null
                    category=categories.first()
                    draw(0)
                }
            })
            setOnEditorActionListener { _,_,_ ->
                (getSystemService(INPUT_METHOD_SERVICE) as InputMethodManager).hideSoftInputFromWindow(windowToken,0)
                true
            }
        }
        field.put(search,0,-1,1f)
        field.put(words("清空",13,accent).apply {
            gravity=Gravity.CENTER
            touch("清空搜索") { search.setText("") }
        },px(48),-1)
        return field
    }

    // An external Presentation has no software keyboard on some Android builds.
    private fun searchFromPad() {
        if (externalInput) return
        externalInput=true
        val q=EditText(this).apply { setSingleLine();setText(query);selectAll();hint="输入名称或功能" }
        val dlg=dockDialog().setTitle("搜索应用市场").setView(q)
            .setPositiveButton("搜索") { _,_-> search.setText(q.text.toString()); search.setSelection(search.length()) }
            .setNegativeButton("取消",null).create()
        dlg.setOnDismissListener { externalInput=false }
        dlg.setOnShowListener { q.requestFocus() }
        dlg.window?.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_VISIBLE)
        dlg.show()
    }
    private fun draw(y: Int) {
        val token=++drawGeneration
        pane.removeAllViews()
        val tabs=if (rail) col() else row()
        val icons=mapOf("全部应用" to "center","兼容" to "vm","游戏" to "droiddeck",
            "工具" to "shell","影音" to "tiny","已安装" to "apps")
        tabs.setPadding(px(8),px(if(rail)16 else 3),px(8),px(6))
        categories.forEach { name ->
            val active=category==name
            val tab=row().apply {
                if(rail) put(WorkspaceMark(context,icons[name]?:"market"),px(21),px(21),gap=11)
                put(words(name,14,if(active)accent else ink,active).apply {
                    if (!rail) gravity=Gravity.CENTER
                },0,-1,1f,if(rail)10 else 0)
                touch(name,if(active)"#CFE4FF" else "#00000000","#DCEBFD") {
                    category=name
                    selection=null
                    draw(0)
                }
            }
            tabs.put(tab,if(rail)-1 else px(if(name.length>2)92 else 72),px(45),gap=3)
        }
        if (rail) {
            val nav=ScrollView(this).apply {
                setBackgroundColor(Color.parseColor("#EBF2FA"))
                addView(tabs)
            }
            pane.put(nav,px(152),-1)
            pane.put(scroller,0,-1,1f)
        } else {
            pane.put(HorizontalScrollView(this).apply {
                addView(tabs)
                post {
                    val i=categories.indexOf(category).coerceAtLeast(0)
                    scrollTo((tabs.getChildAt(i).left-px(32)).coerceAtLeast(0),0)
                }
            },-1,px(56))
            pane.put(scroller,-1,0,1f)
        }
        scroller.removeAllViews()
        val content=col().apply { setPadding(0,px(16),0,px(18)) }
        scroller.addView(content)
        val selected=selection
        if (selected==null) list(content) else detail(content,selected)
        scroller.post { if (token==drawGeneration) scroller.scrollTo(0,y) }
    }

    private fun select(item: DockListing) {
        listY=scroller.scrollY
        selection=item
        draw(0)
    }

    private fun list(content: LinearLayout) {
        val term=query.trim()
        val results=entries.filter { item ->
            val inCategory=when(category) {
                "全部应用" -> true
                "已安装" -> item.id in installed
                else -> item.category==category
            }
            inCategory && (term.isEmpty() || listOf(item.name,item.category,item.summary,item.packageName,item.id)
                .any { it.contains(term,ignoreCase=true) })
        }
        if (term.isEmpty() && category==categories.first()) {
            val featured=entries.filter { it.id=="eden" || it.id=="banana" }
            if (featured.isNotEmpty()) {
                val heroes=if(columns>1)row() else col()
                featured.forEachIndexed { i,item ->
                    heroes.put(feature(item),if(columns>1)0 else -1,px(if(columns>1)142 else 114),
                        if(columns>1)1f else 0f,if(i>0)10 else 0)
                }
                content.put(heroes)
            }
        }
        val heading=row().apply {
            put(words(if(term.isEmpty()) category else "$category · 搜索结果",18,ink,true),0,-1,1f)
            put(words("${results.size} 个项目",13,muted).apply {
                gravity=Gravity.CENTER_VERTICAL or Gravity.END
            },px(103),-1)
        }
        content.put(heading,-1,px(50))
        if (results.isEmpty()) {
            val empty=col(18).apply {
                background=box(white,radius=13)
                label(if(category=="已安装" && term.isEmpty()) "未检测到市场中的已安装应用" else "没有匹配的应用",17,ink,true)
                label("可以清空搜索或查看全部项目。部分安卓设备会限制应用可见性。",14,muted,gap=8)
                action("显示全部应用") { search.setText("") }
            }
            content.put(empty)
        } else {
            results.chunked(columns).forEachIndexed { index,batch ->
                val row=row()
                repeat(columns) { n ->
                    val item=batch.getOrNull(n)
                    row.put(if(item==null) Space(this) else card(item),0,-1,1f,if(n>0)10 else 0)
                }
                content.put(row,-1,px(126),gap=if(index==0)0 else 10)
            }
        }
        content.label("下载来自项目提供的链接。安装或更新前，请在安卓系统中核对并确认。",13,muted,gap=15)
    }

    private fun feature(item: DockListing):View {
        val dark=item.id=="eden"
        val fg=if(dark)white else "#432400"
        val hero=FrameLayout(this)
        hero.touch(item.name+" 详情",if(dark)"#144BBD" else "#FFDA70",
            if(dark)"#2760CE" else "#F9CE55",14) { select(item) }
        hero.clipToOutline=true
        hero.addView(MarketArt(this,item.id,true))
        val label=col().apply {
            gravity=Gravity.CENTER_VERTICAL
            setPadding(px(19),0,0,0)
            put(words("游戏  /  精选",12,fg,true),-1,px(22))
            put(words(item.name,if(contentDp>=760)25 else 20,fg,true),-1,px(40))
            put(words("查看项目  ›",14,fg,true),-1,px(25),gap=if(columns>1)11 else 4)
        }
        val cellWidth=if(columns>1)(contentDp-10)/2 else contentDp
        hero.addView(label,FrameLayout.LayoutParams(px((cellWidth*0.63).toInt()),-1))
        return hero
    }

    private fun actionName(item: DockListing):String = when {
        item.id in installed -> "打开"
        item.url.isBlank() -> "官网"
        else -> "下载"
    }
    private fun action(item: DockListing) {
        when {
            item.id in installed -> DockCatalog.open(this,item)
            item.url.isBlank() -> official(item)
            else -> DockCatalog.install(this,item)
        }
    }
    private fun official(item: DockListing) {
        val page=Uri.parse(item.page)
        if(page.scheme!="https" || page.host.isNullOrEmpty()) { toast("暂未提供可用的项目链接");return }
        try { launchDockApp(Intent(Intent.ACTION_VIEW,page).addCategory(Intent.CATEGORY_BROWSABLE)) }
        catch (_: RuntimeException) { toast("无法启动浏览器，请在详情页查看项目地址") }
    }
    private fun size(item:DockListing) = if(item.size>0) String.format(Locale.ROOT,"%.1f MiB",item.size/1048576.0) else ""
    private fun card(item: DockListing): View {
        val card=col(12)
        card.touch("${item.name} · 查看详情") { select(item) }
        val head=row()
        head.put(MarketArt(this,item.id),px(48),px(48))
        val info=col()
        info.put(words(item.name,16,ink,true),-1,px(25))
        info.put(words(listOf(item.category,size(item)).filter { it.isNotEmpty() }.joinToString("  ·  "),12,muted),-1,px(22))
        head.put(info,0,-1,1f,10)
        val btn=button(actionName(item),item.id !in installed && item.url.isNotBlank()) { action(item) }
        btn.contentDescription=actionName(item)+" "+item.name
        head.put(btn,px(62),px(43),gap=5)
        card.put(head,-1,px(49))
        card.put(words(item.summary,13,muted,lines=2),-1,0,1f,7)
        return card
    }
    private fun detail(content:LinearLayout, item:DockListing) {
        content.put(button("‹  返回列表") { onBackPressed() },px(118),px(43))
        val main=col(18).apply { background=box(white,radius=14) }
        val line=row()
        line.put(MarketArt(this,item.id),px(68),px(68))
        val title=col()
        title.put(words(item.name,24,ink,true),-1,px(37))
        title.put(words(listOf(item.category,item.version,size(item)).filter { it.isNotBlank() }.joinToString("  ·  "),14,muted,lines=2))
        line.put(title,0,-2,1f,14)
        main.put(line)
        main.label(item.summary,15,ink,gap=15)
        if (item.note.isNotBlank()) main.label(item.note,14,muted,gap=9)
        if (item.url.isBlank()) main.label("此项目仅提供官方网站。",14,muted,gap=10)
        val actions=if (contentDp>=460) row() else col()
        fun addAction(t:String,primary:Boolean=false,click:()->Unit) {
            val gap=if(actions.childCount>0)9 else 0
            actions.put(button(t,primary,click), if(contentDp>=460)px(128) else -1,px(44),gap=gap)
        }
        if (item.id in installed) addAction("打开应用",true) { DockCatalog.open(this,item) }
        if (item.url.isNotBlank()) addAction(if(item.id in installed)"检查更新" else "下载并安装",item.id !in installed) {
            DockCatalog.install(this,item)
        }
        addAction("访问官网  ↗",item.url.isBlank() && item.id !in installed) { official(item) }
        main.put(actions,gap=17)
        content.put(main,gap=12)
        val data=col(18).apply { background=box(white,radius=14) }
        data.label("来源与版本",17,ink,true)
        fun attribute(name:String,s:String) {
            if (s.isBlank()) return
            data.label(name,13,muted,true,14)
            data.label(s,14,ink,gap=3)
        }
        attribute("项目地址",item.page)
        attribute("下载地址",item.url)
        attribute("系统要求", "Android API ${item.minSdk} 或更高" + if(item.arm64)" · ARM64" else "")
        attribute("安卓包名",item.packageName)
        attribute("安装包 SHA-256",item.sha256)
        attribute("签名证书 SHA-256",item.expectedSigner(Build.VERSION.SDK_INT))
        content.put(data,gap=12)
    }
}

/** Original app pictograms. No icons or titles are fetched from the network. */
private class MarketArt(ctx:Context, private val id:String, private val featured:Boolean=false) : View(ctx) {
    private val p=Paint(Paint.ANTI_ALIAS_FLAG).apply {
        strokeCap=Paint.Cap.ROUND
        strokeJoin=Paint.Join.ROUND
    }
    override fun onDraw(canvas:Canvas) {
        super.onDraw(canvas)
        canvas.save()
        val c=canvas
        val white="#FFFFFF"
        fun color(s:String) { p.style=Paint.Style.FILL;p.shader=null;p.color=Color.parseColor(s) }
        fun gradient(from:String,to:String) {
            color(from)
            p.shader=LinearGradient(5f,1f,50f,64f,Color.parseColor(from),Color.parseColor(to),Shader.TileMode.CLAMP)
        }
        fun rect(a:Int,b:Int,x:Int,y:Int,r:Int,s:String) {
            color(s)
            c.drawRoundRect(a.toFloat(),b.toFloat(),x.toFloat(),y.toFloat(),r.toFloat(),r.toFloat(),p)
        }
        fun line(s:String,w:Float,vararg xy:Int) {
            color(s)
            p.style=Paint.Style.STROKE;p.strokeWidth=w
            val path=Path().apply { moveTo(xy[0].toFloat(),xy[1].toFloat()) }
            for (i in 2 until xy.size step 2) path.lineTo(xy[i].toFloat(),xy[i+1].toFloat())
            c.drawPath(path,p)
        }
        fun dot(x:Int,y:Int,r:Int,s:String) {
            color(s);c.drawCircle(x.toFloat(),y.toFloat(),r.toFloat(),p)
        }
        val palette=when(id) {
            "eden" -> "#49B4FF" to "#1D48D8"
            "banana" -> "#FFE16A" to "#FFAA2C"
            "droiddeck" -> "#FFB569" to "#E25443"
            "termux" -> "#34415A" to "#0B1729"
            "vlc" -> "#FF9C38" to "#EF5B1D"
            "fdroid" -> "#64B664" to "#217542"
            "winlator" -> "#5FCAFC" to "#194ECC"
            "idroid" -> "#CC87FD" to "#6F2EBD"
            else -> "#40CCBD" to "#087F95"
        }
        if(featured) {
            val w=width.toFloat()
            val h=height.toFloat()
            val eden=id=="eden"
            p.shader=LinearGradient(0f,h*.5f,w,0f,Color.parseColor(if(eden)"#0E318C" else "#FFDF80"),
                Color.parseColor(if(eden)"#4CBAFF" else "#FFAE43"),Shader.TileMode.CLAMP)
            c.drawRect(0f,0f,w,h,p)
            val s=minOf(h*.74f,w*.28f)
            val cx=w*.792f
            val cy=h*.48f
            color(if(eden)"#304FF5FF" else "#44FFF7B7")
            c.drawCircle(cx,cy,s*.99f,p)
            color("#33FFFFFF")
            c.drawCircle(cx,cy,s*.72f,p)
            color(if(eden)"#4D1636C7" else "#40E97624")
            val path=Path().apply {
                moveTo(w*.28f,h)
                cubicTo(w*.50f,h*.98f,w*.52f,h*.30f,w*.76f,h*.87f)
                cubicTo(w*.87f,h*1.03f,w*.93f,h*.76f,w,h*.57f)
                lineTo(w,h)
                close()
            }
            c.drawPath(path,p)
            color("#B0FFFFFF")
            c.drawCircle(w*.61f,h*.21f,s*.023f,p)
            c.drawCircle(w*.95f,h*.71f,s*.038f,p)
            c.drawCircle(w*.58f,h*.59f,s*.05f,p)
            c.translate(cx,cy)
            c.rotate(if(eden) -9f else 9f)
            c.scale(s/64f,s/64f)
            c.translate(-32f,-32f)
            rect(1,4,64,67,17,"#3228306B")
        } else c.scale(width/64f,height/64f)
        if(id!="search") {
            gradient(palette.first,palette.second)
            c.drawRoundRect(1f,1f,63f,63f,15f,15f,p)
        }
        when(id) {
            "search" -> {
                color("#406182");p.style=Paint.Style.STROKE;p.strokeWidth=5f
                c.drawCircle(27f,27f,18f,p)
                line("#406182",5f,41,41,56,56)
            }
            "eden" -> {
                dot(39,23,12,"#FFE688")
                val hills=Path().apply {
                    moveTo(6f,41f);lineTo(23f,19f);lineTo(35f,35f);lineTo(45f,28f)
                    lineTo(58f,41f);lineTo(58f,45f);lineTo(6f,45f);close()
                }
                color("#DEFCFF");c.drawPath(hills,p)
                line("#89F7F6",4f,14,51,46,51)
            }
            "banana" -> {
                val fruit=Path().apply {
                    moveTo(8f,39f);cubicTo(30f,49f,49f,30f,47f,13f)
                    lineTo(52f,13f);cubicTo(60f,48f,25f,66f,8f,42f);close()
                }
                color("#835028");p.style=Paint.Style.STROKE;p.strokeWidth=4.5f
                c.drawPath(fruit,p)
                color("#FFFFA0");c.drawPath(fruit,p)
                line("#604024",4f,48,14,46,9)
                line(white,3f,21,17,21,29)
                line(white,3f,15,23,27,23)
            }
            "termux" -> {
                line(white,5f,14,16,29,31,14,46)
                line("#6DFBD9",5f,32,46,51,46)
            }
            "droiddeck" -> {
                rect(7,19,57,46,10,white);rect(19,23,45,42,3,"#162D4C")
                line("#F68A49",3f,27,27,35,32,27,37)
                line("#26477F",2f,10,32,16,32);line("#26477F",2f,13,29,13,35)
                dot(51,30,2,"#26477F");dot(51,36,2,"#26477F")
            }
            "vlc" -> {
                color(white)
                c.drawPath(Path().apply {
                    moveTo(30f,10f);lineTo(34f,10f);lineTo(50f,50f);lineTo(14f,50f);close()
                },p)
                line("#FC8120",5f,24,22,40,22);line("#FC8120",6f,18,36,46,36)
                rect(9,49,55,54,2,white)
            }
            "idroid" -> {
                rect(16,7,48,57,7,white)
                rect(19,12,45,50,4,"#752FA6")
                line("#9B4DAF",2f,28,53,36,53)
                line("#F8DAFF",4f,25,32,31,37,40,24)
            }
            "winlator" -> {
                rect(8,12,56,50,5,white);rect(11,20,53,47,3,"#216BE0")
                dot(16,16,2,"#247BEF")
                color(white);c.drawPath(Path().apply {
                    moveTo(27f,25f);lineTo(41f,33f);lineTo(27f,41f);close()
                },p)
            }
            "fdroid" -> {
                line(white,3f,19,13,26,21);line(white,3f,45,13,38,21)
                rect(12,20,52,51,9,white)
                dot(23,34,4,"#337953");dot(41,34,4,"#337953")
                line("#337953",3f,27,43,37,43)
            }
            else -> {
                line(white,5f,32,12,32,39);line(white,5f,20,28,32,40,44,28)
                line("#CCFCFF",4f,12,44,12,51,52,51,52,44)
            }
        }
        canvas.restore()
    }
}
