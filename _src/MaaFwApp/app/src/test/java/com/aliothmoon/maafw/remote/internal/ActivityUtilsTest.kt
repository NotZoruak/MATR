package com.aliothmoon.maafw.remote.internal

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ActivityUtilsTest {

    @Test
    fun startResultSuccessfulFollowsAospRange() {
        assertTrue(ActivityUtils.isStartResultSuccessful(0))
        assertTrue(ActivityUtils.isStartResultSuccessful(2))
        assertTrue(ActivityUtils.isStartResultSuccessful(99))
        assertFalse(ActivityUtils.isStartResultSuccessful(-1))
        assertFalse(ActivityUtils.isStartResultSuccessful(-96))
        assertFalse(ActivityUtils.isStartResultSuccessful(100))
        assertFalse(ActivityUtils.isStartResultSuccessful(102))
    }

    @Test
    fun amStartOutputFailureDetectsErrorsAndAllowsDelivered() {
        assertFalse(ActivityUtils.isAmStartOutputFailure("Starting: Intent { cmp=com.example/.Main }", ""))
        assertFalse(
            ActivityUtils.isAmStartOutputFailure(
                "Warning: Activity not started, intent has been delivered to currently running top-most instance.",
                "",
            ),
        )
        assertFalse(
            ActivityUtils.isAmStartOutputFailure(
                "Warning: Activity not started, its current task has been brought to the front",
                "",
            ),
        )
        assertTrue(ActivityUtils.isAmStartOutputFailure("Error: Activity class {a/b} does not exist.", ""))
        assertTrue(ActivityUtils.isAmStartOutputFailure("Error type 3", ""))
        assertTrue(ActivityUtils.isAmStartOutputFailure("", "java.lang.SecurityException: Permission Denial"))
        assertTrue(ActivityUtils.isAmStartOutputFailure("Warning: Activity not started, unable to resolve Intent", ""))
    }
}
