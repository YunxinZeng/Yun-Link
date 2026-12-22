// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import com.limelight.binding.input.touch.EnhancedTouchPointerConfig
import com.limelight.binding.input.touch.EnhancedTouchPointerState
import com.limelight.binding.input.touch.TouchpadScrollScaler
import kotlin.math.abs
import kotlin.math.hypot

/**
 * Yun Link adapter for Moonlight V+ 94bcac94 RelativeTouchContext.isTap /
 * checkForConfirmedScroll and TouchInputHandler.handleSystemTouchpadScroll.
 * High-resolution wheel accumulators and contact jitter filtering are upstream.
 * The tablet supplies finger movement, the inverse of Android scroll distance.
 */
internal class DockPadGesture(
    private val slop: Float,
    horizontalFactor: Float,
    verticalFactor: Float
) {
    private enum class Route { UNDECIDED, WHEEL, PINCH, APPS, SUPPRESSED }
    private var route = Route.UNDECIDED
    private val horizontal = TouchpadScrollScaler()
    private val vertical = TouchpadScrollScaler()
    private val xUnits = -120.0 / horizontalFactor.coerceAtLeast(1f)
    private val yUnits = 120.0 / verticalFactor.coerceAtLeast(1f)
    private var originX = 0f
    private var originY = 0f
    private var originSpan = 0f
    private var lastX = 0f
    private var lastY = 0f
    private var started = 0L
    private var contacts = 0
    private var maximum = 0
    private var tap = false
    private var wheelX = 0
    private var wheelY = 0
    private var first: EnhancedTouchPointerState? = null
    private var second: EnhancedTouchPointerState? = null
    val isPinching get() = route == Route.PINCH
    var pinchScale = 1f
        private set

    fun begin(time: Long) {
        cancel()
        started = time
        contacts = 1
        maximum = 1
        tap = true
    }

    fun add(count: Int, x: Float = 0f, y: Float = 0f) {
        if (contacts == 0) return
        resetAxes()
        // Once a two-finger gesture owns a stroke, an extra contact cancels
        // it. Never turn that stroke into a tap, task switch or another wheel.
        if (count <= maximum || count > 3 || route != Route.UNDECIDED || (count == 3 && !tap)) {
            tap = false
            route = Route.SUPPRESSED
        }
        maximum = maxOf(maximum, count)
        contacts = count
        originX = x
        originY = y
        lastX = x
        lastY = y
    }

    fun pair(x: Float, y: Float, x2: Float, y2: Float, width: Float) {
        add(2, (x + x2) * .5f, (y + y2) * .5f)
        val config = EnhancedTouchPointerConfig(width.coerceAtLeast(1f), slop * .35f, 1, .5f, 1f)
        first = EnhancedTouchPointerState(x, y, config)
        second = EnhancedTouchPointerState(x2, y2, config)
        originSpan = hypot(x2 - x, y2 - y)
    }

    fun moved() { tap = false }

    fun lift() {
        resetAxes()
        if (contacts > 0) contacts--
    }

    fun canScroll() = contacts == 2 && maximum == 2 && route != Route.SUPPRESSED

    fun pointers(x: Float, y: Float, x2: Float, y2: Float) {
        if (!canScroll() || !x.isFinite() || !y.isFinite() || !x2.isFinite() || !y2.isFinite()) return
        val a = first ?: return
        val b = second ?: return
        a.update(x, y)
        b.update(x2, y2)
        val ax = a.selectedX()
        val ay = a.selectedY()
        val bx = b.selectedX()
        val by = b.selectedY()
        val cx = (ax + bx) * .5f
        val cy = (ay + by) * .5f
        val span = hypot(bx - ax, by - ay)
        if (hypot(ax - a.initialX(), ay - a.initialY()) > slop ||
            hypot(bx - b.initialX(), by - b.initialY()) > slop) tap = false

        if (route == Route.UNDECIDED) {
            // Translation moves the focus. A pinch changes the span. Reserve
            // enough room for staggered finger starts before locking either way.
            val translation = hypot(cx - originX, cy - originY)
            val spread = abs(span - originSpan)
            if (spread > translation * 1.45f && originSpan >= slop) {
                if (spread <= slop * 2f) return
                route = Route.PINCH
                tap = false
            }
        }
        if (isPinching) pinchScale = (span / originSpan).coerceIn(.025f, 10f)
        else sample(cx, cy)
    }

    // MOVE may contain historical samples. Drain once per MotionEvent, so
    // rapid tablet sampling doesn't enqueue many tiny events into Binder.
    fun sample(x: Float, y: Float) {
        if (!canScroll() || isPinching || !x.isFinite() || !y.isFinite()) return
        if (route == Route.UNDECIDED) {
            if (hypot(x - originX, y - originY) <= slop) return
            route = Route.WHEEL
            tap = false
        }
        horizontal.sendWheelUnits((x - lastX) * xUnits) { wheelX += it }
        vertical.sendWheelUnits((y - lastY) * yUnits) { wheelY += it }
        lastX = x
        lastY = y
    }

    // Distances are per pointer ID from the instant all three are down.
    fun three(dx1: Float, dy1: Float, dx2: Float, dy2: Float, dx3: Float, dy3: Float) {
        if (contacts != 3 || maximum != 3 || route != Route.UNDECIDED) return
        if (maxOf(hypot(dx1,dy1), hypot(dx2,dy2), hypot(dx3,dy3)) > slop) tap = false
        val up = -(dy1 + dy2 + dy3) / 3f
        if (up > slop * 5f && maxOf(dy1, dy2, dy3) < -slop * 2f &&
            abs(dx1) + abs(dx2) + abs(dx3) < 2.4f * up) route = Route.APPS
    }

    fun drain(emit: (Float, Float) -> Unit) {
        val x = wheelX
        val y = wheelY
        wheelX = 0
        wheelY = 0
        if (x != 0 || y != 0) emit(x / 120f, y / 120f)
    }

    fun end(time: Long): Int {
        val action = when {
            contacts != 1 -> 0
            route == Route.APPS -> RUNNING_APPS
            tap && time - started in 0L..TAP_TIME_MS -> maximum
            else -> 0
        }
        cancel()
        return action
    }

    private fun resetAxes() {
        horizontal.reset()
        vertical.reset()
        wheelX = 0
        wheelY = 0
        first = null
        second = null
        pinchScale = 1f
    }

    fun cancel() {
        contacts = 0
        maximum = 0
        tap = false
        route = Route.UNDECIDED
        resetAxes()
    }

    companion object {
        private const val TAP_TIME_MS = 250L
        const val RUNNING_APPS = -1
        const val SYNTHETIC_CLICK_HOLD_MS = 100L
    }
}

