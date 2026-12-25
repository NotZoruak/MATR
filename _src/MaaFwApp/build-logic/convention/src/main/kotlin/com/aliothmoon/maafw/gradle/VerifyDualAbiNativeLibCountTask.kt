package com.aliothmoon.maafw.gradle

import org.gradle.api.DefaultTask
import org.gradle.api.GradleException
import org.gradle.api.file.DirectoryProperty
import org.gradle.api.file.RegularFileProperty
import org.gradle.api.provider.Property
import org.gradle.api.tasks.Input
import org.gradle.api.tasks.InputDirectory
import org.gradle.api.tasks.OutputFile
import org.gradle.api.tasks.PathSensitive
import org.gradle.api.tasks.PathSensitivity
import org.gradle.api.tasks.TaskAction
import java.io.File

internal data class DualAbiLibCountReport(
    val arm64Count: Int,
    val x8664Count: Int,
    val warning: String? = null,
)

/**
 * Verifies that x86_64 ships at least as many `.so` libraries as arm64-v8a in a dual-ABI package
 *
 * Some x86_64 emulators (such as MuMu) pick the primary ABI of a dual-ABI APK by counting `.so`
 * files; when a single-ABI arm64 native library tips the count, the emulator installs the APK as
 * arm64-v8a under translation instead of native x86_64
 *
 * Debug builds merely report it: only distributed packages can be mis-installed this way
 */
internal fun verifyDualAbiNativeLibDirs(
    libRoot: File,
    strict: Boolean = true,
    abiSetting: String = "build.releaseAbi",
): DualAbiLibCountReport {
    val remedy = "either add the missing x86_64 binaries (for a prebuilt agent, list x86_64 in the profile's " +
        "agent.abi and ship them in agent.sourceDir; for MaaFramework, run scripts/setup_maa_framework.py " +
        "without --abi), or package a single ABI with $abiSetting=arm64-v8a in local.properties"
    val arm64 = libRoot.resolve("arm64-v8a").listFiles { f -> f.isFile && f.extension == "so" }
        ?.map { it.name }?.sorted().orEmpty()
    val x8664 = libRoot.resolve("x86_64").listFiles { f -> f.isFile && f.extension == "so" }
        ?.map { it.name }?.sorted().orEmpty()

    fun mismatch(message: String): DualAbiLibCountReport {
        if (strict) throw GradleException("$message\nTo fix: $remedy")
        return DualAbiLibCountReport(arm64.size, x8664.size, "[ABI] $message\nBefore distributing: $remedy")
    }

    if (arm64.isEmpty() || x8664.isEmpty()) {
        return mismatch(
            "Dual-ABI native library directories are incomplete: arm64-v8a=${arm64.size}, " +
                "x86_64=${x8664.size} ($libRoot)",
        )
    }
    if (x8664.size < arm64.size) {
        val onlyArm64 = arm64 - x8664.toSet()
        val onlyX64 = x8664 - arm64.toSet()
        return mismatch(
            "x86_64 .so count (${x8664.size}) is smaller than arm64-v8a (${arm64.size}); " +
                "emulators such as MuMu may mis-select arm64-v8a for a dual-ABI package " +
                "(only arm64=$onlyArm64, only x86_64=$onlyX64)",
        )
    }
    val warning = if (x8664.size > arm64.size) {
        "[ABI] x86_64 .so count (${x8664.size}) exceeds arm64-v8a (${arm64.size})"
    } else {
        null
    }
    return DualAbiLibCountReport(arm64Count = arm64.size, x8664Count = x8664.size, warning = warning)
}

abstract class VerifyDualAbiNativeLibCountTask : DefaultTask() {

    @get:InputDirectory
    @get:PathSensitive(PathSensitivity.RELATIVE)
    abstract val mergedNativeLibsDir: DirectoryProperty

    @get:Input
    abstract val strict: Property<Boolean>

    @get:Input
    abstract val abiSetting: Property<String>

    @get:OutputFile
    abstract val markerFile: RegularFileProperty

    @TaskAction
    fun verify() {
        val report = verifyDualAbiNativeLibDirs(
            libRoot = mergedNativeLibsDir.get().asFile.resolve("lib"),
            strict = strict.get(),
            abiSetting = abiSetting.get(),
        )
        report.warning?.let { logger.warn(it) }
        markerFile.get().asFile.apply {
            parentFile.mkdirs()
            writeText("arm64-v8a=${report.arm64Count}\nx86_64=${report.x8664Count}\n")
        }
    }
}
