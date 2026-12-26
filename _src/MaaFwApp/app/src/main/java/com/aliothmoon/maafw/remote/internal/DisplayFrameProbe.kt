package com.aliothmoon.maafw.remote.internal

import android.hardware.display.VirtualDisplay
import android.view.Surface
import androidx.annotation.VisibleForTesting
import com.aliothmoon.maafw.bridge.NativeBridgeLib
import com.aliothmoon.maafw.third.Ln

/** 静止界面本来就不出帧，光看帧计数分不出屏坏没坏，所以把输出 Surface 换走再换回，逼系统合成一帧 */
internal object DisplayFrameProbe {
    private const val TAG = "DisplayFrameProbe"
    private const val PASSIVE_WAIT_MS = 100L

    /** 换走与换回挨着会被合并成没换过，逼不出帧 */
    private const val DETACH_MS = 50L
    private const val FRAME_TIMEOUT_MS = 1_000L
    private const val POLL_MS = 10L
    private const val ATTEMPTS = 2

    fun stillComposes(display: VirtualDisplay, output: Surface, width: Int, height: Int): Boolean {
        val spare = runCatching { DisplayHelper.newInstanceImagerReader(width, height) }
            .getOrElse {
                Ln.w("$TAG: spare surface unavailable, assume the display is alive", it)
                return true
            }
        return try {
            probe(
                frameCount = NativeBridgeLib::getFrameCount,
                detach = { display.surface = spare.surface },
                attach = { display.surface = output },
                sleepMs = Thread::sleep,
            )
        } catch (e: Exception) {
            Ln.w("$TAG: surface swap failed", e)
            false
        } finally {
            spare.close()
        }
    }

    @VisibleForTesting
    internal fun probe(
        frameCount: () -> Long,
        detach: () -> Unit,
        attach: () -> Unit,
        sleepMs: (Long) -> Unit,
    ): Boolean {
        val baseline = frameCount()
        fun frameWithin(timeoutMs: Long): Boolean {
            repeat((timeoutMs / POLL_MS).toInt()) {
                if (frameCount() != baseline) return true
                sleepMs(POLL_MS)
            }
            return frameCount() != baseline
        }

        if (frameWithin(PASSIVE_WAIT_MS)) return true
        repeat(ATTEMPTS) {
            try {
                detach()
                sleepMs(DETACH_MS)
            } finally {
                attach()
            }
            if (frameWithin(FRAME_TIMEOUT_MS)) return true
        }
        return false
    }
}
