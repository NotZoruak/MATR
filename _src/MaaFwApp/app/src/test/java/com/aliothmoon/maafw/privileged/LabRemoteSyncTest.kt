package com.aliothmoon.maafw.privileged

import com.aliothmoon.maafw.domain.LabFeature
import com.aliothmoon.maafw.settings.FakePreferencesDataStore
import com.aliothmoon.maafw.settings.LabSettingsManager
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit

class LabRemoteSyncTest {

    @Test
    fun `syncs only when connected and tracks flag updates`() = runBlocking {
        val flagA = LabFeature(id = "flag_a", titleRes = 1, descriptionRes = 2, syncToRemote = true)
        val flagB = LabFeature(id = "flag_b", titleRes = 3, descriptionRes = 4, syncToRemote = true)
        val localOnly = LabFeature(id = "local_only", titleRes = 5, descriptionRes = 6, syncToRemote = false)
        val labSettings = LabSettingsManager(FakePreferencesDataStore(), listOf(flagA, flagB, localOnly))
        labSettings.awaitLoaded()
        labSettings.setEnabled(flagA, true)
        labSettings.setEnabled(localOnly, true)
        withTimeout(5_000) { labSettings.remoteEnabledIds.first { it.isNotEmpty() } }

        val pushed = LinkedBlockingQueue<Set<String>>()
        val fakeService = object : FakePrivilegedService() {
            override fun setLabFlags(enabledIds: Array<out String>?) {
                super.setLabFlags(enabledIds)
                pushed.put(enabledIds?.toSet().orEmpty())
            }
        }
        val port = FakePrivilegedServicePort(service = fakeService)
        port.emit(PrivilegedServiceState.Disconnected)

        val scope = CoroutineScope(SupervisorJob())
        try {
            LabRemoteSync(labSettings, port, scope).start()
            assertNull(pushed.poll(150, TimeUnit.MILLISECONDS))

            port.emit(PrivilegedServiceState.Connected)
            assertEquals(setOf("flag_a"), pushed.poll(2, TimeUnit.SECONDS))

            labSettings.setEnabled(flagB, true)
            assertEquals(setOf("flag_a", "flag_b"), pushed.poll(2, TimeUnit.SECONDS))

            port.emit(PrivilegedServiceState.Died)
            labSettings.resetAll()
            withTimeout(5_000) { labSettings.remoteEnabledIds.first { it.isEmpty() } }
            assertNull(pushed.poll(150, TimeUnit.MILLISECONDS))

            port.emit(PrivilegedServiceState.Connected)
            assertEquals(emptySet<String>(), pushed.poll(2, TimeUnit.SECONDS))
        } finally {
            scope.cancel()
        }
    }
}
