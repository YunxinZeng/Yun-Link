// SPDX-License-Identifier: GPL-3.0-only
// Input math and profile transforms extracted from qiin2333/moonlight-vplus
// 94bcac94ae43296cf80c3afc98af22ea224932d0, binding/input/virtual_controller
// (originally created by Karim Mreisi). Yun Link owns the views, materials,
// placement presets and drag groups. Never attach the streaming OSC or handler.
package com.limelight

import android.content.Context
import android.graphics.*
import android.view.HapticFeedbackConstants
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import android.widget.FrameLayout
import com.limelight.binding.input.virtual_controller.VirtualController
import com.limelight.binding.input.virtual_controller.VirtualControllerElement as Element
import com.limelight.binding.input.virtual_controller.VirtualControllerLayout
import com.limelight.nvstream.input.ControllerPacket as Packet
import kotlin.math.hypot
import kotlin.math.roundToInt

/** Local V+ state. Only the owning, explicitly connected dock session can consume it. */
internal class DockGamepad(context: Context) : FrameLayout(context) {
    // Preserve ControllerPacket bit values. Triggers are unsigned bytes and positive
    // Y means up, just as in VirtualController.sendControllerInputContextInternal().
    var onReport: ((Int, Int, Int, Int, Int, Int, Int) -> Unit)? = null
        set(value) {
            if (field !== value) cancelInput()
            field = value
        }

    private fun publish() {
        if (editingKeys) return
        with(state) {
            onReport?.invoke(inputMap.toInt() and 0xffff,
                leftTrigger.toInt() and 0xff, rightTrigger.toInt() and 0xff,
                leftStickX.toInt(), leftStickY.toInt(), rightStickX.toInt(), rightStickY.toInt())
        }
    }
    private enum class Key(val eid: Int, val label: String, val flag: Int = 0, val group: Int = 0) {
        LT(Element.EID_LT, "LT", group = 1), LB(Element.EID_LB, "LB", Packet.LB_FLAG, 1),
        RT(Element.EID_RT, "RT", group = 2), RB(Element.EID_RB, "RB", Packet.RB_FLAG, 2),
        LS(Element.EID_LS, "LS"), RS(Element.EID_RS, "RS"), PAD(Element.EID_DPAD, "方向键"),
        L3(Element.EID_LSB, "L3", Packet.LS_CLK_FLAG), R3(Element.EID_RSB, "R3", Packet.RS_CLK_FLAG),
        A(Element.EID_A, "A", Packet.A_FLAG, 3), B(Element.EID_B, "B", Packet.B_FLAG, 3),
        X(Element.EID_X, "X", Packet.X_FLAG, 3), Y(Element.EID_Y, "Y", Packet.Y_FLAG, 3),
        BACK(Element.EID_BACK, "视图", Packet.BACK_FLAG, 4),
        HOME(Element.EID_GDB, "主页", Packet.SPECIAL_BUTTON_FLAG, 4),
        START(Element.EID_START, "菜单", Packet.PLAY_FLAG, 4)
    }

    // Keep dock profiles independent from V+ OSC and live streaming preferences.
    private val store = context.getSharedPreferences("yun_dock_gamepad", Context.MODE_PRIVATE)
    private var selected = store.getInt("preset", 0).coerceIn(0, 2)
    val preset get() = selected
    private var editingKeys = false
    private var profile = ""
    private var unit = 1f
    private var topOffset = 0f
    private var layoutWidth = 0
    private var layoutHeight = 0
    private val state = VirtualController.ControllerInputContext()
    private val buttonSources = mutableMapOf<Key, Int>()
    private val keys = Key.entries.associateWith { Cap(it) }
    private val slop = ViewConfiguration.get(context).scaledTouchSlop

    init {
        isMotionEventSplittingEnabled = true
        // Physical controller left/right positions must not follow the locale.
        layoutDirection = LAYOUT_DIRECTION_LTR
        keys.values.forEach { addView(it, LayoutParams(1, 1)) }
    }

