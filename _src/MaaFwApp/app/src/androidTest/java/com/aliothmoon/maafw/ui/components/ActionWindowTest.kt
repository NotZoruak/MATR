package com.aliothmoon.maafw.ui.components

import android.webkit.WebView
import androidx.activity.ComponentActivity
import androidx.compose.material3.Text
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.viewinterop.AndroidView
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.theme.MaaFwTheme
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class ActionWindowTest {
    @get:Rule val compose = createAndroidComposeRule<ComponentActivity>()

    @Test
    fun titleAndCloseBelongToWindowEvenWithoutContent() {
        var open by mutableStateOf(true)
        var content by mutableStateOf("empty")
        val close = compose.activity.getString(R.string.common_close)
        compose.setContent {
            MaaFwTheme {
                if (open) ActionWindow("Window", onClose = { open = false }) {
                    when (content) {
                        "text" -> Text("Content")
                        "web" -> AndroidView(
                            modifier = Modifier.testTag("web"),
                            factory = { WebView(it) },
                            onRelease = { it.destroy() },
                        )
                    }
                }
            }
        }

        for (slot in listOf("empty", "text", "web", "empty")) {
            compose.runOnIdle { content = slot }
            if (slot == "text") compose.onNodeWithText("Content").assertIsDisplayed()
            if (slot == "web") compose.onNodeWithTag("web").assertExists()
            compose.onNodeWithText("Window").assertIsDisplayed()
            compose.onNodeWithContentDescription(close).assertIsDisplayed()
        }
        compose.onNodeWithTag("web").assertDoesNotExist()
        compose.onNodeWithContentDescription(close).performClick()
        compose.onNodeWithText("Window").assertDoesNotExist()
    }
}
