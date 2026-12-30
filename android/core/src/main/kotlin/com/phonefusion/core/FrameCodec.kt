package com.phonefusion.core

import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream

/** Logical channels of the PhoneFusion Protocol. Must match the Windows implementation. */
enum class Channel(val id: Int, val maxPayload: Int) {
    CONTROL(1, 64 * 1024),
    FILE(2, 1024 * 1024);

    companion object {
        fun of(id: Int): Channel? = entries.firstOrNull { it.id == id }
    }
}

class ProtocolException(message: String) : IOException(message)

class Frame(val channel: Channel, val type: Int, val sequence: Long, val payload: ByteArray)

/**
 * Wire format, all integers big-endian:
 *
 *     offset 0  u32  payload length (header not included)
 *     offset 4  u8   channel
 *     offset 5  u8   message type
 *     offset 6  u32  sequence number
 *     offset 10 ...  payload
 */
object FrameCodec {
    const val HEADER_SIZE = 10

    fun write(out: OutputStream, channel: Channel, type: Int, sequence: Long, payload: ByteArray, length: Int = payload.size) {
        if (length > channel.maxPayload) throw ProtocolException("payload of $length bytes exceeds the ${channel.maxPayload} byte limit")
        val header = ByteArray(HEADER_SIZE)
        putU32(header, 0, length.toLong())
        header[4] = channel.id.toByte()
        header[5] = type.toByte()
        putU32(header, 6, sequence)
        out.write(header)
        if (length > 0) out.write(payload, 0, length)
    }

    /**
     * Reads one frame, or returns null on a clean end of stream between frames.
     * The header is validated before the payload is allocated, so a peer cannot make the receiver
     * allocate more than the channel's limit by sending a large length field.
     */
    fun read(input: InputStream): Frame? {
        val header = ByteArray(HEADER_SIZE)
        val got = readUpTo(input, header, header.size)
        if (got == 0) return null
        if (got < header.size) throw ProtocolException("stream ended inside a frame header")

        val length = getU32(header, 0)
        val channel = Channel.of(header[4].toInt() and 0xFF) ?: throw ProtocolException("unknown channel ${header[4].toInt() and 0xFF}")
        if (length > channel.maxPayload) throw ProtocolException("frame of $length bytes exceeds the ${channel.maxPayload} byte limit")

        val payload = ByteArray(length.toInt())
        if (readUpTo(input, payload, payload.size) < payload.size) throw ProtocolException("stream ended inside a frame payload")
        return Frame(channel, header[5].toInt() and 0xFF, getU32(header, 6), payload)
    }

    private fun readUpTo(input: InputStream, buffer: ByteArray, count: Int): Int {
        var total = 0
        while (total < count) {
            val n = try { input.read(buffer, total, count - total) } catch (e: EOFException) { -1 }
            if (n < 0) break
            total += n
        }
        return total
    }

    private fun putU32(target: ByteArray, offset: Int, value: Long) {
        target[offset] = (value ushr 24).toByte()
        target[offset + 1] = (value ushr 16).toByte()
        target[offset + 2] = (value ushr 8).toByte()
        target[offset + 3] = value.toByte()
    }

    private fun getU32(source: ByteArray, offset: Int): Long =
        ((source[offset].toLong() and 0xFF) shl 24) or ((source[offset + 1].toLong() and 0xFF) shl 16) or
            ((source[offset + 2].toLong() and 0xFF) shl 8) or (source[offset + 3].toLong() and 0xFF)
}
