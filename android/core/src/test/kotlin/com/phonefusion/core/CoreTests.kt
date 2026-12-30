package com.phonefusion.core

import com.phonefusion.protocol.v1.Hello
import com.phonefusion.protocol.v1.MessageType
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream

class FrameCodecTest {
    private fun hex(bytes: ByteArray) = bytes.joinToString("") { "%02X".format(it) }

    // The same vector is asserted by the Windows tests (FrameCodecTests.The_wire_format_matches_the_specification_vector).
    @Test fun wireFormatMatchesTheSharedVector() {
        val out = ByteArrayOutputStream()
        FrameCodec.write(out, Channel.FILE, 0x02, 0x01020304, byteArrayOf(0xAA.toByte(), 0xBB.toByte()))
        assertEquals("00000002" + "02" + "02" + "01020304" + "AABB", hex(out.toByteArray()))
    }

    @Test fun aFrameSurvivesARoundTripIncludingALargeSequenceNumber() {
        val out = ByteArrayOutputStream()
        FrameCodec.write(out, Channel.CONTROL, 7, 0xDEADBEEFL, byteArrayOf(1, 2, 3))
        val input = ByteArrayInputStream(out.toByteArray())
        val frame = FrameCodec.read(input)!!
        assertEquals(Channel.CONTROL, frame.channel)
        assertEquals(7, frame.type)
        assertEquals(0xDEADBEEFL, frame.sequence)
        assertArrayEquals(byteArrayOf(1, 2, 3), frame.payload)
        assertNull(FrameCodec.read(input))
    }

    @Test fun anOversizedLengthIsRejectedBeforeAnythingIsAllocated() {
        val header = byteArrayOf(0xFF.toByte(), 0xFF.toByte(), 0xFF.toByte(), 0xFF.toByte(), 2, 1, 0, 0, 0, 0)
        assertThrows(ProtocolException::class.java) { FrameCodec.read(ByteArrayInputStream(header)) }
    }

    @Test fun anUnknownChannelAndATruncatedFrameAreRejected() {
        assertThrows(ProtocolException::class.java) { FrameCodec.read(ByteArrayInputStream(byteArrayOf(0, 0, 0, 0, 99, 1, 0, 0, 0, 0))) }
        assertThrows(ProtocolException::class.java) { FrameCodec.read(ByteArrayInputStream(byteArrayOf(0, 0, 0))) }
        assertThrows(ProtocolException::class.java) { FrameCodec.read(ByteArrayInputStream(byteArrayOf(0, 0, 0, 5, 1, 1, 0, 0, 0, 0, 9))) }
    }

    @Test fun aProtobufMessageTravelsInsideAFrame() {
        val hello = Hello.newBuilder().setProtocolVersion(1).setDeviceId("phone").setDeviceName("Pixel").build()
        val out = ByteArrayOutputStream()
        FrameCodec.write(out, Channel.CONTROL, MessageType.HELLO_VALUE, 1, hello.toByteArray())
        val frame = FrameCodec.read(ByteArrayInputStream(out.toByteArray()))!!
        assertEquals(MessageType.HELLO_VALUE, frame.type)
        assertEquals("Pixel", Hello.parseFrom(frame.payload).deviceName)
    }
}

class ProcParsersTest {
    private val stat1 = """
        cpu  1000 50 500 8000 100 0 20 0 0 0
        cpu0 600 30 300 3900 50 0 10 0 0 0
        cpu1 400 20 200 4100 50 0 10 0 0 0
        intr 12345 0 0
        ctxt 99999
    """.trimIndent()

    private val stat2 = """
        cpu  1300 50 600 8500 100 0 20 0 0 0
        cpu0 850 30 350 3950 50 0 10 0 0 0
        cpu1 450 20 250 4550 50 0 10 0 0 0
    """.trimIndent()

    @Test fun perCoreLinesAreReadAndTheSummaryLineIsSkipped() {
        val cores = ProcParsers.cpuStat(stat1)
        assertEquals(setOf(0, 1), cores.keys)
        assertEquals(600L, cores[0]!!.user)
        assertEquals(3900L + 50L, cores[0]!!.idleAll)
    }

    @Test fun busyPercentIsWorkDoneOverTimeElapsedBetweenTwoSamples() {
        val before = ProcParsers.cpuStat(stat1)
        val after = ProcParsers.cpuStat(stat2)
        // cpu0: total +350 (250 user + 50 system + 50 idle), idle +50 -> 300/350 busy
        assertEquals(300f * 100 / 350, ProcParsers.busyPercent(before[0]!!, after[0]!!), 0.01f)
        // cpu1: total +550, idle +450 -> 100/550 busy
        assertEquals(100f * 100 / 550, ProcParsers.busyPercent(before[1]!!, after[1]!!), 0.01f)
        assertEquals(0f, ProcParsers.busyPercent(before[0]!!, before[0]!!), 0f)
    }