    fun setEditing(editing: Boolean) {
        if (editing == editingKeys) return
        cancelInput()
        editingKeys = editing
        keys.values.forEach { it.invalidate() }
    }

    fun setPreset(index: Int) {
        if (index !in 0..2 || index == selected) return
        cancelInput()
        selected = index
        store.edit().putInt("preset", index).apply()
        layoutWidth = 0
        requestLayout()
    }

    fun resetLayout() {
        cancelInput()
        val edit = store.edit()
        store.all.keys.filter { it.startsWith(profilePrefix()) }.forEach { edit.remove(it) }
        edit.apply()
        layoutWidth = 0
        requestLayout()
    }

    fun cancelInput() {
        endDrag(false)
        // Send one neutral report, not partial button combinations during teardown.
        val held = with(state) {
            inputMap.toInt() != 0 || leftTrigger.toInt() != 0 || rightTrigger.toInt() != 0 ||
                leftStickX.toInt() != 0 || leftStickY.toInt() != 0 ||
                rightStickX.toInt() != 0 || rightStickY.toInt() != 0
        }
        keys.values.forEach { it.release(cancelled = true, report = false) }
        if (held) publish()
    }

    override fun onDetachedFromWindow() {
        cancelInput()
        super.onDetachedFromWindow()
    }

    override fun onWindowFocusChanged(hasWindowFocus: Boolean) {
        super.onWindowFocusChanged(hasWindowFocus)
        if (!hasWindowFocus) cancelInput()
    }

