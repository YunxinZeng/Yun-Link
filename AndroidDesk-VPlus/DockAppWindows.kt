// SPDX-License-Identifier: GPL-3.0-only
@file:Suppress("DEPRECATION")
package com.limelight

import android.content.Context
import android.content.Intent
import android.content.pm.ActivityInfo
import android.graphics.*
import android.graphics.drawable.*
import android.os.Build
import android.text.TextUtils
import android.view.*
import android.widget.*
import kotlin.math.roundToInt

internal data class DockTask(
    val title:String, val icon:View, val minimized:Boolean, val bitmap:Bitmap?, val poster:View,
    val select:()->Unit,val close:()->Unit
)

/** The desktop owns the taskbar and all frames. Each app renders directly into
 * its own TextureView. No screenshot capture, projection permission or mirror. */
internal class DockAppWindows(
    ctx:Context, private val host:DockDesktop,
    private val changed:()->Unit
):FrameLayout(ctx) {
    private val frames=mutableListOf<Frame>()
    private var current:Frame?=null
    private val density=resources.displayMetrics.density
    private val caption=d(41)
    private val rim=d(5)
    private fun d(n:Int)=(density*n).roundToInt()
    private fun box(fill:Int,r:Int=10)=GradientDrawable().apply{setColor(fill);cornerRadius=d(r).toFloat()}
    private val listener:()->Unit={
        if(!DockLink.ready) {
            val lost=frames.filter{it.request!=null}
            lost.forEach{destroy(it)}
            if(lost.isNotEmpty())say("外屏控制已停止，应用窗口已断开")
        }
    }
    val displayId get()=current?.remote?.idOnAndroid ?: 0
    val hasApps get()=frames.any{it.request!=null}
    val count get()=frames.size
    fun hasTool(page:DockPage)=frames.any{it.page===page}
    val active get()=current!=null
    private fun say(t:String)=Toast.makeText(host,t,Toast.LENGTH_SHORT).show()
    init {clipChildren=false;clipToPadding=false;isMotionEventSplittingEnabled=false}
    private val hidden=mutableListOf<Frame>()
    fun clientBounds(x:Float,y:Float):RectF? {
        for(i in childCount-1 downTo 0){
            val f=getChildAt(i) as Frame
            if(f.minimized || x<f.left || x>=f.right || y<f.top || y>=f.bottom)continue
            val client=f.remote ?:return null
            if(client.idOnAndroid<=0)return null
            val left=f.x+f.client.x
            val top=f.y+f.client.y
            val r=RectF(left,top,left+client.width,top+client.height)
            if(!r.contains(x,y))return null
            // Bring the window under the pointer forward before generating
            // either finger. Both contacts must hit the same child surface.
            front(f)
            if(!f.fullSize && r.height()>d(55))r.bottom-=d(21)
            return r
        }
        return null
    }
    fun tasks():List<DockTask> = (childCount-1 downTo 0).map { i->
        val f=getChildAt(i) as Frame
        // Task previews stay in memory only for this task view. Never save or
        // transmit app contents. No preview for hidden or unavailable textures.
        val b=f.remote?.takeIf{!f.minimized && it.isAvailable && it.width>0 && it.height>0}?.let{
            val scale=minOf(1f,512f/it.width,300f/it.height)
            runCatching{it.getBitmap(maxOf(1,(it.width*scale).roundToInt()),maxOf(1,(it.height*scale).roundToInt()))}.getOrNull()
        }
        DockTask(f.title,f.iconView(),f.minimized,b,f.iconView(),{front(f)},{f.close()})
    }
    fun hideAll(){
        hidden.clear()
        for(i in 0 until childCount) {
            val f=getChildAt(i) as Frame
            if(!f.minimized) {
                hidden.add(f);f.minimized=true;f.visibility=INVISIBLE;f.style(false)
            }
        }
        current=null
        changed()
    }
    fun restoreAll(){
        val batch=hidden.toList()
        hidden.clear()
        batch.filter{it in frames}.forEach{front(it)}
    }
    private fun sendBack(id:Int) {
        // A two-argument KeyEvent has a zero timestamp. InputDispatcher
        // rejects such synthetic events as stale when crossing displays.
        val now=android.os.SystemClock.uptimeMillis()
        for(action in 0..1)DockLink.key(host,id,KeyEvent(now,android.os.SystemClock.uptimeMillis(),
            action,KeyEvent.KEYCODE_BACK,0,0,KeyCharacterMap.VIRTUAL_KEYBOARD,0,0,InputDevice.SOURCE_KEYBOARD))
    }
    fun backToApp():Boolean {
        val f=current?:return false
        if(f.page!=null)f.page.onBackPressed()
        else {
            val id=displayId
            if(id>0)sendBack(id)
        }
        return true
    }
    override fun onAttachedToWindow(){super.onAttachedToWindow();DockLink.listen(listener)}
    override fun onDetachedFromWindow(){
        DockLink.remove(listener)
        super.onDetachedFromWindow()
    }

    fun open(request:Intent):Boolean {
        val info=runCatching{request.resolveActivityInfo(host.packageManager,0)}.getOrNull()?:return false
        if(!info.enabled || !info.exported || info.packageName==context.packageName)return false
        val pm=host.packageManager
        if(request.action==Intent.ACTION_MAIN)frames.lastOrNull { it.request?.component==request.component }?.let {
            front(it)
            it.remote?.relaunch()
            return true
        }
        val portrait=info.screenOrientation in listOf(ActivityInfo.SCREEN_ORIENTATION_PORTRAIT,
            ActivityInfo.SCREEN_ORIENTATION_SENSOR_PORTRAIT,ActivityInfo.SCREEN_ORIENTATION_USER_PORTRAIT,
            ActivityInfo.SCREEN_ORIENTATION_REVERSE_PORTRAIT) || info.packageName=="com.xunmeng.pinduoduo"
        val icon=runCatching {info.loadIcon(pm)}.getOrNull()
        val title=runCatching {info.loadLabel(pm).toString()}.getOrDefault(info.packageName)
        addFrame(Frame(title,icon,portrait,Intent(request)))
        return true
    }
    fun tool(page:DockPage,view:View,title:String,mark:String) {
        val existing=frames.firstOrNull{it.page===page}
        if(existing!=null) {
            if(existing.client.getChildAt(0)!==view){
                existing.client.removeAllViews()
                existing.client.addView(view,LayoutParams(-1,-1))
            }
            return
        }
        (view.parent as? ViewGroup)?.removeView(view)
        addFrame(Frame(title,null,false,null,page,mark).apply{client.addView(view,LayoutParams(-1,-1))})
    }
    fun forget(page:DockPage){frames.firstOrNull{it.page===page}?.let{destroy(it)}}
    private fun addFrame(frame:Frame) {
        if(frame.request!=null && current?.page is DockApps)minimizeActive()
        frames.add(frame)
        addView(frame,LayoutParams(1,1))
        if(width>0 && height>0)frame.fit()
        front(frame)
    }
    private fun front(frame:Frame) {
        if(frame !in frames)return
        hidden.remove(frame)
        frame.alpha=1f
        frame.minimized=false
        frame.visibility=VISIBLE
        if(current===frame)return
        val previous=current
        current=frame
        frame.bringToFront()
        previous?.style(false)
        frame.style(true)
        changed()
    }
    private fun next() {
        current=null
        for(i in childCount-1 downTo 0){
            val f=getChildAt(i) as Frame
            if(!f.minimized){front(f);return}
        }
        changed()
    }
    fun minimizeActive():Boolean {
        val f=current?:return false
        f.minimized=true
        // Keep the texture attached while the application is minimized.
        f.visibility=INVISIBLE
        next()
        return true
    }
    private fun destroy(frame:Frame) {
        if(!frames.remove(frame))return
        hidden.remove(frame)
        frame.remote?.dispose()
        removeView(frame)
        if(current===frame)next() else changed()
    }
    fun dispose(){
        frames.toList().forEach{destroy(it)}
    }
    fun taskIcons(pins:List<View>):List<View> {
        val rest=mutableListOf<View>()
        for(f in frames){
            val pin=pins.filterIsInstance<FrameLayout>().firstOrNull{
                f.request?.action==Intent.ACTION_MAIN && it.tag==f.request.component
            }
            val button=pin?:FrameLayout(context).also{rest.add(it)}
            button.apply{
            if(pin==null)addView(f.iconView(),LayoutParams(d(28),d(28),Gravity.CENTER))
            val selected=current===f
            addView(View(context).apply{background=box(if(selected)0xFF086AE5.toInt() else 0xFF8396AE.toInt(),2)},
                LayoutParams(d(if(selected)23 else 10),d(3),Gravity.CENTER_HORIZONTAL or Gravity.BOTTOM))
            background=box(if(selected)0xEDFFFFFF.toInt() else 0x62FFFFFF,9)
            contentDescription=f.title
            if(Build.VERSION.SDK_INT>=26)tooltipText=f.title
            isFocusable=true
            setOnClickListener{if(current===f)minimizeActive() else front(f)}
            }
        }
        return rest
    }
    fun key(e:KeyEvent):Boolean {
        val f=current ?: return false
        if(e.isAltPressed && e.keyCode==KeyEvent.KEYCODE_F4) {
            if(e.action==KeyEvent.ACTION_UP)f.close()
            return true
        }
        if(e.keyCode==KeyEvent.KEYCODE_F11) {
            if(e.action==KeyEvent.ACTION_DOWN && e.repeatCount==0)f.toggle()
            return true
        }
        if(e.keyCode==KeyEvent.KEYCODE_MENU || e.isCtrlPressed && e.keyCode==KeyEvent.KEYCODE_ESCAPE)return false
        val id=displayId
        if(id<=0)return false
        val k=KeyEvent(e.downTime,e.eventTime,e.action,e.keyCode,e.repeatCount,e.metaState,
            KeyCharacterMap.VIRTUAL_KEYBOARD,e.scanCode,e.flags,InputDevice.SOURCE_KEYBOARD)
        DockLink.key(host,id,k)
        return true
    }
    override fun onSizeChanged(w:Int,h:Int,ow:Int,oh:Int){
        if(w>0 && h>0)frames.forEach{it.fit()}
    }
    private inner class Frame(
        val title:String,private val icon:Drawable?,private val portrait:Boolean,
        val request:Intent?,val page:DockPage?=null,private val mark:String="apps"
    ):FrameLayout(this@DockAppWindows.context) {
        // Tools are built with the tablet's density. Measure them at desktop
        // density too, so a 720p PC window is as usable as a physical monitor.
        val client=object:FrameLayout(context){
            override fun onMeasure(ws:Int,hs:Int) {
                if(page==null || childCount==0 || page is DockLinux || page is DockGuest) {
                    super.onMeasure(ws,hs);return
                }
                val w=MeasureSpec.getSize(ws)
                val h=MeasureSpec.getSize(hs)
                val child=getChildAt(0)
                val scale=(density/child.resources.displayMetrics.density).coerceIn(.38f,1f)
                child.pivotX=0f;child.pivotY=0f
                child.scaleX=scale;child.scaleY=scale
                child.measure(MeasureSpec.makeMeasureSpec(kotlin.math.ceil(w/scale).toInt(),MeasureSpec.EXACTLY),
                    MeasureSpec.makeMeasureSpec(kotlin.math.ceil(h/scale).toInt(),MeasureSpec.EXACTLY))
                setMeasuredDimension(w,h)
            }
        }
        private val bar=LinearLayout(context).apply{gravity=Gravity.CENTER_VERTICAL}
        private val zoom=FrameLayout(context)
        private var rect=Rect()
        private var maxed=false
        val fullSize get()=maxed
        private var dragMode=0
        private var sx=0f
        private var sy=0f
        private val start=Rect()
        var minimized=false
        val remote=if(request==null)null else Client(this,request)
        fun iconView():View = if(icon==null)WorkspaceMark(context,mark) else
            ImageView(context).apply{setImageDrawable(icon.constantState?.newDrawable()?:icon)}
        init {
            isClickable=true
            isMotionEventSplittingEnabled=false
            client.isMotionEventSplittingEnabled=false
            background=box(0xFFF3F7FE.toInt(),11)
            clipToOutline=true
            val left=FrameLayout(context)
            left.addView(iconView(),LayoutParams(d(22),d(22),Gravity.CENTER))
            bar.addView(left,LinearLayout.LayoutParams(d(42),-1))
            bar.addView(TextView(context).apply{
                text=title;textSize=14f;typeface=Typeface.create("sans-serif-medium",Typeface.NORMAL)
                setTextColor(0xFF102A4D.toInt());gravity=Gravity.CENTER_VERTICAL
                maxLines=1;ellipsize=TextUtils.TruncateAt.END
            },LinearLayout.LayoutParams(0,-1,1f))
            fun control(name:String,glyph:String,v:FrameLayout=FrameLayout(context),action:()->Unit){
                v.addView(WorkspaceMark(context,glyph),LayoutParams(d(17),d(17),Gravity.CENTER))
                v.contentDescription=name
                if(Build.VERSION.SDK_INT>=26)v.tooltipText=name
                v.background=StateListDrawable().apply{
                    val hover=if(glyph=="close")0xFFFFBDBE.toInt() else 0xFFBDD8FA.toInt()
                    for(state in intArrayOf(android.R.attr.state_pressed,android.R.attr.state_hovered,android.R.attr.state_focused))
                        addState(intArrayOf(state),box(hover,7))
                    addState(intArrayOf(),ColorDrawable(0))
                }
                v.isFocusable=true
                v.setOnClickListener{action()}
                bar.addView(v,LinearLayout.LayoutParams(d(43),d(33)))
            }
            if(remote!=null)control("上一步","back"){
                val id=remote.idOnAndroid
                if(id>0)sendBack(id)
            }
            control("最小化","min"){minimizeActive()}
            control("最大化","max",zoom){toggle()}
            control("关闭","close"){close()}
            bar.setPadding(0,0,d(4),0)
            addView(bar,LayoutParams(-1,caption).apply{topMargin=rim;leftMargin=rim;rightMargin=rim})
            client.setBackgroundColor(Color.WHITE)
            addView(client,LayoutParams(-1,-1).apply{setMargins(rim,rim+caption,rim,rim)})
            remote?.let{client.addView(it,LayoutParams(-1,-1))}
            addView(Grip(context),LayoutParams(d(19),d(19),Gravity.BOTTOM or Gravity.END))
        }
        override fun onResolvePointerIcon(e:MotionEvent,index:Int):PointerIcon? {
            if(Build.VERSION.SDK_INT>=24) {
                val type=when(edge(e.x,e.y)) {
                    1,2->PointerIcon.TYPE_HORIZONTAL_DOUBLE_ARROW
                    4,8->PointerIcon.TYPE_VERTICAL_DOUBLE_ARROW
                    5,10->PointerIcon.TYPE_TOP_LEFT_DIAGONAL_DOUBLE_ARROW
                    6,9->PointerIcon.TYPE_TOP_RIGHT_DIAGONAL_DOUBLE_ARROW
                    else->null
                }
                if(type!=null)return PointerIcon.getSystemIcon(context,type)
            }
            return super.onResolvePointerIcon(e,index)
        }
        fun close(){
            if(page!=null){if(page is DockLinux || page is DockGuest)page.onBackPressed() else page.finish();return}
            destroy(this)
        }
        fun style(selected:Boolean) {
            elevation=d(if(selected)16 else 5).toFloat()
            val tint=if(selected)0xFFE7F1FF.toInt() else 0xFFF2F5F9.toInt()
            background=box(tint,if(maxed)0 else 11)
            bar.setBackgroundColor(tint)
        }
        fun toggle() {
            maxed=!maxed
            zoom.removeAllViews()
            zoom.addView(WorkspaceMark(context,if(maxed)"restore" else "max"),LayoutParams(d(17),d(17),Gravity.CENTER))
            zoom.contentDescription=if(maxed)"还原窗口" else "最大化"
            if(Build.VERSION.SDK_INT>=26)zoom.tooltipText=zoom.contentDescription
            style(current===this)
            fit()
        }
        fun fit(){
            val w=this@DockAppWindows.width
            val h=this@DockAppWindows.height
            if(w<1 || h<1)return
            if(rect.isEmpty) {
                val hh=minOf(h-d(42),d(if(portrait)890 else 728)).coerceAtLeast(1)
                val ww=if(portrait) minOf(d(505),(hh*.62f).roundToInt()) else minOf((w*.79f).roundToInt(),d(1100))
                val step=d(24)*(frames.indexOf(this).coerceAtLeast(0)%5)
                rect.set(0,0,ww,hh)
                rect.offsetTo((w-ww)/2+step,(h-hh)/2+step)
            }
            val rw=rect.width().coerceIn(minOf(w,d(294)),w)
            val rh=rect.height().coerceIn(minOf(h,d(204)),h)
            val x=rect.left.coerceIn(0,w-rw)
            val y=rect.top.coerceIn(0,h-rh)
            rect.set(x,y,x+rw,y+rh)
            layoutParams=if(maxed)LayoutParams(w,h) else LayoutParams(rw,rh).apply{leftMargin=x;topMargin=y}
        }
        private fun edge(x:Float,y:Float):Int {
            if(maxed)return 0
            if(x>=width-d(23) && y>=height-d(23))return 10
            val dx=when{ x<rim->1;x>=width-rim->2;else->0 }
            val dy=when{ y<rim->4;y>=height-rim->8;else->0 }
            return dx or dy
        }
        private var previousTap=0L
        override fun dispatchTouchEvent(e:MotionEvent):Boolean {
            if(e.actionMasked==MotionEvent.ACTION_DOWN){
                front(this)
                val area=edge(e.x,e.y)
                val buttons=d(if(remote!=null)172 else 129)
                dragMode=if(area!=0)area else if(e.y<caption+rim && e.x<width-rim-buttons-d(5))16 else 0
                if(dragMode!=0){
                    sx=e.x+left;sy=e.y+top;start.set(rect)
                    if(dragMode==16 && e.eventTime-previousTap<ViewConfiguration.getDoubleTapTimeout()){
                        toggle();previousTap=0;dragMode=32
                    }
                }
            }
            if(dragMode==0)return super.dispatchTouchEvent(e)
            val dx=(e.x+left-sx).roundToInt()
            val dy=(e.y+top-sy).roundToInt()
            when(e.actionMasked){
                MotionEvent.ACTION_MOVE->if(!maxed && dragMode!=32) {
                    val w=this@DockAppWindows.width
                    val h=this@DockAppWindows.height
                    val mw=minOf(w,d(294))
                    val mh=minOf(h,d(204))
                    rect.set(start)
                    if(dragMode==16)rect.offset(dx,dy)
                    else {
                        if(dragMode and 1!=0)rect.left=(start.left+dx).coerceIn(0,maxOf(0,start.right-mw))
                        if(dragMode and 2!=0)rect.right=(start.right+dx).coerceIn(minOf(start.left+mw,w),w)
                        if(dragMode and 4!=0)rect.top=(start.top+dy).coerceIn(0,maxOf(0,start.bottom-mh))
                        if(dragMode and 8!=0)rect.bottom=(start.bottom+dy).coerceIn(minOf(start.top+mh,h),h)
                    }
                    fit()
                }
                MotionEvent.ACTION_UP,MotionEvent.ACTION_CANCEL->{
                    previousTap=if(dragMode==16 && kotlin.math.abs(dx)+kotlin.math.abs(dy)<d(5) &&
                        e.actionMasked==MotionEvent.ACTION_UP)e.eventTime else 0
                    dragMode=0
                }
            }
            return true
        }
    }
    private class Grip(ctx:Context):View(ctx){
        private val p=Paint(Paint.ANTI_ALIAS_FLAG).apply{color=0xFF6993B5.toInt();strokeWidth=resources.displayMetrics.density*1.7f;strokeCap=Paint.Cap.ROUND}
        override fun onDraw(c:Canvas) {
            for(s in listOf(.32f,.58f))c.drawLine(width*s,height*.85f,width*.85f,height*s,p)
        }
    }
    private inner class Client(val frame:Frame, val request:Intent):TextureView(this@DockAppWindows.context), TextureView.SurfaceTextureListener {
        var idOnAndroid=0
            private set
        private var sourceW=1
        private var sourceH=1
        private var generation=0
        private var disposed=false
        private var inFlight=false
        private var touchStart=0L
        private val resize=Runnable { updateSize() }
        init {
            isOpaque=true
            surfaceTextureListener=this
            isClickable=true
        }
        private fun dpi(w:Int,h:Int)=((160*density).roundToInt().coerceIn(160,320))
            .coerceAtMost((minOf(w,h)*160/350).coerceAtLeast(120))
        override fun onSurfaceTextureAvailable(surface:SurfaceTexture,w:Int,h:Int){
            if(disposed || w<1 || h<1)return
            val n=++generation
            surface.setDefaultBufferSize(w,h)
            DockLink.openWindow(Surface(surface),w,h,dpi(w,h)){id->
                if(n!=generation || disposed || !isAttachedToWindow) {
                    DockLink.closeWindow(id);return@openWindow
                }
                if(id<=0){
                    say("系统未能创建独立窗口，请检查外屏控制权限")
                    destroy(frame)
                    return@openWindow
                }
                idOnAndroid=id
                sourceW=w;sourceH=h
                changed()
                relaunch()
                updateSize()
            }
        }
        fun relaunch(attempt:Int=0) {
            if(disposed || idOnAndroid<=0)return
            val display=host.displayManager().getDisplay(idOnAndroid)
            if(display==null || !display.isValid || display.state!=Display.STATE_ON){
                if(attempt<25)postDelayed({relaunch(attempt+1)},70)
                else if(!disposed){say("应用屏幕启动超时，未改投其他屏幕");destroy(frame)}
                return
            }
            if(!host.launchInWindow(request,display))destroy(frame)
        }
        private fun updateSize() {
            if(disposed || idOnAndroid<=0 || inFlight || !isAvailable)return
            val w=width;val h=height
            if(w<=0 || h<=0 || w==sourceW && h==sourceH)return
            inFlight=true
            val n=generation
            surfaceTexture?.setDefaultBufferSize(w,h)
            DockLink.resizeWindow(idOnAndroid,w,h,dpi(w,h)){ok->
                if(n!=generation || disposed)return@resizeWindow
                inFlight=false
                if(ok) {
                    sourceW=w;sourceH=h
                    if(w!=width || h!=height)postDelayed(resize,100)
                } else say("应用未接受新的窗口尺寸")
            }
        }
        override fun onSurfaceTextureSizeChanged(surface:SurfaceTexture,w:Int,h:Int){
            removeCallbacks(resize)
            postDelayed(resize,115)
        }
        override fun onSurfaceTextureUpdated(surface:SurfaceTexture){}
        override fun onSurfaceTextureDestroyed(surface:SurfaceTexture):Boolean {
            release()
            return true
        }
        private fun release() {
            ++generation
            removeCallbacks(resize)
            DockLink.closeWindow(idOnAndroid)
            idOnAndroid=0
            inFlight=false
        }
        fun dispose(){ disposed=true;release() }
        private fun forward(e:MotionEvent,wheel:Boolean):Boolean {
            if(disposed || idOnAndroid<=0 || width<1 || height<1)return true
            val a=e.actionMasked
            if(!wheel && a!=MotionEvent.ACTION_DOWN && a!=MotionEvent.ACTION_UP &&
                a!=MotionEvent.ACTION_POINTER_DOWN && a!=MotionEvent.ACTION_POINTER_UP &&
                a!=MotionEvent.ACTION_MOVE && a!=MotionEvent.ACTION_CANCEL)return true
            if(a==MotionEvent.ACTION_DOWN)touchStart=e.downTime
            if(!wheel && touchStart==0L)return true
            val mouse=wheel || e.isFromSource(InputDevice.SOURCE_MOUSE)
            val n=e.pointerCount
            val pp=Array(n){i->MotionEvent.PointerProperties().apply {
                id=e.getPointerId(i)
                toolType=if(mouse)MotionEvent.TOOL_TYPE_MOUSE else MotionEvent.TOOL_TYPE_FINGER
            }}
            val coords=Array(n){i->MotionEvent.PointerCoords().apply {
                e.getPointerCoords(i,this)
                x=(e.getX(i)*sourceW/width).coerceIn(0f,(sourceW-1).toFloat())
                y=(e.getY(i)*sourceH/height).coerceIn(0f,(sourceH-1).toFloat())
                if(!mouse && a!=MotionEvent.ACTION_UP && a!=MotionEvent.ACTION_CANCEL && a!=MotionEvent.ACTION_POINTER_UP)
                    pressure=pressure.coerceAtLeast(0.01f)
            }}
            val mapped=MotionEvent.obtain(if(wheel)e.eventTime else touchStart,e.eventTime,e.action,n,pp,coords,
                e.metaState,e.buttonState,1f,1f,0,0,if(mouse)InputDevice.SOURCE_MOUSE else InputDevice.SOURCE_TOUCHSCREEN,0)
            try {DockLink.touch(host,idOnAndroid,mapped)}finally{mapped.recycle()}
            if(a==MotionEvent.ACTION_UP || a==MotionEvent.ACTION_CANCEL)touchStart=0L
            return true
        }
        override fun onTouchEvent(event:MotionEvent)=forward(event,false)
        override fun onGenericMotionEvent(event:MotionEvent):Boolean =
            if(event.actionMasked==MotionEvent.ACTION_SCROLL)forward(event,true) else super.onGenericMotionEvent(event)
    }
}