    @Test fun meminfoFieldsAreInKilobytes() {
        val m = ProcParsers.meminfo("MemTotal:        7654321 kB\nMemFree:          123456 kB\nCached:          2000000 kB\nSwapTotal:       4194300 kB\nSwapFree:        4000000 kB\nHugePages_Total:       0\n")
        assertEquals(7654321L, m["MemTotal"])
        assertEquals(123456L, m["MemFree"])
        assertEquals(0L, m["HugePages_Total"])
    }

    @Test fun pressureReadsTheSomeAvg10Figure() {
        val text = "some avg10=1.25 avg60=0.80 avg300=0.30 total=123456\nfull avg10=0.50 avg60=0.20 avg300=0.10 total=45678\n"
        assertEquals(1.25f, ProcParsers.pressureAvg10(text), 0.001f)
        assertEquals(0f, ProcParsers.pressureAvg10(""), 0f)
    }

    @Test fun aProcessNameWithSpacesAndParenthesesIsParsedFromTheLastParenthesis() {
        //                 1    2                 3 4 5 6 7 8 9 10 11 12 13 14  15 16 17 18 19  20 21 22    23      24
        val line = "4242 (my app (v2) :remote) S 1 2 3 0 -1 0 0  0  0  0  150 50 0  0  10 -10 12 0  9999 123456 2500 18446744073709551615"
        val stat = ProcParsers.pidStat(line)!!
        assertEquals(4242, stat.pid)
        assertEquals("my app (v2) :remote", stat.name)
        assertEquals('S', stat.state)
        assertEquals(150L, stat.utime)
        assertEquals(50L, stat.stime)
        assertEquals(10, stat.priority)
        assertEquals(-10, stat.nice)
        assertEquals(2500L, stat.rssPages)
        assertNull(ProcParsers.pidStat("garbage"))
        assertEquals("sleeping", ProcParsers.stateName('S'))
    }

    @Test fun networkTotalsExcludeLoopback() {
        val text = """
            Inter-|   Receive                                                |  Transmit
             face |bytes    packets errs drop fifo frame compressed multicast|bytes    packets errs drop fifo colls carrier compressed
                lo: 5000 10 0 0 0 0 0 0 5000 10 0 0 0 0 0 0
             wlan0: 1000000 900 0 0 0 0 0 0 200000 800 0 0 0 0 0 0
            rmnet0: 500 5 0 0 0 0 0 0 300 4 0 0 0 0 0 0
        """.trimIndent()
        assertEquals(1000500L to 200300L, ProcParsers.netBytes(text))
    }

    @Test fun batteryLevelAndTemperatureAreRead() {
        val text = "Current Battery Service state:\n  AC powered: false\n  level: 87\n  scale: 100\n  temperature: 312\n"
        val (level, temperature) = ProcParsers.battery(text)
        assertEquals(87, level)
        assertEquals(31.2f, temperature, 0.01f)
    }

    @Test fun schedulingGroupComesFromTheCpuset() {
        assertEquals("top-app", ProcParsers.schedulingGroup("/top-app\n"))
        assertEquals("background", ProcParsers.schedulingGroup("/background"))
        assertEquals("root", ProcParsers.schedulingGroup("/\n"))
    }

    @Test fun aReadableNameIsTakenFromTheCommandLine() {
        assertEquals("com.instagram.android", ProcParsers.displayName("com.instagram.android\u0000\u0000", "stagram.android"))
        assertEquals("com.phonefusion.agent.Main", ProcParsers.displayName("app_process\u0000/\u0000com.phonefusion.agent.Main\u00001000\u0000", "main"))
        assertEquals("com.genymobile.scrcpy.Server", ProcParsers.displayName("app_process\u0000/\u0000com.genymobile.scrcpy.Server\u00005.2\u0000scid=1\u0000", "main"))
        assertEquals("qcrilNrd", ProcParsers.displayName("/vendor/bin/hw/qcrilNrd\u0000-c\u00002\u0000", "main"))
        assertEquals("rcu_preempt", ProcParsers.displayName("", "rcu_preempt"))   // a kernel thread
        assertEquals("gone", ProcParsers.displayName(null, "gone"))             // exited between the two reads
    }

