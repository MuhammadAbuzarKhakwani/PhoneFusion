package com.phonefusion.core

/**
 * Parsers for the kernel's text interfaces under /proc. Pure functions over strings, so they are
 * tested on any JVM with captured samples; only the statistics agent touches the real files.
 *
 * Since Android 7 and 8 an ordinary app cannot read /proc/stat or another process's /proc/<pid>
 * entries, because they leak what other apps are doing. The agent can, because it runs as the
 * shell user. That difference is the point of OS2.
 */
object ProcParsers {

    /** Cumulative CPU time in clock ticks, as on one line of /proc/stat. */
    data class CpuTimes(val user: Long, val nice: Long, val system: Long, val idle: Long, val iowait: Long,
                        val irq: Long, val softirq: Long, val steal: Long) {
        val idleAll get() = idle + iowait
        val total get() = user + nice + system + idle + iowait + irq + softirq + steal
    }

    /** Per-core lines of /proc/stat ("cpu0 ...", "cpu1 ..."), keyed by core number. The summary "cpu" line is skipped. */
    fun cpuStat(text: String): Map<Int, CpuTimes> {
        val cores = sortedMapOf<Int, CpuTimes>()
        for (line in text.lineSequence()) {
            if (!line.startsWith("cpu") || line.length < 4 || !line[3].isDigit()) continue
            val parts = line.trim().split(Regex("\\s+"))
            val index = parts[0].substring(3).toIntOrNull() ?: continue
            val n = parts.drop(1).map { it.toLongOrNull() ?: 0L }
            fun at(i: Int) = n.getOrElse(i) { 0L }
            cores[index] = CpuTimes(at(0), at(1), at(2), at(3), at(4), at(5), at(6), at(7))
        }
        return cores
    }

    /** Share of the interval between two samples that a core spent doing work, 0 to 100. */
    fun busyPercent(previous: CpuTimes, current: CpuTimes): Float {
        val total = current.total - previous.total
        if (total <= 0) return 0f
        val idle = current.idleAll - previous.idleAll
        return ((total - idle).coerceIn(0, total) * 100f) / total
    }

    /** /proc/meminfo as field name to kilobytes. */
    fun meminfo(text: String): Map<String, Long> {
        val fields = HashMap<String, Long>()
        for (line in text.lineSequence()) {
            val colon = line.indexOf(':')
            if (colon <= 0) continue
            val value = line.substring(colon + 1).trim().split(Regex("\\s+")).firstOrNull()?.toLongOrNull() ?: continue
            fields[line.substring(0, colon)] = value
        }
        return fields
    }

    /**
     * The "some avg10" figure of a pressure-stall file (/proc/pressure/cpu, memory or io): the percentage
     * of the last ten seconds in which at least one task was stalled waiting for that resource.
     */
    fun pressureAvg10(text: String): Float {
        val line = text.lineSequence().firstOrNull { it.startsWith("some") } ?: return 0f
        return Regex("avg10=([0-9.]+)").find(line)?.groupValues?.get(1)?.toFloatOrNull() ?: 0f
    }

    data class PidStat(val pid: Int, val name: String, val state: Char, val utime: Long, val stime: Long,
                       val priority: Int, val nice: Int, val rssPages: Long) {
        val cpuTicks get() = utime + stime
    }

    /**
     * One /proc/<pid>/stat line. The process name is in parentheses and may itself contain spaces and
     * parentheses, so the fields after it are located from the LAST closing parenthesis.
     */
    fun pidStat(line: String): PidStat? {
        val open = line.indexOf('(')
        val close = line.lastIndexOf(')')
        if (open < 0 || close < open) return null
        val pid = line.substring(0, open).trim().toIntOrNull() ?: return null
        val rest = line.substring(close + 1).trim().split(Regex("\\s+"))
        // rest[0] is field 3 (state); field N is rest[N - 3].
        if (rest.size < 22) return null
        fun long(field: Int) = rest[field - 3].toLongOrNull() ?: 0L
        return PidStat(pid, line.substring(open + 1, close), rest[0].firstOrNull() ?: '?',
            long(14), long(15), long(18).toInt(), long(19).toInt(), long(24))
    }

    /**
     * A readable process name from /proc/<pid>/cmdline (arguments separated by NUL bytes).
     * The short name in /proc/<pid>/stat is cut to 15 characters and is just "main" for anything
     * started with app_process, so the command line is preferred:
     *   an app                   -> its full package name
     *   app_process / some.Class -> the class name
     *   /vendor/bin/hw/daemon    -> daemon
     * Kernel threads have an empty command line and keep their short name.
     */
    fun displayName(cmdline: String?, shortName: String): String {
        val args = cmdline?.split('\u0000')?.filter { it.isNotBlank() } ?: emptyList()
        if (args.isEmpty()) return shortName
        val first = args[0].trim()
        if (first.substringAfterLast('/').startsWith("app_process")) {
            val mainClass = args.drop(1).firstOrNull { '.' in it && '/' !in it && !it.startsWith("-") }
            return mainClass ?: shortName
        }
        return first.substringAfterLast('/').ifEmpty { shortName }
    }

    /** Human name for the single-letter state in /proc/<pid>/stat. */
    fun stateName(state: Char): String = when (state) {
        'R' -> "running"
        'S' -> "sleeping"
        'D' -> "blocked (I/O)"
        'Z' -> "zombie"
        'T', 't' -> "stopped"
        'I' -> "idle"
        'X', 'x' -> "dead"
        else -> state.toString()
    }

    /** Total bytes received and sent on all interfaces except loopback, from /proc/net/dev. */
    fun netBytes(text: String): Pair<Long, Long> {
        var rx = 0L
        var tx = 0L
        for (line in text.lineSequence()) {
            val colon = line.indexOf(':')
            if (colon <= 0) continue
            if (line.substring(0, colon).trim() == "lo") continue
            val n = line.substring(colon + 1).trim().split(Regex("\\s+"))
            if (n.size < 9) continue
            rx += n[0].toLongOrNull() ?: 0L
            tx += n[8].toLongOrNull() ?: 0L
        }
        return rx to tx
    }

    /** Battery level (percent) and temperature (degrees Celsius) from "dumpsys battery" output. */
    fun battery(text: String): Pair<Int, Float> {
        fun field(name: String) = Regex("^\\s*$name:\\s*(-?\\d+)", RegexOption.MULTILINE).find(text)?.groupValues?.get(1)?.toIntOrNull()
        return (field("level") ?: 0) to ((field("temperature") ?: 0) / 10f)
    }

    /** Android's scheduling group from /proc/<pid>/cpuset, e.g. "/top-app" becomes "top-app". */
    fun schedulingGroup(cpuset: String): String = cpuset.trim().trimStart('/').ifEmpty { "root" }
}
