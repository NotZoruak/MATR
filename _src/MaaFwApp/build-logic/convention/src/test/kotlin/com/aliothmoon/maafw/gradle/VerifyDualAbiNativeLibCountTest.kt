package com.aliothmoon.maafw.gradle

import org.gradle.api.GradleException
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

class VerifyDualAbiNativeLibCountTest {

    @get:Rule
    val temp = TemporaryFolder()

    private fun seed(abi: String, vararg libs: String) {
        val dir = File(temp.root, abi).apply { mkdirs() }
        libs.forEach { File(dir, it).writeBytes(byteArrayOf(0)) }
    }

    @Test
    fun passesWhenCountsMatch() {
        seed("arm64-v8a", "liba.so", "libb.so")
        seed("x86_64", "liba.so", "libb.so")

        val report = verifyDualAbiNativeLibDirs(temp.root)
        assertEquals(2, report.arm64Count)
        assertEquals(2, report.x8664Count)
        assertNull(report.warning)
    }

    @Test
    fun warnsWhenX8664HasMoreLibraries() {
        seed("arm64-v8a", "liba.so")
        seed("x86_64", "liba.so", "libextra.so")

        val report = verifyDualAbiNativeLibDirs(temp.root)
        assertEquals(1, report.arm64Count)
        assertEquals(2, report.x8664Count)
        assertNotNull(report.warning)
    }

    @Test
    fun failsWhenX8664HasFewerLibraries() {
        seed("arm64-v8a", "liba.so", "libpiagent.so")
        seed("x86_64", "liba.so")

        val error = runCatching { verifyDualAbiNativeLibDirs(temp.root) }.exceptionOrNull()
        assertTrue(error is GradleException)
        assertTrue(error!!.message!!.contains("libpiagent.so"))
        assertTrue(error.message!!.contains("build.releaseAbi=arm64-v8a"))
    }

    @Test
    fun reportsInsteadOfFailingWhenNotStrict() {
        seed("arm64-v8a", "liba.so", "libpiagent.so")
        seed("x86_64", "liba.so")

        val report = verifyDualAbiNativeLibDirs(temp.root, strict = false, abiSetting = "build.debugAbi")
        assertEquals(2, report.arm64Count)
        assertEquals(1, report.x8664Count)
        assertTrue(report.warning!!.contains("libpiagent.so"))
        assertTrue(report.warning!!.contains("build.debugAbi=arm64-v8a"))
    }

    @Test
    fun failsWhenEitherAbiDirectoryIsEmpty() {
        seed("arm64-v8a", "liba.so")
        File(temp.root, "x86_64").mkdirs()

        val error = runCatching { verifyDualAbiNativeLibDirs(temp.root) }.exceptionOrNull()
        assertTrue(error is GradleException)
    }
}