    @Test fun aPressureFileTheKernelRefusesIsReportedAsUnavailableNotAsZero() {
        // Seen on a Motorola with Android 15: /proc/pressure is denied even to the shell user.
        val files = mapOf("/proc/pressure/memory" to "some avg10=0.00 avg60=0 avg300=0 total=0\n")
        val sample = StatsSampler({ files[it] }, { emptyList() }).sample(1)
        assertEquals(StatsSampler.UNAVAILABLE, sample.pressureCpuAvg10, 0f)
        assertEquals(0f, sample.pressureMemoryAvg10, 0f)
        assertEquals(StatsSampler.UNAVAILABLE, sample.pressureIoAvg10, 0f)
    }

    @Test fun theProcessTableIsScannedOnlyEveryFewSamplesAndRepeatedInBetween() {
        var statReads = 0
        val sampler = StatsSampler(
            { path -> if (path == "/proc/5/stat") { statReads++; "5 (app) S 1 2 3 0 -1 0 0 0 0 0 10 0 0 0 20 0 1 0 100 1000 50 0" } else null },
            { listOf(5) }, processEvery = 3)
        val counts = (0 until 7).map { sampler.sample(it.toLong()).processesCount }
        assertEquals(List(7) { 1 }, counts)   // every sample still carries the table
        assertEquals(3, statReads)            // but it was read at samples 0, 3 and 6 only
    }

    @Test fun batteryComesFromTheKernelFilesWithoutStartingAProcessWhenTheyExist() {
        var commands = 0
        val files = mapOf("/sys/class/power_supply/battery/capacity" to "81\n", "/sys/class/power_supply/battery/temp" to "305\n")
        val sampler = StatsSampler({ files[it] }, { emptyList() }, { commands++; null })
        val sample = sampler.sample(1)
        assertEquals(81, sample.batteryPercent)
        assertEquals(30.5f, sample.batteryTempC, 0.01f)
        assertEquals(0, commands)
    }

    @Test fun withoutThoseFilesTheBatteryCommandRunsOnlyOccasionally() {
        var commands = 0
        val sampler = StatsSampler({ null }, { emptyList() }, { commands++; "  level: 64\n  temperature: 289\n" })
        repeat(31) { assertEquals(64, sampler.sample(it.toLong()).batteryPercent) }
        assertEquals(2, commands) // at the first sample and again at the thirty-first
    }

    @Test fun theSamplerTurnsTwoReadingsIntoRatesAndRanksTheBusiestProcessFirst() {
        fun pid(pid: Int, name: String, utime: Long) = "$pid ($name) R 1 2 3 0 -1 0 0 0 0 0 $utime 0 0 0 20 0 1 0 100 1000 ${pid * 10} 0"
        var files = mapOf(
            "/proc/stat" to stat1, "/proc/meminfo" to "MemTotal: 8000 kB\nMemFree: 1000 kB\nCached: 2000 kB\nBuffers: 500 kB\nSwapTotal: 4000 kB\nSwapFree: 3000 kB\n",
            "/proc/pressure/memory" to "some avg10=3.50 avg60=1 avg300=1 total=1\n",
            "/proc/1/stat" to pid(1, "init", 10), "/proc/77/stat" to pid(77, "encoder", 100), "/proc/77/cpuset" to "/top-app\n",
        )
        val sampler = StatsSampler({ files[it] }, { listOf(1, 77, 404) }, { if (it == "dumpsys battery") "  level: 64\n  temperature: 289\n" else null }, processEvery = 1)

        val first = sampler.sample(1000)
        assertEquals(2, first.coresCount)
        assertEquals(0f, first.getCores(0).busyPercent, 0f)        // no rate from a single reading
        assertEquals(2500L, first.memCachedKb)
        assertEquals(1000L, first.swapUsedKb)
        assertEquals(3.5f, first.pressureMemoryAvg10, 0.001f)
        assertEquals(64, first.batteryPercent)
        assertEquals(2, first.processesCount)                      // pid 404 has vanished and is skipped

        files = files + mapOf("/proc/stat" to stat2, "/proc/77/stat" to pid(77, "encoder", 400), "/proc/1/stat" to pid(1, "init", 10))
        val second = sampler.sample(2000)
        assertTrue(second.getCores(0).busyPercent > 80f)
        val top = second.getProcesses(0)
        assertEquals("encoder", top.name)
        assertEquals("top-app", top.schedulingGroup)
        // 300 ticks used out of 900 elapsed across 2 cores -> 300 * 100 * 2 / 900 = 66.7 % of one core
        assertEquals(66.67f, top.cpuPercent, 0.05f)
        assertEquals(0f, second.getProcesses(1).cpuPercent, 0f)
    }
}
