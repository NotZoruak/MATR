package com.aliothmoon.maafw.config

import com.aliothmoon.maafw.config.backup.BackupAppInfo
import com.aliothmoon.maafw.config.backup.BackupFixtures
import com.aliothmoon.maafw.config.backup.ConfigBackupCodec
import com.aliothmoon.maafw.domain.ConfiguredTask
import com.aliothmoon.maafw.domain.RunConfiguration
import com.aliothmoon.maafw.domain.RunConfigurationId
import com.aliothmoon.maafw.domain.UserConfiguration
import com.aliothmoon.maafw.domain.duplicate
import com.aliothmoon.maafw.runner.RunDurationLimit
import com.aliothmoon.maafw.runner.RunPlanBuilder
import com.aliothmoon.maafw.runner.RunPlanResult
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream

class PerConfigRunDurationLimitTest {

    private val definition = BackupFixtures.definition

    @Test
    fun `duplicate preserves runDurationLimitMinutes and assigns fresh ids`() {
        val source = RunConfiguration(
            id = RunConfigurationId("orig"),
            name = "Daily",
            tasks = listOf(ConfiguredTask(taskName = "Daily")),
            runDurationLimitMinutes = 75,
        )

        val copy = source.duplicate(RunConfigurationId("copy"), "Daily Copy")

        assertEquals(75, copy.runDurationLimitMinutes)
        assertEquals(RunConfigurationId("copy"), copy.id)
        assertEquals("Daily Copy", copy.name)
        assertNotEquals(source.tasks.single().instanceId, copy.tasks.single().instanceId)
    }

    @Test
    fun `RunPlanBuilder freezes and clamps per-configuration duration limit`() {
        val cfg = RunConfiguration(
            id = RunConfigurationId("c1"),
            name = "Long",
            tasks = listOf(ConfiguredTask(taskName = "Daily")),
            runDurationLimitMinutes = 9999,
        )
        val user = UserConfiguration(
            initialized = true,
            configurations = listOf(cfg),
            activeConfigurationId = cfg.id,
        )

        val result = RunPlanBuilder.build(definition, user)
        assertTrue(result is RunPlanResult.Success)
        assertEquals(RunDurationLimit.MAX_MINUTES, (result as RunPlanResult.Success).plan.runDurationLimitMinutes)
    }

    @Test
    fun `serializer decodes legacy configuration without field as null and clamps out-of-range values`() = runTest {
        val legacyJson = """
            {"schemaVersion":1,"config":{"initialized":true,"configurations":[{"id":"c1","name":"Old","tasks":[]}],"activeConfigurationId":"c1"}}
        """.trimIndent()
        val legacy = UserConfigurationSerializer.readFrom(ByteArrayInputStream(legacyJson.toByteArray()))
        assertNull(legacy.configurations.single().runDurationLimitMinutes)

        val outOfRange = UserConfiguration(
            initialized = true,
            configurations = listOf(
                RunConfiguration(RunConfigurationId("low"), "Low", runDurationLimitMinutes = 0),
                RunConfiguration(RunConfigurationId("high"), "High", runDurationLimitMinutes = 5000),
            ),
            activeConfigurationId = RunConfigurationId("low"),
        )
        val out = ByteArrayOutputStream()
        UserConfigurationSerializer.writeTo(outOfRange, out)
        val reloaded = UserConfigurationSerializer.readFrom(ByteArrayInputStream(out.toByteArray()))
        assertEquals(RunDurationLimit.MIN_MINUTES, reloaded.configurations[0].runDurationLimitMinutes)
        assertEquals(RunDurationLimit.MAX_MINUTES, reloaded.configurations[1].runDurationLimitMinutes)
    }

    @Test
    fun `config backup preserves and clamps runDurationLimitMinutes`() {
        val user = UserConfiguration(
            initialized = true,
            configurations = listOf(
                RunConfiguration(RunConfigurationId("c1"), "A", runDurationLimitMinutes = 120),
                RunConfiguration(RunConfigurationId("c2"), "B", runDurationLimitMinutes = -10),
            ),
            activeConfigurationId = RunConfigurationId("c1"),
        )
        val backup = ConfigBackupCodec.export(
            config = user,
            definition = definition,
            schedules = emptyList(),
            appSettings = emptyMap(),
            app = BackupAppInfo("com.aliothmoon.maafw", "1.0"),
            exportedAt = 1L,
        )
        val restored = ConfigBackupCodec.restore(
            ConfigBackupCodec.decode(ConfigBackupCodec.encode(backup)),
            UserConfiguration(),
            definition,
        )
        assertEquals(120, restored.configurations[0].runDurationLimitMinutes)
        assertEquals(RunDurationLimit.MIN_MINUTES, restored.configurations[1].runDurationLimitMinutes)
    }
}
