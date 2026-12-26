package com.aliothmoon.maafw.gradle

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

class PiInferenceModelsTest {

    @get:Rule
    val tmp = TemporaryFolder()

    private fun verify(backend: String, vararg files: String, interfaceJson: String = WITH_OVERLAY): List<String> {
        val root = tmp.newFolder()
        File(root, "interface.json").writeText(interfaceJson)
        (files.toList() + listOf("resource/pipeline/a.json", "resource_adb/pipeline/a.json")).forEach { rel ->
            File(root, rel).apply { parentFile.mkdirs() }.writeText("{}")
        }
        return verifySyncedPiAssets(root, backend)
    }

    private fun assertMissing(problems: List<String>, dir: String, vararg names: String) {
        assertEquals(problems.toString(), names.size, problems.size)
        names.forEach { name -> assertTrue(name, problems.any { it.startsWith(""""$dir" is missing "$name"""") }) }
    }

    @Test
    fun `a PI without models passes for both backends`() {
        assertEquals(emptyList<String>(), verify(INFERENCE_BACKEND_ONNX))
        assertEquals(emptyList<String>(), verify(INFERENCE_BACKEND_NCNN))
    }

    @Test
    fun `models shipped for both backends pass for either`() {
        val files = arrayOf(
            "resource/model/ocr/det.onnx", "resource/model/ocr/rec.onnx", "resource/model/ocr/keys.txt",
            "resource/model/ocr/det.ncnn.param", "resource/model/ocr/det.ncnn.bin",
            "resource/model/ocr/rec.ncnn.param", "resource/model/ocr/rec.ncnn.bin",
            "resource/model/detect/a/yolo.onnx", "resource/model/detect/a/yolo.ncnn.param",
            "resource/model/detect/a/yolo.ncnn.bin", "resource/model/detect/a/yolo.ncnn.json",
        )
        assertEquals(emptyList<String>(), verify(INFERENCE_BACKEND_ONNX, *files))
        assertEquals(emptyList<String>(), verify(INFERENCE_BACKEND_NCNN, *files))
    }

    @Test
    fun `onnx models alone fail for ncnn`() {
        val ocr = verify(INFERENCE_BACKEND_NCNN, "resource/model/ocr/det.onnx", "resource/model/ocr/rec.onnx", "resource/model/ocr/keys.txt")
        assertMissing(ocr, "resource/model/ocr", "det.ncnn.param", "det.ncnn.bin", "rec.ncnn.param", "rec.ncnn.bin")

        val overlay = verify(INFERENCE_BACKEND_NCNN, "resource_adb/model/classify/cls.onnx")
        assertMissing(overlay, "resource_adb/model/classify", "cls.ncnn.param", "cls.ncnn.bin", "cls.ncnn.json")
    }

    @Test
    fun `ncnn models alone fail for onnx`() {
        val problems = verify(INFERENCE_BACKEND_ONNX, "resource/model/detect/yolo.ncnn.param", "resource/model/detect/yolo.ncnn.bin")
        assertMissing(problems, "resource/model/detect", "yolo.onnx")
    }

    @Test
    fun `an ncnn OCR set may leave out det but not rec or keys`() {
        assertEquals(
            emptyList<String>(),
            verify(INFERENCE_BACKEND_NCNN, "resource/model/ocr/ja/rec.ncnn.param", "resource/model/ocr/ja/rec.ncnn.bin", "resource/model/ocr/ja/keys.txt"),
        )
        val detOnly = verify(INFERENCE_BACKEND_NCNN, "resource/model/ocr/det.ncnn.param", "resource/model/ocr/det.ncnn.bin")
        assertMissing(detOnly, "resource/model/ocr", "rec.ncnn.param", "rec.ncnn.bin", "keys.txt")
    }

    @Test
    fun `models outside MaaFramework's model directories are left alone`() {
        val files = arrayOf("resource/model/map/cls.onnx", "resource/model/map/ref.ncnn.param", "agent/model/detect/foo.onnx")
        assertEquals(emptyList<String>(), verify(INFERENCE_BACKEND_ONNX, *files))
        assertEquals(emptyList<String>(), verify(INFERENCE_BACKEND_NCNN, *files))
    }

    @Test
    fun `derived resources are checked when resource is omitted`() {
        val problems = verify(
            INFERENCE_BACKEND_NCNN, "resource/base/model/detect/yolo.onnx",
            interfaceJson = """{ "interface_version": 2 }""",
        )
        assertMissing(problems, "resource/base/model/detect", "yolo.ncnn.param", "yolo.ncnn.bin", "yolo.ncnn.json")
    }

    private companion object {
        const val WITH_OVERLAY = """{
            "interface_version": 2,
            "resource": [{ "name": "Official", "path": ["./resource"] }],
            "controller": [{ "name": "ADB", "type": "Adb", "attach_resource_path": ["./resource_adb"] }],
        }"""
    }
}
