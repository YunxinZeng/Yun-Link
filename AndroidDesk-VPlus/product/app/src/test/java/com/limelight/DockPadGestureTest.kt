// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class DockPadGestureTest {
    private val g = DockPadGesture(4f, 40f, 80f)
    private val wheels = mutableListOf<Pair<Float, Float>>()

    private fun start() {
        g.begin(1000)
        g.add(2, 200f, 120f)
    }

    private fun drain() = g.drain { x, y -> wheels.add(x to y) }

    @Test fun idleContactsReportJustOneShortcutPerGesture() {
        g.begin(1000)
        assertEquals(1, g.end(1071))
        start()
        g.sample(202f, 119f)
        drain()
        g.lift()
        assertEquals(2, g.end(1118))
        start()
        g.add(3)
        g.lift()
        g.lift()
        assertEquals(3, g.end(1201))
        assertEquals(0, g.end(1202))
        assertTrue(wheels.isEmpty())
    }

    @Test fun fingerUpAndLeftScrollDownAndRightWithoutClick() {
        start()
        g.sample(160f, 40f)
        drain()
        assertEquals(listOf(1f to -1f), wheels)
        g.lift()
        assertEquals(0, g.end(1100))
    }

    @Test fun batchedSamplesAreSummedOnceAndCanReverse() {
        start()
        g.sample(201f, 122f)
        g.sample(201f, 141f)
        g.sample(200f, 160f)
        drain()
        drain()
        g.sample(220f, 140f)
        drain()
        assertEquals(listOf(0f to .5f, -.5f to -.25f), wheels)
    }

    @Test fun subWheelMotionAccumulatesAndResetsOnReentry() {
        start()
        g.sample(200f, 128f)
        drain()
        repeat(4) {
            g.sample(200f + .125f * (it + 1), 128f)
            drain()
        }
        assertEquals(2, wheels.size)
        assertEquals(-1f / 120, wheels.last().first, .00001f)
        g.lift()
        g.end(1100)
        start()
        g.sample(200.25f, 128f)
        drain()
        assertEquals(0f, wheels.last().first, 0f)
    }

    @Test fun liftingEitherContactCannotMoveOrTapWithRemainingFinger() {
        start()
        g.sample(200f, 100f)
        drain()
        g.lift()
        g.sample(120f, 80f)
        drain()
        assertEquals(listOf(0f to -.25f), wheels)
        assertEquals(0, g.end(1084))
    }

    @Test fun cancellationNeverLeavesAPendingScrollOrTap() {
        start()
        g.sample(270f, 190f)
        g.cancel()
        drain()
        assertEquals(0, g.end(1040))
        start()
        g.sample(201f, 121f)
        drain()
        g.lift()
        assertEquals(2, g.end(1100))
        assertTrue(wheels.isEmpty())
    }

    @Test fun thirdContactDuringWheelStopsScrollingWithoutReturningHome() {
        start()
        g.sample(160f, 180f)
        g.add(3)
        g.lift()
        g.sample(180f, 92f)
        drain()
        g.lift()
        assertEquals(0, g.end(1177))
        assertTrue(wheels.isEmpty())
    }

    @Test fun heldPinchedOrReplacedFingersDoNotTriggerTools() {
        start()
        g.lift()
        assertEquals(0, g.end(1500))
        start()
        g.moved()
        g.lift()
        assertEquals(0, g.end(1170))
        start()
        g.lift()
        g.add(2, 82f, 103f)
        g.lift()
        assertEquals(0, g.end(1190))
    }

    private fun pair() {
        g.begin(500)
        g.pair(120f, 90f, 240f, 90f, 640f)
    }

    @Test fun opposingContactsPinchOutWithoutScrollingOrRightClick() {
        pair()
        g.pointers(119f,90f,241f,90f)
        assertTrue(!g.isPinching)
        g.pointers(107f,92f,253f,92f)
        assertTrue(g.isPinching)
        g.pointers(94f,93f,274f,93f)
        assertEquals(1.5f, g.pinchScale, .0001f)
        drain()
        assertTrue(wheels.isEmpty())
        g.lift()
        assertEquals(0, g.end(600))
    }

    @Test fun pinchInRemainsAPinchWhileCentreMoves() {
        pair()
        g.pointers(141f,90f,219f,90f)
        g.pointers(170f,120f,230f,120f)
        assertTrue(g.isPinching)
        assertEquals(.5f, g.pinchScale, .0001f)
        drain()
        assertTrue(wheels.isEmpty())
    }

    @Test fun parallelMovementNeverBecomesPinchOrClick() {
        pair()
        g.pointers(120f, 50f, 240f, 50f)
        drain()
        g.pointers(110f, 50f, 250f, 50f)
        drain()
        assertEquals(listOf(0f to -.5f), wheels)
        assertTrue(!g.isPinching)
        g.lift()
        assertEquals(0, g.end(609))
    }

    @Test fun slowOrMovedPairDoesNotClick() {
        pair()
        g.pointers(117f, 94f, 242f, 86f)
        g.lift()
        assertEquals(0, g.end(591))
        pair()
        g.lift()
        assertEquals(0, g.end(820))
    }

    @Test fun threeFingerUpTakesPriorityOnlyOnce() {
        pair()
        g.add(3)
        g.three(2f,-44f,3f,-40f,5f,-38f)
        g.lift()
        g.lift()
        assertEquals(DockPadGesture.RUNNING_APPS, g.end(996))
        assertEquals(0, g.end(998))
    }

    @Test fun partialOrHorizontalThreeFingerSwipeIsIgnored() {
        pair()
        g.add(3)
        g.three(0f,-80f,0f,-80f,0f,0f)
        g.lift(); g.lift()
        assertEquals(0, g.end(630))
        pair()
        g.add(3)
        g.three(-60f,-35f,-60f,-35f,-60f,-35f)
        g.lift(); g.lift()
        assertEquals(0, g.end(670))
    }

    @Test fun thirdContactCancelsScaleWithoutChangingTasks() {
        pair()
        g.pointers(101f, 90f, 242f, 90f)
        assertTrue(g.isPinching)
        g.add(3)
        assertTrue(!g.isPinching)
        g.three(1f,-53f,0f,-54f,1f,-55f)
        g.lift(); g.lift()
        assertEquals(0, g.end(670))
    }

    @Test fun fourthContactAndCancelCannotSwitchTasks() {
        pair()
        g.add(3)
        g.three(0f,-40f,0f,-40f,0f,-40f)
        g.add(4)
        repeat(3) { g.lift() }
        assertEquals(0, g.end(670))
        pair()
        g.add(3)
        g.three(0f,-40f,0f,-40f,0f,-40f)
        g.cancel()
        assertEquals(0, g.end(670))
    }

    @Test fun pinchFocusIsStationaryAndClippedToClientBounds() {
        for (x in listOf(14f, 152f, 298f)) for (y in listOf(21f, 79f, 138f))
            for (direction in listOf(35f to 0f, 0f to 90f, -65f to 79f, 560f to -10f)) {
                val g = DockPinchGeometry(x,y,12f,20f,300f,140f,direction.first,direction.second,2.5f)
                val anchor = g.at(1f)
                var prior = 0f
                for (scale in listOf(.1f,.5f,1f,1.5f,3f,10f)) {
                    val p = g.at(scale)
                    assertTrue(p[0] in 11.999f..300.001f && p[2] in 11.999f..300.001f)
                    assertTrue(p[1] in 19.999f..140.001f && p[3] in 19.999f..140.001f)
                    assertEquals(anchor[0] + anchor[2], p[0] + p[2], .001f)
                    assertEquals(anchor[1] + anchor[3], p[1] + p[3], .001f)
                    val span = kotlin.math.hypot(p[2] - p[0], p[3] - p[1])
                    assertTrue(span >= prior && span > 0f)
                    prior = span
                }
            }
    }
}
