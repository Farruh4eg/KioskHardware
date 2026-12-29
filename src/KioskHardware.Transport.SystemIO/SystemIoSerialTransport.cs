using System;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using KioskHardware.Abstractions;

namespace KioskHardware.Transport.SystemIO
{
    public sealed class SystemIoSerialTransport : ISerialTransport
    {
        private const int PollIntervalMs = 10;

        private readonly object _sync = new object();
        private SerialPort? _port;
        private int _disposeState;

        public string? PortName
        {
            get
            {
                lock (_sync)
                {
                    try
                    {
                        return _port?.PortName;
                    }
                    catch (ObjectDisposedException)
                    {
                        return null;
                    }
                }
            }
        }

        public bool IsOpen
        {
            get
            {
                lock (_sync)
                {
                    return IsPortOpenSafe(_port);
                }
            }
        }

        public Task OpenAsync(SerialPortSettings settings, CancellationToken cancellationToken = default)
        {
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));

            cancellationToken.ThrowIfCancellationRequested();

            if (Volatile.Read(ref _disposeState) != 0)
                throw new ObjectDisposedException(nameof(SystemIoSerialTransport));

            CloseSafe();

            var port = new SerialPort(
                settings.PortName,
                settings.BaudRate,
                MapParity(settings.Parity),
                settings.DataBits,
                MapStopBits(settings.StopBits))
            {
                Handshake = MapHandshake(settings.Handshake),
                DtrEnable = settings.DtrEnable,
                RtsEnable = settings.RtsEnable,
                ReadTimeout = settings.ReadTimeoutMs,
                WriteTimeout = settings.WriteTimeoutMs
            };

            try
            {
                port.Open();
            }
            catch
            {
                ClosePortInternal(port);
                throw;
            }

            lock (_sync)
            {
                if (Volatile.Read(ref _disposeState) != 0)
                {
                    ClosePortInternal(port);
                    throw new ObjectDisposedException(nameof(SystemIoSerialTransport));
                }

                var previous = _port;
                _port = port;
                if (previous != null)
                {
                    ClosePortInternal(previous);
                }
            }

            return Task.CompletedTask;
        }

        public Task CloseAsync(CancellationToken cancellationToken = default)
        {
            CloseSafe();
            return Task.CompletedTask;
        }

        /// <summary>
        /// Thread-safely closes and disposes the underlying serial port without throwing on USB disconnect or hangup,
        /// avoiding tty file descriptor leaks on Linux.
        /// </summary>
        public void CloseSafe()
        {
            SerialPort? port;
            lock (_sync)
            {
                port = _port;
                _port = null;
            }

            if (port != null)
            {
                ClosePortInternal(port);
            }
        }

        public Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            SerialPort? port;
            lock (_sync)
            {
                port = _port;
            }

            if (port == null || !IsPortOpenSafe(port))
                throw new IOException("Serial port is not open.");

            if (buffer.IsEmpty)
                return Task.CompletedTask;

            try
            {
                if (MemoryMarshal.TryGetArray(buffer, out var segment) && segment.Array != null)
                {
                    port.Write(segment.Array, segment.Offset, segment.Count);
                }
                else
                {
                    var bytes = buffer.ToArray();
                    port.Write(bytes, 0, bytes.Length);
                }
            }
            catch (ObjectDisposedException ex)
            {
                throw new IOException("Serial port was closed.", ex);
            }
            catch (InvalidOperationException ex)
            {
                throw new IOException("Serial port was closed.", ex);
            }

            return Task.CompletedTask;
        }

        public async Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            if (buffer.Length == 0)
                return 0;

            SerialPort? port;
            lock (_sync)
            {
                port = _port;
            }

            if (port == null || !IsPortOpenSafe(port))
                throw new IOException("Serial port is not open.");

            var timeoutMs = timeout <= TimeSpan.Zero
                ? 0L
                : (long)Math.Ceiling(timeout.TotalMilliseconds);

            var stopwatch = Stopwatch.StartNew();

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!IsPortOpenSafe(port))
                    throw new IOException("Serial port was closed.");

                int available;
                try
                {
                    available = port.BytesToRead;
                }
                catch (ObjectDisposedException ex)
                {
                    throw new IOException("Serial port was closed.", ex);
                }
                catch (InvalidOperationException ex)
                {
                    throw new IOException("Serial port was closed.", ex);
                }

                if (available > 0)
                {
                    var toRead = Math.Min(available, buffer.Length);
                    var temp = new byte[toRead];
                    int read;
                    try
                    {
                        read = port.Read(temp, 0, toRead);
                    }
                    catch (ObjectDisposedException ex)
                    {
                        throw new IOException("Serial port was closed.", ex);
                    }
                    catch (InvalidOperationException ex)
                    {
                        throw new IOException("Serial port was closed.", ex);
                    }

                    if (read > 0)
                    {
                        temp.AsSpan(0, read).CopyTo(buffer.Span);
                        return read;
                    }
                }

                var remainingMs = timeoutMs - stopwatch.ElapsedMilliseconds;
                if (remainingMs <= 0)
                    return 0;

                var delayMs = (int)Math.Min(PollIntervalMs, remainingMs);
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            }
        }

        public void DiscardBuffers()
        {
            SerialPort? port;
            lock (_sync)
            {
                port = _port;
            }

            if (port == null || !IsPortOpenSafe(port))
                return;

            try
            {
                port.DiscardInBuffer();
                port.DiscardOutBuffer();
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            catch (IOException)
            {
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposeState, 1) != 0)
                return;

            CloseSafe();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }

        private static bool IsPortOpenSafe(SerialPort? port)
        {
            if (port == null)
                return false;

            try
            {
                return port.IsOpen;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        private static void ClosePortInternal(SerialPort port)
        {
            try
            {
                if (port.IsOpen)
                {
                    port.Close();
                }
            }
            catch
            {
            }

            try
            {
                port.Dispose();
            }
            catch
            {
            }
        }

        private static Parity MapParity(SerialParity parity) => parity switch
        {
            SerialParity.None => Parity.None,
            SerialParity.Odd => Parity.Odd,
            SerialParity.Even => Parity.Even,
            SerialParity.Mark => Parity.Mark,
            SerialParity.Space => Parity.Space,
            _ => throw new ArgumentOutOfRangeException(nameof(parity), parity, "Unsupported parity mode.")
        };

        private static StopBits MapStopBits(SerialStopBits stopBits) => stopBits switch
        {
            SerialStopBits.One => StopBits.One,
            SerialStopBits.Two => StopBits.Two,
            SerialStopBits.OnePointFive => StopBits.OnePointFive,
            _ => throw new ArgumentOutOfRangeException(nameof(stopBits), stopBits, "Unsupported stop bits value.")
        };

        private static Handshake MapHandshake(SerialHandshake handshake) => handshake switch
        {
            SerialHandshake.None => Handshake.None,
            SerialHandshake.XOnXOff => Handshake.XOnXOff,
            SerialHandshake.RequestToSend => Handshake.RequestToSend,
            SerialHandshake.RequestToSendXOnXOff => Handshake.RequestToSendXOnXOff,
            _ => throw new ArgumentOutOfRangeException(nameof(handshake), handshake, "Unsupported handshake mode.")
        };
    }
}
