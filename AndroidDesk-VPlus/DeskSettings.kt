// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.Intent
import android.graphics.Color
import android.os.Bundle
import android.os.Build
import android.text.*
import android.view.*
import android.widget.*
import com.limelight.preferences.*
import kotlinx.coroutines.*
import kotlin.math.*
import java.math.BigDecimal

class DeskSettings : DeskPage() {
    internal val store by lazy { DeskParameters(this) }
    internal val jobs=CoroutineScope(SupervisorJob()+Dispatchers.Main.immediate)
    private val commands by lazy { DeskCommands(this) }
    private var section="串流质量"
    private lateinit var body:LinearLayout
    private lateinit var tabs:LinearLayout
    private lateinit var scroll:ScrollView
    private lateinit var query:EditText
    private val triple get()=resources.configuration.screenWidthDp>=1040 && resources.configuration.fontScale<=1.1f
    private var draftW:String?=null
    private var draftH:String?=null
    private var draftBase:String?=null
    private var vividJob:Job?=null
    private val dual get()=resources.configuration.screenWidthDp>=760 && resources.configuration.fontScale<1.4f
    private fun row()=col().apply { orientation=LinearLayout.HORIZONTAL;gravity=Gravity.CENTER_VERTICAL }
    private fun card()=col(if(dual)18 else 15).apply{background=box(white)}
    private fun LinearLayout.put(v:View,weight:Float=0f,gap:Int=0)=
        addView(v,LinearLayout.LayoutParams(if(weight>0)0 else -2,-2,weight).apply{marginStart=px(gap)})
    private fun text(s:String,size:Int=14,fg:String=ink,b:Boolean=false)=TextView(this).apply{
        text=s;textSize=size.toFloat();setTextColor(Color.parseColor(fg));gravity=Gravity.CENTER_VERTICAL
        if(b)setTypeface(android.graphics.Typeface.DEFAULT_BOLD)
    }
    private fun chip(s:String,selected:Boolean=false,fn:()->Unit)=text(s,14,if(selected)white else blue,true).apply{
        background=android.graphics.drawable.RippleDrawable(android.content.res.ColorStateList.valueOf(0x22396EFF),
            if(selected)box("#2465F8","#304BE0",radius=13) else box("#EAF1FF",radius=13),null)
        setPadding(px(14),px(9),px(14),px(9));minHeight=px(44);gravity=Gravity.CENTER;isFocusable=true
        isSelected=selected
        setOnClickListener { animate().alpha(.65f).setDuration(60).withEndAction{animate().alpha(1f).setDuration(110)};fn() }
    }
    private fun input(h:String,type:Int=InputType.TYPE_CLASS_NUMBER)=EditText(this).apply {
        hint=h;contentDescription=h;textSize=15f;setTextColor(Color.parseColor(ink));setHintTextColor(Color.parseColor(muted))
        background=box("#F1F5FC",radius=12);setPadding(px(12),px(9),px(12),px(9));minHeight=px(46)
        setSingleLine();inputType=type
    }
    private fun title(p:DeskParam)=when(p.key){
        "video_format"->"视频编码"
        "list_resolution"->"分辨率"
        "list_fps"->"帧率"
        "checkbox_reverse_resolution"->"反转宽高"
        "seekbar_resolutions_scale"->"主机渲染比例"
        "checkbox_adaptive_bitrate"->"智能码率"
        "seekbar_bitrate_kbps"->"码率"
        "list_fec_mode"->"前向纠错 FEC"
        "sponsor_panel"->"支持上游项目"
        else->if(p.title==0)p.key else getString(p.title)
    }
    override fun onCreate(state:Bundle?){
        super.onCreate(state)
        section=state?.getString("section")?:section
        draftW=state?.getString("draftW")
        draftH=state?.getString("draftH")
        draftBase=state?.getString("draftBase")
        window.statusBarColor=Color.TRANSPARENT
        if(Build.VERSION.SDK_INT>=23)window.decorView.systemUiVisibility=View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR
        val page=col().apply {
            setBackgroundColor(Color.parseColor("#F1F5FC"))
            setOnApplyWindowInsetsListener { v,i->
                val gap=px(if(dual)24 else 14)
                v.setPadding(i.systemWindowInsetLeft+gap,i.systemWindowInsetTop+px(12),i.systemWindowInsetRight+gap,i.systemWindowInsetBottom)
                i
            }
        }
        val header=row()
        header.put(chip("‹  返回"){finish()})
        header.put(text("串流设置",if(wide)24 else 20,ink,true),1f,12)
        query=input("搜索参数、选项或配置键",InputType.TYPE_CLASS_TEXT).apply{
            background=box(white,radius=14);imeOptions=android.view.inputmethod.EditorInfo.IME_ACTION_SEARCH
        }
        val search=row()
        search.put(query,1f)
        search.put(chip("清除"){query.setText("");hideKeyboard()},gap=6)
        if(wide)header.put(search,1.25f,10)
        page.add(header)
        if(!wide)page.add(search,10)
        tabs=row()
        page.add(HorizontalScrollView(this).apply{isHorizontalScrollBarEnabled=false;addView(tabs)},12)
        body=col()
        scroll=ScrollView(this).apply {addView(body);isVerticalScrollBarEnabled=false}
        page.addView(scroll,LinearLayout.LayoutParams(-1,0,1f))
        setContentView(page)
        query.setText(state?.getString("query").orEmpty())
        query.addTextChangedListener(object:TextWatcher{
            override fun afterTextChanged(s:Editable?){refresh(true)}
            override fun beforeTextChanged(s:CharSequence?,a:Int,b:Int,c:Int){}
            override fun onTextChanged(s:CharSequence?,a:Int,b:Int,c:Int){}
        })
        query.setOnEditorActionListener{_,_,_->hideKeyboard();true}
        refresh(true)
        if(state!=null)scroll.post {scroll.scrollTo(0,state.getInt("y"))}
    }
    override fun onSaveInstanceState(s:Bundle){
        s.putString("draftW",draftW);s.putString("draftH",draftH);s.putString("draftBase",draftBase)
        s.putString("section",section);s.putString("query",query.text.toString());s.putInt("y",scroll.scrollY)
        super.onSaveInstanceState(s)
    }
    override fun onDestroy(){jobs.cancel();super.onDestroy()}
    override fun onBackPressed(){
        when{
            query.text.isNotEmpty()->{query.setText("");hideKeyboard()}
            section!="串流质量"->{section="串流质量";refresh(true)}
            else->finish()
        }
    }
    override fun onActivityResult(requestCode:Int,resultCode:Int,data:Intent?){
        super.onActivityResult(requestCode,resultCode,data)
        if(resultCode==RESULT_OK)data?.data?.let {commands.result(requestCode,it)}
    }
    private fun hideKeyboard(){
        (getSystemService(INPUT_METHOD_SERVICE) as android.view.inputmethod.InputMethodManager).hideSoftInputFromWindow(query.windowToken,0)
        query.clearFocus()
    }
    private fun matches(p:DeskParam,q:String):Boolean {
        if(q.isEmpty())return true
        val extra=when(p.key){
            "list_resolution"->store.modes.joinToString(" ")+" 原生 宽 高 自定义 比例"
            "list_fps"->"刷新率 FPS "+store.rates.joinToString(" ")
            "seekbar_bitrate_kbps"->"计费 流量 推荐 Mbps"
            else->""
        }
        return listOf(p.key,title(p),if(p.title!=0)getString(p.title) else "",if(p.help!=0)getString(p.help) else "",
            extra,store.options(p).values.joinToString(" ")).any{it.contains(q,true)}
    }
    internal fun refresh(top:Boolean=false){
        if(isDestroyed||isFinishing)return
        if(store.value("video_format")=="pyrowave" && vividJob==null){
            vividJob=jobs.launch {
                store.nativeVivid=PyrowaveCapabilityProbe.collect().hasNativeVivid
                refresh()
            }
        }
        val y=if(top)0 else scroll.scrollY
        val q=query.text.toString().trim()
        tabs.removeAllViews()
        for(name in deskSections.keys)tabs.put(chip(name,section==name && q.isEmpty()){
            section=name;hideKeyboard();if(query.text.isEmpty())refresh(true) else query.setText("")
        },gap=if(tabs.childCount==0)0 else 6)
        body.removeAllViews()
        if(section=="串流质量" || q.isNotEmpty())summary()
        val cards=mutableListOf<LinearLayout>()
        for((name,groups) in deskSections){
            if(q.isEmpty() && name!=section)continue
            for((group,keys) in groups){
                val items=keys.map{deskParameters.getValue(it)}.filter {matches(it,q)||group.contains(q,true)||name.contains(q,true)}
                if(items.isEmpty())continue
                val panel=card()
                panel.label(if(q.isEmpty())group else "$name   /   $group",18,ink,true)
                items.forEach{control(panel,it)}
                cards.add(panel)
            }
        }
        if(cards.isEmpty())body.label("没有匹配的参数，试试分辨率、帧率或 HDR。",16,muted,gap=32)
        if(triple && section=="串流质量" && q.isEmpty() && cards.size==4){
            val strip=row().apply{gravity=Gravity.TOP}
            strip.put(cards[0],1f)
            strip.put(cards[1],1f,12)
            strip.put(col().apply{add(cards[2]);add(cards[3],12)},1f,12)
            body.add(strip,12)
        }else if(dual)cards.chunked(2).forEach{pair->
            if(pair.size==2)body.pair(pair.first(),pair.last()) else body.add(pair.first(),14)
        } else cards.forEach{body.add(it,12)}
        if(section=="串流质量" && q.isEmpty()){
            body.action("恢复串流质量默认值"){
                confirm("恢复本页默认值","重置分辨率、帧率、码率、编码、HDR、缩放和纠错。保留已添加的尺寸、常用帧率和其他页面的设置。"){
                    draftBase=null;store.restoreQuality();refresh(true)
                }
            }
        }
        body.add(View(this),26)
        if(top){body.alpha=.35f;body.animate().alpha(1f).setDuration(155)}
        scroll.post{scroll.scrollTo(0,y)}
    }
    private fun summary(){
        val cfg=store.config
        val s=store.size
        val block=col(14).apply{background=box("#102542","#183F7C",radius=20)}
        val strip=row()
        fun metric(name:String,value:String){
            val area=col()
            area.label(name,13,"#BBD8FF")
            area.label(value,if(dual)22 else 16,white,true,3)
            strip.put(area,1f,if(strip.childCount>0)8 else 0)
        }
        metric(if(cfg.isNativeResolution)"预设 · 原生" else "预设",s?.let{"${it.width} × ${it.height}"}?:"—")
        metric(if(cfg.reverseResolution)"请求 · 已反转" else "请求","${cfg.width} × ${cfg.height}")
        if(dual){
            metric("目标帧率","${cfg.fps} fps")
            metric(if(cfg.enableAdaptiveBitrate)"智能码率基准" else "常规码率",mb(cfg.bitrate)+" Mbps")
        }
        if(dual){
            val last=getSharedPreferences("desk",MODE_PRIVATE).getString("qualityTrace",null)
            strip.put(chip("上次实测"){
                message("上次串流观测",last?:"本版还没有采集到解码器输出。连接主机并收到视频后再查看。")
            },gap=6)
        }
        block.add(strip)
        val target=if(cfg.reverseResolution)"已交换宽高" else "保持宽高"
        block.label("下次连接  ·  $target  ·  主机渲染 ${cfg.resolutionScale}%  ·  实际尺寸以会话解码结果为准",13,"#C3DCFF",gap=6)
        if(!dual)block.action("上次实测"){message("上次串流观测",getSharedPreferences("desk",MODE_PRIVATE).getString("qualityTrace",null)?:"本版尚无解码记录。")}
        body.add(block,13)
    }
    private fun control(panel:LinearLayout,p:DeskParam){
        val why=store.dependency(p)
        val key=p.key
        val value=store.value(key)
        val t=title(p)
        val part=col()
        when(key){
            "list_resolution"->resolution(part)
            "list_fps"->frames(part)
            "seekbar_bitrate_kbps"->bandwidth(part)
            else->when(p.type){
                "boolean"->toggle(part,t,store.enabled(key),why==null || store.enabled(key)){checked->
                    val save={store.set(p,checked.toString());refresh()}
                    if(checked&&key in consent)confirm(t,consent.getValue(key),save) else save()
                }
                "enum"->{
                    val options=store.options(p)
                    select(part,t,options[value]?:value.ifEmpty{"自动"},why==null){
                        if(key=="list_hdr_mode"){
                            DeskSheet(this,t).choices(options,value,store::hdrReason){store.set(p,it);refresh()}.show()
                        }else choose(t,options,value){store.set(p,it);refresh()}
                    }
                    if(key=="list_hdr_mode" && why==null){
                        store.hdrReason(value)?.let{part.label("所选模式暂不可用，$it。请重新选择。",13,muted,gap=4)}
                    }
                }
                "integer"->{
                    val unit=if(p.suffix==0)p.unit else getString(p.suffix)
                    slider(part,t,value.toIntOrNull()?:p.min,p.min,p.max,p.step,unit,why==null,divisor=p.divisor,keyStep=p.keyStep){store.set(p,it.toString());refresh()}
                }
                "text"->part.action(t){edit(t,value,InputType.TYPE_CLASS_TEXT){v->store.set(p,v);refresh();null}}
                "command"->part.action(t){commands.run(p,t)}
            }
        }
        if(key=="use_external_display" && store.enabled(key) && store.display.displayId==Display.DEFAULT_DISPLAY)
            part.label("未连接可用的外接显示器，当前使用内置屏幕。",13,muted,gap=4)
        if(why!=null)part.label(why,13,muted,gap=4)
        part.contentDescription=null
        part.tag=key
        if(p.help!=0){
            part.setOnLongClickListener{message(t,getString(p.help));true}
            if(key !in setOf("list_resolution","list_fps","seekbar_bitrate_kbps")&&section!="串流质量" && why==null){
                val info=getString(p.help)
                if(info.isNotBlank())part.label(info,13,muted,gap=4).apply{
                    maxLines=2;ellipsize=TextUtils.TruncateAt.END;setOnClickListener{message(t,info)}
                }
            }
        }
        panel.add(part,4)
    }
    private fun toggle(panel:LinearLayout,t:String,on:Boolean,available:Boolean=true,change:(Boolean)->Unit){
        val line=row()
        line.put(text(t,15,if(available)ink else muted),1f)
        val sw=Switch(this).apply{
            contentDescription=t;isChecked=on;isEnabled=available;minHeight=px(46)
            thumbTintList=android.content.res.ColorStateList.valueOf(Color.parseColor(if(on)blue else "#8192AB"))
            trackTintList=android.content.res.ColorStateList.valueOf(Color.parseColor(if(on)"#A9C6FF" else "#DAE3F0"))
            setOnClickListener{isChecked=on;change(!on)}
        }
        line.put(sw,gap=8)
        if(available)line.setOnClickListener{sw.performClick()}
        panel.add(line,3)
    }
    private fun select(panel:LinearLayout,t:String,value:String,available:Boolean=true,fn:()->Unit){
        val line=row()
        line.put(text(t,15),1f)
        val pick=chip("$value   ▾",false,fn).apply{isEnabled=available;if(!available)alpha=.6f;contentDescription="$t，$value"}
        line.put(pick,1.4f,8)
        panel.add(line,6)
    }
    internal fun message(t:String,m:String){DeskSheet(this,t).detail(m).show()}
    internal fun confirm(t:String,m:String,action:()->Unit){
        DeskSheet(this,t).detail(m).applyButton("确认"){action();true}.show()
    }
    internal fun choose(t:String,options:Map<String,String>,current:String,select:(String)->Unit){
        DeskSheet(this,t).choices(options,current,choose=select).show()
    }
    internal fun edit(t:String,old:String,type:Int,submit:(String)->String?){
        val field=input(t,type).apply{setText(old);selectAll()}
        val d=DeskSheet(this,t).content(col(12).apply{add(field)}).applyButton("应用"){
            val err=submit(field.text.toString().let{if(type and InputType.TYPE_TEXT_VARIATION_PASSWORD!=0)it else it.trim()})
            if(err!=null)field.error=err
            err==null
        }
        d.show()
        field.requestFocus()
    }
    private fun resolution(panel:LinearLayout){
        val size=store.size
        val mode=store.preset
        fun label(v:String)=if(v==PreferenceConfiguration.RES_NATIVE)"跟随显示器" else v.replace("x"," × ")
        select(panel,"分辨率",label(mode)){
            val choices=store.modes.associateWith{v->
                label(v)+(ResolutionValidator.parseResolution(v)?.let{"    "+ratioText(it.width,it.height)}?:"")+
                    if(v==PreferenceConfiguration.RES_NATIVE)store.native?.let{"   ${it.first} × ${it.second}"}.orEmpty() else if(store.capability.supportsResolution(v))"" else "  ·  超出建议范围"
            }
            choose("选择分辨率",choices,mode){draftBase=null;store.setDisplay(it);refresh()}
        }
        val line=row()
        if(draftBase!=mode){
            draftBase=mode;draftW=size?.width?.toString();draftH=size?.height?.toString()
        }
        fun field(name:String,raw:String?,save:(String)->Unit)=input(name).apply{
            setText(raw);setSelectAllOnFocus(true)
            addTextChangedListener(object:TextWatcher{
                override fun afterTextChanged(s:Editable?){save(s.toString())}
                override fun beforeTextChanged(s:CharSequence?,a:Int,b:Int,c:Int){}
                override fun onTextChanged(s:CharSequence?,a:Int,b:Int,c:Int){}
            })
        }
        val w=field("宽度",draftW){draftW=it}
        val h=field("高度",draftH){draftH=it}
        line.put(w,1f);line.put(text("×"),gap=8);line.put(h,1f,8)
        line.put(chip("应用",true){
            val error=store.custom(w.text.toString().toIntOrNull(),h.text.toString().toIntOrNull())
            if(error==null){draftBase=null;hideKeyboard();refresh()} else{
                val width=error.field==ResolutionField.WIDTH
                val field=if(width)w else h
                field.requestFocus();field.error=if(width)"宽度须为 320–7680 的偶数" else "高度须为 240–4320 的偶数"
            }
        },gap=8)
        panel.add(line,10)
        val tools=row()
        tools.put(text("比例    "+(size?.let{ratioText(it.width,it.height)}?:"—"),14,muted),1f)
        tools.put(chip("管理自定义尺寸"){manageSizes()})
        panel.add(tools,8)
    }
    private fun manageSizes(){
        val items=store.loadSizes()
        if(items.isEmpty()){message("自定义尺寸","在宽高输入框中填写尺寸并应用即可保存。");return}
        val flags=BooleanArray(items.size){true}
        DeskSheet(this,"保留勾选的尺寸").checks(items.map{it.toString()},flags){keep->
            store.saveSizes(items.filterIndexed{i,_->keep[i]});refresh()
        }.show()
    }
    private fun frames(panel:LinearLayout){
        val rates=store.rates
        val max=store.capability.maxRefreshRate.roundToInt()
        select(panel,"帧率","${store.fps} fps"){
            choose("帧率  ·  显示器最高 $max Hz",rates.associateWith{it+" fps"+if(store.capability.exceedsRefreshRate(it))"  ·  高于屏幕刷新率" else ""},store.fps){
                store.setDisplay(rate=it);refresh()
            }
        }
        val line=row()
        line.put(chip("自定义帧率"){
            edit("自定义帧率 (fps)",store.fps,InputType.TYPE_CLASS_NUMBER){v->
                val rate=v.toIntOrNull()
                if(rate==null||rate<=0)"请输入正整数" else {store.setDisplay(rate=rate.toString());refresh();null}
            }
        },1f)
        line.put(chip("常用帧率"){
            val saved=store.favorites()?:rates.toSet()
            val flags=BooleanArray(rates.size){rates[it] in saved}
            DeskSheet(this,"常用帧率").checks(rates.map{it+" fps"},flags){keep->
                val chosen=rates.filterIndexed{i,_->keep[i]}.toSet()
                store.saveFavorites(chosen.takeIf{it.isNotEmpty()&&it.size<rates.size});refresh()
            }.show()
        },1f,8)
        panel.add(line,9)
        if(store.capability.exceedsRefreshRate(store.fps))panel.label("目标帧率高于屏幕最高 $max Hz",13,muted,gap=4)
    }
    private fun mb(n:Int)=BigDecimal.valueOf(n.toLong(),3).stripTrailingZeros().toPlainString()
    private fun slider(panel:LinearLayout,t:String,current:Int,min:Int,max:Int,step:Int,unit:String,available:Boolean=true,rate:Boolean=false,divisor:Int=if(rate)1000 else 1,keyStep:Int=0,accept:(Int)->Unit){
        fun format(n:Int)=DeskQuality.format(n,divisor)
        val line=row()
        line.put(text(t,15),1f)
        val value=chip(format(current)+" "+unit){
            edit("$t  ·  ${format(min)}–${format(max)} $unit",format(current),
                InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_FLAG_DECIMAL or InputType.TYPE_NUMBER_FLAG_SIGNED){v->
                val increment=if(rate)1 else step
                val n=DeskQuality.parse(v,divisor,min,max,increment)
                if(n==null)"请输入范围内的有效值，步长 "+format(increment)
                else {accept(n);null}
            }
        }.apply{isEnabled=available;contentDescription="输入$t"}
        line.put(value,gap=6);panel.add(line,6)
        val ticks=if(rate)DeskQuality.lastTick else (max-min)/step
        fun decode(n:Int)=if(rate)DeskQuality.fromTick(n) else min+n*step
        val bar=SeekBar(this).apply{
            contentDescription=t;isEnabled=available;this.max=ticks
            progress=if(rate)DeskQuality.toTick(current) else ((current-min).toDouble()/step).roundToInt()
            keyProgressIncrement=if(rate)1 else maxOf(1,keyStep/step)
            minimumHeight=px(36)
            progressTintList=android.content.res.ColorStateList.valueOf(Color.parseColor(blue))
            thumbTintList=progressTintList
        }
        bar.setOnSeekBarChangeListener(object:SeekBar.OnSeekBarChangeListener{
            private var dragging=false
            override fun onStartTrackingTouch(v:SeekBar){dragging=true}
            override fun onStopTrackingTouch(v:SeekBar){dragging=false;accept(decode(v.progress))}
            override fun onProgressChanged(v:SeekBar,n:Int,user:Boolean){
                if(!user)return
                value.text=format(decode(n))+" "+unit
                if(!dragging)accept(decode(n))
            }
        })
        panel.add(bar,2)
    }
    private fun bandwidth(panel:LinearLayout){
        val cfg=store.config
        val p=deskParameters.getValue("seekbar_bitrate_kbps")
        slider(panel,if(cfg.enableAdaptiveBitrate)"基准码率" else "码率",cfg.bitrate,p.min,p.max,p.step,"Mbps",rate=true){store.rate(it);refresh()}
        panel.label("0.5 – 800 Mbps    ·    点数值可精确输入",13,muted)
        toggle(panel,"随分辨率和帧率推荐",store.recommended){store.useRecommended(it);refresh()}
        toggle(panel,"计费网络单独设置",store.metered){store.setMetered(it);refresh()}
        if(store.metered)slider(panel,"计费码率",store.meteredRate,p.min,p.max,p.step,"Mbps",rate=true){store.rate(it,true);refresh()}
        if(cfg.enableAdaptiveBitrate)store.range.let{panel.label("动态范围    ${mb(it.first)} – ${mb(it.last)} Mbps",13,blue,gap=6)}
    }
    private val consent=mapOf(
        "checkbox_enable_mic" to "允许在授权后向连接的电脑回传麦克风音频？",
        "checkbox_clipboard_sync_text" to "允许会话期间与已配对电脑双向同步剪贴板文字？",
        "checkbox_clipboard_sync_image" to "允许会话期间与已配对电脑双向同步剪贴板图片？",
        "checkbox_enable_analytics" to "允许发送运行分析数据？",
        "checkbox_config_sync_background_sync" to "允许在已授权目录中后台同步设置？"
    )
}
