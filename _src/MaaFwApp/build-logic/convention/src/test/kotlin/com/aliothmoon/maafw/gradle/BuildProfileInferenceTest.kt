package com.aliothmoon.maafw.gradle

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class BuildProfileInferenceTest {

    @get:Rule
    val tmp = TemporaryFolder()

    @Test
    fun `inference defaults to onnx when omitted`() {
        val profile = parseBuildProfile("assets: ./pi\n", tmp.root)
        assertEquals(INFERENCE_BACKEND_ONNX, profile.inferenceBackend)
    }

    @Test
    fun `inference accepts onnx and ncnn`() {
        val onnx = parseBuildProfile("assets: ./pi\ninference: onnx\n", tmp.root)
        assertEquals(INFERENCE_BACKEND_ONNX, onnx.inferenceBackend)

        val ncnn = parseBuildProfile("assets: ./pi\ninference: ncnn\n", tmp.root)
        assertEquals(INFERENCE_BACKEND_NCNN, ncnn.inferenceBackend)
    }

    @Test
    fun `inference rejects unsupported or blank values`() {
        for (yaml in listOf("inference: vulkan\n", "inference: NCNN\n", "inference: \"\"\n")) {
            try {
                parseBuildProfile(yaml, tmp.root)
                fail("expected IllegalArgumentException for: $yaml")
            } catch (e: IllegalArgumentException) {
                assertTrue(e.message.orEmpty().contains("inference must be one of"))
            }
        }
    }

    @Test
    fun `buildSummary prints configured inference backend`() {
        val profile = parseBuildProfile("assets: ./pi\ninference: ncnn\n", tmp.root)
        val summary = buildSummary(
            profilePath = "/tmp/profile.yaml",
            profile = profile,
            versionName = "1.0.0",
            versionCode = 1,
            frameworkVersion = "v6.0.0",
            debugAbis = listOf("arm64-v8a"),
            releaseAbis = listOf("arm64-v8a"),
            releaseSigned = false,
        )
        assertTrue(summary.contains("inference"))
        assertTrue(summary.contains("ncnn"))
    }
}
