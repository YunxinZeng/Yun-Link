// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.ResolveInfo
import android.graphics.*
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.StateListDrawable
import android.text.TextUtils
import android.util.LruCache
import android.view.*
import android.widget.*
import java.text.Collator
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import kotlin.math.roundToInt

/** A desktop drawn entirely in its presentation. No activity context or child windows. */
internal class DockWorkspace(context: Context, private val launch: (String) -> Unit) : FrameLayout(context) {
    init { isMotionEventSplittingEnabled=false }
    private val unit = resources.displayMetrics.density
    private fun d(n: Int) = (n * unit).roundToInt()
    private fun color(s: String) = Color.parseColor(s)
    private val ink = "#15243D"
    private val muted = "#4D6280"
    private val blue = "#075ECC"
    private val labels = linkedMapOf(
        "files" to "文件管理器", "market" to "应用市场",
        "pick" to "打开软件", "apps" to "安卓应用", "shell" to "终端", "editor" to "文本编辑器",
        "calc" to "计算器", "clock" to "时钟", "eyes" to "XEyes", "vm" to "虚拟机",
        "tiny" to "Tiny Core", "remote" to "远程虚拟机", "droiddeck" to "DroidDeck",
        "display" to "显示设置", "phone" to "手机模式", "center" to "应用中心", "start" to "开始")
    private val linux = listOf("shell","editor","calc","clock","eyes")
    private val machines = listOf("vm","tiny","remote")
    private val groups = listOf("所有应用","Linux 应用","虚拟机","系统工具","安卓应用")
    private val stage = FrameLayout(context)
    private val desktop = FrameLayout(context)
    private val panel = column()
    private val tray = FrameLayout(context)
    private val menuLayer = FrameLayout(context)
    var windows:DockAppWindows?=null
        private set
    fun attachWindows(host:DockDesktop) {
        if(windows!=null)return
        windows=DockAppWindows(context,host){
            if(windows?.hasApps==true && panel.visibility==VISIBLE)minimize(false)
            if(stage.width>0)taskbar()
            host.targetChanged()
        }.apply {
            elevation=d(17).toFloat()
            stage.addView(this,LayoutParams(-1,-1).apply{bottomMargin=barHeight})
        }
    }
    private var category = 0
    private var maximized = false
    private var closed = false
    private var normalX = -1
    private var normalY = -1
    private var customW = 0
    private var customH = 0
    private val grip=View(context).apply {
        contentDescription="拖动缩放应用中心"
        elevation=d(16).toFloat()
        visibility=GONE
        background=object:android.graphics.drawable.Drawable(){
            val paint=Paint(Paint.ANTI_ALIAS_FLAG).apply{color=0xFF6B90B5.toInt();strokeWidth=unit*1.5f;strokeCap=Paint.Cap.ROUND}
            override fun draw(c:Canvas){
                val w=bounds.width().toFloat()
                for(a in listOf(.30f,.51f))c.drawLine(w*a,w*.82f,w*.82f,w*a,paint)
            }
            override fun setAlpha(a:Int){paint.alpha=a}
            override fun setColorFilter(f:ColorFilter?){paint.colorFilter=f}
            @Suppress("DEPRECATION") override fun getOpacity()=PixelFormat.TRANSLUCENT
        }
    }
    private fun fitGrip() {
        grip.visibility=if(!maximized && panel.visibility==VISIBLE && stage.width>=d(525) && areaH>=d(350))VISIBLE else GONE
        grip.x=panel.x+panel.layoutParams.width-d(23)
        grip.y=panel.y+panel.layoutParams.height-d(23)
    }
    private var barHeight = 0
    private val areaH get() = (stage.height - barHeight).coerceAtLeast(1)
    private var barIcon: View? = null

    private fun round(fill: String, radius: Int = 9, border: String? = null) = GradientDrawable().apply {
        setColor(color(fill))
        cornerRadius = d(radius).toFloat()
        if (border != null) setStroke(d(1).coerceAtLeast(1), color(border))
    }
    private fun column() = LinearLayout(context).apply { orientation = LinearLayout.VERTICAL }
    private fun line() = LinearLayout(context).apply { gravity = Gravity.CENTER_VERTICAL }
    private fun LinearLayout.put(v: View, w: Int = -1, h: Int = -2, weight: Float = 0f, gap: Int = 0) {
        addView(v, LinearLayout.LayoutParams(w,h,weight).apply {
            if (orientation == LinearLayout.HORIZONTAL) leftMargin = d(gap) else topMargin = d(gap)
        })
    }
    private fun text(s: String, size: Int = 14, tint: String = ink, bold: Boolean = false) = TextView(context).apply {
        text = s
        setTextColor(color(tint))
        textSize = size.toFloat()
        if (bold) typeface = Typeface.DEFAULT_BOLD
        gravity = Gravity.CENTER_VERTICAL
        // Let autosizing use the actual width. setSingleLine() enables horizontal scrolling.
        maxLines = 1
        setHorizontallyScrolling(false)
        ellipsize = TextUtils.TruncateAt.END
        includeFontPadding = false
        if (Build.VERSION.SDK_INT >= 26) setAutoSizeTextTypeUniformWithConfiguration(
            minOf(11,size-1), size, 1, android.util.TypedValue.COMPLEX_UNIT_SP)
    }
    private fun View.click(name: String, fill: String = "#00000000", hover: String = "#E3EFFF",
                           radius: Int = 8, action: () -> Unit) {
        contentDescription = name
        isFocusable = true
        background = StateListDrawable().apply {
            addState(intArrayOf(android.R.attr.state_pressed),round("#AFBAD9FF",radius))
            addState(intArrayOf(android.R.attr.state_focused),round("#E6F2FF",radius,"#3079E8"))
            addState(intArrayOf(android.R.attr.state_hovered),round(hover,radius))
            addState(intArrayOf(),round(fill,radius))
        }
        setOnClickListener { action() }
        if (Build.VERSION.SDK_INT >= 24) pointerIcon = PointerIcon.getSystemIcon(context, PointerIcon.TYPE_HAND)
    }
    private fun glyph(id: String) = WorkspaceMark(context,id)
    private fun tile(id: String, dark: Boolean = false, small: Boolean = false): View {
        val size = d(if (small) 30 else if (dark) 42 else 38)
        val cell = column().apply { gravity = Gravity.CENTER }
        val title = labels.getValue(id)
        cell.put(glyph(id), size, size)
        val caption = text(title,13, if (dark) "#FFFFFF" else ink)
        caption.gravity = Gravity.CENTER
        if (dark) caption.setShadowLayer(d(3).toFloat(),0f,d(1).toFloat(),color("#EE00132B"))
        cell.put(caption,-1,d(21),gap=5)
        cell.click(title,hover=if (dark) "#42BBDEFF" else "#DFEDFF") { open(id) }
        if (dark) cell.onFocusChangeListener = OnFocusChangeListener { _, focus ->
            caption.setTextColor(color(if (focus) ink else "#FFFFFF"))
            if (focus) caption.setShadowLayer(0f,0f,0f,0)
            else caption.setShadowLayer(d(3).toFloat(),0f,d(1).toFloat(),color("#EE00132B"))
        }
        return cell
    }
    private fun grid(ids: List<String>, count: Int, rowHeight: Int): LinearLayout {
        val matrix = column()
        for (part in ids.chunked(count)) {
            val row = line()
            repeat(count) { i ->
                row.put(part.getOrNull(i)?.let { tile(it,small=rowHeight<80) } ?: Space(context),0,-1,1f)
            }
            matrix.put(row,-1,d(rowHeight))
        }
        return matrix
    }

