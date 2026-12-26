package com.aliothmoon.maafw.gradle

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class ProfileDebugIconTest {

    @Test
    fun debugSuffixIsDotDev() {
        assertEquals(".dev", DEBUG_APP_ID_SUFFIX)
    }

    @Test
    fun profileDebugIconLayersProfileBitmapAndDevBadge() {
        val xml = profileDebugIconXml("ic_profile_launcher")

        assertTrue(xml.contains("<layer-list"))
        assertTrue(xml.contains("""android:drawable="@mipmap/ic_profile_launcher""""))
        assertTrue(xml.contains("""android:drawable="@drawable/ic_launcher_dev_badge""""))
    }
}
