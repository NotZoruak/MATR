package com.aliothmoon.maafw.remote.recovery

import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.io.IOException
import java.util.concurrent.TimeUnit

class RecoveryLeaseTest {

    @get:Rule
    val temp = TemporaryFolder()

    @Test
    fun `file lock fallback serializes holders and releases cleanly`() {
        val lockFile = File(temp.root, "journal.lock")
        val deadline1 = System.nanoTime() + TimeUnit.SECONDS.toNanos(1)
        val first = DefaultRecoveryLeaseAcquirer.acquireFileLock(lockFile, deadline1)
        assertNotNull(first)

        val deadline2 = System.nanoTime() + TimeUnit.MILLISECONDS.toNanos(80)
        val contended = DefaultRecoveryLeaseAcquirer.acquireFileLock(lockFile, deadline2)
        assertNull(contended)

        first!!.close()

        val deadline3 = System.nanoTime() + TimeUnit.SECONDS.toNanos(1)
        val reacquired = DefaultRecoveryLeaseAcquirer.acquireFileLock(lockFile, deadline3)
        assertNotNull(reacquired)
        reacquired!!.close()
    }

    @Test
    fun `isAddressInUse detects IOException message patterns`() {
        assertTrue(DefaultRecoveryLeaseAcquirer.isAddressInUse(IOException("Address already in use")))
        assertTrue(DefaultRecoveryLeaseAcquirer.isAddressInUse(RuntimeException(IOException("bind failed: EADDRINUSE"))))
        assertFalse(DefaultRecoveryLeaseAcquirer.isAddressInUse(IOException("Permission denied")))
    }
}