/** The receiving app performs the actual zoom. Keep the pair in one client
 * rectangle and keep the pivot stationary even near a display edge. */
internal class DockPinchGeometry(
    x: Float, y: Float, left: Float, top: Float, right: Float, bottom: Float,
    dx: Float, dy: Float, dp: Float
) {
    private val span = hypot(dx, dy).coerceAtLeast(1f)
    private val ux = dx / span
    private val uy = dy / span
    private val ax = abs(ux).coerceAtLeast(.0001f)
    private val ay = abs(uy).coerceAtLeast(.0001f)
    private val room = minOf((right - left) * .5f / ax, (bottom - top) * .5f / ay)
    private val radius = minOf((span * .5f).coerceIn(32f * dp, 68f * dp), room * .6f)
    private val safe = minOf(room * .99f, radius * 1.8f)
    private val cx = x.coerceIn(left + safe * ax, right - safe * ax)
    private val cy = y.coerceIn(top + safe * ay, bottom - safe * ay)
    private val limit = minOf((cx - left) / ax, (right - cx) / ax, (cy - top) / ay, (bottom - cy) / ay)
    fun at(scale: Float): FloatArray {
        val r = (radius * scale).coerceIn(radius * .025f, limit)
        return floatArrayOf(cx - ux * r, cy - uy * r, cx + ux * r, cy + uy * r)
    }
}
