package com.aliothmoon.maafw.util

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class RomInfoTest {

    private fun props(vararg pairs: Pair<String, String>): (String) -> String {
        val map = mapOf(*pairs)
        return { key -> map[key].orEmpty() }
    }

    @Test
    fun xiaomi_isEitherHyperOsOrMiui() {
        assertTrue(RomInfo.isXiaomi(props("ro.mi.os.version.name" to "OS3.0")))
        assertTrue(RomInfo.isXiaomi(props("ro.miui.ui.version.name" to "V125")))
        assertFalse(RomInfo.isXiaomi(props("ro.vivo.os.name" to "Funtouch")))
    }

    @Test
    fun romDetector_detectsAllMajorRomsAndRespectsPrecedence() {
        assertEquals(
            Rom("hyperos", "2.0.1"),
            RomDetector.detect(props("ro.mi.os.version.name" to "OS2.0.1", "ro.miui.ui.version.name" to "V816")),
        )
        assertEquals(
            Rom("miui", "V140"),
            RomDetector.detect(props("ro.miui.ui.version.name" to "V140")),
        )
        assertEquals(
            Rom("originos", "5"),
            RomDetector.detect(props("ro.vivo.os.build.display.id" to "OriginOS 5", "ro.vivo.os.name" to "Funtouch")),
        )
        assertEquals(
            Rom("coloros", "V15.0.0"),
            RomDetector.detect(props("ro.build.version.oplusrom" to "V15.0.0")),
        )
        assertEquals(
            Rom("harmonyos", "4.2.0"),
            RomDetector.detect(props("hw_sc.build.platform.version" to "4.2.0", "ro.build.version.emui" to "EmotionUI_14")),
        )
        assertEquals(
            Rom("magicos", "9.0"),
            RomDetector.detect(props("ro.build.version.magic" to "MagicOS_9.0")),
        )
        assertEquals(
            Rom("emui", "12.0"),
            RomDetector.detect(props("ro.build.version.emui" to "EmotionUI_12.0")),
        )
        assertEquals(
            Rom("oneui", "6.1.1"),
            RomDetector.detect(props("ro.build.version.oneui" to "60101")),
        )
        assertEquals(
            Rom("zuxos", "1.1"),
            RomDetector.detect(props("ro.build.version.zuxos" to "1.1", "ro.build.version.zui" to "16")),
        )
        assertEquals(
            Rom("zui", "16.0"),
            RomDetector.detect(props("ro.build.version.zui" to "16.0")),
        )
        assertEquals(
            Rom("flyme", "11.0"),
            RomDetector.detect(props("ro.flyme.version.id" to "11.0")),
        )
        assertEquals(
            Rom("redmagicos", "10.0"),
            RomDetector.detect(props("ro.build.rom.id" to "RedMagicOS_10.0")),
        )
        assertEquals(
            Rom("myos", "14.5"),
            RomDetector.detect(props("ro.build.rom.id" to "MyOS 14.5")),
        )
        assertEquals(Rom("other", ""), RomDetector.detect(props()))
    }

    @Test
    fun romHelperPredicatesMatchExpectedFamilies() {
        assertTrue(Rom("coloros", "15").isColorOs)
        assertTrue(Rom("magicos", "9").isMagicOrEmui)
        assertTrue(Rom("harmonyos", "4").isMagicOrEmui)
        assertTrue(Rom("emui", "12").isMagicOrEmui)
        assertTrue(Rom("originos", "5").isOriginOs)
        assertTrue(Rom("funtouch", "14").isOriginOs)
        assertFalse(Rom("oneui", "6.1.1").isMagicOrEmui)
    }
}
