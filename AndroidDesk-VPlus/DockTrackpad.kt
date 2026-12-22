// SPDX-License-Identifier: GPL-3.0-only
@file:Suppress("DEPRECATION")
package com.limelight

import android.os.Build
import android.os.SystemClock
import android.view.*
import android.widget.FrameLayout
import android.widget.Toast
import com.limelight.binding.input.touch.LocalCursorRenderer
import java.util.ArrayDeque
import kotlin.math.hypot

/** One touch stream per destination. The user's pointer stays fixed while scrolling. */
internal class DockTrackpad(
    private val host: DockPage,
    private val goHome: () -> Unit,
    private val tools: () -> Boolean
) : FrameLayout(host) {
    private val receiver=if(Build.VERSION.SDK_INT>=35)DockPadSurface(this,host.windowManager) else null
    private var listening=true
    private val syncInput=Runnable{if(listening && isAttachedToWindow)receiver?.sync()}
    fun acceptGestures(enabled:Boolean){
        listening=enabled
        removeCallbacks(syncInput)
        if(enabled)post(syncInput) else {receiver?.clear();cancel()}
    }
    override fun onLayout(changed:Boolean,l:Int,t:Int,r:Int,b:Int) {
        super.onLayout(changed,l,t,r,b)
        if(listening && changed){removeCallbacks(syncInput);post(syncInput)}
    }
    private val pointer = DockPointer(host)
    private var cursor: LocalCursorRenderer? = null
    private val config = ViewConfiguration.get(context)
    private val slop = config.scaledTouchSlop.toFloat()
    private val legacyFactor = resources.displayMetrics.density * 48f
    private val gesture = DockPadGesture(slop,
        if (Build.VERSION.SDK_INT >= 26) config.scaledHorizontalScrollFactor else legacyFactor,
        if (Build.VERSION.SDK_INT >= 26) config.scaledVerticalScrollFactor else legacyFactor)
    private var downX = 0f
    private var downY = 0f
    private var x0 = 0f
    private var y0 = 0f
    private var count = 0
    private var moved = false
    private var direct = false
    private var gain = 1f
    private var firstId = -1
    private var secondId = -1
    private var secondX = 0f
    private var secondY = 0f
    private var thirdId = -1
    private var thirdX = 0f
    private var thirdY = 0f
    private var wheelTime = 0L
    private var pinch: Pinch? = null
    private data class Pinch(val target: Contact, val mapping: DockPinchGeometry, var coords: FloatArray)

    private data class Contact(
        val view: View?, val display: Display?, val x: Float, val y: Float,
        val width: Int, val height: Int, val downAt: Long = 0, val secondary: Boolean = false
    )
    private var press: Contact? = null
    private var click: Contact? = null
    private val taps = ArrayDeque<Contact>()
    private val releaseClick = Runnable { endClick(MotionEvent.ACTION_UP); pumpClicks() }
    private val hold = Runnable {
        if (count == 1 && !moved && press == null && startPress() && !direct) {
            performHapticFeedback(HapticFeedbackConstants.LONG_PRESS)
        }
    }

    init {
        contentDescription = "触控区，轻点选择，长按拖动，双指滑动滚动，双指捏合缩放，双指轻点右键，三指上滑显示运行中应用，三指轻点返回"
        background = shell("#121C24", 26)
        clipToOutline = true
        addView(DockFinish(host, true), LayoutParams(-1, -1))
        addView(pointer, LayoutParams(d(32), d(32)))
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        cancel()
        if (w < 1 || h < 1) return
        cursor?.setViewDimensions(w, h) ?: run { cursor = LocalCursorRenderer(null, w, h) }
        host.padPosition?.let { place(it.x * (w - 1), it.y * (h - 1)) }
        drawPosition(false)
    }

    private fun drawPosition(external: Boolean = true) {
        val pos = cursor?.getCursorAbsolutePosition() ?: return
        pointer.translationX = pos[0].coerceAtMost((width - d(11)).toFloat())
        pointer.translationY = pos[1].coerceAtMost((height - d(11)).toFloat())
        if (external) {
            val unitX=pos[0] / maxOf(1, width - 1)
            val unitY=pos[1] / maxOf(1, height - 1)
            host.padPosition=(host.padPosition ?: android.graphics.PointF()).apply{set(unitX,unitY)}
            host.cursor(unitX,unitY,true)
        }
    }

    private fun place(x: Float, y: Float) {
        val pos = cursor?.getCursorAbsolutePosition() ?: return
        cursor?.updateCursorPosition(x - pos[0], y - pos[1])
    }

    private fun point(): Contact? {
        val v = host.inputTarget()
        val display = if (v == null && DockLink.ready) host.externalInput() else null
        val w = v?.width ?: display?.width ?: return null
        val h = v?.height ?: display?.height ?: return null
        if (w <= 0 || h <= 0) return null
        val p = cursor?.getCursorAbsolutePosition() ?: return null
        return Contact(v, display, p[0] * (w - 1) / maxOf(1, width - 1),
            p[1] * (h - 1) / maxOf(1, height - 1), w, h)
    }

    private fun current(c: Contact): Boolean {
        val v = c.view
        if (v != null) return host.inputTarget() === v && v.width == c.width && v.height == c.height
        val display = host.externalInput() ?: return false
        return DockLink.ready && display.displayId == c.display?.displayId &&
            display.width == c.width && display.height == c.height
    }

    // The short MotionEvent.obtain() overload leaves toolType UNKNOWN. Supply an
    // actual finger for taps/drags, and an Android mouse wheel for generic motion.
    private fun send(c: Contact, action: Int, horizontal: Float = 0f, vertical: Float = 0f) {
        val wheel = action == MotionEvent.ACTION_SCROLL
        val mouse = wheel || c.secondary
        val touching = action == MotionEvent.ACTION_DOWN || action == MotionEvent.ACTION_MOVE
        val props = MotionEvent.PointerProperties().apply {
            id = 0
            toolType = if (mouse) MotionEvent.TOOL_TYPE_MOUSE else MotionEvent.TOOL_TYPE_FINGER
        }
        val coords = MotionEvent.PointerCoords().apply {
            x = c.x
            y = c.y
            pressure = if (touching) 1f else 0f
            size = if (mouse) 0f else 1f
            if (wheel) {
                setAxisValue(MotionEvent.AXIS_HSCROLL, horizontal)
                setAxisValue(MotionEvent.AXIS_VSCROLL, vertical)
            }
        }
        val source = if (mouse) InputDevice.SOURCE_MOUSE else InputDevice.SOURCE_TOUCHSCREEN
        val buttons = if (c.secondary && touching) MotionEvent.BUTTON_SECONDARY else 0
        val e = MotionEvent.obtain(c.downAt, SystemClock.uptimeMillis(), action, 1, arrayOf(props),
            arrayOf(coords), 0, buttons, 1f, 1f, 0, 0, source, 0)
        try {
            if (c.view != null) {
                if (wheel) c.view.dispatchGenericMotionEvent(e) else c.view.dispatchTouchEvent(e)
            } else if (c.display?.isValid == true) DockLink.touch(host, c.display.displayId, e)
        } finally { e.recycle() }
    }

    // V+ RelativeTouchContext.pumpLeftClicks / startLeftSyntheticClick adapted
    // to Android DOWN/UP pairs. Do not move a queued click to a new screen.
    private fun pumpClicks() {
        if (click != null || press != null) return
        while (taps.isNotEmpty()) {
            val queued = taps.removeFirst()
            if (!current(queued)) continue
            if (queued.secondary && queued.view != null && host.padGestureBounds(queued.x, queued.y) == null) {
                host.padContextMenu(queued.x, queued.y)
                continue
            }
            val c = queued.copy(downAt = SystemClock.uptimeMillis())
            click = c
            send(c, MotionEvent.ACTION_DOWN)
            if (click === c) postDelayed(releaseClick, DockPadGesture.SYNTHETIC_CLICK_HOLD_MS)
            return
        }
    }

    private fun endClick(action: Int) {
        removeCallbacks(releaseClick)
        val c = click ?: return
        click = null
        send(c, if (current(c)) action else MotionEvent.ACTION_CANCEL)
    }

    private fun startPress(): Boolean {
        endClick(MotionEvent.ACTION_UP)
        val c = point()?.copy(downAt = SystemClock.uptimeMillis()) ?: return false
        press = c
        send(c, MotionEvent.ACTION_DOWN)
        return press === c
    }

    private fun movePress() {
        val c = press ?: return
        if (!current(c)) { cancel(); return }
        val next = point()?.copy(downAt = c.downAt) ?: return
        press = next
        send(next, MotionEvent.ACTION_MOVE)
    }

    private fun endPress(action: Int) {
        val c = press ?: return
        press = null
        // A short direct tap can end just as the deferred DOWN is dispatched.
        // Keep the click visible for the same minimum interval as relative taps.
        val remaining = c.downAt + DockPadGesture.SYNTHETIC_CLICK_HOLD_MS - SystemClock.uptimeMillis()
        if (action == MotionEvent.ACTION_UP && direct && !moved && remaining > 0 && current(c)) {
            click = c
            postDelayed(releaseClick, remaining)
        } else send(c, if (current(c)) action else MotionEvent.ACTION_CANCEL)
    }

    fun cancel() {
        removeCallbacks(hold)
        count = 0
        gesture.cancel()
        endPinch(cancelled = true)
        taps.clear()
        endClick(MotionEvent.ACTION_CANCEL)
        endPress(MotionEvent.ACTION_CANCEL)
        host.cursor(0f, 0f, false)
    }

    override fun onDetachedFromWindow() {
        acceptGestures(false)
        cursor?.destroy()
        cursor = null
        super.onDetachedFromWindow()
    }

    // As in V+ TouchInputHandler, IDs identify the contacts; their array
    // indices can change between frames. The app receives the real two-finger
    // sequence, never an artificial view scale or a Ctrl-wheel shortcut.
    private fun sendPinch(stream: Pinch, action: Int, ids: IntArray) {
        val props = Array(ids.size) { index ->
            MotionEvent.PointerProperties().apply {
                id = ids[index]
                toolType = MotionEvent.TOOL_TYPE_FINGER
            }
        }
        val masked = action and MotionEvent.ACTION_MASK
        val coords = Array(ids.size) { index ->
            MotionEvent.PointerCoords().apply {
                x = stream.coords[ids[index] * 2]
                y = stream.coords[ids[index] * 2 + 1]
                size = .04f
                pressure = when (masked) {
                    MotionEvent.ACTION_CANCEL, MotionEvent.ACTION_UP -> 0f
                    MotionEvent.ACTION_POINTER_UP -> if (index == action shr MotionEvent.ACTION_POINTER_INDEX_SHIFT) 0f else 1f
                    else -> 1f
                }
            }
        }
        val c = stream.target
        val event = MotionEvent.obtain(c.downAt, SystemClock.uptimeMillis(), action, ids.size,
            props, coords, 0, 0, 1f, 1f, 0, 0, InputDevice.SOURCE_TOUCHSCREEN, 0)
        try {
            if (c.view != null) c.view.dispatchTouchEvent(event)
            else if (c.display?.isValid == true) DockLink.touch(host, c.display.displayId, event)
        } finally { event.recycle() }
    }

    private fun updatePinch() {
        if (pinch == null) {
            endClick(MotionEvent.ACTION_UP)
            val hit = point() ?: return
            val area = if (hit.view == null) android.graphics.RectF(0f, 0f, hit.width.toFloat(), hit.height.toFloat())
                else host.padGestureBounds(hit.x, hit.y) ?: return
            if (!area.contains(hit.x, hit.y) || area.width() < 8f || area.height() < 8f) return
            val map = DockPinchGeometry(hit.x, hit.y, area.left + 2f, area.top + 2f, area.right - 2f, area.bottom - 2f,
                secondX - x0, secondY - y0, hit.view?.resources?.displayMetrics?.density ?: resources.displayMetrics.density)
            val stream = Pinch(hit.copy(downAt = SystemClock.uptimeMillis()), map, map.at(1f))
            pinch = stream
            sendPinch(stream, MotionEvent.ACTION_DOWN, intArrayOf(0))
            if (pinch !== stream) return
            sendPinch(stream, MotionEvent.ACTION_POINTER_DOWN or (1 shl MotionEvent.ACTION_POINTER_INDEX_SHIFT), intArrayOf(0,1))
        }
        val stream = pinch ?: return
        if (!current(stream.target)) { cancel(); return }
        stream.coords = stream.mapping.at(gesture.pinchScale)
        sendPinch(stream, MotionEvent.ACTION_MOVE, intArrayOf(0,1))
    }

    private fun endPinch(cancelled: Boolean, lifted: Int = 1) {
        val stream = pinch ?: return
        pinch = null
        if (cancelled || !current(stream.target)) {
            sendPinch(stream, MotionEvent.ACTION_CANCEL, intArrayOf(0,1))
        } else {
            sendPinch(stream, MotionEvent.ACTION_POINTER_UP or (lifted shl MotionEvent.ACTION_POINTER_INDEX_SHIFT), intArrayOf(0,1))
            sendPinch(stream, MotionEvent.ACTION_UP, intArrayOf(1 - lifted))
        }
    }

    private fun pairMove(e: MotionEvent) {
        if (!gesture.canScroll() || e.pointerCount != 2) return
        val i = e.findPointerIndex(firstId)
        val j = e.findPointerIndex(secondId)
        if (i < 0 || j < 0) { cancel(); return }
        for (k in 0 until e.historySize) {
            gesture.pointers(e.getHistoricalX(i, k), e.getHistoricalY(i, k),
                e.getHistoricalX(j, k), e.getHistoricalY(j, k))
        }
        gesture.pointers(e.getX(i), e.getY(i), e.getX(j), e.getY(j))
        if (gesture.isPinching) updatePinch()
        else gesture.drain { dx, dy ->
            point()?.let { send(it.copy(downAt = wheelTime), MotionEvent.ACTION_SCROLL, dx, dy) }
        }
    }

    private fun tripleMove(e: MotionEvent) {
        if (e.pointerCount != 3) return
        val i = e.findPointerIndex(firstId)
        val j = e.findPointerIndex(secondId)
        val k = e.findPointerIndex(thirdId)
        if (i < 0 || j < 0 || k < 0) { cancel(); return }
        gesture.three(e.getX(i)-x0, e.getY(i)-y0, e.getX(j)-secondX, e.getY(j)-secondY,
            e.getX(k)-thirdX, e.getY(k)-thirdY)
    }

    private fun click(secondary: Boolean) {
        val hit = point()
        if (hit == null) Toast.makeText(context, "请先启用外屏控制，或用实体外设。三指轻点返回", Toast.LENGTH_SHORT).show()
        else { taps.addLast(hit.copy(secondary = secondary)); pumpClicks() }
    }

    override fun onTouchEvent(e: MotionEvent): Boolean {
        if (Build.VERSION.SDK_INT >= 33 && e.flags and MotionEvent.FLAG_CANCELED != 0) {
            cancel()
            return true
        }
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                if (count != 0) cancel()
                gesture.begin(e.eventTime)
                count = 1
                moved = false
                firstId = e.getPointerId(0)
                direct = host.directMode
                gain = host.dockPrefs().getInt("padSpeed", 125) / 100f
                x0 = e.x; y0 = e.y; downX = x0; downY = y0
                if (direct) place(x0, y0)
                // Let a second contact choose scrolling before pressing the
                // destination. Direct dragging still starts at the original point.
                val wait = if (direct) ViewConfiguration.getTapTimeout() else ViewConfiguration.getLongPressTimeout()
                postDelayed(hold, wait.toLong())
                drawPosition()
            }
            MotionEvent.ACTION_POINTER_DOWN -> if (count != 0) {
                removeCallbacks(hold)
                if (press != null && !direct) gesture.moved()
                endPress(MotionEvent.ACTION_CANCEL)
                endPinch(cancelled = true)
                if (e.pointerCount == 2 && count <= 2) {
                    val j = e.actionIndex
                    val i = 1 - j
                    firstId = e.getPointerId(i)
                    secondId = e.getPointerId(j)
                    x0 = e.getX(i); y0 = e.getY(i)
                    secondX = e.getX(j); secondY = e.getY(j)
                    wheelTime = e.eventTime
                    gesture.pair(x0, y0, secondX, secondY, width.toFloat())
                } else {
                    if (e.pointerCount == 3) {
                        val i = e.findPointerIndex(firstId)
                        val j = e.findPointerIndex(secondId)
                        if (i < 0 || j < 0) { cancel(); return true }
                        x0 = e.getX(i); y0 = e.getY(i)
                        secondX = e.getX(j); secondY = e.getY(j)
                        thirdId = e.getPointerId(e.actionIndex)
                        thirdX = e.getX(e.actionIndex)
                        thirdY = e.getY(e.actionIndex)
                    }
                    gesture.add(e.pointerCount)
                }
                count = maxOf(count, e.pointerCount)
            }
            MotionEvent.ACTION_MOVE -> if (count == 1 && e.pointerCount == 1) {
                if (hypot(e.x - downX, e.y - downY) > slop) {
                    moved = true
                    gesture.moved()
                    removeCallbacks(hold)
                }
                if (direct) {
                    if (moved && press == null) startPress()
                    if (moved || press != null) place(e.x, e.y)
                } else if (moved || press != null) cursor?.updateCursorPosition((e.x - x0) * gain, (e.y - y0) * gain)
                x0 = e.x; y0 = e.y
                drawPosition()
                movePress()
            } else if (count == 2) pairMove(e)
            else if (count == 3) tripleMove(e)
            MotionEvent.ACTION_POINTER_UP -> {
                if (count == 2) {
                    pairMove(e)
                    endPinch(false, if (e.getPointerId(e.actionIndex) == firstId) 0 else 1)
                } else if (count == 3) tripleMove(e)
                gesture.lift()
            }
            MotionEvent.ACTION_UP -> if (count != 0) {
                removeCallbacks(hold)
                val maxCount = count
                count = 0
                val tap = gesture.end(e.eventTime)
                when {
                    tap == DockPadGesture.RUNNING_APPS -> host.showRunningApps()
                    maxCount >= 3 -> if (tap == 3) goHome()
                    maxCount == 2 -> if (tap == 2) click(secondary = true)
                    host.inputTarget() == null && downY < height * .025f && e.y - downY > height * .15f -> {
                        endPress(MotionEvent.ACTION_CANCEL)
                        tools()
                    }
                    press != null -> endPress(MotionEvent.ACTION_UP)
                    tap == 1 && hypot(e.x - downX, e.y - downY) <= slop -> click(secondary = false)
                }
            }
            MotionEvent.ACTION_CANCEL -> cancel()
        }
        return true
    }
}
