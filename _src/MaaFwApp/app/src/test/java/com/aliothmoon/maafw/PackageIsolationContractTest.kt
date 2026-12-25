package com.aliothmoon.maafw

import com.aliothmoon.maafw.constant.ShellDirs
import com.aliothmoon.maafw.remote.RemoteRuntimePaths
import com.aliothmoon.maafw.remote.recovery.RecoveryPaths
import com.aliothmoon.maafw.schedule.ScheduleAlarmManager
import com.aliothmoon.maafw.schedule.ScheduleExecutionService
import com.aliothmoon.maafw.service.AccessibilityHelperService
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.w3c.dom.Element
import javax.xml.parsers.DocumentBuilderFactory

class PackageIsolationContractTest {

    @Test
    fun debugBuild_usesDevApplicationIdSuffix() {
        if (BuildConfig.DEBUG) {
            assertTrue(
                "debug applicationId should end with .dev: ${BuildConfig.APPLICATION_ID}",
                BuildConfig.APPLICATION_ID.endsWith(".dev"),
            )
        }
    }

    @Test
    fun accessibilityServiceId_matchesComponentNameShortFormRule() {
        assertEquals(
            "com.aliothmoon.maafw/.service.AccessibilityHelperService",
            AccessibilityHelperService.serviceId("com.aliothmoon.maafw"),
        )
        // 带后缀或 profile 包名与源码 namespace 不同，不能生成前导点简写，否则系统会展开错误类名
        assertEquals(
            "com.aliothmoon.maafw.dev/com.aliothmoon.maafw.service.AccessibilityHelperService",
            AccessibilityHelperService.serviceId("com.aliothmoon.maafw.dev"),
        )
        assertEquals(
            "com.aliothmoon.maafw.m9a/com.aliothmoon.maafw.service.AccessibilityHelperService",
            AccessibilityHelperService.serviceId("com.aliothmoon.maafw.m9a"),
        )
        assertEquals(
            AccessibilityHelperService.serviceId(BuildConfig.APPLICATION_ID),
            AccessibilityHelperService.SERVICE_ID,
        )
    }

    @Test
    fun shellDirs_areScopedToApplicationId() {
        assertEquals(BuildConfig.APPLICATION_ID, ShellDirs.AGENT_DIR.name)
        assertTrue(RecoveryPaths.legacyScreenFlagFile().name.endsWith(BuildConfig.APPLICATION_ID))
        assertTrue(RecoveryPaths.leaseSocketName(0).endsWith(BuildConfig.APPLICATION_ID))
        if (BuildConfig.APPLICATION_ID != "com.aliothmoon.maafw") {
            assertTrue(RecoveryPaths.recoveryDir().name.startsWith("maafw_recovery_"))
            assertTrue(RemoteRuntimePaths.runtimeDir(0).contains("/maafw_runtime_"))
        } else {
            assertEquals("/data/local/tmp/maafw_runtime", RemoteRuntimePaths.runtimeDir(0))
        }
        assertEquals("/data/local/tmp/maafw_runtime", RemoteRuntimePaths.runtimeDirFor("com.aliothmoon.maafw", 0))
        assertEquals("/data/local/tmp/maafw_runtime_dev", RemoteRuntimePaths.runtimeDirFor("com.aliothmoon.maafw.dev", 0))
        assertEquals("/data/local/tmp/maafw_runtime_dev_u10", RemoteRuntimePaths.runtimeDirFor("com.aliothmoon.maafw.dev", 10))
    }

    @Test
    fun customActions_areScopedToApplicationId() {
        val prefix = "${BuildConfig.APPLICATION_ID}."
        assertTrue(ScheduleAlarmManager.ACTION_SCHEDULE_TRIGGER.startsWith(prefix))
        assertTrue(ScheduleExecutionService.ACTION_START_NOW.startsWith(prefix))
        assertTrue(ScheduleExecutionService.ACTION_CANCEL_RUN.startsWith(prefix))
    }

    @Test
    fun manifestProvidersAndCustomActions_useApplicationIdPlaceholder() {
        val manifestFile = TestSources.resolve("src/main/AndroidManifest.xml")
        val doc = DocumentBuilderFactory.newInstance().apply { isNamespaceAware = true }
            .newDocumentBuilder()
            .parse(manifestFile)
        val androidNs = "http://schemas.android.com/apk/res/android"

        val providers = doc.getElementsByTagName("provider")
        assertTrue(providers.length > 0)
        for (i in 0 until providers.length) {
            val el = providers.item(i) as Element
            val authorities = el.getAttributeNS(androidNs, "authorities")
            assertTrue(
                "provider authorities should start with \${applicationId}: $authorities",
                authorities.startsWith("\${applicationId}."),
            )
        }

        val actions = doc.getElementsByTagName("action")
        for (i in 0 until actions.length) {
            val el = actions.item(i) as Element
            val name = el.getAttributeNS(androidNs, "name")
            assertFalse(
                "custom action in Manifest should use \${applicationId} instead of hardcoded package: $name",
                name.startsWith("com.aliothmoon.maafw."),
            )
        }
    }
}
