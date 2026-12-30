package com.phonefusion.companion

import com.phonefusion.core.Channel
import com.phonefusion.core.FrameCodec
import com.phonefusion.core.ProtocolException
import com.phonefusion.protocol.v1.Capability
import com.phonefusion.protocol.v1.Goodbye
import com.phonefusion.protocol.v1.Heartbeat
import com.phonefusion.protocol.v1.HeartbeatAck
import com.phonefusion.protocol.v1.Hello
import com.phonefusion.protocol.v1.MessageType
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.IOException
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketTimeoutException
import kotlin.concurrent.thread

/**
 * The phone's end of the control channel. The laptop always dials; the phone listens.
 *
 * In this first version the server listens on the loopback interface only and is reached through an
 * ADB port forward, so the connection is carried inside the authenticated ADB transport. Listening on
 * the Wi-Fi interface is added together with mutual TLS (milestone M2), never before it.
 */
class ControlServer(
    private val deviceId: String,
    private val deviceName: String,
    private val appVersion: String,
    private val onState: (String) -> Unit,
    private val onConnected: () -> Unit = {},
) {
    private val senders = java.util.concurrent.CopyOnWriteArrayList<(Int, ByteArray) -> Unit>()

    /** Sends a message to the connected laptop, if there is one. Never throws. */
    fun sendToAll(type: Int, payload: ByteArray) {
        for (send in senders) try { send(type, payload) } catch (_: Exception) { }
    }

    companion object {
        const val PORT = 38917
        const val PROTOCOL_VERSION = 1
        private const val HEARTBEAT_MS = 2000
        private const val MISSED_LIMIT = 3
    }

    @Volatile private var server: ServerSocket? = null
    @Volatile private var running = false

    fun start() {
        if (running) return
        running = true
        thread(name = "pf-control-accept", isDaemon = true) {
            try {
                ServerSocket(PORT, 4, InetAddress.getLoopbackAddress()).use { listening ->
                    server = listening
                    onState("Waiting for the laptop")
                    while (running) {
                        val socket = listening.accept()
                        thread(name = "pf-control", isDaemon = true) { serve(socket) }
                    }
                }
            } catch (e: IOException) {
                if (running) onState("Control server stopped: ${e.message}")
            }
        }
    }

    fun stop() {
        running = false
        try { server?.close() } catch (_: IOException) { }
    }

    private fun serve(socket: Socket) {
        var reason = "laptop disconnected"
        try {
            socket.use {
                socket.tcpNoDelay = true
                // No message for three heartbeat intervals means the link is dead.
                socket.soTimeout = HEARTBEAT_MS * MISSED_LIMIT
                val input = BufferedInputStream(socket.getInputStream())
                val output = BufferedOutputStream(socket.getOutputStream())
                val writeLock = Any()
                var sequence = 0L

                fun send(type: Int, payload: ByteArray) = synchronized(writeLock) {
                    FrameCodec.write(output, Channel.CONTROL, type, ++sequence, payload)
                    output.flush()
                }

                send(MessageType.HELLO_VALUE, Hello.newBuilder()
                    .setProtocolVersion(PROTOCOL_VERSION).setAppVersion(appVersion)
                    .setDeviceId(deviceId).setDeviceName(deviceName)
                    .addCapabilities(Capability.NOTIFICATIONS)
                    .build().toByteArray())

                // Nothing else is accepted until the laptop's Hello validates.
                val first = FrameCodec.read(input) ?: throw ProtocolException("closed before Hello")
                if (first.channel != Channel.CONTROL || first.type != MessageType.HELLO_VALUE) throw ProtocolException("first message was not Hello")
                val peer = Hello.parseFrom(first.payload)
                if (peer.protocolVersion != PROTOCOL_VERSION) throw ProtocolException("laptop speaks protocol version ${peer.protocolVersion}")
                if (peer.deviceId.isEmpty()) throw ProtocolException("Hello has no device identifier")
                onState("Connected to ${peer.deviceName.ifEmpty { "laptop" }}")
                val sender: (Int, ByteArray) -> Unit = { type, payload -> send(type, payload) }
                senders.add(sender)
                try { onConnected() } catch (_: Exception) { }

                val beating = thread(name = "pf-heartbeat", isDaemon = true) {
                    try {
                        while (!socket.isClosed) {
                            Thread.sleep(HEARTBEAT_MS.toLong())
                            send(MessageType.HEARTBEAT_VALUE, Heartbeat.newBuilder().setSentAtMs(System.currentTimeMillis()).build().toByteArray())
                        }
                    } catch (_: Exception) { }
                }

                try {
                    while (true) {
                        val frame = FrameCodec.read(input) ?: break
                        if (frame.channel != Channel.CONTROL) throw ProtocolException("file frame on the control connection")
                        when (frame.type) {
                            MessageType.HEARTBEAT_VALUE -> send(MessageType.HEARTBEAT_ACK_VALUE,
                                HeartbeatAck.newBuilder().setEchoSentAtMs(Heartbeat.parseFrom(frame.payload).sentAtMs).build().toByteArray())
                            MessageType.HEARTBEAT_ACK_VALUE -> { }
                            MessageType.GOODBYE_VALUE -> { reason = "laptop closed the session: ${Goodbye.parseFrom(frame.payload).reason}"; break }
                            MessageType.HELLO_VALUE -> throw ProtocolException("unexpected second Hello")
                            else -> { /* notification, clipboard and app-list messages arrive with milestone M4 */ }
                        }
                    }
                } finally {
                    senders.remove(sender)
                    beating.interrupt()
                }
            }
        } catch (e: SocketTimeoutException) {
            reason = "no message from the laptop for ${HEARTBEAT_MS * MISSED_LIMIT / 1000} s"
        } catch (e: IOException) {
            reason = "link lost: ${e.message}"
        }
        if (running) onState("Waiting for the laptop ($reason)")
    }
}