    init {
        setBackgroundColor(color("#063067"))
        addView(WorkspaceSky(context),LayoutParams(-1,-1))
        addView(stage,LayoutParams(-1,-1))
        with(stage) {
            addView(desktop,LayoutParams(-1,-1))
            addView(panel,LayoutParams(1,1))
            addView(grip,LayoutParams(d(23),d(23)))
            addView(menuLayer,LayoutParams(-1,-1))
            addView(tray,LayoutParams(-1,1,Gravity.BOTTOM))
        }
        grip.setOnTouchListener { v,e->
            when(e.actionMasked){
                MotionEvent.ACTION_MOVE->{
                    customW=(v.x+e.x+d(11)-panel.x).roundToInt().coerceIn(minOf(stage.width-normalX,d(400)),stage.width-normalX)
                    customH=(v.y+e.y+d(11)-panel.y).roundToInt().coerceIn(minOf(areaH-normalY,d(310)),areaH-normalY)
                    panel.layoutParams=LayoutParams(customW,customH)
                    fitGrip()
                }
                MotionEvent.ACTION_UP,MotionEvent.ACTION_CANCEL->placeWindow()
            }
            true
        }
        panel.isClickable=true
        panel.elevation=d(15).toFloat()
        panel.clipToOutline=true
        tray.elevation=d(22).toFloat()
        menuLayer.elevation=d(20).toFloat()
        menuLayer.visibility=GONE
        menuLayer.setOnClickListener { hideMenu() }
        stage.addOnLayoutChangeListener { _, l,t,r,b, ol,ot,or,ob ->
            if (r-l != or-ol || b-t != ob-ot) post { layoutDesktop() }
        }
    }

    private fun layoutDesktop() {
        if (stage.width <= 0 || stage.height <= 0) return
        barHeight = d(if (stage.height < d(420)) 48 else 58)
        tray.layoutParams = LayoutParams(-1,barHeight,Gravity.BOTTOM)
        windows?.layoutParams=LayoutParams(-1,-1).apply{bottomMargin=barHeight}
        desktop.removeAllViews()
        val shortcutH = if (areaH >= d(540)) 92 else 83
        val icons = listOf("files","market","pick","apps","shell","vm","droiddeck","display")
        val n = ((areaH-d(20))/d(shortcutH)).coerceAtLeast(1)
        icons.take(n).forEachIndexed { i, id ->
            desktop.addView(tile(id,dark=true), LayoutParams(d(96),d(shortcutH-3)).apply {
                topMargin = d(12 + i*shortcutH)
                leftMargin = d(10)
            })
        }
        normalX = -1
        normalY = -1
        taskbar()
        placeWindow()
        if (menuLayer.visibility == VISIBLE)hideMenu()
    }

