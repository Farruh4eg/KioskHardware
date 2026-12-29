using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using KioskHardware.Abstractions;

namespace KioskHardware.Transport.SystemIO
{
    /// <summary>
    /// Raw file-based byte transport for OS character devices such as Linux USB printers (/dev/usb/lp0).
    /// Thread-safely closes and disposes the underlying stream without throwing on USB disconnect.
    /// </summary>
    public sealed class RawFileDeviceTransport : IByteTransport
    {
        private readonly string _devicePath;
        private readonly bool _readWrite;
        private readonly object _sync = new object();
        private FileStream? _stream;
        private int _disposeState;

        public string? DeviceName => _devicePath;

        public bool IsOpen
        {
            get
            {
                lock (_sync)
                {
                    if (_stream == null)
                        return false;

                    try
                    {
                        return _stream.CanWrite || _stream.CanRead;
                    }
                    catch (ObjectDisposedException)
                    {
                        return false;
                    }
                }
            }
        }

        public RawFileDeviceTransport(string devicePath, bool readWrite = true)
        {
            if (string.IsNullOrWhiteSpace(devicePath))
                throw new ArgumentException("Device path must not be null or whitespace.", nameof(devicePath));

            _devicePath = devicePath;
            _readWrite = readWrite;
        }

        public Task OpenAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Volatile.Read(ref _disposeState) != 0)
                throw new ObjectDisposedException(nameof(RawFileDeviceTransport));

            CloseSafe();

            var access = _readWrite ? FileAccess.ReadWrite : FileAccess.Write;
            var stream = new FileStream(
                _devicePath,
                FileMode.Open,
                access,
                FileShare.ReadWrite,
                bufferSize: 4096,
                useAsync: true);

            lock (_sync)
            {
                if (Volatile.Read(ref _disposeState) != 0)
                {
                    CloseStreamInternal(stream);
                    throw new ObjectDisposedException(nameof(RawFileDeviceTransport));
                }

                var previous = _stream;
                _stream = stream;
                if (previous != null)
                {
                    CloseStreamInternal(previous);
                }
            }

            return Task.CompletedTask;
        }

        public Task CloseAsync(CancellationToken cancellationToken = default)
        {
            CloseSafe();
            return Task.CompletedTask;
        }

        public void CloseSafe()
        {
            FileStream? stream;
            lock (_sync)
            {
                stream = _stream;
                _stream = null;
            }

            if (stream != null)
            {
                CloseStreamInternal(stream);
            }
        }

        public async Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var stream = GetOpenStream();
            if (buffer.IsEmpty)
                return;

            if (MemoryMarshal.TryGetArray(buffer, out var segment) && segment.Array != null)
            {
                await stream.WriteAsync(segment.Array, segment.Offset, segment.Count, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                var bytes = buffer.ToArray();
                await stream.WriteAsync(bytes, 0, bytes.Length, cancellationToken).ConfigureAwait(false);
            }

            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        public async Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            if (buffer.Length == 0)
                return 0;

            var stream = GetOpenStream();
            if (!stream.CanRead)
                throw new InvalidOperationException("Device stream was opened write-only.");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (timeout <= TimeSpan.Zero)
            {
                return 0;
            }
            else if (timeout != Timeout.InfiniteTimeSpan)
            {
                timeoutCts.CancelAfter(timeout);
            }

            var temp = new byte[buffer.Length];
            var readTask = stream.ReadAsync(temp, 0, temp.Length, timeoutCts.Token);
            var delayTask = Task.Delay(Timeout.Infinite, timeoutCts.Token);

            var completed = await Task.WhenAny(readTask, delayTask).ConfigureAwait(false);
            if (completed != readTask)
            {
                // Character devices on Linux/Windows may ignore CancellationToken mid-read;
                // observe any late fault on the abandoned task to avoid UnobservedTaskException.
                _ = readTask.ContinueWith(
                    t => _ = t.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);

                if (cancellationToken.IsCancellationRequested)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                return 0;
            }

            try
            {
                var read = await readTask.ConfigureAwait(false);
                if (read > 0)
                {
                    temp.AsSpan(0, read).CopyTo(buffer.Span);
                }

                return read;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return 0;
            }
            catch (ObjectDisposedException ex)
            {
                throw new IOException($"Raw device '{_devicePath}' was closed.", ex);
            }
        }

        public void DiscardBuffers()
        {
            // Raw device file streams do not expose a portable buffer-discard API.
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

        private FileStream GetOpenStream()
        {
            lock (_sync)
            {
                if (_stream == null)
                    throw new IOException($"Raw device '{_devicePath}' is not open.");

                return _stream;
            }
        }

        private static void CloseStreamInternal(FileStream stream)
        {
            try
            {
                stream.Close();
            }
            catch
            {
            }

            try
            {
                stream.Dispose();
            }
            catch
            {
            }
        }
    }
}
