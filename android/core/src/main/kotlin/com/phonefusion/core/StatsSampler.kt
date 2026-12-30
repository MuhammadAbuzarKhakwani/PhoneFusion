package com.phonefusion.core

import com.phonefusion.protocol.v1.CpuCore
import com.phonefusion.protocol.v1.ProcessInfo
import com.phonefusion.protocol.v1.StatsSample

/**
 * Turns successive readings of the kernel's statistics files into samples for the dashboard.
 * Rates (CPU busy per core, CPU share per process) need two readings, so the sampler keeps the
 * previous one. How text is obtained is injected, which keeps this class testable off the device.
 *
 * Cost matters: the sampler runs on the phone it is measuring. Reading one file per process is by far
 * the most expensive part (over 800 processes on the first test phone), so the process table is
 * refreshed only every [processEvery] samples and repeated in between; the cheap whole-system figures
 * are fresh in every sample.
 *
 * @param readFile returns a file's text, or null if it cannot be read
 * @param listPids the numeric directory names under /proc
 * @param run      runs a command and returns its output, or null (fallback for the battery only)
 */
class StatsSampler(
    private val readFile: (String) -> String?,
    private val listPids: () -> List<Int>,
    private val run: (String) -> String? = { null },
    private val pageSizeKb: Long = 4,
    private val maxProcesses: Int = 40,
    private val processEvery: Int = 3,
) {
    /** Reported for a pressure figure the kernel would not let the agent read. */
    companion object { const val UNAVAILABLE = -1f }

    private var previousCores: Map<Int, ProcParsers.CpuTimes> = emptyMap()
    private var previousProcessTicks: Map<Int, Long> = emptyMap()
    private var ticksAtLastProcessScan = 0L
    private var processTable: List<ProcessInfo> = emptyList()
    private var samplesTaken = 0
    private var lastBattery: Pair<Int, Float>? = null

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
        previousCores = cores
        val totalTicks = cores.values.sumOf { it.total }

        // Memory
        readFile("/proc/meminfo")?.let(ProcParsers::meminfo)?.let { m ->
            sample.setMemTotalKb(m["MemTotal"] ?: 0).setMemFreeKb(m["MemFree"] ?: 0)
                .setMemCachedKb((m["Cached"] ?: 0) + (m["Buffers"] ?: 0))
                .setSwapUsedKb(((m["SwapTotal"] ?: 0) - (m["SwapFree"] ?: 0)).coerceAtLeast(0))
        }

        // Pressure stall information. Some phones refuse these files even to the shell user.
        fun pressure(resource: String) = readFile("/proc/pressure/$resource")?.let(ProcParsers::pressureAvg10) ?: UNAVAILABLE
        sample.setPressureCpuAvg10(pressure("cpu")).setPressureMemoryAvg10(pressure("memory")).setPressureIoAvg10(pressure("io"))

        // Battery: two small files when the kernel exposes them. Starting "dumpsys battery" every second
        // was measured to be a noticeable part of the agent's own load, so it is only the fallback.
        val level = readFile("/sys/class/power_supply/battery/capacity")?.trim()?.toIntOrNull()
        val tenths = readFile("/sys/class/power_supply/battery/temp")?.trim()?.toIntOrNull()
        if (level != null && tenths != null) {
            sample.setBatteryPercent(level).setBatteryTempC(tenths / 10f)
        } else {
            if (samplesTaken % 30 == 0) lastBattery = run("dumpsys battery")?.let(ProcParsers::battery) ?: lastBattery
            lastBattery?.let { (l, t) -> sample.setBatteryPercent(l).setBatteryTempC(t) }
        }

        readFile("/proc/net/dev")?.let(ProcParsers::netBytes)?.let { (rx, tx) -> sample.setNetRxBytes(rx).setNetTxBytes(tx) }

        if (samplesTaken % processEvery == 0) processTable = scanProcesses(totalTicks, cores.size.coerceAtLeast(1))
        sample.addAllProcesses(processTable)

        samplesTaken++
        return sample.build()
    }

    /** The busiest processes since the previous scan, with readable names. */
    private fun scanProcesses(totalTicks: Long, coreCount: Int): List<ProcessInfo> {
        val elapsedTicks = totalTicks - ticksAtLastProcessScan
        val stats = listPids().mapNotNull { pid -> readFile("/proc/$pid/stat")?.let(ProcParsers::pidStat) }
        val hadPrevious = previousProcessTicks.isNotEmpty()

        val table = stats.map { stat ->
            val delta = (stat.cpuTicks - (previousProcessTicks[stat.pid] ?: stat.cpuTicks)).coerceAtLeast(0)
            // Share of one core, as "top" reports it: 100 means one core fully used.
            val percent = if (elapsedTicks > 0 && hadPrevious) delta * 100f * coreCount / elapsedTicks else 0f
            stat to percent
        }.sortedWith(compareByDescending<Pair<ProcParsers.PidStat, Float>> { it.second }.thenByDescending { it.first.rssPages })
            .take(maxProcesses)
            .map { (stat, percent) ->
                // Only the rows that will be shown pay for the two extra reads.
                ProcessInfo.newBuilder().setPid(stat.pid)
                    .setName(ProcParsers.displayName(readFile("/proc/${stat.pid}/cmdline"), stat.name))
                    .setState(ProcParsers.stateName(stat.state)).setPriority(stat.priority).setNice(stat.nice)
                    .setSchedulingGroup(readFile("/proc/${stat.pid}/cpuset")?.let(ProcParsers::schedulingGroup) ?: "")
                    .setRssKb(stat.rssPages * pageSizeKb).setCpuPercent(percent).build()
            }

        previousProcessTicks = stats.associate { it.pid to it.cpuTicks }
        ticksAtLastProcessScan = totalTicks
        return table
    }
}
