package com.aliothmoon.maafw.bridge

import com.aliothmoon.maafw.third.Ln
import com.aliothmoon.maafw.third.wrappers.InputManager
import io.mockk.every
import io.mockk.mockk
import io.mockk.mockkStatic
import io.mockk.unmockkStatic
import io.mockk.verify
import org.junit.After
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

class InputControlUtilsSendKeyTest {

    private val manager = mockk<InputManager>(relaxed = true)
    private val managerField = InputControlUtils::class.java.getDeclaredField("manager").apply { isAccessible = true }
    private var original: Any? = null

    @Before
    fun setUp() {
        mockkStatic(Ln::class, InputManager::class)
        every { InputManager.setDisplayId(any(), any()) } returns true
        original = managerField.get(null)
        managerField.set(null, manager)
    }

    @After
    fun tearDown() {
        managerField.set(null, original)
        unmockkStatic(Ln::class, InputManager::class)
    }

    /** DOWN 超时返回 false 时按键可能已经送达，不补 UP 就卡在按下状态 */
    @Test
    fun upIsStillSentWhenDownReportsFailure() {
        every { manager.injectInputEvent(any(), any()) } returnsMany listOf(false, true)

        assertFalse(InputControlUtils.sendKey(67, 2))

        verify(exactly = 2) { manager.injectInputEvent(any(), any()) }
    }

    @Test
    fun succeedsOnlyWhenBothHalvesAreDelivered() {
        every { manager.injectInputEvent(any(), any()) } returns true
        assertTrue(InputControlUtils.sendKey(66, 2))

        every { manager.injectInputEvent(any(), any()) } returnsMany listOf(true, false)
        assertFalse(InputControlUtils.sendKey(66, 2))
    }

    @Test
    fun nothingIsSentWhenTheDisplayCannotBeSet() {
        every { InputManager.setDisplayId(any(), any()) } returns false

        assertFalse(InputControlUtils.sendKey(66, 2))

        verify(exactly = 0) { manager.injectInputEvent(any(), any()) }
    }
}