    private val pinStore by lazy { DockPins(context,{id->hideMenu();launch(id)}) { if(isAttachedToWindow && stage.width>0)taskbar() } }
    private var flyout=""
    private var returnCenter=false
    private fun taskbar() {
        tray.removeAllViews()
        tray.background=round("#F7ECF4FF",0)
        val widthDp=(stage.width/unit).toInt()
        val side=if(widthDp<820)43 else 49
        val tiny=widthDp<480
        val statusW=when {widthDp>=940->258;widthDp>=600->205;widthDp>=415->150;else->0}
        val homeW=if(tiny)24 else 31
        val rightW=statusW+homeW+(if(statusW==0)40 else 0)+44
        val brandW=if(widthDp>=885)117 else 0
        val available=(widthDp-rightW-brandW-12).coerceAtLeast(64)
        val pins=line()
        fun cell(id:String,label:String,action:()->Unit):FrameLayout {
            return FrameLayout(context).apply {
                addView(glyph(id),LayoutParams(d(if(id=="start")32 else 29),d(if(id=="start")32 else 29),Gravity.CENTER))
                click(label,hover="#F9FFFFFF",radius=9,action=action)
                if(Build.VERSION.SDK_INT>=26)tooltipText=label
            }
        }
        pins.put(cell("start","开始"){open("start")},d(side),d(43))
        pins.put(cell("tasks","任务视图"){showTasks()},d(side),d(43))
        val custom=pinStore.buttons()
        val running=windows?.taskIcons(custom).orEmpty()
        val budget=(available/(side+2)-3-running.size-custom.size).coerceAtLeast(1)
        listOf("center","files","market","apps","shell","display").take(budget).forEach{id->
            val button=cell(id,labels.getValue(id)){open(id)}
            if(id=="center")button.addView(View(context).also{barIcon=it},
                LayoutParams(d(18),d(3),Gravity.CENTER_HORIZONTAL or Gravity.BOTTOM))
            pins.put(button,d(side),d(43),gap=2)
        }
        custom.forEach { pins.put(it,d(side),d(43),gap=2) }
        pins.put(cell("addPin","固定应用到任务栏"){editPins()},d(side-3),d(43),gap=2)
        if(running.isNotEmpty()){
            pins.put(View(context).apply{setBackgroundColor(0x3752769F)},d(1),d(24),gap=5)
            running.forEach{pins.put(it,d(side-4),d(43),gap=6)}
        }
        val strip=HorizontalScrollView(context).apply{
            isHorizontalScrollBarEnabled=false
            addView(pins,LayoutParams(-2,-1))
        }
        pins.measure(MeasureSpec.UNSPECIFIED,MeasureSpec.makeMeasureSpec(barHeight,MeasureSpec.EXACTLY))
        val rowWidth=minOf(d(available),pins.measuredWidth)
        val x=minOf((stage.width-rowWidth)/2,stage.width-d(rightW+6)-rowWidth).coerceAtLeast(d(brandW))
        tray.addView(strip,LayoutParams(rowWidth,-1,Gravity.START).apply{leftMargin=x})
        if(brandW>0)tray.addView(line().apply{
            setPadding(d(12),0,d(6),0)
            put(glyph("display"),d(22),d(22))
            put(text("Yun Link",14,ink,true),d(65),d(28),gap=7)
            click("显示设置",hover="#E0EEFF"){open("display")}
        },LayoutParams(d(brandW),d(43),Gravity.START or Gravity.CENTER_VERTICAL))
        val end=line()
        end.put(cell("back","返回"){goBack()},d(44),d(43))
        if(statusW>0)end.put(DockStatus(context,::showStatus),d(statusW),-1)
        else end.put(cell("display","查看状态"){showStatus("")},d(40),d(42))
        val home=FrameLayout(context).apply {
            addView(View(context).apply{background=round("#768DA8",1)}, LayoutParams(d(2),d(29),Gravity.CENTER))
            click("显示桌面",hover="#D4E4F8",radius=2){showDesktop()}
            if(Build.VERSION.SDK_INT>=26)tooltipText="显示桌面"
        }
        end.put(home,d(homeW),-1)
        tray.addView(end,LayoutParams(d(rightW),-1,Gravity.END))
        indicate()
    }
    private fun goBack(){
        if(menuLayer.visibility==VISIBLE){hideMenu();return}
        if(windows?.backToApp()==true)return
        if(panel.visibility==VISIBLE){
            if(category!=0){category=0;placeWindow()}else minimize(false)
        }
    }
    private fun showDesktop(){
        hideMenu()
        if(panel.visibility==VISIBLE || windows?.active==true) {
            returnCenter=panel.visibility==VISIBLE
            if(returnCenter)minimize(false)
            windows?.hideAll()
        } else {
            if(returnCenter && !closed){panel.visibility=VISIBLE;placeWindow();indicate()}
            windows?.restoreAll()
            returnCenter=false
        }
    }
    private fun floating(v:View,w:Int,h:Int,kind:String,align:Int=Gravity.CENTER) {
        hideMenu()
        flyout=kind
        menuLayer.setBackgroundColor(if(kind=="tasks")0x9A071832.toInt() else 0x24071C36)
        v.isClickable=true
        menuLayer.addView(v,LayoutParams(w,h,align).apply {
            bottomMargin=barHeight+d(9)
            if(align and Gravity.HORIZONTAL_GRAVITY_MASK==Gravity.RIGHT)rightMargin=d(14)
        })
        menuLayer.visibility=VISIBLE
    }
    private fun editPins(){
        if(flyout=="pins"){hideMenu();return}
        floating(pinStore.editor(::hideMenu),minOf(stage.width-d(20),d(660)).coerceAtLeast(1),
            minOf(areaH-d(18),d(490)).coerceAtLeast(1),"pins")
    }
    fun pinField()=if(flyout=="pins")menuLayer.findViewWithTag<EditText>("yun_pin_search") else null
    private fun showStatus(details:String){
        if(flyout=="status"){hideMenu();return}
        val card=column().apply{
            background=round("#FAF5F9FF",17,"#FFFFFF")
            setPadding(d(19),d(17),d(19),d(14))
            put(text("设备状态",18,ink,true),-1,d(35))
            if(details.isNotBlank())put(TextView(context).apply{
                text=details;textSize=14f;setTextColor(color(ink));setLineSpacing(0f,1.38f)
            },gap=10)
            else put(DockStatus(context){hideMenu();showStatus(it)},-1,d(56))
            put(text("显示设置",14,blue,true).apply{
                gravity=Gravity.CENTER
                click("显示设置","#DFEBFC"){open("display")}
            },-1,d(43),gap=14)
        }
        floating(ScrollView(context).apply{addView(card)},minOf(stage.width-d(22),d(326)),-2,"status",Gravity.END or Gravity.BOTTOM)
    }
    fun showTasks(){
        if(flyout=="tasks"){hideMenu();return}
        val list=windows?.tasks()?.toMutableList()?:mutableListOf()
        if(!closed)list.add(DockTask("应用中心",glyph("center"),panel.visibility!=VISIBLE,null,glyph("center"),{
            hideMenu()
            if(windows?.active==true)windows?.hideAll()
            panel.visibility=VISIBLE;placeWindow();indicate()
        },{minimize(true)}))
        val bound=minOf(stage.width-d(30),d(when(list.size){0,1->440;2->790;else->1160})).coerceAtLeast(1)
        val count=minOf(maxOf(1,list.size),(bound/d(300)).coerceIn(1,4))
        val pane=column().apply{setPadding(d(6),d(10),d(6),d(10))}
        val head=line()
        head.put(text("任务视图",24,"#FFFFFF",true),0,d(44),weight=1f)
        head.put(text("显示桌面",14,ink,true).apply{
            gravity=Gravity.CENTER;click("显示桌面","#F3F8FF"){showDesktop()}
        },d(105),d(40))
        pane.put(head,-1,d(54))
        if(list.isEmpty())pane.put(text("暂无运行中的应用",16,"#FFFFFF").apply{gravity=Gravity.CENTER},-1,d(110))
        val rowHeight=minOf(d(221),maxOf(d(124),areaH-d(98)))
        list.chunked(count).forEach { part->
            val row=line()
            repeat(count){i->
                val task=part.getOrNull(i)
                if(task==null)row.put(Space(context),0,-1,1f,if(i==0)0 else 14)
                else {
                    val card=column().apply{
                        setPadding(d(10),d(6),d(10),d(10))
                        click(task.title,"#F9F4F9FF","#FFFFFFFF",15){hideMenu();task.select()}
                    }
                    val title=line()
                    title.put(task.icon,d(23),d(23))
                    title.put(text(task.title,14,ink,true),0,-1,1f,8)
                    if(task.minimized)title.put(text("已最小化",12,muted),-2,-1,gap=6)
                    title.put(FrameLayout(context).apply{
                        addView(glyph("close"),LayoutParams(d(18),d(18),Gravity.CENTER))
                        click("关闭 "+task.title,hover="#FFD1CF"){hideMenu();task.close()}
                    },d(38),d(33),gap=5)
                    card.put(title,-1,d(40))
                    val preview=FrameLayout(context).apply{
                        background=round("#DFEAF9",10);clipToOutline=true
                        if(task.bitmap!=null)addView(ImageView(context).apply{
                            scaleType=ImageView.ScaleType.FIT_CENTER;setImageBitmap(task.bitmap)
                        },LayoutParams(-1,-1))
                        else addView(task.poster,LayoutParams(d(57),d(57),Gravity.CENTER))
                    }
                    card.put(preview,-1,0,1f,3)
                    row.put(card,0,-1,1f,if(i==0)0 else 14)
                }
            }
            pane.put(row,-1,rowHeight,gap=13)
        }
        val scroll=ScrollView(context).apply{addView(pane)}
        floating(scroll,bound,-2,"tasks")
    }
    fun contextMenu(x:Float,y:Float) {
        if(y>=areaH){
            val point=IntArray(2)
            val origin=IntArray(2)
            getLocationOnScreen(origin)
            fun findPin(v:View):View? {
                if(v.tag is ComponentName) {
                    v.getLocationOnScreen(point)
                    if(x+origin[0]>=point[0] && x+origin[0]<point[0]+v.width &&
                        y+origin[1]>=point[1] && y+origin[1]<point[1]+v.height)return v
                }
                if(v is ViewGroup)for(i in 0 until v.childCount)findPin(v.getChildAt(i))?.let{return it}
                return null
            }
            val pin=findPin(tray)
            if(pin!=null) {
                val remove=text("从任务栏取消固定",15,ink,true).apply{
                    gravity=Gravity.CENTER
                    click("从任务栏取消固定","#FFF6F9FF","#E3EFFF",12){hideMenu();pin.performLongClick()}
                }
                val menuWidth=minOf(stage.width-d(10),d(196))
                floating(remove,menuWidth,d(54),"unpin",Gravity.START or Gravity.BOTTOM)
                remove.layoutParams=(remove.layoutParams as LayoutParams).apply{
                    leftMargin=(x-menuWidth/2).toInt().coerceIn(0,maxOf(0,stage.width-menuWidth-d(6)))
                }
                return
            }
        }
        val card=column().apply{background=round("#FBF6FAFF",13,"#FFFFFF");setPadding(d(6),d(6),d(6),d(6))}
        fun action(mark:String,label:String,run:()->Unit){
            card.put(line().apply{
                setPadding(d(10),0,0,0)
                put(glyph(mark),d(21),d(21))
                put(text(label,14,ink),0,-1,1f,11)
                click(label){hideMenu();run()}
            },-1,d(41))
        }
        action("tasks","任务视图",::showTasks)
        action("addPin","固定应用到任务栏",::editPins)
        action("display","显示设置"){open("display")}
        action("center","显示桌面",::showDesktop)
        val w=minOf(d(225),stage.width-d(10))
        floating(card,w,-2,"context",Gravity.TOP or Gravity.START)
        card.layoutParams=(card.layoutParams as LayoutParams).apply{
            leftMargin=x.toInt().coerceIn(0,maxOf(0,stage.width-w-d(5)))
            topMargin=y.toInt().coerceIn(0,maxOf(0,areaH-d(187)))
        }
    }
    private fun indicate() {
        barIcon?.background = round(if (panel.visibility == VISIBLE) "#1274DD" else "#9DAFC9",2)
        barIcon?.visibility = if (closed) GONE else VISIBLE
    }
    val covering get()=menuLayer.visibility==VISIBLE
    private fun hideMenu() {
        menuLayer.visibility=GONE
        menuLayer.removeAllViews()
        menuLayer.setBackgroundColor(Color.TRANSPARENT)
        flyout=""
    }

