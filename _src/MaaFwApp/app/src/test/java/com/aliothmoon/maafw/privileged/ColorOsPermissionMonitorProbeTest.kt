package com.aliothmoon.maafw.privileged

import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.util.ColorOsPermissionMonitor.Source
import com.aliothmoon.maafw.util.Rom
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ColorOsPermissionMonitorProbeTest {

    private val colorOs = Rom("coloros", "V16.0.0")

    @Test
    fun rootBackendWithEmptyPropSkipsShizukuCheck() = runTest {
        var shizukuCalled = false
        val result = ColorOsPermissionMonitorProbe.detect(
            backend = RemoteBackend.ROOT,
            rom = colorOs,
            prop = { "" },
            shizukuGrantDenied = {
                shizukuCalled = true
                true
            },
        )
        assertFalse(result.isRestricted)
        assertEquals(Source.PROP_EMPTY, result.source)
        assertFalse(shizukuCalled)
    }

    @Test
    fun shizukuBackendWithEmptyPropFallsBackToShizukuCheck() = runTest {
        val result = ColorOsPermissionMonitorProbe.detect(
            backend = RemoteBackend.SHIZUKU,
            rom = colorOs,
            prop = { "" },
            shizukuGrantDenied = { true },
        )
        assertTrue(result.isRestricted)
        assertEquals(Source.SHIZUKU_GRANT_DENIED, result.source)
    }

    @Test
    fun rootBackendWithPropTrueStillReportsRestricted() = runTest {
        val result = ColorOsPermissionMonitorProbe.detect(
            backend = RemoteBackend.ROOT,
            rom = colorOs,
            prop = { "true" },
            shizukuGrantDenied = { false },
        )
        assertTrue(result.isRestricted)
        assertEquals(Source.PROP, result.source)
    }
}
