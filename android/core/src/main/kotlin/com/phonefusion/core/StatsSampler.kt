package com.phonefusion.core

import com.phonefusion.protocol.v1.CpuCore
import com.phonefusion.protocol.v1.ProcessInfo
import com.phonefusion.protocol.v1.StatsSample

/**
 * Turns successive readings of the kernel's statistics files into samples for the dashboard.
 * Rates (CPU busy per core, CPU share per process) need two readings, so the sampler keeps the
 * previous one. How text is obtained is injected, which keeps this class testable off the device.
 *
 * @param readFile returns a file's text, or null if it cannot be read
 * @param listPids the numeric directory names under /proc
 * @param run      runs a command and returns its output, or null (used for "dumpsys battery")
 */
class StatsSampler(
    private val readFile: (String) -> String?,
    private val listPids: () -> List<Int>,
    private val run: (String) -> String? = { null },
    private val pageSizeKb: Long = 4,
    private val maxProcesses: Int = 40,
) {
    private var previousCores: Map<Int, ProcParsers.CpuTimes> = emptyMap()
    private var previousProcessTicks: Map<Int, Long> = emptyMap()
    private var previousTotalTicks = 0L

    fun sample(nowMs: Long): StatsSample {
        val sample = StatsSample.newBuilder().setTakenAtMs(nowMs)

        // CPU, per core
        val cores = readFile("/proc/stat")?.let(ProcParsers::cpuStat) ?: emptyMap()
        for ((index, times) in cores) {
            val before = previousCores[index]
            val frequency = readFile("/sys/devices/system/cpu/cpu$index/cpufreq/scaling_cur_freq")?.trim()?.toIntOrNull() ?: 0
            sample.addCores(CpuCore.newBuilder().setIndex(index)
                .setBusyPercent(if (before == null) 0f else ProcParsers.busyPercent(before, times))
                .setFrequencyKhz(frequency))
        }
        val totalTicks = cores.values.sumOf { it.total }
        val elapsedTicks = totalTicks - previousTotalTicks

        // Memory
        readFile("/proc/meminfo")?.let(ProcParsers::meminfo)?.let { m ->
            sample.setMemTotalKb(m["MemTotal"] ?: 0).setMemFreeKb(m["MemFree"] ?: 0)
                .setMemCachedKb((m["Cached"] ?: 0) + (m["Buffers"] ?: 0))
                .setSwapUsedKb(((m["SwapTotal"] ?: 0) - (m["SwapFree"] ?: 0)).coerceAtLeast(0))
        }

        // Pressure stall information
        sample.setPressureCpuAvg10(readFile("/proc/pressure/cpu")?.let(ProcParsers::pressureAvg10) ?: 0f)
        sample.setPressureMemoryAvg10(readFile("/proc/pressure/memory")?.let(ProcParsers::pressureAvg10) ?: 0f)
        sample.setPressureIoAvg10(readFile("/proc/pressure/io")?.let(ProcParsers::pressureAvg10) ?: 0f)

        // Battery and network
        run("dumpsys battery")?.let(ProcParsers::battery)?.let { (level, temperature) ->
            sample.setBatteryPercent(level).setBatteryTempC(temperature)
        }
        readFile("/proc/net/dev")?.let(ProcParsers::netBytes)?.let { (rx, tx) -> sample.setNetRxBytes(rx).setNetTxBytes(tx) }

        // Process table: the busiest processes since the previous sample
        val stats = listPids().mapNotNull { pid -> readFile("/proc/$pid/stat")?.let(ProcParsers::pidStat) }
        val ticksNow = stats.associate { it.pid to it.cpuTicks }
        val coreCount = cores.size.coerceAtLeast(1)
        stats.map { stat ->
            val delta = (stat.cpuTicks - (previousProcessTicks[stat.pid] ?: stat.cpuTicks)).coerceAtLeast(0)
            // Share of one core, as "top" reports it: 100 means one core fully used.
            val percent = if (elapsedTicks > 0 && previousProcessTicks.isNotEmpty()) delta * 100f * coreCount / elapsedTicks else 0f
            stat to percent
        }.sortedWith(compareByDescending<Pair<ProcParsers.PidStat, Float>> { it.second }.thenByDescending { it.first.rssPages })
            .take(maxProcesses)
            .forEach { (stat, percent) ->
                sample.addProcesses(ProcessInfo.newBuilder().setPid(stat.pid).setName(stat.name)
                    .setState(ProcParsers.stateName(stat.state)).setPriority(stat.priority).setNice(stat.nice)
                    .setSchedulingGroup(readFile("/proc/${stat.pid}/cpuset")?.let(ProcParsers::schedulingGroup) ?: "")
                    .setRssKb(stat.rssPages * pageSizeKb).setCpuPercent(percent))
            }

        previousCores = cores
        previousProcessTicks = ticksNow
        previousTotalTicks = totalTicks
        return sample.build()
    }
}