    // Only the launchable components of this Android user. Nothing is persisted or sent.
    private data class LocalApp(val component:ComponentName, val label:String, val info:ResolveInfo)
    private var localApps = emptyList<LocalApp>()
    private val localViews = mutableSetOf<AppRows>()
    private val ui = Handler(Looper.getMainLooper())
    private var reader: ExecutorService? = null
    private var reading = false
    private val appIcons = object : LruCache<ComponentName, Bitmap>(6 * 1024 * 1024) {
        override fun sizeOf(key:ComponentName,value:Bitmap) = value.allocationByteCount
    }
    private fun readLocalApps() {
        if (reading) return
        val work = reader ?: Executors.newFixedThreadPool(2).also { reader=it }
        reading=true
        work.execute {
            val result=runCatching {
                val pm=context.packageManager
                val order=Collator.getInstance()
                listOf(Intent.CATEGORY_LAUNCHER,Intent.CATEGORY_LEANBACK_LAUNCHER).flatMap { category ->
                    pm.queryIntentActivities(Intent(Intent.ACTION_MAIN).addCategory(category),0)
                }.mapNotNull { entry ->
                    if (Thread.currentThread().isInterrupted) return@execute
                    val app=entry.activityInfo ?: return@mapNotNull null
                    if (!app.enabled || !app.exported || !app.applicationInfo.enabled) return@mapNotNull null
                    val name=runCatching { entry.loadLabel(pm)?.toString()?.trim() }.getOrNull()
                    LocalApp(ComponentName(app.packageName,app.name),
                        name?.takeIf { it.isNotEmpty() } ?: app.packageName, entry)
                }.distinctBy { it.component }.sortedWith { a,b -> order.compare(a.label,b.label) }
            }
            ui.post {
                if(reader!==work) return@post
                reading=false
                localApps=result.getOrDefault(emptyList())
                android.util.Log.i("YunDock","Start menu launcher entries="+localApps.size)
                appIcons.evictAll()
                localViews.toList().forEach { it.refresh() }
            }
        }
    }
    override fun onDetachedFromWindow() {
        pinStore.dispose()
        reader?.shutdownNow()
        reader=null
        reading=false
        appIcons.evictAll()
        super.onDetachedFromWindow()
    }
    private fun appIcon(item:LocalApp):ImageView {
        val image=ImageView(context)
        val cached=appIcons.get(item.component)
        if(cached!=null) {
            image.setImageBitmap(cached)
            return image
        }
        image.setImageResource(android.R.drawable.sym_def_app_icon)
        val work=reader ?: return image
        val side=d(32).coerceIn(32,144)
        work.execute {
            val bitmap=runCatching {
                val icon=item.info.loadIcon(context.packageManager).mutate()
                Bitmap.createBitmap(side,side,Bitmap.Config.ARGB_8888).also {
                    icon.setBounds(0,0,side,side)
                    icon.draw(Canvas(it))
                }
            }.getOrNull() ?: return@execute
            ui.post {
                if (reader===work) {
                    appIcons.put(item.component,bitmap)
                    image.setImageBitmap(bitmap)
                }
            }
        }
        return image
    }
    private inner class AppRows(val cols:Int, val inset:Int, val heading:TextView) : BaseAdapter() {
        fun refresh() {
            heading.text=when {
                localApps.isNotEmpty() -> "安卓应用   ${localApps.size}"
                reading -> "正在读取应用…"
                else -> "安卓应用"
            }
            notifyDataSetChanged()
        }
        override fun getCount() = if(localApps.isEmpty()) 1 else (localApps.size+cols-1)/cols
        override fun getItem(position:Int)=localApps.subList(position*cols,minOf((position+1)*cols,localApps.size))
        override fun getItemId(position:Int)=position.toLong()
        override fun getView(position:Int,recycled:View?,parent:ViewGroup):View {
            val row=(recycled as? LinearLayout) ?: line()
            row.removeAllViews()
            row.setPadding(d(inset),0,d(inset),0)
            if(localApps.isEmpty()) {
                val hint=if(reading) "正在读取本机应用…" else "没有可启动的应用，请在系统设置中检查读取应用列表权限。"
                row.put(text(hint,13,muted).apply { maxLines=3 },-1,d(62))
                return row
            }
            repeat(cols) { index ->
                val item=localApps.getOrNull(position*cols+index)
                if (item==null) row.put(Space(context),0,d(52),1f)
                else row.put(line().apply {
                    setPadding(d(9),0,d(8),0)
                    put(appIcon(item),d(32),d(32))
                    put(text(item.label,14),0,-1,1f,10)
                    click(item.label,hover="#DEEBFF") {
                        hideMenu()
                        launch("native:"+item.component.flattenToString())
                    }
                },0,d(52),1f)
            }
            return row
        }
    }
    // A single scrolling surface preserves all pinned tools and recycles long app lists.
    private fun withApps(header:LinearLayout,clientWidth:Int,inset:Int):ListView {
        val label=text("安卓应用",16,ink,true)
        val rows=AppRows((clientWidth/d(226)).coerceIn(1,4),inset,label)
        header.put(line().apply {
            setPadding(d(9),0,d(5),0)
            label.click("安卓应用") { open("apps") }
            put(label,0,-1,1f)
            put(text("查看全部  ›",13,blue,true).apply {
                gravity=Gravity.CENTER
                click("查看全部安卓应用","#E2EFFF") { open("apps") }
            },d(94),d(42))
        },-1,d(50),gap=8)
        return ListView(context).apply {
            divider=null
            setItemsCanFocus(true)
            addHeaderView(header,null,false)
            adapter=rows
            addOnAttachStateChangeListener(object:OnAttachStateChangeListener {
                override fun onViewAttachedToWindow(v:View) {
                    localViews.add(rows)
                    readLocalApps()
                    rows.refresh()
                }
                override fun onViewDetachedFromWindow(v:View) { localViews.remove(rows) }
            })
        }
    }
    private fun showMenu() {
        hideMenu();flyout="start"
        val width = minOf(stage.width-d(16),d(526)).coerceAtLeast(1)
        val height = minOf(areaH-d(16),d(615)).coerceAtLeast(1)
        val count = (width/d(83)).coerceIn(2,5)
        val menu = column().apply {
            background = round("#FAF2F7FE",16,"#FFFFFF")
            clipToOutline=true
            elevation=d(14).toFloat()
            isClickable=true
        }
        val content = column().apply { setPadding(d(13),d(10),d(13),d(10)) }
        val heading = line().apply {
            setPadding(d(12),0,d(8),0)
            put(text("已固定",16,ink,true),0,d(44),1f)
            put(text("所有应用  ›",13,blue,true).apply {
                gravity=Gravity.CENTER
                click("所有应用","#E2EFFF") { open("center") }
            },d(98),d(42))
        }
        content.put(heading,-1,d(52))
        content.put(grid(listOf("files","market","pick","apps")+linux+machines+listOf("droiddeck","display"),count,81))
        menu.put(withApps(content,width-d(26),13),-1,0,1f)
        val footer = line().apply {
            setPadding(d(16),0,d(12),0)
            setBackgroundColor(color("#DFECFC"))
            put(glyph("start"),d(24),d(24))
            put(text("Yun Link",14,ink,true),0,d(40),1f,9)
            put(line().apply {
                gravity=Gravity.CENTER
                put(glyph("phone"),d(22),d(22))
                put(text("手机模式",14,ink),d(72),d(40),gap=7)
                click("返回手机模式",hover="#F3F8FF") { open("phone") }
            },d(116),d(44))
        }
        menu.put(footer,-1,d(58))
        menuLayer.removeAllViews()
        menuLayer.addView(menu,LayoutParams(width,height,Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL).apply {
            bottomMargin=barHeight+d(8)
        })
        menuLayer.visibility=VISIBLE
        if (!isInTouchMode) heading.getChildAt(1).requestFocus()
    }
    override fun dispatchTouchEvent(e:MotionEvent):Boolean {
        if(e.actionMasked==MotionEvent.ACTION_DOWN && e.buttonState and MotionEvent.BUTTON_SECONDARY!=0 &&
            (covering || windows?.clientBounds(e.x,e.y)==null)){
            contextMenu(e.x,e.y)
            return true
        }
        return super.dispatchTouchEvent(e)
    }
    private fun open(id: String) {
        if (id == "start") {
            if (menuLayer.visibility == VISIBLE) hideMenu() else showMenu()
            return
        }
        val fromMenu = menuLayer.visibility == VISIBLE
        hideMenu()
        if (id == "center") {
            if(windows?.active==true){
                while(windows?.minimizeActive()==true) { /* expose the application center */ }
                panel.visibility=VISIBLE;closed=false;placeWindow();indicate();return
            }
            if (!fromMenu && panel.visibility == VISIBLE) minimize(false)
            else {
                if (fromMenu || closed) category=0
                closed = false
                panel.visibility = VISIBLE
                placeWindow()
                indicate()
            }
        } else launch(id)
    }
    private fun minimize(close: Boolean) {
        closed = close
        panel.visibility = GONE
        grip.visibility = GONE
        if (close) { maximized=false;normalX=-1;normalY=-1 }
        indicate()
    }
    fun back(): Boolean {
        if (menuLayer.visibility == VISIBLE) hideMenu()
        else if (windows?.minimizeActive()==true)return true
        else if (panel.visibility == VISIBLE) minimize(false)
        else return false
        return true
    }
    override fun dispatchKeyEvent(e: KeyEvent): Boolean {
        if(covering && e.keyCode!=KeyEvent.KEYCODE_BACK && e.keyCode!=KeyEvent.KEYCODE_ESCAPE && e.keyCode!=KeyEvent.KEYCODE_MENU) {
            if(menuLayer.dispatchKeyEvent(e))return true
            return true
        }
        if(!covering && windows?.key(e)==true)return true
        if (e.keyCode == KeyEvent.KEYCODE_ESCAPE || e.keyCode == KeyEvent.KEYCODE_BACK ||
            e.keyCode == KeyEvent.KEYCODE_F4 && e.isAltPressed) {
            if (e.action==KeyEvent.ACTION_UP) {
                if (e.keyCode==KeyEvent.KEYCODE_ESCAPE && e.isCtrlPressed) open("start")
                else if (e.keyCode==KeyEvent.KEYCODE_F4 && menuLayer.visibility!=VISIBLE && panel.visibility==VISIBLE) minimize(true)
                else if (!back()) open("phone")
            }
            return true
        }
        if (e.keyCode == KeyEvent.KEYCODE_MENU) {
            if (e.action == KeyEvent.ACTION_UP) open("start")
            return true
        }
        // SurfaceView forwards key events below the presentation's ViewRootImpl,
        // so its default Tab / arrow navigation does not run for these events.
        val direction = when(e.keyCode) {
            KeyEvent.KEYCODE_TAB -> if(e.isShiftPressed) FOCUS_BACKWARD else FOCUS_FORWARD
            KeyEvent.KEYCODE_DPAD_LEFT -> FOCUS_LEFT
            KeyEvent.KEYCODE_DPAD_RIGHT -> FOCUS_RIGHT
            KeyEvent.KEYCODE_DPAD_UP -> FOCUS_UP
            KeyEvent.KEYCODE_DPAD_DOWN -> FOCUS_DOWN
            else -> return super.dispatchKeyEvent(e)
        }
        if(e.action==KeyEvent.ACTION_DOWN) {
            val scope = if(menuLayer.visibility==VISIBLE) menuLayer else stage
            val focused=scope.findFocus()
            val finder=FocusFinder.getInstance()
            val next=finder.findNextFocus(scope,focused,direction)
                ?: finder.findNextFocus(scope,null,direction)
            next?.requestFocusFromTouch()
        }
        return true
    }

