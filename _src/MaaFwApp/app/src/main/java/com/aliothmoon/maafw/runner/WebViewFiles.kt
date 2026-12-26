package com.aliothmoon.maafw.runner

import java.io.File
import java.nio.file.Files
import java.nio.file.StandardCopyOption.ATOMIC_MOVE
import java.nio.file.StandardCopyOption.REPLACE_EXISTING

/** 只传固定原因，不能把网址、路径或脚本内容带进日志。 */
internal class WebViewInputError(val reason: String) : IllegalArgumentException(reason)

internal class WebViewFiles(root: File, output: String) {
    private val project = root.canonicalFile
    private val directory = project.resolve("webview")
    private val target: File

    init {
        if (output.isBlank() || output == "." || output == ".." || '/' in output || '\\' in output) {
            throw WebViewInputError("invalid output filename")
        }
        if (directory.canonicalFile != directory) throw WebViewInputError("invalid output directory")
        target = directory.resolve(output)
    }

    fun readScript(path: String): String {
        val file = project.resolve(path).canonicalFile
        if (File(path).isAbsolute || !file.startsWith(project)) throw WebViewInputError("script outside project")
        return file.readText(Charsets.UTF_8)
    }

    /** 写入期间任务可能被叫停。只在发布完整结果前检查一次，不触碰上一次的文件。 */
    fun writeResult(text: String, stillWaiting: () -> Boolean): Boolean {
        directory.mkdirs()
        val temp = File.createTempFile("result-", ".tmp", directory)
        try {
            temp.writeText(text, Charsets.UTF_8)
            if (!stillWaiting()) return false
            Files.move(temp.toPath(), target.toPath(), ATOMIC_MOVE, REPLACE_EXISTING)
            return true
        } finally {
            temp.delete()
        }
    }
}
