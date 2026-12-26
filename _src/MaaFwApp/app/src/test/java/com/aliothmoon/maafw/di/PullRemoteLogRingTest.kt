package com.aliothmoon.maafw.di

import com.aliothmoon.maafw.RemoteService
import com.aliothmoon.maafw.log.LogCatalog
import io.mockk.every
import io.mockk.mockk
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import kotlin.random.Random

class PullRemoteLogRingTest {

    @get:Rule
    val temp = TemporaryFolder()

    private val remote = mutableMapOf<String, ByteArray>()
    private val service = mockk<RemoteService> {
        every { readRuntimeLogChunk(any(), any(), any()) } answers {
            val bytes = remote[firstArg<String>()] ?: ByteArray(0)
            val from = secondArg<Long>().toInt().coerceAtMost(bytes.size)
            bytes.copyOfRange(from, (from + thirdArg<Int>()).coerceAtMost(bytes.size))
        }
    }

    @Test
    fun `slots are pulled whole across chunks`() = runTest {
        val (first, second) = LogCatalog.REMOTE.slotNames()
        remote[first] = Random(1).nextBytes(300_000)
        remote[second] = Random(2).nextBytes(10)
        val dir = File(temp.root, "ring")

        val pulled = pullRemoteLogRing(service, dir)

        assertEquals(setOf(first, second), pulled.keys)
        assertArrayEquals(remote[first], pulled.getValue(first).readBytes())
        assertArrayEquals(remote[second], pulled.getValue(second).readBytes())
    }

    @Test
    fun `leftovers from the previous export are gone and empty slots leave no file`() = runTest {
        val dir = File(temp.root, "ring").apply { mkdirs() }
        val stale = File(dir, "stale.log").apply { writeText("old") }

        assertTrue(pullRemoteLogRing(service, dir).isEmpty())
        assertFalse(stale.exists())
    }

    @Test
    fun `a dead service yields what was read so far`() = runTest {
        val name = LogCatalog.REMOTE.slotNames().first()
        every { service.readRuntimeLogChunk(name, any(), any()) } answers {
            if (secondArg<Long>() == 0L) ByteArray(8) { 1 } else throw IllegalStateException("dead")
        }

        assertEquals(8L, pullRemoteLogRing(service, File(temp.root, "ring")).getValue(name).length())
    }
}