    private fun placeWindow() {
        val w = stage.width
        val h = areaH
        if (w <= 0 || h <= 0) return
        val full = maximized || w < d(525) || h < d(350)
        val winW = if (full) w else if(customW>0)minOf(customW,w) else minOf(d(838), w - if (w >= d(850)) d(212) else d(46))
        val winH = if (full) h else if(customH>0)minOf(customH,h) else minOf(d(535),h-d(45))
        val side = winW >= d(608) && winH >= d(398)
        if (normalX < 0) normalX=(w-winW)/2
        if (normalY < 0) normalY=(h-winH)/2
        panel.x = if (full) 0f else normalX.coerceIn(0,w-winW).toFloat()
        panel.y = if (full) 0f else normalY.coerceIn(0,h-winH).toFloat()
        panel.layoutParams = LayoutParams(winW,winH)
        if(!full){normalX=panel.x.roundToInt();normalY=panel.y.roundToInt()}
        fitGrip()
        panel.background=round("#F6F9FD",if(full) 0 else 14,"#EEFFFFFF")
        panel.removeAllViews()
        val titlebar = line().apply {
            setBackgroundColor(color("#E2EDFB"))
            setPadding(d(14),0,0,0)
            put(glyph("center"),d(22),d(22))
            put(text("应用中心",14,ink,true),0,d(45),1f,8)
        }
        fun control(id:String,name:String,onClick:()->Unit) {
            val cell=FrameLayout(context)
            cell.addView(glyph(id),LayoutParams(d(17),d(17),Gravity.CENTER))
            cell.click(name,hover=if (id=="close") "#FFB8BE" else "#C8DCF6",radius=0,action=onClick)
            titlebar.put(cell,d(46),-1)
        }
        control("min","最小化") { minimize(false) }
        if (w>=d(525) && h>=d(350)) {
            control(if (maximized) "restore" else "max",if (maximized) "还原" else "最大化") {
                maximized = !maximized
                placeWindow()
            }
        }
        control("close","关闭") { minimize(true) }
        if (!full) titlebar.setOnTouchListener(object : OnTouchListener {
            private var dx=0f
            private var dy=0f
            override fun onTouch(v: View, e: MotionEvent): Boolean {
                when (e.actionMasked) {
                    MotionEvent.ACTION_DOWN -> { dx=e.x; dy=e.y }
                    MotionEvent.ACTION_MOVE -> {
                        normalX=(panel.x+e.x-dx).roundToInt().coerceIn(0,w-winW)
                        normalY=(panel.y+e.y-dy).roundToInt().coerceIn(0,h-winH)
                        panel.x=normalX.toFloat()
                        panel.y=normalY.toFloat()
                        fitGrip()
                    }
                }
                return true
            }
        })
        panel.put(titlebar,-1,d(46))

        val content = if (side) line() else column()
        val sidebar = if (side) column() else line()
        val sidebarWidth = d(170)
        if (side) {
            sidebar.setPadding(d(10),d(14),d(10),d(12))
            sidebar.setBackgroundColor(color("#EBF2FA"))
            val brand = line().apply {
                setPadding(d(9),0,0,0)
                put(glyph("start"),d(30),d(30))
                put(text("Yun Link",17,ink,true),0,-1,1f,10)
            }
            sidebar.put(brand,-1,d(47))
            sidebar.put(Space(context),-1,d(16))
        }
        groups.forEachIndexed { index, name ->
            val tab = line()
            val active = category == index
            if (side) {
                tab.put(View(context).apply { if(active) background=round(blue,2) },d(3),d(21))
                tab.put(glyph(listOf("center","shell","vm","display","apps")[index]),d(20),d(20),gap=12)
            }
            val label=text(name,14,if(active)blue else ink,active)
            if (!side) label.gravity=Gravity.CENTER
            tab.put(label,0,-1,1f,if(side)10 else 0)
            tab.click(name,if (active) "#D4E6FC" else "#00000000",hover="#DCEAF9") {
                if(index==4) open("apps") else {
                    category=index
                    placeWindow()
                }
            }
            sidebar.put(tab, if(side) -1 else d(98),d(if(side && winH<d(420))41 else 45),gap=2)
        }
        if (side) {
            sidebar.put(Space(context),-1,0,1f)
            val phone = line().apply {
                put(glyph("phone"),d(22),d(22),gap=13)
                put(text("手机模式",14),0,-1,1f,9)
                click("切回手机模式",hover="#DAE8FD") { open("phone") }
            }
            sidebar.put(phone,-1,d(46))
            content.put(sidebar,sidebarWidth,-1)
        } else {
            content.put(HorizontalScrollView(context).apply {
                addView(sidebar)
                post { scrollTo((category-1).coerceAtLeast(0)*d(98),0) }
            },-1,d(49))
        }

        val pad = if (side) 22 else 12
        val clientW = winW - (if(side) sidebarWidth else 0) - d(pad*2)
        val client = column().apply { setPadding(d(pad),d(10),d(pad),d(if(category==0)3 else 14)) }
        val heading = line().apply {
            put(text(groups[category], if (side) 22 else 19, ink, true),0,-1,1f)
            if (clientW >= d(290)) put(text("打开软件  ↗",14,"#FFFFFF",true).apply {
                gravity=Gravity.CENTER
                click("打开软件","#1163D4","#0D52AB") { open("pick") }
            },d(107),d(43))
        }
        client.put(heading,-1,d(if(category==0)49 else 54))
        val names = when (category) {
            1 -> linux
            2 -> machines
            3 -> listOf("files","market","pick","apps","droiddeck","display","phone")
            else -> linux + listOf("files","market","apps","pick") + machines + listOf("droiddeck","display")
        }
        val tag = listOf("默认优先使用 Linux 应用","Alpine Linux  ·  本机容器",
            "ISO / RAW  ·  Tiny Core  ·  远程连接","原生应用、下载与桌面设置")[category]
        client.put(text(tag,13,muted),-1,d(24))
        val cols = (clientW / d(94)).coerceIn(2,if(side) 5 else 4)
        val rowHeight = if (category==0) 74 else if (winH>=d(470)) 97 else 78
        client.put(grid(names,cols,rowHeight),gap=10)
        if (category==0 && clientW>d(350)) {
            client.put(line().apply {
                setPadding(d(12),0,d(10),0)
                put(glyph("vm"),d(24),d(24))
                put(text("远程连接 macOS 等虚拟机",13,ink),0,-1,1f,10)
                put(text("连接  ›",13,blue,true).apply { gravity=Gravity.END or Gravity.CENTER_VERTICAL },d(60),-1)
                click("连接远程虚拟机","#E6F0FF","#D9EAFE") { open("remote") }
            },-1,d(47),gap=9)
        }
        val scroll=if(category==0) withApps(client,clientW,pad) else ScrollView(context).apply { addView(client) }
        if (side) content.put(scroll,0,-1,1f) else content.put(scroll,-1,0,1f)
        panel.put(content,-1,0,1f)
    }
}

