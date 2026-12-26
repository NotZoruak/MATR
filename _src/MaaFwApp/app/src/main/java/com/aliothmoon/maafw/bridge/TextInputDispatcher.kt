package com.aliothmoon.maafw.bridge

import android.os.RemoteException
import android.view.KeyCharacterMap
import com.aliothmoon.maafw.ITextInputSink
import com.aliothmoon.maafw.constant.TextInputResult
import com.aliothmoon.maafw.third.Ln

/**
 * 文本输入统一分发：先走纯 ASCII 按键注入，映射不出（中文 / emoji / 混排）再走无障碍 ACTION_SET_TEXT
 *
 * 不走输入法：要换掉系统输入法，和用户自己的冲突；不走剪贴板：会覆盖用户剪贴板，密码也会进剪贴板历史
 */
object TextInputDispatcher {

    private const val TAG = "TextInput"
    private const val MAX_TEXT_BYTES = 16 * 1024

    @Volatile
    var sink: ITextInputSink? = null

    private val keyCharacterMap: KeyCharacterMap by lazy { KeyCharacterMap.load(KeyCharacterMap.VIRTUAL_KEYBOARD) }

    @JvmStatic
    fun input(text: String, displayId: Int, targetPackage: String?): Boolean =
        inputWithResult(text, displayId, targetPackage) == TextInputResult.OK

    /** 用户直视画面，不校验目标包名 */
    fun inputManually(text: String, displayId: Int): Int =
        dispatch(text, displayId) { it.setTextManually(displayId, text) }

    fun inputWithResult(text: String, displayId: Int, targetPackage: String?): Int =
        dispatch(text, displayId) { it.setText(displayId, targetPackage.orEmpty(), text) }

    private inline fun dispatch(text: String, displayId: Int, viaSink: (ITextInputSink) -> Int): Int {
        if (text.isEmpty()) return TextInputResult.OK
        if (text.toByteArray(Charsets.UTF_8).size > MAX_TEXT_BYTES) {
            Ln.w("$TAG: text too long chars=${text.length}")
            return TextInputResult.TEXT_TOO_LONG
        }
        // Virtual.kcm 会把重音符映射为死键、\r 映射为回车，只有可打印 ASCII 走按键注入
        if (isPrintableAscii(text)) {
            val events = keyCharacterMap.getEvents(text.toCharArray())
            if (events != null) {
                Ln.i("$TAG: route=keys chars=${text.length} events=${events.size} displayId=$displayId")
                return if (InputControlUtils.injectTextKeys(events, displayId)) {
                    TextInputResult.OK
                } else {
                    TextInputResult.KEY_INJECT_FAILED
                }
            }
        }
        return viaAccessibility(text, displayId, viaSink)
    }

    internal fun isPrintableAscii(text: String): Boolean {
        for (i in text.indices) {
            val c = text[i]
            if (c != '\n' && c != '\t' && (c.code < 0x20 || c.code > 0x7E)) {
                return false
            }
        }
        return true
    }

    private inline fun viaAccessibility(text: String, displayId: Int, viaSink: (ITextInputSink) -> Int): Int {
        val current = sink
        if (current == null) {
            Ln.w("$TAG: route=accessibility but no sink registered, app process may be gone")
            return TextInputResult.NO_SINK
        }
        val result = try {
            viaSink(current)
        } catch (e: RemoteException) {
            Ln.w("$TAG: text input sink died", e)
            sink = null
            return TextInputResult.NO_SINK
        }
        Ln.i("$TAG: route=accessibility chars=${text.length} displayId=$displayId result=$result")
        return result
    }
}
