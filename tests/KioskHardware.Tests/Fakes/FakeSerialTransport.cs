using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KioskHardware.Abstractions;

namespace KioskHardware.Tests.Fakes
{
    public sealed class FakeSerialTransport : ISerialTransport
    {
        private readonly object _sync = new object();
        private readonly Queue<ReadStep> _readQueue = new Queue<ReadStep>();
        private readonly List<byte> _activeChunk = new List<byte>();
        private readonly List<byte[]> _writtenFrames = new List<byte[]>();
        private readonly List<byte> _writtenBytes = new List<byte>();

        public string? PortName { get; private set; }
        public bool IsOpen { get; private set; }
        public bool IsDisposed { get; private set; }
        public int OpenCount { get; private set; }
        public int CloseCount { get; private set; }
        public int DiscardCount { get; private set; }

        public Action<byte[], FakeSerialTransport>? OnWrite { get; set; }
        public Func<byte[], Exception?>? WriteExceptionProvider { get; set; }
        public Exception? CloseException { get; set; }

        public IReadOnlyList<byte[]> WrittenFrames
        {
            get
            {
                lock (_sync)
                {
                    return _writtenFrames.Select(f => f.ToArray()).ToArray();
                }
            }
        }

        public byte[] WrittenBytes
        {
            get
            {
                lock (_sync)
                {
                    return _writtenBytes.ToArray();
                }
            }
        }

        public void EnqueueBytes(params byte[] data)
        {
            if (data == null || data.Length == 0)
                return;

            lock (_sync)
            {
                _readQueue.Enqueue(ReadStep.FromBytes(data));
            }
        }

        public void EnqueueChunked(params byte[][] chunks)
        {
            foreach (var chunk in chunks)
            {
                EnqueueBytes(chunk);
            }
        }

        public void EnqueueTimeout()
        {
            lock (_sync)
            {
                _readQueue.Enqueue(ReadStep.TimeoutStep());
            }
        }

        public void EnqueueError(Exception exception)
        {
            lock (_sync)
            {
                _readQueue.Enqueue(ReadStep.ErrorStep(exception));
            }
        }

        public void EnqueueDisconnect(bool throwOnRead = true)
        {
            lock (_sync)
            {
                _readQueue.Enqueue(ReadStep.DisconnectStep(throwOnRead));
            }
        }

        public void SimulateDisconnect()
        {
            lock (_sync)
            {
                IsOpen = false;
            }
        }

        public void ClearWritten()
        {
            lock (_sync)
            {
                _writtenFrames.Clear();
                _writtenBytes.Clear();
            }
        }

        public Task OpenAsync(SerialPortSettings settings, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            lock (_sync)
            {
                if (IsDisposed)
                    throw new ObjectDisposedException(nameof(FakeSerialTransport));

                PortName = settings.PortName;
                IsOpen = true;
                OpenCount++;
            }

            return Task.CompletedTask;
        }

        public Task CloseAsync(CancellationToken cancellationToken = default)
        {
            Exception? closeEx;
            lock (_sync)
            {
                IsOpen = false;
                CloseCount++;
                closeEx = CloseException;
            }

            if (closeEx != null)
                throw closeEx;

            return Task.CompletedTask;
        }

        public Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            byte[] frame = buffer.ToArray();
            Action<byte[], FakeSerialTransport>? onWrite;
            Exception? writeEx = null;

            lock (_sync)
            {
                if (!IsOpen)
                    throw new IOException("Fake serial port is closed.");

                writeEx = WriteExceptionProvider?.Invoke(frame);
                if (writeEx == null)
                {
                    _writtenFrames.Add(frame);
                    _writtenBytes.AddRange(frame);
                }

                onWrite = OnWrite;
            }

            if (writeEx != null)
                throw writeEx;

            onWrite?.Invoke(frame, this);
            return Task.CompletedTask;
        }

        public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (buffer.Length == 0)
                return Task.FromResult(0);

            lock (_sync)
            {
                if (!IsOpen)
                    throw new IOException("Fake serial port is closed.");

                if (_activeChunk.Count > 0)
                {
                    return Task.FromResult(DrainActiveChunk(buffer.Span));
                }

                if (_readQueue.Count == 0)
                {
                    return Task.FromResult(0);
                }

                var step = _readQueue.Dequeue();
                switch (step.Kind)
                {
                    case ReadStepKind.Bytes:
                        _activeChunk.AddRange(step.Data!);
                        return Task.FromResult(DrainActiveChunk(buffer.Span));

                    case ReadStepKind.Timeout:
                        return Task.FromResult(0);

                    case ReadStepKind.Error:
                        throw step.Error!;

                    case ReadStepKind.Disconnect:
                        IsOpen = false;
                        if (step.ThrowOnDisconnect)
                            throw new IOException("Fake serial port disconnected.");
                        return Task.FromResult(0);

                    default:
                        return Task.FromResult(0);
                }
            }
        }

        public void DiscardBuffers()
        {
            lock (_sync)
            {
                DiscardCount++;
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                IsOpen = false;
                IsDisposed = true;
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }

        private int DrainActiveChunk(Span<byte> destination)
        {
            var count = Math.Min(destination.Length, _activeChunk.Count);
            for (var i = 0; i < count; i++)
            {
                destination[i] = _activeChunk[i];
            }

            _activeChunk.RemoveRange(0, count);
            return count;
        }

        private enum ReadStepKind
        {
            Bytes,
            Timeout,
            Error,
            Disconnect
        }

        private sealed class ReadStep
        {
            public ReadStepKind Kind { get; private set; }
            public byte[]? Data { get; private set; }
            public Exception? Error { get; private set; }
            public bool ThrowOnDisconnect { get; private set; }

            public static ReadStep FromBytes(byte[] data) => new ReadStep
            {
                Kind = ReadStepKind.Bytes,
                Data = data.ToArray()
            };

            public static ReadStep TimeoutStep() => new ReadStep
            {
                Kind = ReadStepKind.Timeout
            };

            public static ReadStep ErrorStep(Exception ex) => new ReadStep
            {
                Kind = ReadStepKind.Error,
                Error = ex
            };

            public static ReadStep DisconnectStep(bool throwOnDisconnect) => new ReadStep
            {
                Kind = ReadStepKind.Disconnect,
                ThrowOnDisconnect = throwOnDisconnect
            };
        }
    }

    public sealed class FakeSerialTransportFactory : ISerialTransportFactory
    {
        public FakeSerialTransport Transport { get; }

        public FakeSerialTransportFactory(FakeSerialTransport? transport = null)
        {
            Transport = transport ?? new FakeSerialTransport();
        }

        public ISerialTransport Create() => Transport;
    }
}
