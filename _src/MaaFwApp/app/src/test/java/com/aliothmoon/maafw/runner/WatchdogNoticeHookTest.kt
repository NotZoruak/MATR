package com.aliothmoon.maafw.runner

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.domain.ControllerDefinition
import com.aliothmoon.maafw.domain.ResourceDefinition
import com.aliothmoon.maafw.domain.RunConfigurationId
import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.i18n.isResource
import com.aliothmoon.maafw.log.ProcessExitRecorder
import com.aliothmoon.maafw.log.TargetExitCause
import com.aliothmoon.maafw.log.TargetExitReport
import com.aliothmoon.maafw.notification.NotificationCenter
import com.aliothmoon.maafw.privileged.FakePrivilegedService
import com.aliothmoon.maafw.privileged.FakePrivilegedServicePort
import com.aliothmoon.maafw.privileged.WatchdogState
import io.mockk.clearMocks
import io.mockk.coEvery
import io.mockk.every
import io.mockk.mockk
import io.mockk.mockkObject
import io.mockk.unmockkObject
import io.mockk.verify
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.runTest
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Test
import java.time.ZoneId

@OptIn(ExperimentalCoroutinesApi::class)
class WatchdogNoticeHookTest {

    private val dispatcher = UnconfinedTestDispatcher()
    private val plan = RunPlan(
        projectName = "demo",
        projectVersion = "1",
        controller = ControllerDefinition(),
        resource = ResourceDefinition("default", listOf("./base")),
        runConfigurationId = RunConfigurationId("c1"),
        tasks = emptyList(),
    )

    private class RecordingJournal : RunJournal {
        val notes = mutableListOf<Pair<RunNote, UiText>>()
        override suspend fun begin(plan: RunPlan, executionId: String) = Unit
        override suspend fun end(executionId: String, reason: RunEndReason) = Unit
        override fun note(executionId: String, level: RunNote, text: UiText) {
            notes += level to text
        }
    }

    @Before
    fun setUp() {
        clearMocks(MaaDispatchers)
        every { MaaDispatchers.IO } returns dispatcher
    }

    private fun runContext(journal: RunJournal) =
        RunContext(RunTrigger.Manual, RunMode.BACKGROUND, plan, journal = journal)

    /** 闭环 R1 #2：特权进程自己调 forceStop（如 PI 的 StopApp）不得弹误报提醒 */
    @Test
    fun selfForceStoppedTarget_doesNotWarnOrNotify() = runTest(dispatcher) {
        val state = MutableStateFlow(WatchdogState.WATCHING)
        val service = object : FakePrivilegedService() {
            override fun watchdogTargetPackage(): String = "com.example.target"
        }
        val recorder = mockk<ProcessExitRecorder>()
        coEvery { recorder.recordTarget("com.example.target") } returns TargetExitReport.SelfForceStopped
        val notifications = mockk<NotificationCenter>(relaxed = true)
        val journal = RecordingJournal()

        val hook = WatchdogNoticeHook(
            watchdogState = state,
            servicePort = FakePrivilegedServicePort(service),
            journal = journal,
            scope = backgroundScope,
            exitRecorder = recorder,
            notifications = notifications,
            keepAliveHintRes = { R.string.target_exit_oem_hint_miui },
            zone = ZoneId.of("UTC"),
        )
        hook.engage(runContext(journal))
        state.value = WatchdogState.APP_DIED

        assertTrue(journal.notes.isEmpty())
        verify(exactly = 0) { notifications.onRunAlert(any()) }
    }

    @Test
    fun backgroundKilledTarget_logsCauseAndOemHintAndNotifies() = runTest(dispatcher) {
        val state = MutableStateFlow(WatchdogState.WATCHING)
        val service = object : FakePrivilegedService() {
            override fun watchdogTargetPackage(): String = "com.example.target"
        }
        val recorder = mockk<ProcessExitRecorder>()
        coEvery { recorder.recordTarget("com.example.target") } returns TargetExitReport.Explained(
            TargetExitCause(TargetExitCause.Kind.BACKGROUND_KILL, 0L, "USER_REQUESTED, com.vivo.sps"),
        )
        val notifications = mockk<NotificationCenter>(relaxed = true)
        val journal = RecordingJournal()

        val hook = WatchdogNoticeHook(
            watchdogState = state,
            servicePort = FakePrivilegedServicePort(service),
            journal = journal,
            scope = backgroundScope,
            exitRecorder = recorder,
            notifications = notifications,
            keepAliveHintRes = { R.string.target_exit_oem_hint_vivo },
            zone = ZoneId.of("UTC"),
        )
        hook.engage(runContext(journal))
        state.value = WatchdogState.APP_DIED

        assertEquals(3, journal.notes.size)
        assertTrue(journal.notes[0].second.isResource(R.string.run_log_app_process_gone))
        assertTrue(journal.notes[1].second.isResource(R.string.run_log_target_exit_background_kill))
        assertTrue(journal.notes[2].second.isResource(R.string.target_exit_oem_hint_vivo))
        verify(exactly = 1) {
            notifications.onRunAlert(match { it.isResource(R.string.notification_target_gone_background_kill) })
        }
    }

    @Test
    fun unavailableExitRecord_stillWarnsAndAppendsKeepAliveHint() = runTest(dispatcher) {
        val state = MutableStateFlow(WatchdogState.WATCHING)
        val service = object : FakePrivilegedService() {
            override fun watchdogTargetPackage(): String = "com.example.target"
        }
        val recorder = mockk<ProcessExitRecorder>()
        coEvery { recorder.recordTarget("com.example.target") } returns TargetExitReport.Unavailable
        val notifications = mockk<NotificationCenter>(relaxed = true)
        val journal = RecordingJournal()

        val hook = WatchdogNoticeHook(
            watchdogState = state,
            servicePort = FakePrivilegedServicePort(service),
            journal = journal,
            scope = backgroundScope,
            exitRecorder = recorder,
            notifications = notifications,
            keepAliveHintRes = { R.string.target_exit_oem_hint_generic },
            zone = ZoneId.of("UTC"),
        )
        hook.engage(runContext(journal))
        state.value = WatchdogState.APP_DIED

        assertEquals(2, journal.notes.size)
        assertTrue(journal.notes[0].second.isResource(R.string.run_log_app_process_gone))
        assertTrue(journal.notes[1].second.isResource(R.string.target_exit_oem_hint_generic))
        verify(exactly = 1) {
            notifications.onRunAlert(match { it.isResource(R.string.notification_target_gone_aborted) })
        }
    }

    companion object {
        @JvmStatic
        @BeforeClass
        fun mockAll() = mockkObject(MaaDispatchers)

        @JvmStatic
        @AfterClass
        fun unmockAll() = unmockkObject(MaaDispatchers)
    }
}
