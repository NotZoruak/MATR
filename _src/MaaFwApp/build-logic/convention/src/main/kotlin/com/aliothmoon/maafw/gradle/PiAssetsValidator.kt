package com.aliothmoon.maafw.gradle

import kotlinx.serialization.ExperimentalSerializationApi
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject
import java.io.File

/**
 * Lenient JSONC reader matching PiParser on the app side: upstream PIs routinely use comments and
 * trailing commas in interface.json
 */
@OptIn(ExperimentalSerializationApi::class)
private val piInterfaceJson = Json {
    ignoreUnknownKeys = true
    allowComments = true
    allowTrailingComma = true
}

/**
 * Checks that every resource directory Android can pass to `MaaResourcePostBundle` actually made it
 * into the synced PI tree with at least one file, and that the models in them fit [inferenceBackend]
 *
 * A profile that narrows `include` away from `resource_*&#47;**` (to keep desktop-only overlays out of
 * the APK) otherwise ships a clean build whose missing directory only surfaces on a device when the
 * user selects that resource or Adb controller and `prepare()` aborts. Empty directories count as
 * missing too because `packPiArchive` sets `includeEmptyDirs = false`
 */
internal fun verifySyncedPiAssets(piRoot: File, inferenceBackend: String = INFERENCE_BACKEND_ONNX): List<String> {
    val interfaceFile = File(piRoot, "interface.json")
    if (!interfaceFile.isFile) {
        return listOf("interface.json is missing")
    }

    val root = try {
        piInterfaceJson.parseToJsonElement(interfaceFile.readText()).jsonObject
    } catch (e: Exception) {
        return listOf("interface.json is not a valid JSON object: ${e.message}")
    }

    val problems = mutableListOf<String>()
    val resourceDirs = linkedSetOf<String>()

    // Android only drives Adb controllers (see ProjectLoader.resolveControllers); Win32/Linux/MacOS/PlayCover
    // overlays and resources scoped exclusively to non-Adb controllers are expected to be excluded by profiles
    // that trim desktop assets
    val controllers = (root["controller"] as? JsonArray).orEmpty().filterIsInstance<JsonObject>()
    val adbControllers = controllers.filter { it.string("type")?.equals("Adb", ignoreCase = true) == true }
    val adbControllerNames = adbControllers.mapNotNull { it.string("name") }.toSet()

    val resources = (root["resource"] as? JsonArray).orEmpty().filterIsInstance<JsonObject>()
    if (resources.isNotEmpty()) {
        resources.forEachIndexed { index, obj ->
            val supportedControllers = obj.stringList("controller")
            if (supportedControllers.isNotEmpty() && controllers.isNotEmpty() &&
                supportedControllers.none { it in adbControllerNames }
            ) {
                return@forEachIndexed
            }
            val name = obj.string("name") ?: "#$index"
            obj.stringList("path").forEach { rawPath ->
                checkResourceDir(piRoot, rawPath)?.let { reason ->
                    problems += """resource "$name": path "${rawPath.removePrefix("./")}" $reason"""
                } ?: resourceDirs.add(rawPath.removePrefix("./"))
            }
        }
    } else {
        // ProjectLoader.deriveResources falls back to subdirectories of resource/ when resource[] is omitted
        checkResourceDir(piRoot, "resource")?.let { reason ->
            problems += """resource/ $reason (interface.json declares no resource[])"""
        }
        File(piRoot, "resource").listFiles().orEmpty().filter { it.isDirectory }.mapTo(resourceDirs) { "resource/${it.name}" }
    }

    adbControllers.forEachIndexed { index, obj ->
        val name = obj.string("name") ?: "#$index"
        obj.stringList("attach_resource_path").forEach { rawPath ->
            checkResourceDir(piRoot, rawPath)?.let { reason ->
                problems += """controller "$name" (Adb): attach_resource_path "${rawPath.removePrefix("./")}" $reason"""
            } ?: resourceDirs.add(rawPath.removePrefix("./"))
        }
    }

    resourceDirs.forEach { problems += verifyInferenceModels(File(piRoot, it), it, inferenceBackend) }
    return problems
}

private const val OCR_MODEL_DIR = "model/ocr"

/** The only places MaaFramework loads models from inside a resource; models anywhere else belong to agents */
private val MODEL_DIRS = listOf(OCR_MODEL_DIR, "model/classify", "model/detect")

private val NCNN_SUFFIXES = listOf(".ncnn.param", ".ncnn.bin", ".ncnn.json")
private val MODEL_SUFFIXES = NCNN_SUFFIXES + ".onnx"

/**
 * Every model has to ship for [inferenceBackend] next to whatever other backend it ships for:
 * MaaFramework loads models lazily and never falls back, so a gap only shows up as failed recognitions
 */
private fun verifyInferenceModels(resourceDir: File, relDir: String, inferenceBackend: String): List<String> =
    MODEL_DIRS.flatMap { modelDir ->
        File(resourceDir, modelDir).walkTopDown().filter { it.isDirectory }.sortedBy { it.path }.flatMap { dir ->
            val files = dir.listFiles().orEmpty().filter { it.isFile }.map { it.name }.toSet()
            val models = files.mapNotNull { name ->
                MODEL_SUFFIXES.firstOrNull(name::endsWith)?.let(name::removeSuffix)
            }.toSet()
            requiredModelFiles(models, inferenceBackend, isOcr = modelDir == OCR_MODEL_DIR)
                .filterNot(files::contains)
                .map { """"$relDir/${dir.relativeTo(resourceDir).invariantSeparatorsPath}" is missing "$it" for inference=$inferenceBackend""" }
        }.toList()
    }

private fun requiredModelFiles(models: Set<String>, inferenceBackend: String, isOcr: Boolean): Set<String> {
    // MaaFramework only knows these two names in model/ocr
    val wanted = if (isOcr) models intersect setOf("det", "rec") else models
    return when {
        wanted.isEmpty() -> emptySet()
        inferenceBackend == INFERENCE_BACKEND_ONNX -> wanted.mapTo(linkedSetOf()) { "$it.onnx" }
        // rec and keys.txt are read from the same directory as det, only det may be left out
        isOcr -> (wanted + "rec").flatMapTo(linkedSetOf("keys.txt")) { listOf("$it.ncnn.param", "$it.ncnn.bin") }
        else -> wanted.flatMapTo(linkedSetOf()) { model -> NCNN_SUFFIXES.map { "$model$it" } }
    }
}

private fun checkResourceDir(piRoot: File, rawPath: String): String? {
    val normalized = rawPath.removePrefix("./")
    if (normalized.isBlank() || File(normalized).isAbsolute) {
        return "is not a relative path inside the PI root"
    }
    val rootNorm = piRoot.toPath().toAbsolutePath().normalize()
    val targetNorm = rootNorm.resolve(normalized).normalize()
    if (!targetNorm.startsWith(rootNorm) || targetNorm == rootNorm) {
        return "escapes the PI root"
    }
    val dir = targetNorm.toFile()
    if (!dir.isDirectory) {
        return "is missing"
    }
    if (dir.walkTopDown().none { it.isFile }) {
        return "contains no files"
    }
    return null
}

private fun JsonObject.string(key: String): String? =
    (this[key] as? JsonPrimitive)?.contentOrNull

private fun JsonObject.stringList(key: String): List<String> = when (val value = this[key]) {
    is JsonArray -> value.mapNotNull { (it as? JsonPrimitive)?.contentOrNull }
    is JsonPrimitive -> value.contentOrNull?.let(::listOf).orEmpty()
    else -> emptyList()
}
