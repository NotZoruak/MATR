package com.aliothmoon.maafw.privileged

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class PrimaryScreenKeepOnSyncTest {

    @Test
    fun `cold connect with screen saver off skips redundant ipc`() {
        val showing = MutableStateFlow(false)
        val sent = mutableListOf<Boolean>()
        val port = FakePrivilegedServicePort(service = recordingService(sent))
        port.emit(PrivilegedServiceState.Disconnected)
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
        try {
            PrimaryScreenKeepOnSync(showing, port, scope, Dispatchers.Unconfined).start()
            port.emit(PrivilegedServiceState.Connected)
            assertTrue(sent.isEmpty())
        } finally {
            scope.cancel()
        }
    }

    @Test
    fun `screen saver toggle syncs and deduplicates`() {
        val showing = MutableStateFlow(false)
        val sent = mutableListOf<Boolean>()
        val port = FakePrivilegedServicePort(service = recordingService(sent))
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
        try {
            PrimaryScreenKeepOnSync(showing, port, scope, Dispatchers.Unconfined).start()
            assertTrue(sent.isEmpty())

            showing.value = true
            showing.value = true
            showing.value = false
            showing.value = false

            assertEquals(listOf(true, false), sent)
        } finally {
            scope.cancel()
        }
    }

    @Test
    fun `activity and screen saver are or-combined and deduplicated`() {
        val showing = MutableStateFlow(false)
        val sent = mutableListOf<Boolean>()
        val port = FakePrivilegedServicePort(service = recordingService(sent))
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
        try {
            val sync = PrimaryScreenKeepOnSync(showing, port, scope, Dispatchers.Unconfined)
            sync.start()

            sync.setActivityKeepOn(true)
            showing.value = true
            sync.setActivityKeepOn(false)
            assertEquals(listOf(true), sent)

            showing.value = false
            assertEquals(listOf(true, false), sent)
        } finally {
            scope.cancel()
        }
    }

    @Test
    fun `reconnect while screen saver active resyncs to new service`() {
        val showing = MutableStateFlow(true)
        val sent1 = mutableListOf<Boolean>()
        val sent2 = mutableListOf<Boolean>()
        val port = FakePrivilegedServicePort(service = recordingService(sent1))
        port.emit(PrivilegedServiceState.Disconnected)
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
        try {
            PrimaryScreenKeepOnSync(showing, port, scope, Dispatchers.Unconfined).start()
            port.emit(PrivilegedServiceState.Connected)
            port.emit(PrivilegedServiceState.Died)
            port.service = recordingService(sent2)
            port.emit(PrivilegedServiceState.Connected)

            assertEquals(listOf(true), sent1)
            assertEquals(listOf(true), sent2)
        } finally {
            scope.cancel()
        }
    }

    @Test
    fun `remote error clears cache and retries on next connect`() {
        val showing = MutableStateFlow(true)
        val failing = object : FakePrivilegedService() {
            override fun setPrimaryScreenKeepOn(enabled: Boolean) {
                throw RuntimeException("binder dead")
            }
        }
        val sent2 = mutableListOf<Boolean>()
        val port = FakePrivilegedServicePort(service = failing)
        port.emit(PrivilegedServiceState.Disconnected)
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
        try {
            PrimaryScreenKeepOnSync(showing, port, scope, Dispatchers.Unconfined).start()
            port.emit(PrivilegedServiceState.Connected)
            port.emit(PrivilegedServiceState.Died)
            port.service = recordingService(sent2)
            port.emit(PrivilegedServiceState.Connected)

            assertEquals(listOf(true), sent2)
        } finally {
            scope.cancel()
        }
    }

    private fun recordingService(target: MutableList<Boolean>) = object : FakePrivilegedService() {
        override fun setPrimaryScreenKeepOn(enabled: Boolean) {
            super.setPrimaryScreenKeepOn(enabled)
            target += enabled
        }
    }
}
