// SPDX-License-Identifier: GPL-3.0-only
@file:Suppress("DEPRECATION")
package com.limelight

import android.app.Dialog
import android.content.Context
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.os.Build
import android.text.InputFilter
import android.text.TextUtils
import android.util.TypedValue
import android.view.*
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.*
import com.limelight.DockSymbol.*

/** Tablet-only control surface. The presentation stays mounted as modes change. */
internal class DockControls(
    private val host:DockPage,
    private val output:Display,
    private val goHome:()->Unit,
    private val revealTools:()->Boolean
):FrameLayout(host) {
    private enum class Mode(val title:String,val icon:DockSymbol,val hint:String) {
        TRACK("触控板",PAD,"移动光标，使用本地或 Win 键盘"),
        GAMEPAD("Xbox 手柄",GAME,"连接外屏游戏，调整键位"),
        SCREENS("多显示器",MULTI,"拖动排列屏幕，需实体外设"),
        PLAY("主机模式",CONSOLE,"关闭内屏，保留实体外屏")
    }
    private val prefs=host.dockPrefs()
    private var mode=Mode.TRACK
    private var overlay:View?=null
    private var pad:DockTrackpad?=null
    private var keyboard:DockWinKeyboard?=null
    private var game:DockGamepad?=null
    private var input:Dialog?=null
    private var editing=false
    private var dark=false
    private var suspended=false
    private var pairing=false
    private var gameStatus:TextView?=null
    private var padActive=false
    private var padTarget=0
    private var health=0
    private fun selected()=host.windowDisplay()?.displayId?:output.displayId
    fun windowChanged(){
        if(closed || suspended || mode!=Mode.GAMEPAD || padTarget==selected())return
        cancelInput()
        disconnectPad()
        connectPad()
    }
    private var layoutView:DockArrangement?=null
    private var layoutStatus:TextView?=null
    private var pendingPower=false
    private var closed=false
    val inConsole get()=dark || pendingPower
    private val linkChanged:()->Unit={
        if(!closed) {
            if(!DockLink.ready) {
                padActive=false;pairing=false
                if(inConsole)wake()
            }
            if(!inConsole)build()
        }
    }
    override fun onAttachedToWindow() {
        super.onAttachedToWindow()
        DockLink.listen(linkChanged)
    }
    fun nativeChanged() {
        if(!closed && !inConsole)build()
    }
    fun pauseControls() {
        suspended=true
        pad?.acceptGestures(false)
        if(!inConsole)disconnectPad()
    }
    fun resumeControls() {
        suspended=false
        if(!closed && overlay==null)pad?.acceptGestures(true)
        if(!closed && mode==Mode.GAMEPAD && game!=null)connectPad()
    }
    private fun disconnectPad() {
        game?.onReport=null
        health++
        if(padTarget>0)DockLink.command(padTarget,"unplug")
        padTarget=0
        pairing=false;padActive=false
    }
    private var epoch=0
    private fun connectPad() {
        if(closed || suspended || editing || !DockLink.ready || mode!=Mode.GAMEPAD)return
        if(padActive){bindPad();return}
        if(pairing)return
        pairing=true
        val n=++epoch
        gameStatus?.text="正在连接手柄…"
        padTarget=selected()
        DockLink.command(padTarget,"gamepad"){result->
            if(!closed && pairing && n==epoch) {
                pairing=false
                padActive=result=="OK"
                if(padActive)bindPad() else {
                    gameStatus?.text="手柄未连接"
                    message(result)
                }
            }
        }
    }
    private fun bindPad() {
        if(editing || suspended || !padActive || game==null)return
        gameStatus?.text=if(narrow)"手柄已连接" else "Yun Link Xbox Pad 已连接   ·   游戏没反应？"
        val target=padTarget
        game?.onReport={buttons,lt,rt,lx,ly,rx,ry->
            DockLink.report(host,target,intArrayOf(buttons,lt,rt,lx,ly,rx,ry))
        }
        val ticket=++health
        postDelayed({
            if(ticket==health && padActive && !closed && !suspended) {
                DockLink.command(target,"gamepad"){state->
                    if(ticket==health && state!="OK"){disconnectPad();gameStatus?.text="手柄断开，点此重连"}
                }
            }
        },1000)
    }
    private fun message(value:String) {
        if(!closed)Toast.makeText(host,value,Toast.LENGTH_SHORT).show()
    }
    private val narrow get()=width-paddingLeft-paddingRight<d(650)
    private val short get()=height<d(490)
    private val gap get()=if(narrow||short)12 else 26
    private val head get()=if(short)60 else 82
    private val foot get()=if(short)62 else 84
    private val bodyHeight get()=height-paddingTop-paddingBottom-d(head+foot)
    private val refresh=Runnable { if(isAttachedToWindow && !dark)build() }

    init {
        layoutDirection=LAYOUT_DIRECTION_LTR
        setBackgroundColor(tone("#0B1319"))
        setOnApplyWindowInsetsListener{_,i->
            if(Build.VERSION.SDK_INT>=28){
                val cut=i.displayCutout
                val t=cut?.safeInsetTop?:0
                val b=cut?.safeInsetBottom?:0
                val l=cut?.safeInsetLeft?:0
                val r=cut?.safeInsetRight?:0
                if(t!=paddingTop || b!=paddingBottom || l!=paddingLeft || r!=paddingRight) {
                    setPadding(l,t,r,b)
                    removeCallbacks(refresh);post(refresh)
                }
            }
            i
        }
    }
    override fun onConfigurationChanged(newConfig:android.content.res.Configuration) {
        super.onConfigurationChanged(newConfig)
        removeCallbacks(refresh)
        if(!dark)post(refresh)
    }
    override fun onSizeChanged(w:Int,h:Int,oldw:Int,oldh:Int) {
        removeCallbacks(refresh)
        if(!dark && w>0 && h>0)post(refresh)
    }
    fun cancelInput() {
        pad?.cancel();game?.cancelInput();keyboard?.cancelInput()
    }
    fun release() {
        if(closed)return
        closed=true
        DockLink.remove(linkChanged)
        removeCallbacks(refresh);removeCallbacks(checkPower)
        input?.dismiss();input=null
        disconnectPad()
        if(inConsole)DockLink.command(output.displayId,"release")
        cancelInput()
        dark=false;pendingPower=false
    }
    override fun onDetachedFromWindow() { release();super.onDetachedFromWindow() }
    fun back():Boolean {
        when {
            inConsole->wake()
            overlay!=null->dismiss()
            editing->{editing=false;build()}
            mode!=Mode.TRACK->select(Mode.TRACK)
            else->return false
        }
        return true
    }
    private fun select(next:Mode) {
        if(next!=Mode.GAMEPAD)disconnectPad()
        editing=false
        mode=next
        build()
    }
    fun arrange()=select(Mode.SCREENS)

    private fun FrameLayout.place(v:View,w:Int=-2,h:Int=-2,g:Int=Gravity.CENTER,x:Int=0,y:Int=0) {
        addView(v,LayoutParams(w,h,g).apply{
            if(g and Gravity.HORIZONTAL_GRAVITY_MASK==Gravity.RIGHT)rightMargin=d(x) else leftMargin=d(x)
            if(g and Gravity.VERTICAL_GRAVITY_MASK==Gravity.BOTTOM)bottomMargin=d(y) else topMargin=d(y)
        })
    }
    private fun stack(vertical:Boolean=false)=LinearLayout(host).apply {
        orientation=if(vertical) LinearLayout.VERTICAL else LinearLayout.HORIZONTAL
        gravity=if(vertical) Gravity.CENTER_HORIZONTAL else Gravity.CENTER_VERTICAL
    }
    private fun LinearLayout.put(v:View,w:Int=-2,h:Int=-2,space:Int=0,weight:Float=0f) {
        addView(v,LinearLayout.LayoutParams(w,h,weight).apply{
            if(orientation==LinearLayout.VERTICAL)topMargin=d(space) else leftMargin=d(space)
        })
    }
    private fun text(label:String,size:Int=14,color:String=bright,bold:Boolean=false,center:Boolean=false)=TextView(host).apply {
        text=label
        setTextColor(tone(color))
        textSize=size.toFloat()
        includeFontPadding=false
        gravity=if(center)Gravity.CENTER else Gravity.CENTER_VERTICAL
        if(bold)typeface=Typeface.create("sans-serif-medium",Typeface.NORMAL)
        setLineSpacing(0f,1.13f)
    }
    private fun View.click(name:String,action:()->Unit) {
        contentDescription=name;isFocusable=true
        setOnClickListener{action()}
        if(Build.VERSION.SDK_INT>=24)pointerIcon=PointerIcon.getSystemIcon(host,PointerIcon.TYPE_HAND)
    }
    private fun chip(label:String,icon:DockSymbol?=null,primary:Boolean=false,selected:Boolean=false,
                     desc:String=label,arrow:Boolean=false,action:()->Unit):LinearLayout {
        val ink=if(primary)"#092D29" else if(selected)mint else bright
        val pad=if(label.isEmpty())12 else if(narrow)12 else 17
        return stack().apply{
            gravity=Gravity.CENTER
            minimumHeight=d(46)
            setPadding(d(pad),0,d(pad),0)
            background=buttonSurface(if(arrow)26 else 15,primary,selected)
            if(icon!=null)put(DockIcon(host,icon,ink),d(21),d(21))
            if(label.isNotEmpty())put(text(label,if(arrow)16 else 14,ink,true).apply{
                maxLines=1;ellipsize=TextUtils.TruncateAt.END
                if(Build.VERSION.SDK_INT>=26)setAutoSizeTextTypeUniformWithConfiguration(11,if(arrow)16 else 14,1,TypedValue.COMPLEX_UNIT_SP)
            },space=if(icon==null)0 else 9)
            if(arrow)put(DockIcon(host,DOWN,ink),d(17),d(17),9)
            click(desc,action)
        }
    }
    private fun build() {
        dismiss()
        cancelInput()
        if(inConsole || closed)return
        game?.onReport=null
        gameStatus=null;layoutView=null;layoutStatus=null
        pad=null;game=null
        removeAllViews()
        place(DockFinish(host),-1,-1)
        header()
        val content=FrameLayout(host)
        addView(content,LayoutParams(-1,-1).apply{
            leftMargin=d(gap);rightMargin=d(gap);topMargin=d(head);bottomMargin=d(foot)
        })
        val footer=FrameLayout(host)
        place(footer,-1,d(foot),Gravity.BOTTOM)
        when(mode) {
            Mode.TRACK->track(content,footer)
            Mode.GAMEPAD->gamepad(content,footer)
            Mode.SCREENS,Mode.PLAY->displays(content,footer)
        }
    }
    private fun header() {
        val bar=FrameLayout(host)
        place(bar,-1,d(head),Gravity.TOP)
        val left=stack().apply {
            minimumHeight=d(46);gravity=Gravity.CENTER
            setPadding(d(13),0,d(13),0)
            background=buttonSurface(15)
            put(DockIcon(host,MULTI,mint),d(22),d(22))
            if(!narrow)put(text(output.dockName(),14,if(DockLink.ready)mint else bright,true).apply{
                maxLines=1;maxWidth=d(161);ellipsize=TextUtils.TruncateAt.END
            },space=10)
            if(!narrow)put(DockIcon(host,DOWN,quiet),d(16),d(16),8)
            click("显示器与控制模式"){ modes(true) }
        }
        bar.place(left,g=Gravity.START or Gravity.CENTER_VERTICAL,x=gap)
        bar.place(chip(mode.title,mode.icon,selected=true,desc="切换控制模式",arrow=true){modes(false)},h=d(46))
        val actions=stack()
        if(!narrow)actions.put(chip("",HELP,desc="手势与帮助"){ help() })
        actions.put(chip("",SETTINGS,desc="设置"){ settings() },space=if(narrow)0 else 10)
        bar.place(actions,g=Gravity.END or Gravity.CENTER_VERTICAL,x=gap)
    }
    private fun track(content:FrameLayout,footer:FrameLayout) {
        val w=prefs.getInt("padWidth",100).coerceIn(45,100)
        val h=prefs.getInt("padHeight",100).coerceIn(45,100)
        pad=DockTrackpad(host,goHome,revealTools).also{
            content.place(it,((width-paddingLeft-paddingRight-d(gap*2))*w/100).coerceAtLeast(1),
                (bodyHeight*h/100).coerceAtLeast(1))
        }
        val keys=stack()
        keys.put(chip(if(width<d(355))"本地" else "本地键盘",KEY,desc="本地键盘"){ localKeyboard() })
        keys.put(chip(if(width<d(355))"Win" else "Win 键盘",WIN,desc="Win 键盘"){ winKeyboard() },space=10)
        footer.place(keys,g=Gravity.START or Gravity.CENTER_VERTICAL,x=gap)
        if(!narrow){
            val tip=if(host.directMode)"按位置点按" else "滑动移动光标"
            val label=if(host.externalInput()!=null && !host.directMode) {
                if(DockLink.ready)"正在控制外屏   ·   三指返回" else "未启用外屏控制   ·   点左上角查看"
            } else if(width-paddingLeft-paddingRight>=d(880))"$tip     ·     双指滚动与缩放     ·     双指右键     ·     三指上滑" else "$tip   ·   三指返回"
            footer.place(text(label,13,quiet),g=Gravity.END or Gravity.CENTER_VERTICAL,x=gap+3)
        } else footer.place(chip("",HELP,desc="手势与帮助"){help()},g=Gravity.END or Gravity.CENTER_VERTICAL,x=gap)
    }
    private fun gamepad(content:FrameLayout,footer:FrameLayout) {
        val controller=DockGamepad(host)
        game=controller
        controller.setEditing(editing)
        content.place(controller,-1,-1)
        if(editing) {
            footer.place(chip(if(narrow)"" else "还原键位",RESET,desc="还原键位"){controller.resetLayout()},
                g=Gravity.START or Gravity.CENTER_VERTICAL,x=gap)
            footer.place(text(if(narrow)"拖动调整键位" else "拖动调整键位，长按可整组移动",14,mint,true))
            footer.place(chip("完成",CHECK,primary=true){editing=false;build()},
                g=Gravity.END or Gravity.CENTER_VERTICAL,x=gap)
        } else {
            footer.place(chip("编辑键位",EDIT){editing=true;build()},g=Gravity.START or Gravity.CENTER_VERTICAL,x=gap)
            val status=text(if(narrow)"未连接" else "未连接   ·   点此查看启用方法",13,if(DockLink.ready)mint else quiet)
            status.click("手柄连接状态"){
                if(padActive)gameHelp() else if(DockLink.ready)connectPad() else help()
            }
            gameStatus=status
            footer.place(status,h=d(46),g=Gravity.END or Gravity.CENTER_VERTICAL,x=gap)
            connectPad()
        }
    }
    private fun displays(content:FrameLayout,footer:FrameLayout) {
        val console=mode==Mode.PLAY
        val sheet=stack(true)
        val compact=bodyHeight<d(408)
        sheet.put(text(if(console)"专注外接屏幕" else "排列显示器",if(compact)21 else 28,bright,true,true),-1)
        if(!compact)sheet.put(text(if(console)"关闭内屏显示，外接屏幕继续工作。" else
            "拖动屏幕调整位置，松开后应用到系统。",14,quiet,center=true),-1,space=8)
        val drawing=DockArrangement(host,output,console)
        layoutView=drawing
        val artHeight=if(compact)(bodyHeight-d(141)).coerceIn(d(125),d(203))
            else minOf(if(narrow)d(226) else d(264),bodyHeight-d(191))
        sheet.put(drawing,-1,artHeight,if(compact)8 else 22)
        val note=stack().apply {
            val v=d(if(compact)8 else 13)
            setPadding(d(15),v,d(15),v)
            background=shell("#29251E",16,"#4A3B29")
            put(DockIcon(host,ALERT,"#F7C078"),d(21),d(21))
            put(text("请连接实体键鼠或手柄，否则无法操作外屏。",14,"#FBD8AA",true),0,-2,12,1f)
        }
        sheet.put(note,-1,space=if(compact)8 else 14)
        val limit=when {
            !DockLink.ready->DockLink.OFFLINE
            output.isPcDisplay()->"请连接独立的实体显示器"
            console->"拔下外屏或在 Windows 停止外屏控制，即可恢复内屏。"
            else->"正在读取系统排列…"
        }
        val status=text(limit,13,quiet,center=true)
        sheet.put(status,-1,space=12)
        layoutStatus=status
        if(!console) {
            drawing.onArrange={side,offset->applyDisplay(drawing,side,offset)}
            if(DockLink.ready && !output.isPcDisplay())readDisplay(drawing)
        }
        sheet.setPadding(0,d(4),0,d(8))
        val scroll=ScrollView(host).apply {addView(sheet);isVerticalScrollBarEnabled=true}
        content.place(scroll,minOf(d(676),width-paddingLeft-paddingRight-2*d(gap)),-2)
        val row=stack()
        row.put(chip(if(narrow)"触控板" else "返回触控板",PAD){select(Mode.TRACK)})
        row.put(if(console)chip("关闭内屏",CONSOLE,primary=true){blackout()}
            else chip("恢复靠右",RESET){applyDisplay(drawing,1,0f)},space=12)
        footer.place(row)
    }
    private var revision=0
    private fun readDisplay(drawing:DockArrangement) {
        val n=++revision
        DockLink.command(output.displayId,"layout"){reply->
            if(layoutView===drawing && n==revision && !closed) {
                val side=reply.substringBefore(' ').toIntOrNull()
                val offset=reply.substringAfter(' ').toFloatOrNull()
                if(side!=null && side in 0..3 && offset!=null) {
                    drawing.systemPosition(side,offset)
                    layoutStatus?.text="系统排列   ·   外屏在本机"+listOf("左侧","右侧","上方","下方")[side]
                } else layoutStatus?.text=reply
            }
        }
    }
    private fun applyDisplay(drawing:DockArrangement,side:Int,offset:Float) {
        if(!DockLink.ready){message(DockLink.OFFLINE);return}
        val n=++revision
        layoutStatus?.text="正在调整显示器…"
        DockLink.command(output.displayId,"apply",side,offset){reply->
            if(n==revision && layoutView===drawing && !closed) {
                if(reply!="OK")message(reply)
                readDisplay(drawing)
            }
        }
    }
    private val checkPower=object:Runnable {
        override fun run() {
            if(!dark || closed)return
            DockLink.command(output.displayId,"dark"){reply->
                if(dark && !closed) {
                    if(reply=="ON")postDelayed(this,1800) else wake()
                }
            }
        }
    }
    fun wakeKey(e:KeyEvent):Boolean {
        if(!inConsole || e.keyCode !in listOf(KeyEvent.KEYCODE_VOLUME_UP,KeyEvent.KEYCODE_VOLUME_DOWN,KeyEvent.KEYCODE_BACK))return false
        if(e.action==KeyEvent.ACTION_DOWN)wake()
        return true
    }
    private fun blackout() {
        if(pendingPower || dark)return
        if(!DockLink.ready){message(DockLink.OFFLINE);return}
        if(output.isPcDisplay()){message("请连接实体外屏");return}
        dismiss();cancelInput()
        pendingPower=true
        layoutStatus?.text="正在确认外屏输出…"
        DockLink.command(output.displayId,"console"){reply->
            if(closed || !pendingPower)return@command
            pendingPower=false
            if(reply!="OK") {layoutStatus?.text=reply;message(reply);return@command}
            dark=true
            removeAllViews()
            val restore=View(host).apply {
                setBackgroundColor(android.graphics.Color.BLACK)
                click("恢复内屏"){wake()}
            }
            place(restore,-1,-1)
            postDelayed(checkPower,1800)
        }
    }
    private fun wake() {
        if(!inConsole)return
        removeCallbacks(checkPower)
        dark=false;pendingPower=false
        DockLink.command(output.displayId,"wake")
        if(!closed)build()
    }
    private fun dismiss() {
        keyboard?.cancelInput()
        keyboard=null
        overlay?.let{removeView(it);pad?.acceptGestures(true)}
        overlay=null
    }
    private fun cover():FrameLayout {
        dismiss()
        pad?.acceptGestures(false)
        cancelInput()
        val layer=FrameLayout(host).apply {
            setBackgroundColor(0xAC03090D.toInt())
            setOnClickListener {dismiss()}
        }
        place(layer,-1,-1)
        overlay=layer
        return layer
    }
    private fun panel(name:String,gravity:Int=Gravity.CENTER_HORIZONTAL,body:LinearLayout.()->Unit) {
        val layer=cover()
        val inside=stack(true).apply {
            setPadding(d(17),d(13),d(17),d(18))
            val row=stack()
            row.put(text(name,19,bright,true),0,-2,3,1f)
            row.put(chip("",DockSymbol.X,desc="关闭"){dismiss()})
            put(row,-1)
            body()
        }
        val scroll=ScrollView(host).apply {
            isClickable=true
            background=shell("#19262E",24,"#354852","#10191F")
            elevation=d(12).toFloat()
            clipToOutline=true
            addView(inside)
        }
        val side=if(narrow)12 else 24
        val top=if(height-paddingTop-paddingBottom<d(530))d(10) else d(head-6)
        val w=minOf(d(414),width-paddingLeft-paddingRight-2*d(side))
        layer.addView(scroll,LayoutParams(w,-2,Gravity.TOP or gravity).apply{
            topMargin=top;bottomMargin=d(12)
            if(gravity==Gravity.START)leftMargin=d(side)
            if(gravity==Gravity.END)rightMargin=d(side)
        })
        scroll.alpha=0f;scroll.translationY=-d(8).toFloat()
        scroll.animate().alpha(1f).translationY(0f).setDuration(145).start()
    }
    private fun LinearLayout.option(icon:DockSymbol,label:String,sub:String,active:Boolean=false,action:()->Unit) {
        val item=stack().apply{
            background=buttonSurface(16,selected=active)
            val v=d(if(short)9 else 14)
            setPadding(d(15),v,d(14),v)
            put(DockIcon(host,icon,if(active)mint else bright),d(25),d(25))
            val labels=stack(true)
            labels.put(text(label,16,if(active)mint else bright,true),-1)
            labels.put(text(sub,13,quiet),-1,space=5)
            put(labels,0,-2,15,1f)
            put(DockIcon(host,if(active)CHECK else NEXT,if(active)mint else quiet),d(19),d(19),10)
            click(label){action()}
        }
        put(item,-1,space=10)
    }
    private fun modes(left:Boolean) {
        panel(if(left)"显示器与控制" else "切换模式",if(left)Gravity.START else Gravity.CENTER_HORIZONTAL) {
            if(left)put(text(output.dockName()+"   ·   "+output.width+" × "+output.height,14,mint),-1,space=9)
            for(m in Mode.entries)option(m.icon,m.title,m.hint,m==mode){if(mode==m)dismiss() else select(m)}
            if(left) {
                put(chip(if(host.externalInput()==null)"操作外屏应用" else "返回 Yun Link",TV){
                    dismiss();host.handoff()
                },-1,space=12)
                put(chip(if(DockLink.ready)"外屏控制已启用" else "如何启用外屏控制",INFO){help()},-1,space=8)
            }
        }
    }
    private fun help() {
        panel("操作指南",Gravity.END) {
            put(text("触控板",16,mint,true),-1,space=16)
            put(text("单指移动光标，轻点选择，长按拖动。双指轻点是右键，平移可上下左右滚动，捏合可缩放。三指上滑打开任务视图，三指轻点返回。右上角可改为本次按位置点按。",14),-1,space=9)
            put(text("外屏应用",16,mint,true),-1,space=18)
            put(text("在 Windows 选择已授权的设备，打开底座菜单，启用平板外屏控制。随后可断开电脑。应用将在 Yun Link 窗口中打开。拖动标题栏移动，拖动边框缩放。键鼠和手柄跟随当前窗口。重启或底座进程退出后需重新启用。",14),-1,space=9)
            put(chip("返回桌面",BACK){dismiss();goHome()},-1,space=20)
            if(DockLink.ready)put(chip("停止外屏控制",CONSOLE){
                dismiss();DockLink.command(0,"stop")
            },-1,space=10)
        }
    }
    private fun gameHelp() {
        panel("游戏中的手柄",Gravity.END) {
            put(text("Yun Link Xbox Pad",16,mint,true),-1,space=16)
            put(text("保持手柄模式，进入游戏的控制器设置。若同时连接鼠标或实体手柄，自动选择可能选错设备。请逐个选择手柄编号，保存后在游戏内核对设备名。",14),-1,space=10)
            put(text("按 X 或推动左摇杆，确认游戏中有对应反馈。重新插拔或改变连接顺序后，手柄编号可能改变。",14,quiet),-1,space=12)
            put(chip("返回游戏",GAME,primary=true){dismiss()},-1,space=18)
        }
    }
    private fun settings() {
        when(mode) {
            Mode.TRACK->panel("触控板设置",Gravity.END) {
                val row=stack()
                val direct=host.directMode
                fun style(name:String,isDirect:Boolean)=chip(name,selected=direct==isDirect) {
                    host.directMode=isDirect
                    build();settings()
                }
                row.put(style("滑动光标",false),0,-2,0,1f)
                row.put(style("按位置点按",true),0,-2,8,1f)
                put(row,-1,space=14)
                put(text(if(direct)"仅限本次桌面。点按位置与外屏一一对应。" else
                    "滑动移动光标，轻点在光标处单击，长按拖动。双指轻点右键，平移滚动，捏合缩放。",13,quiet),-1,space=11)
                fun slider(label:String,key:String,low:Int,high:Int,initial:Int) {
                    val line=stack()
                    val num=text("",14,mint,true)
                    line.put(text(label,14),0,-2,0,1f)
                    line.put(num)
                    put(line,-1,space=17)
                    val value=prefs.getInt(key,initial).coerceIn(low,high)
                    num.text="$value%"
                    val seek=SeekBar(host).apply {
                        max=high-low;progress=value-low
                        val color=android.content.res.ColorStateList.valueOf(tone(mint))
                        progressTintList=color;thumbTintList=color
                        contentDescription=label
                        setOnSeekBarChangeListener(object:SeekBar.OnSeekBarChangeListener {
                            override fun onProgressChanged(v:SeekBar,n:Int,user:Boolean) {
                                num.text="${low+n}%"
                                if(!user)return
                                prefs.edit().putInt(key,low+n).apply()
                                pad?.let { surface->
                                    surface.layoutParams=surface.layoutParams.apply {
                                        if(key=="padWidth")width=(this@DockControls.width-this@DockControls.paddingLeft-this@DockControls.paddingRight-d(2*gap))*(low+n)/100
                                        if(key=="padHeight")height=bodyHeight*(low+n)/100
                                    }
                                }
                            }
                            override fun onStartTrackingTouch(v:SeekBar){}
                            override fun onStopTrackingTouch(v:SeekBar){}
                        })
                    }
                    put(seek,-1,d(38))
                }
                slider("触控区宽度","padWidth",45,100,100)
                slider("触控区高度","padHeight",45,100,100)
                if(!direct)slider("光标速度","padSpeed",50,250,125)
                put(chip("恢复默认",RESET){
                    host.directMode=false
                    prefs.edit().remove("padWidth").remove("padHeight").remove("padSpeed").remove("padDirect").apply()
                    build()
                },-1,space=12)
            }
            Mode.GAMEPAD->panel("Xbox 键位布局",Gravity.END) {
                val controller=game?:return@panel
                val layouts=listOf("标准 Xbox" to "左摇杆在上，右摇杆在下","紧凑" to "缩小按键，留出更多空间","左右对调" to "方向键与动作键分区互换")
                layouts.forEachIndexed{i,(name,details)->option(GAME,name,details,controller.preset==i) {
                    controller.setPreset(i)
                    dismiss()
                }}
                put(chip("编辑键位",EDIT,primary=true){editing=true;build()},-1,space=14)
            }
            Mode.SCREENS,Mode.PLAY->panel("显示设置",Gravity.END) {
                put(text(output.dockName()+"   ·   "+output.width+" × "+output.height,14,mint),-1,space=10)
                option(MULTI,"排列显示器","调整本机与外屏的系统位置"){arrange()}
                option(CONSOLE,"主机模式","准备实体键鼠或手柄，关闭内屏显示"){select(Mode.PLAY)}
                if(host is DockDesktop)put(chip("外接显示选项",TV){dismiss();host.openFromPad("display")},-1,space=12)
            }
        }
    }
    private fun winKeyboard() {
        val layer=cover()
        layer.setBackgroundColor(0x5A03090D)
        val keys=DockWinKeyboard(host,host::virtualKey,::dismiss)
        keyboard=keys
        val available=height-paddingBottom-paddingTop
        val size=minOf((available*.77f).toInt(),d(if(narrow)282 else 325))
        layer.addView(keys,LayoutParams(-1,size,Gravity.BOTTOM).apply {
            leftMargin=d(8);rightMargin=d(8);bottomMargin=d(10)
        })
        keys.translationY=d(34).toFloat()
        keys.animate().translationY(0f).setDuration(150).start()
    }
    private fun localKeyboard() {
        cancelInput()
        val dialog=Dialog(host,android.R.style.Theme_Material_Dialog_NoActionBar)
        val box=stack(true)
        box.background=shell("#18262F",22,"#334550")
        box.setPadding(d(16),d(14),d(16),d(16))
        val title=stack()
        val external=host.windowDisplay()?:host.externalInput()
        if(external!=null && !DockLink.ready){message(DockLink.OFFLINE);return}
        val pin=host.pinSearch()
        val action=if(pin!=null)"搜索固定应用" else if(external!=null)"发送到外屏输入框" else when(host) {
            is DockDesktop,is DockApps->"搜索安卓应用"
            is DockMarket->"搜索应用市场"
            is DockFiles->"搜索当前目录"
            is DockGuest->"发送到虚拟机（仅半角英文与符号）"
            else->"发送到外屏当前输入位置"
        }
        title.put(text(action,16,bright,true),0,-2,0,1f)
        title.put(chip("",DockSymbol.X,desc="关闭"){dialog.dismiss()})
        box.put(title,-1)
        if(external!=null)box.put(text("请先点选外屏输入框。中文等字符需临时使用剪贴板，请勿输入密码。",13,quiet),-1,space=6)
        val line=stack()
        val field=EditText(host).apply {
            setTextColor(tone(bright));setHintTextColor(tone(quiet))
            hint="使用本地键盘输入"
            setSingleLine();textSize=16f
            filters=arrayOf(InputFilter.LengthFilter(if(host is DockGuest)256 else 1024))
            imeOptions=EditorInfo.IME_ACTION_SEND or EditorInfo.IME_FLAG_NO_EXTRACT_UI
            background=shell("#0E181E",14,"#38535D")
            setPadding(d(14),0,d(14),0)
            isSaveEnabled=false
        }
        fun submit(){
            if(field.text.isEmpty())return
            val value=field.text.toString()
            val sent=if(pin!=null && host.pinSearch()===pin){
                pin.setText(value);pin.setSelection(pin.length());true
            } else if(external!=null)(host.windowDisplay()?:host.externalInput())?.displayId==external.displayId &&
                DockLink.text(host,external.displayId,value) else host.insertText(value)
            if(sent)dialog.dismiss()
            else field.error="请检查输入内容，并确认外屏已回到 Yun Link"
        }
        field.setOnEditorActionListener{_,id,e->
            if(id==EditorInfo.IME_ACTION_SEND || e?.keyCode==KeyEvent.KEYCODE_ENTER) {
                if(e==null || e.action==KeyEvent.ACTION_UP)submit()
                true
            } else false
        }
        line.put(field,0,d(50),0,1f)
        line.put(chip(if(action.startsWith("搜索"))"搜索" else "发送",primary=true){submit()},space=10)
        box.put(line,-1,space=14)
        dialog.setContentView(box)
        dialog.window?.apply {
            setBackgroundDrawable(ColorDrawable(0))
            setGravity(Gravity.BOTTOM)
            setLayout(minOf(width-d(20),d(625)),-2)
            setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_VISIBLE or
                WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        }
        dialog.setOnShowListener {
            field.requestFocus()
            field.post { if(field.isAttachedToWindow)
                (host.getSystemService(Context.INPUT_METHOD_SERVICE) as InputMethodManager).showSoftInput(field,InputMethodManager.SHOW_IMPLICIT) }
        }
        dialog.setOnDismissListener {input=null;if(!host.isDestroyed)host.immersiveDock()}
        input=dialog
        dialog.show()
    }
}
