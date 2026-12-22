// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.content.Context
import android.graphics.Canvas
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Shader
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.os.SystemClock
import android.view.HapticFeedbackConstants
import android.view.InputDevice
import android.view.KeyCharacterMap
import android.view.KeyEvent
import android.view.KeyEvent.*
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import android.widget.FrameLayout
import android.widget.LinearLayout
import com.limelight.binding.input.advance_setting.*
import kotlin.math.min
import kotlin.math.roundToInt

/**
 * Yun Link keycaps over Moonlight V+ 94bcac94 KeyboardLayout / KeyboardPageLayouts
 * data and KeyboardGestureDetector. The destination is the dock's own view tree.
 */
internal class DockWinKeyboard(
    context: Context,
    private val onKey: (KeyEvent) -> Unit,
    private val onClose: () -> Unit
) : FrameLayout(context), KeyboardGestureDetector.GestureListener {
    private val dp = resources.displayMetrics.density
    private val medium = Typeface.create("sans-serif-medium", Typeface.NORMAL)
    private val mint = 0xff64e7c6.toInt()
    private val fold = KeySpec(label = "收起键盘", kind = KeyKind.SPECIAL)
    private val column = LinearLayout(context).apply {
        orientation = LinearLayout.VERTICAL
        layoutDirection = LAYOUT_DIRECTION_LTR
        isMotionEventSplittingEnabled = true
    }
    private var tier: KeyboardTier? = null
    private var page = KeyboardPage.MAIN
    private val keys = mutableListOf<Cap>()
    private val downTimes = linkedMapOf<Int, Long>()
    private val held = mutableSetOf<Int>()
    private val usedInChord = mutableSetOf<Int>()
    private val locked = mutableSetOf<Int>()
    private var caps = false

    init {
        isClickable = true // The space between keys must not reach the touchpad.
        background = GradientDrawable().apply {
            setColor(0xff11191e.toInt())
            setStroke((dp * .75f).roundToInt().coerceAtLeast(1), 0xff304048.toInt())
            cornerRadius = 17f * dp
        }
        addView(column, LayoutParams(-1, -1))
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val next = KeyboardGeometry.tierFor(MeasureSpec.getSize(widthMeasureSpec) / dp)
        if (next != tier) {
            tier = next
            rebuild(KeyboardPage.MAIN)
        }
        super.onMeasure(widthMeasureSpec, heightMeasureSpec)
    }

    private fun rebuild(next: KeyboardPage) {
        cancelInput()
        keys.clear()
        column.removeAllViews()
        page = next
        val compact = tier == KeyboardTier.POCKET
        val pad = (dp * if (compact) 5 else 8).roundToInt()
        column.setPadding(pad, pad, pad, pad)
        val nav = KeyboardPageLayouts.spec(KeyboardPage.NAV, KeyboardTier.STANDARD)
            .blocks.filterIsInstance<KeyboardBlockSpec.Rows>().first().rows
        val functions = nav[0].keys
        val edit = nav[1].keys.map { it.copy(weight = 1f) }
        val arrows = nav[2].keys.take(4).map { it.copy(weight = 1f) }
        val standard = KeyboardRows.rows(KeyboardTier.STANDARD).map { it.keys }
        if (compact) {
            // Keep Win/Alt visible in portrait. Fn gives F keys full finger-sized targets.
            val alpha = KeyboardRows.rows(KeyboardTier.POCKET).map { it.keys }
            val fn = KeySpec(label = if (page == KeyboardPage.NAV) "ABC" else "Fn",
                page = if (page == KeyboardPage.NAV) KeyboardPage.MAIN else KeyboardPage.NAV)
            row(listOf(functions.first(), standard[1].first(), standard[2].first()) +
                standard.last().take(3) + fn + fold)
            if (page == KeyboardPage.NAV) {
                row(functions.subList(1, 7))
                row(functions.subList(7, 13))
                row(edit.take(4) + functions.last().copy(weight = 1f) + edit[8])
                row(listOf(standard[3].first()) + edit.subList(4, 8) + standard[0].last())
            } else {
                row(standard[0].subList(1, 11))
                if (page == KeyboardPage.NUM) {
                    row(listOf(standard[0].first()) + standard[0].subList(11, 13) + standard[1].takeLast(3))
                    row(standard[2].takeLast(3).take(2) + standard[3].subList(8, 11))
                    row(listOf(standard[3].first(), standard[0].last(), standard[2].last()))
                } else alpha.take(3).forEach { row(it) }
            }
            val symbols = if (page == KeyboardPage.MAIN) alpha[3].first()
                else KeySpec(label = "ABC", page = KeyboardPage.MAIN, weight = 1.3f)
            row(listOf(symbols) + alpha[3].subList(2, 5) + arrows)
        } else if (tier == KeyboardTier.STUDIO) {
            row(functions.dropLast(1) + edit[8] + fold, .86f)
            val side = edit.take(3) + KeyboardRows.navCells().drop(3)
            KeyboardRows.rows(KeyboardTier.STUDIO).forEachIndexed { i, main ->
                row(main.keys + side.subList(i * 3, i * 3 + 3))
            }
        } else {
            row(functions.dropLast(1) + edit[3] + fold, .86f)
            standard.take(3).forEach { row(it) }
            // Place Up directly over Down and keep a forward Delete next to it.
            row(standard[3].dropLast(2) + standard[3][11].copy(label = "⇧", weight = .75f) +
                standard[3].last() + functions.last().copy(weight = 1f))
            row(standard.last())
        }
    }

    private fun row(specs: List<KeySpec?>, weight: Float = 1f) {
        val strip = LinearLayout(context).apply { isMotionEventSplittingEnabled = true }
        for (spec in specs) {
            val cap = if (spec == null) View(context) else Cap(spec).also { keys.add(it) }
            strip.addView(cap, LinearLayout.LayoutParams(0, -1, spec?.weight ?: 1f))
        }
        column.addView(strip, LinearLayout.LayoutParams(-1, 0, weight))
    }

    private fun meta(): Int {
        var mask = if (caps) META_CAPS_LOCK_ON else 0
        for (code in downTimes.keys) mask = mask or when (code) {
            KEYCODE_SHIFT_LEFT -> META_SHIFT_LEFT_ON
            KEYCODE_SHIFT_RIGHT -> META_SHIFT_RIGHT_ON
            KEYCODE_CTRL_LEFT -> META_CTRL_LEFT_ON
            KEYCODE_CTRL_RIGHT -> META_CTRL_RIGHT_ON
            KEYCODE_ALT_LEFT -> META_ALT_LEFT_ON
            KEYCODE_ALT_RIGHT -> META_ALT_RIGHT_ON
            KEYCODE_META_LEFT -> META_META_LEFT_ON
            else -> 0
        }
        return KeyEvent.normalizeMetaState(mask)
    }

    private fun send(code: Int, repeat: Int = 0, up: Boolean = false, cancelled: Boolean = false) {
        val start = if (up) downTimes.remove(code) else downTimes[code]
        if (start == null) return
        onKey(KeyEvent(start, SystemClock.uptimeMillis(), if (up) ACTION_UP else ACTION_DOWN,
            code, repeat, meta(), KeyCharacterMap.VIRTUAL_KEYBOARD, 0,
            FLAG_SOFT_KEYBOARD or (if (cancelled) FLAG_CANCELED else 0), InputDevice.SOURCE_KEYBOARD))
    }

    private fun refreshKeys() = keys.forEach { it.refresh() }

    // A tap latches a modifier for the next key. Double tap locks it until tapped again.
    override fun onKeyPress(view: View, keyCode: Int) {
        view.performHapticFeedback(HapticFeedbackConstants.KEYBOARD_TAP)
        if (KeyEvent.isModifierKey(keyCode)) {
            if (keyCode in downTimes) {
                locked.remove(keyCode)
                send(keyCode, up = true)
                refreshKeys()
                return
            }
            held.add(keyCode)
        } else usedInChord.addAll(held)
        if (keyCode in downTimes) return
        if (keyCode == KEYCODE_CAPS_LOCK) caps = !caps
        downTimes[keyCode] = SystemClock.uptimeMillis()
        send(keyCode)
        if (KeyEvent.isModifierKey(keyCode) || keyCode == KEYCODE_CAPS_LOCK) refreshKeys()
    }

    override fun onDoubleTap(view: View, keyCode: Int) {
        if (KeyEvent.isModifierKey(keyCode) && keyCode in downTimes && locked.add(keyCode)) {
            view.performHapticFeedback(HapticFeedbackConstants.KEYBOARD_TAP)
            refreshKeys()
        } else onKeyPress(view, keyCode)
    }

    override fun onKeyRelease(view: View, keyCode: Int) {
        if (KeyEvent.isModifierKey(keyCode)) {
            held.remove(keyCode)
            if (usedInChord.remove(keyCode) && keyCode !in locked) {
                send(keyCode, up = true)
                refreshKeys()
            }
            return
        }
        send(keyCode, up = true)
        if (downTimes.isNotEmpty() && downTimes.keys.all { KeyEvent.isModifierKey(it) }) {
            for (mod in downTimes.keys.toList().asReversed()) {
                if (mod !in held && mod !in locked) send(mod, up = true)
            }
            refreshKeys()
        }
    }

    override fun onModifierHoldRelease(view: View, keyCode: Int) {
        if (!KeyEvent.isModifierKey(keyCode)) return onKeyRelease(view, keyCode)
        held.remove(keyCode)
        usedInChord.remove(keyCode)
        if (keyCode !in locked) send(keyCode, up = true)
        refreshKeys()
    }

    fun cancelInput() {
        held.clear()
        usedInChord.clear()
        locked.clear()
        keys.forEach { it.stop() }
        for (code in downTimes.keys.toList().asReversed()) send(code, up = true, cancelled = true)
        refreshKeys()
    }

    override fun onWindowFocusChanged(hasWindowFocus: Boolean) {
        super.onWindowFocusChanged(hasWindowFocus)
        if (!hasWindowFocus) cancelInput()
    }

    override fun onDetachedFromWindow() {
        cancelInput()
        super.onDetachedFromWindow()
    }

    private inner class Cap(private val key: KeySpec) : View(context) {
        private val code = key.code
        private val gesture = KeyboardGestureDetector(this@DockWinKeyboard)
        private val label = when (code) {
            KEYCODE_SPACE -> "空格"
            KEYCODE_ENTER -> "Enter"
            else -> key.label.substringAfter(' ')
        }
        private val repeatable = code == KEYCODE_DEL || code == KEYCODE_FORWARD_DEL ||
            code in KEYCODE_DPAD_UP..KEYCODE_DPAD_RIGHT
        private var repeats = 0
        private val repeatKey = object : Runnable {
            override fun run() {
                if (!isPressed || code !in downTimes || !isShown) return
                send(code, ++repeats)
                postDelayed(this, ViewConfiguration.getKeyRepeatDelay().toLong())
            }
        }
        private val ink = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            typeface = medium
            textAlign = Paint.Align.CENTER
            strokeCap = Paint.Cap.ROUND
        }
        private var surface: Shader? = null

        init {
            tag = "k$code"
            isFocusable = true
            setOnClickListener {
                val next = key.page
                when {
                    key === fold -> { cancelInput(); onClose() }
                    next != null -> rebuild(next)
                    else -> { onKeyPress(this, code); onKeyRelease(this, code) }
                }
            }
            refresh()
        }

        fun stop() {
            removeCallbacks(repeatKey)
            isPressed = false
        }

        override fun drawableStateChanged() {
            super.drawableStateChanged()
            invalidate()
        }

        fun refresh() {
            val active = (key.isModifier && code in downTimes) || (code == KEYCODE_CAPS_LOCK && caps)
            isSelected = active
            contentDescription = when {
                code in locked -> "$label，已锁定"
                active -> "$label，已按下"
                code == KEYCODE_DEL -> "退格"
                else -> label
            }
            invalidate()
        }

        override fun onTouchEvent(event: MotionEvent): Boolean {
            if (key.isPageKey || key === fold) return super.onTouchEvent(event)
            if (event.actionMasked == MotionEvent.ACTION_CANCEL) {
                cancelInput()
                return true
            }
            if (repeatable && event.actionMasked == MotionEvent.ACTION_DOWN) {
                repeats = 0
                postDelayed(repeatKey, ViewConfiguration.getKeyRepeatTimeout().toLong())
            } else if (event.actionMasked == MotionEvent.ACTION_UP) removeCallbacks(repeatKey)
            return gesture.onTouchEvent(this, event)
        }

        override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
            val typing = key.kind == KeyKind.NORMAL && !key.isPageKey
            surface = LinearGradient(0f, 0f, 0f, h.coerceAtLeast(1).toFloat(),
                (if (typing) 0xff344149 else 0xff263238).toInt(),
                (if (typing) 0xff29363d else 0xff202c32).toInt(), Shader.TileMode.CLAMP)
        }

        override fun onDraw(canvas: Canvas) {
            val gap = min(min(width * .055f, height * .06f), 3f * dp)
            val lift = if (isPressed) 0f else 1.6f * dp
            val r = min(height * .19f, 10f * dp)
            val cx = width / 2f
            val cy = height / 2f - lift
            val accent = key.kind == KeyKind.ACCENT || isPressed || isSelected
            ink.style = Paint.Style.FILL
            ink.color = 0xff080e12.toInt()
            canvas.drawRoundRect(gap, gap, width-gap, height-gap, r, r, ink)
            ink.color = if (isPressed) 0xff9af8df.toInt() else mint
            if (!accent) ink.shader = surface
            canvas.drawRoundRect(gap, gap, width-gap, height-gap-lift, r, r, ink)
            ink.shader = null
            ink.style = Paint.Style.STROKE
            ink.strokeWidth = if (isFocused) 1.5f * dp else .65f * dp
            ink.color = if (isFocused) mint else 0x29e2f2f8
            canvas.drawRoundRect(gap, gap, width-gap, height-gap-lift, r, r, ink)
            ink.style = Paint.Style.FILL
            ink.color = when {
                accent -> 0xff09342e.toInt()
                key === fold || key.isPageKey || code == KEYCODE_META_LEFT || code == KEYCODE_ESCAPE -> mint
                key.kind == KeyKind.NORMAL -> 0xfff4f8fa.toInt()
                else -> 0xffcfdee3.toInt()
            }
            if (key === fold) {
                val s = min(6 * dp, width * .22f)
                ink.strokeWidth = 1.8f * dp
                canvas.drawLine(cx-s, cy-s*.4f, cx, cy+s*.5f, ink)
                canvas.drawLine(cx, cy+s*.5f, cx+s, cy-s*.4f, ink)
                return
            }
            val shifted = meta() and META_SHIFT_ON != 0
            val text = if (shifted) key.secondary ?: label else label
            val size = if (text.length == 1) 17f else 13f
            ink.textSize = min(dp * size, height * .43f)
            val available = width - 2f * gap - 5f * dp
            ink.textSize *= (available / ink.measureText(text)).coerceIn(.25f, 1f)
            canvas.drawText(text, cx, cy - (ink.ascent() + ink.descent()) / 2f, ink)
            if (code in locked || code == KEYCODE_CAPS_LOCK && caps) {
                canvas.drawCircle(cx, cy + height * .29f, 1.7f * dp, ink)
            } else if (!shifted && key.secondary != null && width >= 43f * dp && height >= 36f * dp) {
                ink.color = if (accent) 0xff184f45.toInt() else 0xffafc1c9.toInt()
                ink.textSize = 10f * dp
                canvas.drawText(key.secondary, width - gap - 8f * dp, gap + 12f * dp, ink)
            }
        }
    }
}
