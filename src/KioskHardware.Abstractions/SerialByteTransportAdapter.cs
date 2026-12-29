using System;
using System.Threading;
using System.Threading.Tasks;

namespace KioskHardware.Abstractions
{
    public sealed class SerialByteTransportAdapter : IByteTransport
    {
        private readonly ISerialTransport _serialTransport;
        private readonly SerialPortSettings? _settings;
        private readonly bool _leaveOpen;
        private int _disposeState;

        public string? DeviceName => _serialTransport.PortName ?? _settings?.PortName;

        public bool IsOpen => _serialTransport.IsOpen;

        public SerialByteTransportAdapter(
            ISerialTransport serialTransport,
            SerialPortSettings? settings = null,
            bool leaveOpen = false)
        {
            _serialTransport = serialTransport ?? throw new ArgumentNullException(nameof(serialTransport));
            _settings = settings;
            _leaveOpen = leaveOpen;
        }

        public async Task OpenAsync(CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref _disposeState) != 0)
                throw new ObjectDisposedException(nameof(SerialByteTransportAdapter));

            if (_serialTransport.IsOpen)
                return;

            if (_settings == null)
                throw new InvalidOperationException("SerialPortSettings must be provided when opening a closed ISerialTransport.");

            await _serialTransport.OpenAsync(_settings, cancellationToken).ConfigureAwait(false);
        }

        public Task CloseAsync(CancellationToken cancellationToken = default)
            => _serialTransport.CloseAsync(cancellationToken);

        public Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => _serialTransport.WriteAsync(buffer, cancellationToken);

        public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken = default)
            => _serialTransport.ReadAsync(buffer, timeout, cancellationToken);

        public void DiscardBuffers()
            => _serialTransport.DiscardBuffers();

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposeState, 1) != 0)
                return;

            if (!_leaveOpen)
            {
                _serialTransport.Dispose();
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposeState, 1) != 0)
                return;

            if (!_leaveOpen)
            {
                await _serialTransport.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
