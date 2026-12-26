package com.aliothmoon.maafw.remote.internal

import android.os.Build
import com.aliothmoon.maafw.third.Ln
import io.mockk.clearMocks
import io.mockk.clearStaticMockk
import io.mockk.every
import io.mockk.just
import io.mockk.mockkObject
import io.mockk.mockkStatic
import io.mockk.runs
import io.mockk.unmockkObject
import io.mockk.unmockkStatic
import org.junit.After
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Test

class PermissionGrantHelperTest {

    private val commands = mutableListOf<String>()

    @Before
    fun setUp() {
        commands.clear()
        PermissionGrantHelper.resetForTest()
        clearMocks(RemoteUtils, AppOpsHelper)
        clearStaticMockk(Ln::class)
        every { Ln.i(any()) } just runs
        every { Ln.w(any()) } just runs
        every { Ln.e(any()) } just runs
        every { AppOpsHelper.set(any(), any(), any(), any()) } returns true
        every { RemoteUtils.shellExec(any(), any()) } answers {
            commands += firstArg<String>()
            0
        }
    }

    @After
    fun tearDown() {
        PermissionGrantHelper.resetForTest()
    }

    @Test
    fun `grantBackgroundUnrestricted batches commands into single shell plus cached phantom killer`() {
        PermissionGrantHelper.sdkInt = { Build.VERSION_CODES.UPSIDE_DOWN_CAKE }

        assertTrue(PermissionGrantHelper.grantBackgroundUnrestricted("com.example.app", 10123))
        assertEquals(2, commands.size)
        assertTrue(commands[0].contains("am set-standby-bucket com.example.app active"))
        assertTrue(commands[0].contains("am set-inactive com.example.app false"))
        assertTrue(commands[0].contains("am set-bg-restriction-level com.example.app unrestricted"))
        assertTrue(commands[1].contains("max_phantom_processes"))

        // 第二次不再重复跑 phantom killer 命令
        commands.clear()
        assertTrue(PermissionGrantHelper.grantBackgroundUnrestricted("com.example.app", 10123))
        assertEquals(1, commands.size)
    }

    @Test
    fun `disablePhantomProcessKiller retries after non-zero exit or exception`() {
        PermissionGrantHelper.sdkInt = { Build.VERSION_CODES.S }
        every { RemoteUtils.shellExec(any(), any()) } returnsMany listOf(1, -1, 0)

        assertFalse(PermissionGrantHelper.disablePhantomProcessKiller())
        assertFalse(PermissionGrantHelper.isPhantomKillerDisabled)

        assertFalse(PermissionGrantHelper.disablePhantomProcessKiller())
        assertFalse(PermissionGrantHelper.isPhantomKillerDisabled)

        assertTrue(PermissionGrantHelper.disablePhantomProcessKiller())
        assertTrue(PermissionGrantHelper.isPhantomKillerDisabled)

        // 成功后幂等命中缓存
        every { RemoteUtils.shellExec(any(), any()) } throws AssertionError("should stay cached")
        assertTrue(PermissionGrantHelper.disablePhantomProcessKiller())
    }

    @Test
    fun `disablePhantomProcessKiller skips shell below Android 12`() {
        PermissionGrantHelper.sdkInt = { Build.VERSION_CODES.R }
        every { RemoteUtils.shellExec(any(), any()) } throws AssertionError("must not exec below API 31")

        assertTrue(PermissionGrantHelper.disablePhantomProcessKiller())
    }

    @Test
    fun `isAccessibilityServiceListed normalizes short form and splits by colon`() {
        val baseFull = "com.aliothmoon.maafw/com.aliothmoon.maafw.service.AccessibilityHelperService"
        val baseShort = "com.aliothmoon.maafw/.service.AccessibilityHelperService"
        val devFull = "com.aliothmoon.maafw.dev/com.aliothmoon.maafw.service.AccessibilityHelperService"

        assertTrue(PermissionGrantHelper.isAccessibilityServiceListed(baseShort, baseFull))
        assertTrue(PermissionGrantHelper.isAccessibilityServiceListed(baseFull, baseShort))
        assertTrue(PermissionGrantHelper.isAccessibilityServiceListed("other.pkg/.Svc:$devFull", devFull))
        assertFalse(PermissionGrantHelper.isAccessibilityServiceListed(devFull, baseFull))
        assertFalse(PermissionGrantHelper.isAccessibilityServiceListed(devFull, baseShort))
        assertFalse(PermissionGrantHelper.isAccessibilityServiceListed("", baseShort))
    }

    companion object {
        @JvmStatic
        @BeforeClass
        fun mockAll() {
            mockkObject(RemoteUtils, AppOpsHelper)
            mockkStatic(Ln::class)
        }

        @JvmStatic
        @AfterClass
        fun unmockAll() {
            unmockkStatic(Ln::class)
            unmockkObject(RemoteUtils, AppOpsHelper)
        }
    }
}
