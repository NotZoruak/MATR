package com.aliothmoon.maafw.update

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import io.mockk.every
import io.mockk.mockk
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class AutoDownloadPolicyTest {

    @Test
    fun wifiOnly_usesTheActiveTransportRegardlessOfMetering() {
        val network = mockk<Network>()
        val capabilities = mockk<NetworkCapabilities>()
        val cm = mockk<ConnectivityManager>()
        val context = mockk<Context>()
        every { context.getSystemService(ConnectivityManager::class.java) } returns cm
        every { cm.activeNetwork } returns network
        every { cm.getNetworkCapabilities(network) } returns capabilities
        fun allowed() = AutoDownloadPolicy.WIFI_ONLY.allowsAutoDownload { isActiveNetworkWifi(context) }

        every { capabilities.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) } returns false
        every { cm.isActiveNetworkMetered } returns false
        assertFalse(allowed())
        every { capabilities.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) } returns true
        every { cm.isActiveNetworkMetered } returns true
        assertTrue(allowed())
        every { cm.getNetworkCapabilities(network) } returns null
        assertFalse(allowed())
        every { cm.activeNetwork } returns null
        assertFalse(allowed())
    }

    @Test
    fun fromStored_mapsLegacyBooleansAndEnumNames() {
        assertEquals(AutoDownloadPolicy.ALWAYS, AutoDownloadPolicy.fromStored("true"))
        assertEquals(AutoDownloadPolicy.ALWAYS, AutoDownloadPolicy.fromStored(" TRUE "))
        assertEquals(AutoDownloadPolicy.ALWAYS, AutoDownloadPolicy.fromStored("ALWAYS"))
        assertEquals(AutoDownloadPolicy.WIFI_ONLY, AutoDownloadPolicy.fromStored("WIFI_ONLY"))
        assertEquals(AutoDownloadPolicy.WIFI_ONLY, AutoDownloadPolicy.fromStored("wifi_only"))
        assertEquals(AutoDownloadPolicy.OFF, AutoDownloadPolicy.fromStored("false"))
        assertEquals(AutoDownloadPolicy.OFF, AutoDownloadPolicy.fromStored("OFF"))
        assertEquals(AutoDownloadPolicy.OFF, AutoDownloadPolicy.fromStored(""))
        assertEquals(AutoDownloadPolicy.OFF, AutoDownloadPolicy.fromStored("unexpected"))
    }

    @Test
    fun allowsAutoDownload_queriesTheNetworkOnlyForWifiOnly() {
        var queries = 0
        fun network(wifi: Boolean): () -> Boolean = { queries++; wifi }

        assertFalse(AutoDownloadPolicy.OFF.allowsAutoDownload(network(true)))
        assertTrue(AutoDownloadPolicy.ALWAYS.allowsAutoDownload(network(false)))
        assertEquals(0, queries)

        assertTrue(AutoDownloadPolicy.WIFI_ONLY.allowsAutoDownload(network(true)))
        assertFalse(AutoDownloadPolicy.WIFI_ONLY.allowsAutoDownload(network(false)))
        assertEquals(2, queries)
    }
}
