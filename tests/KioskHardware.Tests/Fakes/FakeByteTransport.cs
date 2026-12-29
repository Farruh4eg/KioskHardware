using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KioskHardware.Abstractions;

namespace KioskHardware.Tests.Fakes
{
    public sealed class FakeByteTransport : IByteTransport
    {
        private readonly object _sync = new object();
        private readonly Queue<byte> _readBuffer = new Queue<byte>();
        private readonly List<byte[]> _writtenChunks = new List<byte[]>();
        private readonly List<byte> _writtenBytes = new List<byte>();

        public string? DeviceName { get; set; } = "/dev/usb/lp_fake";
        public bool IsOpen { get; private set; }
        public bool IsDisposed { get; private set; }
        public Action<byte[], FakeByteTransport>? OnWrite { get; set; }

        public IReadOnlyList<byte[]> WrittenChunks
        {
            get
            {
                lock (_sync)
                {
                    return _writtenChunks.Select(c => c.ToArray()).ToArray();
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
            lock (_sync)
            {
                foreach (var b in data)
                {
                    _readBuffer.Enqueue(b);
                }
            }
        }

        public Task OpenAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_sync)
            {
                if (IsDisposed)
                    throw new ObjectDisposedException(nameof(FakeByteTransport));
                IsOpen = true;
            }

            return Task.CompletedTask;
        }

        public Task CloseAsync(CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                IsOpen = false;
            }

            return Task.CompletedTask;
        }

        public Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = buffer.ToArray();
            Action<byte[], FakeByteTransport>? callback;

            lock (_sync)
            {
                if (!IsOpen)
                    throw new IOException("Fake byte transport is closed.");
                _writtenChunks.Add(chunk);
                _writtenBytes.AddRange(chunk);
                callback = OnWrite;
            }

            callback?.Invoke(chunk, this);
            return Task.CompletedTask;
        }

        public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_sync)
            {
                if (!IsOpen)
                    throw new IOException("Fake byte transport is closed.");

                var count = Math.Min(buffer.Length, _readBuffer.Count);
                for (var i = 0; i < count; i++)
                {
                    buffer.Span[i] = _readBuffer.Dequeue();
                }

                return Task.FromResult(count);
            }
        }

        public void DiscardBuffers()
        {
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
    }
}
