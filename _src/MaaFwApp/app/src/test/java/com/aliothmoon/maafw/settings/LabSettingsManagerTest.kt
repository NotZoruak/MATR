package com.aliothmoon.maafw.settings

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.emptyPreferences
import com.aliothmoon.maafw.domain.LabFeature
import com.aliothmoon.maafw.domain.LabFeatures
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.emitAll
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.concurrent.atomic.AtomicInteger

internal class FakePreferencesDataStore(
    initial: Preferences = emptyPreferences(),
) : DataStore<Preferences> {
    private val state = MutableStateFlow(initial)
    private val mutex = Mutex()
    val editCount = AtomicInteger(0)

    override val data: Flow<Preferences> = state

    override suspend fun updateData(transform: suspend (t: Preferences) -> Preferences): Preferences =
        mutex.withLock {
            editCount.incrementAndGet()
            val updated = transform(state.value)
            state.value = updated
            updated
        }
}

class LabSettingsManagerTest {

    @Test
    fun `registered features have unique ids`() {
        val ids = LabFeatures.all.map { it.id }
        assertEquals(ids.size, ids.toSet().size)
    }

    @Test(expected = IllegalArgumentException::class)
    fun `invalid feature id is rejected`() {
        LabFeature(id = "Invalid-Id", titleRes = 1, descriptionRes = 2)
    }

    @Test
    fun `cold start awaitLoaded filters inapplicable and retired ids`() = runBlocking {
        val xiaomiFeature = LabFeature(
            id = "hyperos_dim_keep_alive",
            titleRes = 1,
            descriptionRes = 2,
            syncToRemote = true,
            applicable = { false },
        )
        val remoteFeature = LabFeature(
            id = "remote_experiment",
            titleRes = 3,
            descriptionRes = 4,
            syncToRemote = true,
        )
        val backing = FakePreferencesDataStore()
        backing.edit {
            it[LabSettingsManager.ENABLED_IDS_KEY] = setOf(
                xiaomiFeature.id,
                remoteFeature.id,
                "retired_flag",
            )
        }
        val gate = CompletableDeferred<Unit>()
        val delayedStore = object : DataStore<Preferences> by backing {
            override val data = flow {
                gate.await()
                emitAll(backing.data)
            }
        }

        val manager = LabSettingsManager(delayedStore, listOf(xiaomiFeature, remoteFeature))
        val ready = async { manager.awaitLoaded() }
        assertFalse(ready.isCompleted)

        gate.complete(Unit)
        ready.await()

        assertEquals(listOf(remoteFeature), manager.applicableFeatures)
        assertEquals(setOf(remoteFeature.id), manager.enabledIds.value)
        assertEquals(setOf(remoteFeature.id), manager.remoteEnabledIds.value)
        assertFalse(manager.isEnabled(xiaomiFeature))
        assertTrue(manager.isEnabled(remoteFeature))
        assertEquals(mapOf(remoteFeature to true), manager.states())
        assertEquals("remote_experiment", manager.formatForDiagnostics())
    }

    @Test
    fun `inapplicable feature cannot be enabled`() = runBlocking {
        val inapplicable = LabFeature(
            id = "hyperos_dim_keep_alive",
            titleRes = 1,
            descriptionRes = 2,
            applicable = { false },
        )
        val store = FakePreferencesDataStore()
        val manager = LabSettingsManager(store, listOf(inapplicable))
        manager.awaitLoaded()

        assertTrue(manager.applicableFeatures.isEmpty())
        manager.setEnabled(inapplicable, true)

        assertFalse(manager.isEnabled(inapplicable))
        assertTrue(manager.enabledIds.value.isEmpty())
        assertTrue(manager.states().isEmpty())
        assertEquals(0, store.editCount.get())
        assertEquals("none", manager.formatForDiagnostics())
    }

    @Test
    fun `toggling updates states remote ids and resetAll clears store`() = runBlocking {
        val localFeature = LabFeature(
            id = "local_experiment",
            titleRes = 1,
            descriptionRes = 2,
            syncToRemote = false,
        )
        val remoteFeature = LabFeature(
            id = "remote_experiment",
            titleRes = 3,
            descriptionRes = 4,
            syncToRemote = true,
        )
        val store = FakePreferencesDataStore()
        val manager = LabSettingsManager(store, listOf(localFeature, remoteFeature))
        manager.awaitLoaded()

        assertEquals(
            linkedMapOf(localFeature to false, remoteFeature to false),
            manager.states(),
        )

        manager.setEnabled(localFeature, true)
        manager.setEnabled(remoteFeature, true)

        // remoteEnabledIds 最后更新，等到它别的就都到位了
        val remoteIds = withTimeout(5_000) { manager.remoteEnabledIds.first { it.isNotEmpty() } }
        assertEquals(setOf(remoteFeature.id), remoteIds)
        assertTrue(manager.isEnabled(localFeature))
        assertTrue(manager.isEnabled(remoteFeature.id))
        assertEquals("local_experiment, remote_experiment", manager.formatForDiagnostics())

        manager.resetAll()
        withTimeout(5_000) { manager.remoteEnabledIds.first { it.isEmpty() } }
        assertTrue(manager.enabledIds.value.isEmpty())
        assertEquals("none", manager.formatForDiagnostics())
        assertEquals(
            linkedMapOf(localFeature to false, remoteFeature to false),
            manager.states(),
        )
    }
}
