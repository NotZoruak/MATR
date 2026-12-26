package com.aliothmoon.maafw.runner

import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.constant.AndroidVersions
import com.aliothmoon.maafw.constant.VirtualDisplayStatus
import com.aliothmoon.maafw.domain.ControllerDefinition
import com.aliothmoon.maafw.domain.ResourceDefinition
import com.aliothmoon.maafw.domain.RunConfigurationId
import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.i18n.isResource
import com.aliothmoon.maafw.i18n.uiTextFormatted
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class DisplayHazardsTest {

    private val plan = RunPlan(
        projectName = "demo",
        projectVersion = "1",
        controller = ControllerDefinition(),
        resource = ResourceDefinition("官服", listOf("./base")),
        runConfigurationId = RunConfigurationId("c1"),
        tasks = emptyList(),
    )

    private class RecordingRunJournal : RunJournal {
        val notes = mutableListOf<Pair<RunNote, UiText>>()

        override suspend fun begin(plan: RunPlan, executionId: String) = Unit
        override suspend fun end(executionId: String, reason: RunEndReason) = Unit
        override fun note(executionId: String, level: RunNote, text: UiText) {
            notes += level to text
        }
    }

    private fun context(
        runMode: RunMode = RunMode.BACKGROUND,
        acknowledged: Set<ConfirmToken> = emptySet(),
        journal: RunJournal = DiscardingRunJournal,
    ) = RunContext(RunTrigger.Manual, runMode, plan, acknowledged, journal = journal)

    private val both = DisplayHazards(smartResolution = true, eyeProtectionSource = "xiaomi:screen_paper_mode_enabled")

    private fun precheck(hazards: DisplayHazards) = DisplayHazardPrecheck { hazards }

    // ── 检查 ─────────────────────────────────────────────────────────

    @Test
    fun `nothing on passes`() = runTest {
        assertEquals(Verdict.Pass, precheck(DisplayHazards()).evaluate(context()))
    }

    @Test
    fun `smart resolution is asked first and only in background mode`() = runTest {
        val background = precheck(both).evaluate(context())
        assertTrue(background is Verdict.NeedsConfirmation)
        background as Verdict.NeedsConfirmation
        assertEquals(DisplayHazardPrecheck.SMART_RESOLUTION, background.token)
        assertTrue(background.prompt.isResource(R.string.precheck_smart_resolution_enabled))
        // 只是提醒：定时与悬浮窗照跑
        assertTrue(background.advisory)

        val foreground = precheck(both).evaluate(context(RunMode.FOREGROUND))
        assertEquals(DisplayHazardPrecheck.EYE_PROTECTION, (foreground as Verdict.NeedsConfirmation).token)
    }

    /** 点了没反应最难查，排在最前；只是提醒，定时照跑 */
    @Test
    fun `restricted adb input is asked before display settings`() = runTest {
        val verdict = precheck(both.copy(adbInputRestricted = true)).evaluate(context())

        verdict as Verdict.NeedsConfirmation
        assertEquals(DisplayHazardPrecheck.ADB_INPUT, verdict.token)
        assertTrue(verdict.prompt.isResource(R.string.precheck_adb_input_restricted))
        assertTrue(verdict.advisory)
    }

    @Test
    fun `eye protection is still asked after smart resolution is acknowledged`() = runTest {
        val verdict = precheck(both).evaluate(context(acknowledged = setOf(DisplayHazardPrecheck.SMART_RESOLUTION)))

        assertEquals(DisplayHazardPrecheck.EYE_PROTECTION, (verdict as Verdict.NeedsConfirmation).token)
        assertTrue(verdict.prompt.isResource(R.string.precheck_eye_protection_enabled))
    }

    @Test
    fun `both acknowledged passes without probing`() = runTest {
        var reads = 0
        val check = DisplayHazardPrecheck {
            reads++
            both
        }
        val acked = setOf(
            DisplayHazardPrecheck.ADB_INPUT,
            DisplayHazardPrecheck.SMART_RESOLUTION,
            DisplayHazardPrecheck.EYE_PROTECTION,
        )

        assertEquals(Verdict.Pass, check.evaluate(context(acknowledged = acked)))
        assertEquals(0, reads)
    }

    // ── 运行日志 ─────────────────────────────────────────────────────

    @Test
    fun `notice hook warns about every hazard that is on`() = runTest {
        val journal = RecordingRunJournal()

        val result = DisplayHazardNoticeHook({ both }, journal).engage(context(journal = journal))

        assertTrue(result is EngageResult.Engaged)
        assertEquals(listOf(RunNote.Warning, RunNote.Warning), journal.notes.map { it.first })
        assertTrue(journal.notes[0].second.isResource(R.string.run_log_smart_resolution_enabled))
        assertTrue(
            journal.notes[1].second.isResource(
                R.string.run_log_eye_protection_enabled,
                uiTextFormatted("xiaomi:screen_paper_mode_enabled"),
            ),
        )
    }

    @Test
    fun `notice hook warns about restricted adb input first`() = runTest {
        val journal = RecordingRunJournal()

        val result = DisplayHazardNoticeHook({ DisplayHazards(adbInputRestricted = true) }, journal)
            .engage(context(RunMode.FOREGROUND, journal = journal))

        assertTrue(result is EngageResult.Engaged)
        assertEquals(1, journal.notes.size)
        assertTrue(journal.notes[0].second.isResource(R.string.run_log_adb_input_restricted))
    }

    /** 兼容档只会出现在后台虚拟屏上；前台模式没有虚拟屏，旧屏的档位不该记进这一轮 */
    @Test
    fun `notice hook warns about a compat virtual display only in background mode`() = runTest {
        val journal = RecordingRunJournal()
        val hook = DisplayHazardNoticeHook(
            probe = { DisplayHazards() },
            journal = journal,
            virtualDisplayStatus = { VirtualDisplayStatus(displayId = 2, flagTier = 1, displayGroupId = 0) },
            sdkInt = { AndroidVersions.API_34_ANDROID_14 },
        )

        hook.engage(context(RunMode.BACKGROUND, journal = journal))
        assertEquals(1, journal.notes.size)
        assertTrue(journal.notes.single().second.isResource(R.string.run_log_virtual_display_compat))

        journal.notes.clear()
        assertTrue(hook.engage(context(RunMode.FOREGROUND, journal = journal)) is EngageResult.Skipped)
        assertTrue(journal.notes.isEmpty())
    }

    @Test
    fun `notice hook warns when full-tier virtual display lands in group 0 on Android 13+`() = runTest {
        val journal = RecordingRunJournal()
        val group0Status = VirtualDisplayStatus(displayId = 2, flagTier = 0, displayGroupId = 0)
        val hookApi33 = DisplayHazardNoticeHook(
            probe = { DisplayHazards() },
            journal = journal,
            virtualDisplayStatus = { group0Status },
            sdkInt = { AndroidVersions.API_33_ANDROID_13 },
        )

        assertTrue(hookApi33.engage(context(RunMode.BACKGROUND, journal = journal)) is EngageResult.Engaged)
        assertEquals(1, journal.notes.size)
        assertTrue(journal.notes.single().second.isResource(R.string.run_log_virtual_display_group0))

        // API 32 及以下没有 OWN_DISPLAY_GROUP，落入组 0 是正常态不告警
        journal.notes.clear()
        val hookApi32 = DisplayHazardNoticeHook(
            probe = { DisplayHazards() },
            journal = journal,
            virtualDisplayStatus = { group0Status },
            sdkInt = { AndroidVersions.API_32_ANDROID_12L },
        )
        assertTrue(hookApi32.engage(context(RunMode.BACKGROUND, journal = journal)) is EngageResult.Skipped)
        assertTrue(journal.notes.isEmpty())

        // 独立显示组不告警
        val hookOwnGroup = DisplayHazardNoticeHook(
            probe = { DisplayHazards() },
            journal = journal,
            virtualDisplayStatus = { VirtualDisplayStatus(displayId = 2, flagTier = 0, displayGroupId = 2) },
            sdkInt = { AndroidVersions.API_34_ANDROID_14 },
        )
        assertTrue(hookOwnGroup.engage(context(RunMode.BACKGROUND, journal = journal)) is EngageResult.Skipped)
        assertTrue(journal.notes.isEmpty())
    }

    @Test
    fun `notice hook describes degraded VDM tiers by what they lost`() = runTest {
        val journal = RecordingRunJournal()
        suspend fun notesFor(tier: Int, focus: Boolean): List<Int> {
            journal.notes.clear()
            DisplayHazardNoticeHook(
                probe = { DisplayHazards() },
                journal = journal,
                virtualDisplayStatus = {
                    VirtualDisplayStatus(displayId = 2, usingVdm = true, flagTier = tier, displayGroupId = 3, hasOwnFocus = focus)
                },
                sdkInt = { AndroidVersions.API_35_ANDROID_15 },
            ).engage(context(RunMode.BACKGROUND, journal = journal))
            return listOf(
                R.string.run_log_vdm_without_focus,
                R.string.run_log_vdm_keyguard_bound,
                R.string.run_log_virtual_display_compat,
                R.string.run_log_virtual_display_group0,
            ).filter { id -> journal.notes.any { it.second.isResource(id) } }
        }
        assertEquals(emptyList<Int>(), notesFor(tier = 0, focus = true))
        assertEquals(listOf(R.string.run_log_vdm_without_focus), notesFor(tier = 1, focus = false))
        assertEquals(listOf(R.string.run_log_vdm_keyguard_bound), notesFor(tier = 2, focus = true))
        assertEquals(
            listOf(R.string.run_log_vdm_without_focus, R.string.run_log_vdm_keyguard_bound),
            notesFor(tier = 3, focus = false),
        )
    }

    @Test
    fun `notice hook ignores smart resolution in foreground mode`() = runTest {
        val journal = RecordingRunJournal()
        val hook = DisplayHazardNoticeHook({ DisplayHazards(smartResolution = true) }, journal)

        val result = hook.engage(context(RunMode.FOREGROUND, journal = journal))

        assertTrue(result is EngageResult.Skipped)
        assertEquals(emptyList<Pair<RunNote, UiText>>(), journal.notes)
    }
}
