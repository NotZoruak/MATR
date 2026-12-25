package com.aliothmoon.maafw.settings

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.domain.LabFeature
import io.mockk.every
import io.mockk.mockkObject
import io.mockk.unmockkObject
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class LabSettingsViewModelTest {

    private val testDispatcher = StandardTestDispatcher()
    private val featureA = LabFeature(id = "flag_a", titleRes = 1, descriptionRes = 2)
    private val featureB = LabFeature(id = "flag_b", titleRes = 3, descriptionRes = 4)

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
        mockkObject(MaaDispatchers)
        every { MaaDispatchers.IO } returns testDispatcher
    }

    @After
    fun tearDown() {
        unmockkObject(MaaDispatchers)
        Dispatchers.resetMain()
    }

    @Test
    fun `toggles and resets applicable features`() = runTest(testDispatcher) {
        val manager = LabSettingsManager(FakePreferencesDataStore(), listOf(featureA, featureB))
        manager.awaitLoaded()

        val vm = LabSettingsViewModel(manager)
        val job = backgroundScope.launch { vm.items.collect {} }
        advanceUntilIdle()

        assertEquals(listOf(false, false), vm.items.value.map { it.enabled })

        vm.setEnabled(featureA, true)
        advanceUntilIdle()

        assertEquals(listOf(true, false), vm.items.value.map { it.enabled })

        vm.resetAll()
        advanceUntilIdle()

        assertEquals(listOf(false, false), vm.items.value.map { it.enabled })

        job.cancel()
    }

    @Test
    fun `inapplicable feature is listed but cannot be enabled`() = runTest(testDispatcher) {
        val inapplicable = LabFeature(id = "flag_c", titleRes = 5, descriptionRes = 6, applicable = { false })
        val manager = LabSettingsManager(FakePreferencesDataStore(), listOf(featureA, inapplicable))
        manager.awaitLoaded()

        val vm = LabSettingsViewModel(manager)
        val job = backgroundScope.launch { vm.items.collect {} }
        advanceUntilIdle()

        assertEquals(listOf(true, false), vm.items.value.map { it.applicable })

        vm.setEnabled(inapplicable, true)
        advanceUntilIdle()

        assertEquals(listOf(false, false), vm.items.value.map { it.enabled })

        job.cancel()
    }
}