/** Layered folds, cached by Android's display list. */
internal class WorkspaceSky(ctx:Context):View(ctx) {
    override fun onDraw(c:Canvas) {
        val p = Paint(Paint.ANTI_ALIAS_FLAG)
        c.save()
        c.scale(width/1600f,height/960f)
        p.shader=LinearGradient(120f,40f,1300f,830f,
            intArrayOf(0xFF07235E.toInt(),0xFF165FCA.toInt(),0xFF4DADFF.toInt(),0xFF163895.toInt()), null,Shader.TileMode.CLAMP)
        c.drawRect(0f,0f,1600f,960f,p)
        p.shader=RadialGradient(1300f,130f,850f,0xFFA5E3FF.toInt(),0x0048A9FF,Shader.TileMode.CLAMP)
        c.drawRect(0f,0f,1600f,960f,p)
        fun fold(sx:Float,sy:Float,end:Float,top:Float,shade:Int) {
            c.save()
            c.translate(sx,sy)
            val path=Path()
            path.moveTo(-250f,880f)
            path.cubicTo(215f,380f,410f,855f,775f,624f)
            path.cubicTo(1060f,445f,912f,top,1350f,top)
            path.cubicTo(1470f,top,1520f,end,1900f,end-170f)
            path.lineTo(2000f,1400f)
            path.lineTo(-250f,1400f)
            path.close()
            p.style=Paint.Style.FILL
            p.shader=LinearGradient(750f,320f,1280f,780f,
                intArrayOf(0xFF18348C.toInt(),shade,0xFF357DFF.toInt(),0xFF74CAFF.toInt(),
                    0xFF215AE2.toInt(),0xFF092692.toInt(),0xFF06134B.toInt()),
                floatArrayOf(0f,.15f,.32f,.435f,.54f,.72f,1f),Shader.TileMode.CLAMP)
            c.drawPath(path,p)
            p.style=Paint.Style.STROKE
            p.strokeWidth=2.1f
            p.shader=LinearGradient(260f,0f,1680f,40f, intArrayOf(0x105EA8FF,0xAA64D1FF.toInt(),0xD1BAEFFF.toInt(),0x20E8FFFF),null,Shader.TileMode.CLAMP)
            c.drawPath(path,p)
            c.restore()
        }
        for (k in 0..6) fold(-230f+k*37f,-135f+k*33f,
            220f+55f*k,184f+24f*k,0xFF0B49CE.toInt())
        for (k in 0..4) fold(-10f+k*21f,85f+k*39f,
            400f+k*33f,290f+25f*k,0xFF082289.toInt())
        c.restore()
    }
}

