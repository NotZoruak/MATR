package com.aliothmoon.maafw.log

import java.io.File

/**
 * 挑出要打进 zip 的文件；不删源、不写盘，纯函数好测
 *
 * 我们的日志分在两棵目录下（`log/` 与 `debug/`），有意不归拢成一棵：`debug/` 那份的路径
 * 在特权进程侧是硬解析的（见 `RemoteBootTrace`），挪了要连着改两边
 */
object LogExportCollector {

    const val EXPORT_DIR_NAME = LogCatalog.EXPORT_DIR

    /**
     * 会无限长的那几个目录只留近 7 天；其余（app.log、maa.log、触发日志）本身就有上限，全带
     *
     * 份数没上限的还要过体积预算，见 [plan]
     */
    const val ROLLING_KEEP_DAYS = 7

    private const val MS_PER_DAY = 24L * 60 * 60 * 1000

    /**
     * 按次或按轮堆文件的目录
     *
     * 加新目录时记得往这里补一条，否则一年后的导出包会有上千个文件
     */
    private val ROLLING_MARKERS = LogCatalog.ROLLING_DIRS.map { "/$it/" }

    /**
     * agent 以 PI 根为工作目录，日志写在它下面；外壳不知道这些文件会不会轮转，一律只收近 7 天
     *
     * [include] 是相对 [root] 的 glob，来自配方的 `logs.include`
     */
    data class PiLogs(val root: File, val include: List<String>)

    /** MaaFramework 轮转出的备份，份数不设上限；v6 起轮转完压成 `.log.gz` */
    private val MAAFW_BACKUP = Regex("""maafw\.bak\..+\.log(?:\.gz)?""")

    /** v6 轮转、压缩写到一半的文件：打不了码，进程被杀还会留下上百 MB 的孤儿 */
    private val MAAFW_TEMP = Regex("""maafw\.bak\..+\.tmp""")

    private val IMAGE_EXTENSIONS = setOf("png", "jpg", "jpeg")

    /**
     * 一次导出怎么装：[required] 全带；[texts]、[shellBackups]、[errorShots] 依次各先占剩余预算的一半；
     * [optional] 是必带之外的全部，前面没装下的在这里还有机会
     */
    data class Plan(
        val required: List<File>,
        val texts: List<File>,
        val shellBackups: List<File>,
        val errorShots: List<File>,
        val optional: List<File>,
    )

    /**
     * [piRoot] 下的日志外壳不知道会不会轮转，不能必带：一份不轮转的 agent 日志就能把别的全挤出包
     *
     * agent 的轮转备份九成是与外壳日志重复的事件行，一份却要占几 MB，排在最后
     */
    fun plan(files: List<File>, piRoot: File? = null): Plan {
        fun fromAgent(file: File) = piRoot != null && file.startsWith(piRoot)

        val (images, logs) = files.partition { it.extension.lowercase() in IMAGE_EXTENSIONS }
        val (backups, current) = logs.partition { MAAFW_BACKUP.matches(it.name) }
        val (agentBackups, shellBackups) = backups.partition(::fromAgent)
        val (texts, required) = current.partition { isRolling(it.invariantSeparatorsPath) || fromAgent(it) }

        val modified = files.associateWith { it.lastModified() }
        val newest = compareByDescending<File> { modified.getValue(it) }
        return Plan(
            required = required,
            texts = newestFirstAcrossDirs(texts, newest),
            shellBackups = shellBackups.sortedWith(newest),
            errorShots = images.filter(::isErrorShot).sortedWith(newest),
            optional = newestFirstAcrossDirs(texts + shellBackups + images, newest) + agentBackups.sortedWith(newest),
        )
    }

    private fun isErrorShot(file: File): Boolean =
        "/${LogCatalog.ON_ERROR_DIR}/" in file.invariantSeparatorsPath

    private fun newestFirstAcrossDirs(files: List<File>, newest: Comparator<File>): List<File> {
        return files.groupBy { it.parentFile }.values
            .flatMap { it.sortedWith(newest).withIndex() }
            .sortedWith(compareBy<IndexedValue<File>> { it.index }.thenBy(newest) { it.value })
            .map { it.value }
    }

    fun collect(roots: List<File>, now: Long, piLogs: PiLogs? = null): List<File> {
        val rollingCutoff = now - ROLLING_KEEP_DAYS * MS_PER_DAY
        val own = roots.asSequence()
            .filter { it.isDirectory }
            .flatMap { it.walkTopDown() }
            .filter { it.isFile }
            .filter { shouldExport(it, rollingCutoff) }
        val agents = piLogs?.let(::piLogFiles).orEmpty().filter { it.lastModified() >= rollingCutoff }
        return (own + agents).toList()
    }

    private fun shouldExport(file: File, rollingCutoff: Long): Boolean {
        val path = file.invariantSeparatorsPath
        // 上一次导出的 zip 不能再打进这一次，否则每导一次体积翻一倍
        if (path.contains("/$EXPORT_DIR_NAME/")) return false
        if (MAAFW_TEMP.matches(file.name)) return false
        if (!isRolling(path)) return true
        return file.lastModified() >= rollingCutoff
    }

    private fun isRolling(path: String): Boolean = ROLLING_MARKERS.any { path.contains(it) }

    /** 从各 glob 里不含通配符的那段目录开始走：PI 根下的资源文件成千上万 */
    fun piLogFiles(piLogs: PiLogs): Sequence<File> {
        if (piLogs.include.isEmpty() || !piLogs.root.isDirectory) return emptySequence()
        val patterns = piLogs.include.map(::globToRegex)
        val prefixes = piLogs.include.map(::staticPrefix).distinct()
        // 套在别的前缀里面的不再单走，免得同一棵子树走两遍
        val starts = prefixes.filterNot { p -> prefixes.any { q -> q != p && (q.isEmpty() || p.startsWith("$q/")) } }
        return starts.asSequence()
            .map { File(piLogs.root, it) }
            .filter { it.isDirectory }
            .flatMap { it.walkTopDown() }
            .filter { file ->
                val relative = file.relativeTo(piLogs.root).invariantSeparatorsPath
                // v6 把轮转备份就地压成 `.gz`，按原名写的 glob 也要认
                val uncompressed = relative.removeSuffix(".gz")
                patterns.any { it.matches(relative) || it.matches(uncompressed) }
            }
            .filter { it.isFile }
    }

    internal fun staticPrefix(glob: String): String =
        glob.split('/').dropLast(1).takeWhile { '*' !in it && '?' !in it }.joinToString("/")

    /** 与配方 `include` 同一套写法：`**` 跨目录，`*`、`?` 不跨 `/` */
    internal fun globToRegex(glob: String): Regex {
        val out = StringBuilder()
        var i = 0
        while (i < glob.length) {
            when {
                glob.startsWith("**/", i) -> {
                    out.append("(?:.*/)?")
                    i += 3
                }
                glob.startsWith("**", i) -> {
                    out.append(".*")
                    i += 2
                }
                else -> {
                    out.append(
                        when (val c = glob[i]) {
                            '*' -> "[^/]*"
                            '?' -> "[^/]"
                            else -> Regex.escape(c.toString())
                        },
                    )
                    i++
                }
            }
        }
        return Regex(out.toString())
    }
}
