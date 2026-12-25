package com.aliothmoon.maafw.domain

import com.aliothmoon.maafw.constant.AndroidVersions
import org.junit.Assert.assertEquals
import org.junit.Test

class VirtualDisplayBackendTest {

    @Test
    fun `VDM restored onto Android 13 falls back to legacy`() {
        assertEquals(
            VirtualDisplayBackend.LEGACY,
            VirtualDisplayBackend.resolve("VDM").effectiveOn(AndroidVersions.API_33_ANDROID_13),
        )
        assertEquals(
            VirtualDisplayBackend.VDM,
            VirtualDisplayBackend.resolve("VDM").effectiveOn(AndroidVersions.API_34_ANDROID_14),
        )
        assertEquals(
            VirtualDisplayBackend.LEGACY,
            VirtualDisplayBackend.LEGACY.effectiveOn(AndroidVersions.API_36_ANDROID_16),
        )
    }
}