/** 48-unit glyphs, drawn at the destination density. */
internal class WorkspaceMark(ctx:Context,private val id:String):View(ctx) {
    private val paint=Paint(Paint.ANTI_ALIAS_FLAG).apply {
        strokeCap=Paint.Cap.ROUND
        strokeJoin=Paint.Join.ROUND
    }
    override fun onDraw(c:Canvas) {
        c.save()
        c.scale(width/48f,height/48f)
        val white="#FFFFFF"
        val dark="#18334F"
        fun ink(a:String,b:String?=null) {
            paint.style=Paint.Style.FILL
            paint.color=Color.parseColor(a)
            paint.shader=if(b==null) null else LinearGradient(8f,4f,36f,44f,
                Color.parseColor(a),Color.parseColor(b),Shader.TileMode.CLAMP)
        }
        fun rect(l:Int,t:Int,r:Int,b:Int,radius:Int,a:String,z:String?=null) {
            ink(a,z)
            c.drawRoundRect(l.toFloat(),t.toFloat(),r.toFloat(),b.toFloat(),radius.toFloat(),radius.toFloat(),paint)
        }
        fun dot(x:Int,y:Int,r:Int,a:String,z:String?=null) {
            ink(a,z)
            c.drawCircle(x.toFloat(),y.toFloat(),r.toFloat(),paint)
        }
        fun line(a:String,size:Float,vararg pts:Int) {
            ink(a)
            paint.style=Paint.Style.STROKE
            paint.strokeWidth=size
            val path=Path()
            path.moveTo(pts[0].toFloat(),pts[1].toFloat())
            for(i in 2 until pts.size step 2) path.lineTo(pts[i].toFloat(),pts[i+1].toFloat())
            c.drawPath(path,paint)
        }
        fun polygon(a:String,b:String,vararg pts:Int) {
            ink(a,b)
            val path=Path()
            path.moveTo(pts[0].toFloat(),pts[1].toFloat())
            for(i in 2 until pts.size step 2) path.lineTo(pts[i].toFloat(),pts[i+1].toFloat())
            path.close()
            c.drawPath(path,paint)
        }
        when(id) {
            "tasks" -> {
                rect(4,16,33,43,5,"#666972","#171A1F")
                rect(15,5,44,33,5,"#FFFFFF","#D0D6DF")
                rect(15,16,33,33,3,"#ACB0B7","#878C96")
            }
            "addPin" -> {
                rect(5,5,43,43,11,"#DFEAFA","#CADAF1")
                line("#2F557F",3f,14,24,34,24)
                line("#2F557F",3f,24,14,24,34)
            }
            "back" -> line(dark,3f,28,9,13,24,28,39)
            "min" -> line(dark,3f,8,25,40,25)
            "max" -> line(dark,3f,10,10,38,10,38,38,10,38,10,10)
            "restore" -> {
                line(dark,3f,16,14,16,6,42,6,42,32,35,32)
                line(dark,3f,7,16,32,16,32,41,7,41,7,16)
            }
            "close" -> {
                line(dark,3f,9,9,39,39)
                line(dark,3f,9,39,39,9)
            }
            "start" -> {
                rect(3,3,22,22,4,"#42D3FF","#1079EF")
                rect(26,3,45,22,4,"#288AFF","#1143D8")
                rect(3,26,22,45,4,"#2996FF","#0561E6")
                rect(26,26,45,45,4,"#2584FE","#192ABD")
            }
            "files" -> {
                rect(3,7,23,28,4,"#F0A51C")
                rect(3,12,45,40,4,"#FFD55B","#E68604")
                rect(6,16,42,30,3,"#FFFADE")
                polygon("#FFE577","#F8B928",2,20,46,20,44,41,4,41)
                rect(14,29,34,43,3,"#1C9FF9","#165EC6")
                line(white,2f,19,34,29,34)
            }
            "market" -> {
                line("#1455CC",4f,16,18,16,10,20,5,28,5,32,10,32,18)
                rect(4,13,44,45,7,"#37D5F8","#1055D6")
                polygon("#FFFFFF","#DAF6FF",24,19,27,25,34,26,29,31,30,38,24,35,18,38,19,31,14,26,21,25)
            }
            "pick" -> {
                rect(4,4,44,44,10,"#5AD5D1","#017DA9")
                rect(10,11,38,37,4,white)
                rect(10,11,38,17,2,"#A7E7E5")
                polygon("#1DABBF","#066F9C",20,21,20,33,31,27)
            }
            "shell" -> {
                rect(2,6,46,42,6,"#586579","#10182E")
                rect(5,12,43,39,4,"#1D334B","#0D1427")
                line("#A6FFF0",3f,11,19,18,25,11,31)
                line(white,3f,23,31,32,31)
            }
            "editor" -> {
                rect(7,3,40,45,5,"#55BDFF","#0964DC")
                rect(10,10,37,42,2,white,"#D7F5FF")
                for(y in 17..30 step 6) line("#83ACDB",2f,15,y,30,y)
                line("#F69A1E",6f,27,37,43,18)
                line("#FCD77C",2f,26,36,41,18)
            }
            "apps" -> {
                rect(3,3,45,45,12,"#67EBAA","#008773")
                line(white,2f,13,11,18,18)
                line(white,2f,35,11,30,18)
                ink(white)
                c.drawArc(8f,15f,40f,44f,180f,180f,true,paint)
                dot(17,24,2,"#0A936F")
                dot(31,24,2,"#0A936F")
                rect(11,32,37,36,2,"#B8FFDA")
            }
            "calc" -> {
                rect(6,2,42,46,7,"#7088AA","#203D60")
                rect(10,7,38,17,3,"#D9F7FF")
                for (i in 0..2) for (j in 0..2)
                    rect(11+i*9,21+j*8,18+i*9,27+j*8,2,if(i==2)"#FFBB4F" else "#EDF5FF")
            }
            "clock" -> {
                dot(24,24,22,"#75D8FE","#225DEB")
                dot(24,24,18,white,"#ECF8FF")
                line(dark,3f,24,12,24,24,34,28)
                line("#E85C5B",2f,24,24,15,31)
                dot(24,24,2,dark)
            }
            "eyes" -> {
                rect(2,4,46,44,13,"#C6A4FF","#7C3BDD")
                for(x in listOf(15,33)){
                    rect(x-8,11,x+8,37,8,white)
                    dot(x+2,25,5,dark)
                }
            }
            "vm" -> {
                polygon("#775CF5","#4920AB",4,13,24,24,24,46,4,35)
                polygon("#825AFF","#6737E4",24,24,44,13,44,35,24,46)
                polygon("#D1B5FF","#8659FF",4,13,24,2,44,13,24,24)
                line("#F3DEFF",2f,5,13,24,24,43,13)
                line("#F3DEFF",2f,24,24,24,44)
            }
            "tiny" -> {
                dot(24,24,22,"#50DDFB","#1852D2")
                dot(24,24,15,white)
                dot(24,24,10,"#1751AF","#45D9FF")
                dot(24,24,5,"#112B64")
            }
            "droiddeck" -> {
                rect(2,9,46,39,10,"#FFB562","#F06742")
                rect(12,12,36,36,4,"#283456","#131E36")
                line(white,2f,5,23,10,23)
                line(white,2f,8,20,8,26)
                dot(40,21,2,white)
                dot(40,27,2,white)
                line("#FFC486",3f,20,18,29,24,20,30)
            }
            "phone" -> {
                rect(11,2,37,46,6,"#39597E","#193354")
                rect(14,5,34,43,4,"#8BE6FD","#235FF2")
                rect(20,6,28,8,1,dark)
                line(white,2f,20,40,28,40)
            }
            else -> {
                val remote=id=="remote"
                if (id=="center") rect(10,3,46,33,5,"#63D7F7","#1E70EB")
                else {
                    rect(22,32,26,41,1,dark)
                    rect(13,40,35,43,1,dark)
                }
                val y=if(id=="center") 11 else 5
                rect(2,y,42,y+30,5,"#2356B0","#172A65")
                rect(5,y+3,39,y+27,3,if(remote)"#68E5DB" else "#91DCFF",if(remote)"#059880" else "#0B64EB")
                if(id=="center") {
                    rect(6,19,38,37,1,"#F8FCFF")
                    rect(7,20,16,36,1,"#BDD9FF")
                    rect(19,22,26,28,1,"#0884E8")
                    rect(28,22,35,28,1,"#21BEA6")
                } else line(white,3f,13,y+20,22,y+11,31,y+20)
            }
        }
        c.restore()
    }
}