    private fun profilePrefix() = "${VirtualControllerLayout.XBOX.preferenceValue}.$selected."

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val w = MeasureSpec.getSize(widthMeasureSpec)
        val h = MeasureSpec.getSize(heightMeasureSpec)
        if (w > 0 && h > 0 && (w != layoutWidth || h != layoutHeight)) {
            cancelInput()
            layoutWidth = w
            layoutHeight = h
            arrange(w, h)
        }
        super.onMeasure(widthMeasureSpec, heightMeasureSpec)
    }

    // VirtualControllerConfigurationLoader.createDefaultLayout: 72 high with
    // 88 units minimum width. Keep the Xbox stagger, enlarge shoulders and
    // place the centre controls in their own row when the tablet is narrow.
    private fun arrange(w: Int, h: Int) {
        val narrow = w < h * 1.35f
        val rows = if (narrow) 86f else 72f
        val base = minOf(h / rows, w / if (narrow) 88f else 98f)
        unit = base * if (preset == 1) .84f else 1f
        topOffset = (h - rows * unit) * if (preset == 1) .75f else .5f
        profile = profilePrefix() + if (narrow) "tall." else "wide."
        val stretch = if (narrow) (h / unit - rows).coerceIn(0f, 36f) else 0f
        val shoulders = if (narrow) 19f - stretch * .23f else 7.5f
        val centre = if (narrow) 6.5f - stretch * .45f else 24f
        val main = if (narrow) 41f else 30f
        val lower = if (narrow) 71f + stretch * .28f else 58.25f
        val edge = ((w / unit - 100) * .08f).coerceIn(0f, 7f)
        val left = 18f + edge
        val right = w / unit - left
        val middle = w / unit / 2f
        val swap = preset == 2
        val face = if (swap) left else right
        val stick = if (swap) right else left
        val sign = if (swap) -1f else 1f
        fun place(key: Key, x: Float, y: Float, width: Float, height: Float = width) {
            val lp = keys.getValue(key).layoutParams as LayoutParams
            val l = ((x - width / 2) * unit).roundToInt()
            val t = (topOffset + (y - height / 2) * unit).roundToInt()
            // Round shared boundaries once as in V+.
            lp.width = (((x + width / 2) * unit).roundToInt() - l).coerceIn(1, w)
            lp.height = ((topOffset + (y + height / 2) * unit).roundToInt() - t).coerceIn(1, h)
            lp.leftMargin = l.coerceIn(0, w - lp.width)
            lp.topMargin = t.coerceIn(0, h - lp.height)
        }
        place(Key.LT, stick - 8 * sign, shoulders, 15f, 9.5f)
        place(Key.LB, stick + 8 * sign, shoulders, 15f, 9.5f)
        place(Key.RT, face + 8 * sign, shoulders, 15f, 9.5f)
        place(Key.RB, face - 8 * sign, shoulders, 15f, 9.5f)
        place(Key.LS, stick, main, 26f)
        place(Key.PAD, stick + 10 * sign, lower, 23f)
        place(Key.RS, face - 10 * sign, lower, 26f)
        place(Key.L3, stick - 8 * sign, lower, 9f)
        place(Key.R3, face + 8 * sign, lower, 9f)
        place(Key.A, face, main + 10f, 10f)
        place(Key.B, face + 10f, main, 10f)
        place(Key.X, face - 10f, main, 10f)
        place(Key.Y, face, main - 10f, 10f)
        place(Key.BACK, middle - 11f, centre, 8.5f)
        place(Key.HOME, middle, centre, 10f)
        place(Key.START, middle + 11f, centre, 8.5f)
        // V+ loadFromPreferences: scale from the nearer side and clamp.
        // Save only changed positions. A smaller split window can make two
        // previously valid positions collide; keep the user's full-size profile.
        val saved = keys.values.mapNotNull { cap ->
            val id = profile + cap.key.eid
            if (!store.contains("$id.LEFT")) return@mapNotNull null
            val lp = cap.layoutParams as LayoutParams
            val px = (store.getFloat("$id.LEFT", 0f) * unit).roundToInt()
            val py = (store.getFloat("$id.TOP", 0f) * unit + topOffset).roundToInt()
            val x = if (store.getBoolean("$id.R_SIDE", false)) w - px else px
            Triple(lp, lp.leftMargin, lp.topMargin).also {
                lp.leftMargin = x.coerceIn(0, w - lp.width)
                lp.topMargin = py.coerceIn(0, h - lp.height)
            }
        }
        if (saved.any { overlaps(it.first) }) {
            saved.forEach { (lp, x, y) -> lp.leftMargin = x; lp.topMargin = y }
        }
    }

    private fun overlaps(p: LayoutParams) = keys.values.any { cap ->
        val q = cap.layoutParams as LayoutParams
        q !== p && p.leftMargin < q.leftMargin + q.width - 1 && p.leftMargin + p.width > q.leftMargin + 1 &&
            p.topMargin < q.topMargin + q.height - 1 && p.topMargin + p.height > q.topMargin + 1
    }

    private var owner: Cap? = null
    private var moving = emptyList<Cap>()
    private var startX = 0f
    private var startY = 0f
    private val selectGroup = Runnable {
        val cap = owner ?: return@Runnable
        if (cap.key.group == 0) return@Runnable
        moving = keys.values.filter { it.key.group == cap.key.group }
        moving.forEach { it.invalidate() }
        performHapticFeedback(HapticFeedbackConstants.LONG_PRESS)
    }

    private fun beginDrag(cap: Cap, event: MotionEvent) {
        owner = cap
        moving = listOf(cap)
        startX = event.x + cap.x
        startY = event.y + cap.y
        cap.invalidate()
        postDelayed(selectGroup, ViewConfiguration.getLongPressTimeout().toLong())
    }

    private fun drag(cap: Cap, x: Float, y: Float) {
        if (owner !== cap) return
        val dx = x + cap.x - startX
        val dy = y + cap.y - startY
        if (hypot(dx, dy) > slop) removeCallbacks(selectGroup)
        else if (cap.translationX == 0f && cap.translationY == 0f) return
        val tx = dx.coerceIn(-moving.minOf { it.left }.toFloat(), (width - moving.maxOf { it.right }).toFloat())
        val ty = dy.coerceIn(-moving.minOf { it.top }.toFloat(), (height - moving.maxOf { it.bottom }).toFloat())
        moving.forEach { it.translationX = tx; it.translationY = ty }
    }

    private fun endDrag(save: Boolean) {
        val cap = owner ?: return
        removeCallbacks(selectGroup)
        val changed = save && (cap.translationX != 0f || cap.translationY != 0f)
        moving.forEach {
            val lp = it.layoutParams as LayoutParams
            lp.leftMargin = it.x.roundToInt()
            lp.topMargin = it.y.roundToInt()
        }
        val valid = changed && moving.none { overlaps(it.layoutParams as LayoutParams) }
        if (changed && !valid) {
            android.widget.Toast.makeText(context, "请将按键移到空白处", android.widget.Toast.LENGTH_SHORT).show()
        }
        val edit = if (valid) store.edit() else null
        moving.forEach {
            val lp = it.layoutParams as LayoutParams
            if (valid) {
                // VirtualControllerConfigurationLoader.saveProfile
                val id = profile + it.key.eid
                val right = lp.leftMargin * 2 + lp.width >= width
                edit?.putBoolean("$id.R_SIDE", right)
                    ?.putFloat("$id.LEFT", (if (right) width - lp.leftMargin else lp.leftMargin) / unit)
                    ?.putFloat("$id.TOP", (lp.topMargin - topOffset) / unit)
            } else {
                lp.leftMargin = it.left
                lp.topMargin = it.top
            }
            it.translationX = 0f
            it.translationY = 0f
            it.invalidate()
        }
        edit?.apply()
        owner = null
        moving = emptyList()
        if (valid) requestLayout()
    }

    // VirtualController.setButtonState: a stick double-tap and its L3/R3
    // button can hold the same flag. Release exclusively by input source.
    private fun buttons(key: Key, flags: Int) {
        if (flags != 0) buttonSources[key] = flags else buttonSources.remove(key)
        val old = state.inputMap.toInt()
        state.inputMap = buttonSources.values.fold(0) { bits, value -> bits or value }.toShort()
        val changed = old xor state.inputMap.toInt()
        if (changed != 0) keys.values.forEach { if (it.key.flag and changed != 0) it.invalidate() }
    }

    private inner class Cap(val key: Key) : View(this@DockGamepad.context) {
        private var pointer = MotionEvent.INVALID_POINTER_ID
        private var lastClick = Long.MIN_VALUE
        private var doubleClick = false
        private var active = false
        private var direction = 0
        private val stick = key == Key.LS || key == Key.RS
        private val normal = 0xffe5ecf5.toInt()
        private val mint = 0xff64e7c6.toInt()
        private val ink = when (key) {
            Key.A -> 0xff8ee98d.toInt()
            Key.B -> 0xffff777c.toInt()
            Key.X -> 0xff71baff.toInt()
            Key.Y -> 0xffffd367.toInt()
            Key.HOME -> mint
            else -> normal
        }

        init {
            contentDescription = key.label
            isClickable = true
        }

        override fun onTouchEvent(event: MotionEvent): Boolean {
            val action = event.actionMasked
            if (action == MotionEvent.ACTION_CANCEL) {
                if (owner === this) endDrag(false)
                release(cancelled = true)
                return true
            }
            if (action == MotionEvent.ACTION_DOWN) {
                if (editingKeys && owner != null) return false
                pointer = event.getPointerId(0)
                if (editingKeys) beginDrag(this, event)
                else {
                    isPressed = true
                    if (key != Key.PAD) performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
                    when (key) {
                        Key.LT -> state.leftTrigger = 0xff.toByte()
                        Key.RT -> state.rightTrigger = 0xff.toByte()
                        else -> if (key.flag != 0) buttons(key, key.flag)
                    }
                }
                invalidate()
            }
            // VirtualControllerElement.onTouchEvent: retain ownership when
            // Android changes pointer indices or lifts only one finger.
            val index = event.findPointerIndex(pointer)
            if (index < 0 || action == MotionEvent.ACTION_POINTER_DOWN ||
                action == MotionEvent.ACTION_POINTER_UP && event.actionIndex != index) return true
            if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_POINTER_UP) {
                if (owner === this) endDrag(true)
                release(false)
                if (!editingKeys) performClick()
                return true
            }
            val px = event.getX(index)
            val py = event.getY(index)
            if (editingKeys) drag(this, px, py)
            else if (stick) moveStick(px, py, event)
            else if (key == Key.PAD) movePad(px, py)
            if (action == MotionEvent.ACTION_DOWN || stick || key == Key.PAD) publish()
            return true
        }

        fun release(cancelled: Boolean, report: Boolean = true) {
            if (cancelled) {
                lastClick = Long.MIN_VALUE
                doubleClick = false
            }
            if (pointer == MotionEvent.INVALID_POINTER_ID) return
            pointer = MotionEvent.INVALID_POINTER_ID
            isPressed = false
            active = false
            direction = 0
            when (key) {
                Key.LT -> state.leftTrigger = 0
                Key.RT -> state.rightTrigger = 0
                Key.LS -> { state.leftStickX = 0; state.leftStickY = 0 }
                Key.RS -> { state.rightStickX = 0; state.rightStickY = 0 }
                else -> Unit
            }
            buttons(key, 0)
            if (report) publish()
            invalidate()
        }

        // AnalogStick.onSizeChanged/onElementTouchEvent and the Left/Right
        // AnalogStick listeners, with no sendControllerInputContext side effect.
        private fun moveStick(x: Float, y: Float, event: MotionEvent) {
            val size = minOf(width, height)
            val radius = (size / 2f - 2 * maxOf(1f, resources.displayMetrics.density * 1.25f)).coerceAtLeast(1f)
            val dx = x - width / 2f
            val dy = y - height / 2f
            val distance = hypot(dx, dy)
            if (event.actionMasked == MotionEvent.ACTION_DOWN) {
                doubleClick = !doubleClick && lastClick != Long.MIN_VALUE && event.eventTime - lastClick <= 350
                if (doubleClick) buttons(key, if (key == Key.LS) Packet.LS_CLK_FLAG else Packet.RS_CLK_FLAG)
                lastClick = event.eventTime
                active = false
            }
            val travel = (radius - size * .1f).coerceAtLeast(1f)
            val scale = if (distance > travel) travel / distance else 1f
            active = active || event.eventTime - lastClick > 150 || distance > size * .15f
            if (active) {
                val sx = (dx * scale / travel * 0x7FFE).toInt().toShort()
                val sy = (-dy * scale / travel * 0x7FFE).toInt().toShort()
                if (key == Key.LS) { state.leftStickX = sx; state.leftStickY = sy }
                else { state.rightStickX = sx; state.rightStickY = sy }
                invalidate()
            }
        }

        // DigitalPad.onElementTouchEvent + createDefaultLayout's flag mapping.
        private fun movePad(x: Float, y: Float) {
            var result = 0
            if (x < width * .33f) result = result or Packet.LEFT_FLAG
            if (x > width * .66f) result = result or Packet.RIGHT_FLAG
            if (y < height * .33f) result = result or Packet.UP_FLAG
            if (y > height * .66f) result = result or Packet.DOWN_FLAG
            if (direction == result) return
            direction = result
            if (result != 0) performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            buttons(key, result)
            invalidate()
        }

        // All paths and shaders use one local coordinate system. No bitmaps
        // or per-frame gradient allocation while both sticks are moving.
        private val p = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            textAlign = Paint.Align.CENTER
            typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
            strokeJoin = Paint.Join.ROUND
            strokeCap = Paint.Cap.ROUND
        }
        private val groove = LinearGradient(0f, -50f, 0f, 50f, 0xff05090e.toInt(), 0xff3c4957.toInt(), Shader.TileMode.CLAMP)
        private val bevel = LinearGradient(0f, -46f, 0f, 46f, 0xff647382.toInt(), 0xff10151f.toInt(), Shader.TileMode.CLAMP)
        private val metal = LinearGradient(0f, -42f, 0f, 43f, 0xff3e4856.toInt(), 0xff1b232e.toInt(), Shader.TileMode.CLAMP)
        private val socket = RadialGradient(0f, 8f, 52f, 0xff293643.toInt(), 0xff090e14.toInt(), Shader.TileMode.CLAMP)
        private val grip = LinearGradient(0f, -22f, 0f, 22f, 0xff1a232e.toInt(), 0xff394553.toInt(), Shader.TileMode.CLAMP)
        private val glow = RadialGradient(0f, 0f, 49f, 0x3964e7c6, 0x0064e7c6, Shader.TileMode.CLAMP)
        private val outline = DashPathEffect(floatArrayOf(5f, 4f), 0f)
        private val cross = Path().apply {
            moveTo(-13f, -39f); lineTo(13f, -39f); lineTo(13f, -13f); lineTo(39f, -13f)
            lineTo(39f, 13f); lineTo(13f, 13f); lineTo(13f, 39f); lineTo(-13f, 39f)
            lineTo(-13f, 13f); lineTo(-39f, 13f); lineTo(-39f, -13f); lineTo(-13f, -13f); close()
        }
        private val house = Path().apply {
            moveTo(-17f, 0f); lineTo(0f, -15f); lineTo(17f, 0f)
            moveTo(-13f, -2f); lineTo(-13f, 14f); lineTo(13f, 14f); lineTo(13f, -2f)
            moveTo(0f, 14f); lineTo(0f, 5f)
        }
        private val directions = intArrayOf(Packet.UP_FLAG, Packet.RIGHT_FLAG, Packet.DOWN_FLAG, Packet.LEFT_FLAG)

        private fun fill(color: Int = Color.WHITE, shader: Shader? = null): Paint = p.apply {
            this.color = color
            this.shader = shader
            style = Paint.Style.FILL
        }

        private fun line(color: Int, size: Float): Paint = fill(color).apply {
            style = Paint.Style.STROKE
            strokeWidth = size
        }

        private fun Canvas.label(size: Float, color: Int) {
            p.textSize = size
            drawText(key.label, 0f, size * .354f, fill(color))
        }

        override fun onDraw(canvas: Canvas) = with(canvas) {
            val checkpoint = save()
            // Software canvases may report the whole window's dimensions.
            val w = this@Cap.width
            val h = this@Cap.height
            translate(w / 2f, h / 2f)
            val localScale = minOf(w, h).coerceAtLeast(1) / 100f
            scale(localScale, localScale)
            val half = w / (2 * localScale)
            val down = when (key) {
                Key.LT -> state.leftTrigger.toInt() != 0
                Key.RT -> state.rightTrigger.toInt() != 0
                Key.PAD, Key.LS, Key.RS -> isPressed
                else -> state.inputMap.toInt() and key.flag != 0
            }
            val held = this@Cap in moving
            if (editingKeys) {
                val frame = line(if (held) mint else 0x8864e7c6.toInt(), if (held) 2.2f else 1.1f)
                if (!held) frame.pathEffect = outline
                drawRoundRect(-half + 1.5f, -48.5f, half - 1.5f, 48.5f, 13f, 13f, frame)
                frame.pathEffect = null
            }
            if (down || held) scale(.96f, .96f)
            when {
                stick -> drawStick(down)
                key == Key.PAD -> drawPad()
                key.group == 1 || key.group == 2 -> drawShoulder(half, down)
                else -> drawButton(down)
            }
            restoreToCount(checkpoint)
        }

        private fun Canvas.drawButton(down: Boolean) {
            drawCircle(0f, 1f, 47f, fill(shader = groove))
            drawCircle(0f, 0f, 45f, fill(0xff080d15.toInt()))
            val rim = if (down) mint else if (key == Key.HOME) 0xaa64e7c6.toInt() else 0
            drawCircle(0f, -1f, 42f, if (rim != 0) fill(rim) else fill(shader = bevel))
            drawCircle(0f, -1f, 40f, fill(shader = metal))
            drawCircle(0f, -1f, 37f, line(0x18ffffff, 1f))
            if (down || key == Key.HOME) drawCircle(0f, 0f, 40f, fill(shader = glow))
            val text = if (down) mint else ink
            when (key) {
                Key.HOME -> drawPath(house, line(text, 4f))
                Key.BACK -> {
                    drawRoundRect(-6f, -6f, 17f, 13f, 2f, 2f, line(text, 3.7f))
                    drawLine(-16f, -14f, 6f, -14f, p)
                    drawLine(-16f, -14f, -16f, 5f, p)
                }
                Key.START -> for (i in -1..1) drawLine(-15f, i * 10f, 15f, i * 10f, line(text, 4f))
                Key.L3, Key.R3 -> label(31f, text)
                else -> label(46f, ink)
            }
        }

        private fun Canvas.drawShoulder(half: Float, down: Boolean) {
            val edge = half - 3
            drawRoundRect(-edge, -46f, edge, 47f, 28f, 28f, fill(shader = groove))
            drawRoundRect(-edge + 2, -44f, edge - 2, 44f, 26f, 26f, fill(0xff080c13.toInt()))
            drawRoundRect(-edge + 5, -41f, edge - 5, 40f, 23f, 23f, if (down) fill(mint) else fill(shader = bevel))
            drawRoundRect(-edge + 7, -39f, edge - 7, 38f, 21f, 21f, fill(shader = metal))
            val trigger = key == Key.LT || key == Key.RT
            if (trigger) drawLine(-17f, -29f, 17f, -29f, line(if (down) Color.WHITE else mint, 2.8f))
            label(30f, if (down) mint else normal)
        }

        private fun Canvas.drawStick(down: Boolean) {
            drawCircle(0f, 0f, 47f, fill(shader = groove))
            drawCircle(0f, 0f, 46f, fill(shader = socket))
            drawCircle(0f, 0f, 41f, line(if (down) mint else 0x4e64e7c6, .65f))
            for (i in 0 until 48) {
                val major = i % 12 == 0
                drawLine(0f, -44f, 0f, if (major) -41.8f else -43f,
                    line(if (major) mint else 0x7096a8bc, if (major) 1.4f else .65f))
                rotate(7.5f)
            }
            if (down) drawCircle(0f, 0f, 41f, fill(shader = glow))
            val dx = if (key == Key.LS) state.leftStickX else state.rightStickX
            val dy = if (key == Key.LS) state.leftStickY else state.rightStickY
            translate(15f * dx / 0x7ffe, -15f * dy / 0x7ffe)
            drawCircle(0f, 2f, 27.5f, fill(0x80000000.toInt()))
            drawCircle(0f, 0f, 26.5f, fill(shader = bevel))
            drawCircle(0f, 0f, 25f, fill(shader = metal))
            drawCircle(0f, 0f, 22f, line(0x453d4f5d, .8f))
            drawCircle(0f, 0f, 20.5f, fill(shader = grip))
            drawCircle(0f, 0f, 20.5f, line(0x486c7989, .6f))
            label(10.8f, if (down) mint else 0xffabb9c9.toInt())
        }

        private fun Canvas.drawPad() {
            drawCircle(0f, 0f, 47f, fill(shader = groove))
            drawCircle(0f, 0f, 46f, fill(shader = socket))
            drawPath(cross, line(0xff090d15.toInt(), 6f))
            drawPath(cross, line(0xff4a5868.toInt(), 3f))
            drawPath(cross, fill(shader = metal))
            drawCircle(0f, 0f, 9f, fill(shader = grip))
            for (flag in directions) {
                val color = if (direction and flag != 0) mint else 0xffadbdcf.toInt()
                drawLine(-4f, -26f, 0f, -30f, line(color, 2.2f))
                drawLine(0f, -30f, 4f, -26f, p)
                rotate(90f)
            }
        }
    }
}
