package com.aliothmoon.maafw.log

import android.content.Context
import com.aliothmoon.maafw.FakeSharedPreferences
import com.aliothmoon.maafw.RemoteService
import com.aliothmoon.maafw.privileged.FakePrivilegedServicePort
import io.mockk.every
import io.mockk.mockk
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class ProcessExitRecorderTest {

    private val now = 1_700_000_000_000L
    private val servicePid = 4321
    private val game = "com.game"
    private var records = emptyList<ProcessExitRecord>()
    private var sinceForceStop = -1L

    private val service = mockk<RemoteService> {
        every { pid() } returns servicePid
        every { getProcessExitRecords(any(), any(), any()) } answers { records.toWireJson() }
        every { millisSinceForceStop(game) } answers { sinceForceStop }
    }
    private val prefs = FakeSharedPreferences()
    private val context = mockk<Context> {
        every { applicationContext } returns this@mockk
        every { getSharedPreferences(any(), any()) } returns prefs
    }
    private val recorder = ProcessExitRecorder(context, FakePrivilegedServicePort(service)) { File("unused") }
        .apply { clock = { now } }

    private fun exit(process: String, agoMs: Long, description: String?, pid: Int) = ProcessExitRecord(
        timestamp = now - agoMs,
        pid = pid,
        processName = process,
        reason = 10,
        reasonName = "USER_REQUESTED",
        detail = 21,
        detailName = "FORCE_STOP",
        status = 0,
        importance = 100,
        pssKb = 0,
        rssKb = 0,
        description = description,
    )

    @Test
    fun `without exit records a recent force stop of ours is still recognised`() = runTest {
        sinceForceStop = 12_000L
        assertEquals(TargetExitReport.SelfForceStopped, recorder.recordTarget(game))
    }

    @Test
    fun `without exit records and without a recent force stop the cause stays unknown`() = runTest {
        assertEquals(TargetExitReport.Unavailable, recorder.recordTarget(game))

        sinceForceStop = 10 * 60_000L
        assertEquals(TargetExitReport.Unavailable, recorder.recordTarget(game))
    }

    @Test
    fun `main process exit is found behind many child process exits`() = runTest {
        records = (1..6).map { exit("$game:child$it", agoMs = 1_000L * it, description = null, pid = 100 + it) } +
            exit(game, agoMs = 9_000L, description = "stop $game due to from pid $servicePid", pid = 99)

        assertEquals(TargetExitReport.SelfForceStopped, recorder.recordTarget(game))
    }

    @Test
    fun `someone else stopping the target is explained`() = runTest {
        records = listOf(exit(game, agoMs = 2_000L, description = "stop $game due to from pid 777", pid = 99))

        assertTrue(recorder.recordTarget(game) is TargetExitReport.Explained)
    }

    @Test
    fun `an old exit is not blamed for the current one`() = runTest {
        records = listOf(exit(game, agoMs = 3_600_000L, description = "stop $game due to from pid 777", pid = 99))

        assertEquals(TargetExitReport.Unavailable, recorder.recordTarget(game))
    }
}
