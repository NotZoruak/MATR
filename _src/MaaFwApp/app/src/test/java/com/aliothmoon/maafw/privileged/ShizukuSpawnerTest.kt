package com.aliothmoon.maafw.privileged

import io.mockk.every
import io.mockk.mockk
import io.mockk.mockkObject
import io.mockk.unmockkObject
import io.mockk.verify
import moe.shizuku.server.IRemoteProcess
import moe.shizuku.server.IShizukuService
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import timber.log.Timber

class ShizukuSpawnerTest {

    private val server = mockk<IShizukuService>(relaxed = true)
    private val logged = mutableListOf<Throwable>()
    private val recordingTree = object : Timber.Tree() {
        override fun log(priority: Int, tag: String?, message: String, t: Throwable?) {
            t?.let(logged::add)
        }
    }

    @Before
    fun setUp() {
        Timber.plant(recordingTree)
        mockkObject(ShizukuSpawner, recordPrivateCalls = true)
        every { ShizukuSpawner["requireServer"]() } returns server
    }

    @After
    fun tearDown() {
        unmockkObject(ShizukuSpawner)
        Timber.uproot(recordingTree)
    }

    @Test
    fun spawnThrowsReadableErrorWhenNewProcessReturnsNull() {
        every { server.newProcess(any(), any(), any()) } returns null

        val error = assertThrows(IllegalStateException::class.java) { ShizukuSpawner.spawn("echo hi") }
        assertTrue(error.message.orEmpty().contains("newProcess returned null"))
    }

    @Test
    fun findProcessesReturnsEmptyWhenNewProcessReturnsNull() {
        every { server.newProcess(any(), any(), any()) } returns null

        assertEquals(emptyList<ResidualProcess>(), ShizukuSpawner.findProcesses("maafw"))
        assertTrue(logged.single().message.orEmpty().contains("newProcess returned null"))
    }

    @Test
    fun findProcessesDestroysProcessWhenStreamIsNull() {
        val process = mockk<IRemoteProcess>(relaxed = true)
        every { process.inputStream } returns null
        every { server.newProcess(any(), any(), any()) } returns process

        assertEquals(emptyList<ResidualProcess>(), ShizukuSpawner.findProcesses("maafw"))
        verify(exactly = 1) { process.destroy() }
        assertTrue(logged.single().message.orEmpty().contains("inputStream is null"))
    }
}
