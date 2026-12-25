package com.aliothmoon.maafw.schedule

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class OemPowerHintsTest {

    @Test
    fun `known manufacturers map to their 9-tier hint`() {
        assertEquals(OemPowerHint.MIUI, OemPowerHints.hintFor("Xiaomi"))
        assertEquals(OemPowerHint.MIUI, OemPowerHints.hintFor("redmi"))
        assertEquals(OemPowerHint.MIUI, OemPowerHints.hintFor("POCO"))
        assertEquals(OemPowerHint.MIUI, OemPowerHints.hintFor("blackshark"))
        assertEquals(OemPowerHint.HUAWEI, OemPowerHints.hintFor("HUAWEI"))
        assertEquals(OemPowerHint.HONOR, OemPowerHints.hintFor("honor"))
        assertEquals(OemPowerHint.OPPO, OemPowerHints.hintFor("oppo"))
        assertEquals(OemPowerHint.OPPO, OemPowerHints.hintFor("realme"))
        assertEquals(OemPowerHint.OPPO, OemPowerHints.hintFor("OnePlus"))
        assertEquals(OemPowerHint.VIVO, OemPowerHints.hintFor("vivo"))
        assertEquals(OemPowerHint.VIVO, OemPowerHints.hintFor("iQOO"))
        assertEquals(OemPowerHint.SAMSUNG, OemPowerHints.hintFor("samsung"))
        assertEquals(OemPowerHint.LENOVO, OemPowerHints.hintFor("Lenovo"))
        assertEquals(OemPowerHint.ZTE, OemPowerHints.hintFor("ZTE"))
        assertEquals(OemPowerHint.ZTE, OemPowerHints.hintFor("nubia"))
        assertEquals(OemPowerHint.MEIZU, OemPowerHints.hintFor("Meizu"))
    }

    @Test
    fun `rom name takes precedence over manufacturer`() {
        assertEquals(OemPowerHint.HONOR, OemPowerHints.hintFor("HUAWEI", romName = "magicos"))
        assertEquals(OemPowerHint.MIUI, OemPowerHints.hintFor("Google", romName = "hyperos"))
        assertEquals(OemPowerHint.LENOVO, OemPowerHints.hintFor("motorola", romName = "zuxos"))
        assertEquals(OemPowerHint.ZTE, OemPowerHints.hintFor("other", romName = "redmagicos"))
        assertEquals(OemPowerHint.VIVO, OemPowerHints.hintFor("other", romName = "originos"))
    }

    @Test
    fun `unknown manufacturers get no hint`() {
        assertNull(OemPowerHints.hintFor("Google"))
        assertNull(OemPowerHints.hintFor(""))
    }
}
