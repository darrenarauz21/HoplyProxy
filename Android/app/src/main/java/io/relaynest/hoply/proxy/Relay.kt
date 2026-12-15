package io.relaynest.hoply.proxy

import java.io.IOException
import java.io.InputStream
import java.net.Socket
import java.net.SocketTimeoutException
import java.util.concurrent.atomic.AtomicLong

/**
 * Copia bytes en los dos sentidos entre el cliente y el destino. Cuando un lado termina de enviar se cierra solo la
 * escritura del otro (half-close); tras [idleTimeoutMillis] sin datos en un sentido se corta todo.
 */
object Relay {
    private const val BUFFER_SIZE = 32 * 1024

    fun run(
        client: Socket,
        clientInput: InputStream,
        remote: Socket,
        idleTimeoutMillis: Int,
        upCounter: AtomicLong,
        downCounter: AtomicLong,
    ) {
        client.soTimeout = idleTimeoutMillis
        remote.soTimeout = idleTimeoutMillis
        val upload = Thread({ pump(clientInput, remote, upCounter, client) }, "hoply-up")
        upload.isDaemon = true
        upload.start()
        pump(remote.getInputStream(), client, downCounter, remote)
        upload.join()
    }

    private fun pump(input: InputStream, destination: Socket, counter: AtomicLong, source: Socket) {
        val buffer = ByteArray(BUFFER_SIZE)
        val output = destination.getOutputStream()
        try {
            while (true) {
                val read = input.read(buffer)
                if (read < 0) break
                output.write(buffer, 0, read)
                output.flush()
                counter.addAndGet(read.toLong())
            }
            runCatching { destination.shutdownOutput() }
        } catch (_: SocketTimeoutException) {
            closeQuietly(source, destination)
        } catch (_: IOException) {
            closeQuietly(source, destination)
        }
    }

    fun closeQuietly(vararg sockets: Socket) {
        for (socket in sockets) runCatching { socket.close() }
    }
}
