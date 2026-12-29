using System;
using System.Threading;
using System.Threading.Tasks;

namespace KioskHardware.Abstractions
{
    public interface ISerialTransport : IAsyncDisposable, IDisposable
    {
        string? PortName { get; }

        bool IsOpen { get; }

        Task OpenAsync(SerialPortSettings settings, CancellationToken cancellationToken = default);

        Task CloseAsync(CancellationToken cancellationToken = default);

        Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default);

        /// <summary>
        /// Waits up to <paramref name="timeout"/> for at least 1 byte and reads up to <paramref name="buffer"/>.Length
        /// available bytes. Returns 0 when the timeout elapses while the port is still open.
        /// Throws <see cref="OperationCanceledException"/> on cancellation and <see cref="System.IO.IOException"/>
        /// or <see cref="InvalidOperationException"/> when the port is closed or disconnected.
        /// </summary>
        Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken = default);

        void DiscardBuffers();
    }
}
