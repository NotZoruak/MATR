package com.aliothmoon.maafw.util

import com.aliothmoon.maafw.util.ColorOsPermissionMonitor.Source
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ColorOsPermissionMonitorTest {

    private val colorOs = Rom("coloros", "V16.0.0")
    private val otherRom = Rom("hyperos", "2.0")

    @Test
    fun nonColorOsSkipsProbe() {
        var probed = false
        val result = ColorOsPermissionMonitor.detect(
            rom = otherRom,
            prop = {
                probed = true
                "true"
            },
            shizukuGrantDenied = {
                probed = true
                true
            },
        )
        assertFalse(result.isRestricted)
        assertEquals(Source.NON_COLOROS, result.source)
        assertFalse(probed)
    }

    @Test
    fun propTrueMarksRestrictedWithoutShizukuCheck() {
        var shizukuCalled = false
        val result = ColorOsPermissionMonitor.detect(
            rom = colorOs,
            prop = { "true" },
            shizukuGrantDenied = {
                shizukuCalled = true
                false
            },
        )
        assertTrue(result.isRestricted)
        assertEquals(Source.PROP, result.source)
        assertFalse(shizukuCalled)
    }

    @Test
    fun propFalseAllowsWithoutShizukuCheck() {
        var shizukuCalled = false
        val result = ColorOsPermissionMonitor.detect(
            rom = colorOs,
            prop = { "FALSE" },
            shizukuGrantDenied = {
                shizukuCalled = true
                true
            },
        )
        assertFalse(result.isRestricted)
        assertEquals(Source.PROP, result.source)
        assertFalse(shizukuCalled)
    }

    @Test
    fun emptyPropFallsBackToShizukuCapabilityCheck() {
        val denied = ColorOsPermissionMonitor.detect(
            rom = colorOs,
            prop = { "" },
            shizukuGrantDenied = { true },
        )
        assertTrue(denied.isRestricted)
        assertEquals(Source.SHIZUKU_GRANT_DENIED, denied.source)

        val allowed = ColorOsPermissionMonitor.detect(
            rom = colorOs,
            prop = { "" },
            shizukuGrantDenied = { false },
        )
        assertFalse(allowed.isRestricted)
        assertEquals(Source.PROP_EMPTY, allowed.source)
    }

    @Test
    fun unknownPropValueDoesNotFallbackOrFalsePositive() {
        var shizukuCalled = false
        val result = ColorOsPermissionMonitor.detect(
            rom = colorOs,
            prop = { "unexpected" },
            shizukuGrantDenied = {
                shizukuCalled = true
                true
            },
        )
        assertFalse(result.isRestricted)
        assertEquals(Source.PROP_UNKNOWN, result.source)
        assertFalse(shizukuCalled)
    }
}
