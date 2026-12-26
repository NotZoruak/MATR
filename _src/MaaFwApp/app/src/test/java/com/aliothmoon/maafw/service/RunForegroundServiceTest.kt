package com.aliothmoon.maafw.service

import android.app.Notification
import android.content.Context
import android.service.notification.StatusBarNotification
import com.aliothmoon.maafw.runner.RunnerPhase
import io.mockk.every
import io.mockk.mockk
import io.mockk.verify
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class RunForegroundServiceTest {

    @Test
    fun `hasOrphanForegroundNotification detects only progress id with FGS flag`() {
        fun sbn(id: Int, flags: Int): StatusBarNotification {
            val notif = mockk<Notification>(relaxed = true)
            notif.flags = flags
            return mockk {
                every { this@mockk.id } returns id
                every { notification } returns notif
            }
        }

        assertFalse(RunForegroundService.hasOrphanForegroundNotification(null))
        assertFalse(RunForegroundService.hasOrphanForegroundNotification(emptyArray()))
        assertFalse(
            RunForegroundService.hasOrphanForegroundNotification(
                arrayOf(sbn(RunForegroundService.NOTIFICATION_ID + 1, Notification.FLAG_FOREGROUND_SERVICE)),
            ),
        )
        assertFalse(
            RunForegroundService.hasOrphanForegroundNotification(
                arrayOf(sbn(RunForegroundService.NOTIFICATION_ID, Notification.FLAG_ONGOING_EVENT)),
            ),
        )
        assertTrue(
            RunForegroundService.hasOrphanForegroundNotification(
                arrayOf(
                    sbn(2000, Notification.FLAG_AUTO_CANCEL),
                    sbn(
                        RunForegroundService.NOTIFICATION_ID,
                        Notification.FLAG_ONGOING_EVENT or Notification.FLAG_FOREGROUND_SERVICE,
                    ),
                ),
            ),
        )
    }

    @Test
    fun `reclaimOrphanForegroundIfNeeded skips while runner is busy`() {
        val context = mockk<Context>(relaxed = true)

        RunForegroundService.reclaimOrphanForegroundIfNeeded(context, RunnerPhase.Running)
        RunForegroundService.reclaimOrphanForegroundIfNeeded(context, RunnerPhase.Preparing)
        RunForegroundService.reclaimOrphanForegroundIfNeeded(context, RunnerPhase.Stopping)

        verify(exactly = 0) { context.getSystemService(any<String>()) }
        verify(exactly = 0) { context.startForegroundService(any()) }
    }
}
