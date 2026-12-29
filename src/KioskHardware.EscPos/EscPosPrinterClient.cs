using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using KioskHardware.Abstractions;

namespace KioskHardware.EscPos
{
    public sealed class EscPosPrinterClient : IEscPosPrinter
    {
        private const string LogCategory = "EscPos";
        private const byte Dle = 0x10;
        private const byte Eot = 0x04;
        private const byte Vkp80FullStatusCode = 20;

        private readonly IByteTransport _transport;
        private readonly EscPosPrinterOptions _options;
        private readonly IHardwareLogger _logger;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private int _disposeState;

        public bool IsOpen => _transport.IsOpen;
        public string? DeviceName => _transport.DeviceName;

        public EscPosPrinterClient(
            IByteTransport transport,
            EscPosPrinterOptions? options = null,
            IHardwareLogger? logger = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _options = options ?? new EscPosPrinterOptions();
            _logger = logger ?? NullHardwareLogger.Instance;
        }

        public EscPosPrinterClient(
            ISerialTransport serialTransport,
            SerialPortSettings? settings = null,
            EscPosPrinterOptions? options = null,
            IHardwareLogger? logger = null,
            bool leaveOpen = false)
            : this(
                new SerialByteTransportAdapter(
                    serialTransport ?? throw new ArgumentNullException(nameof(serialTransport)),
                    settings,
                    leaveOpen),
                options,
                logger)
        {
        }

        public async Task OpenAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ThrowIfDisposed();
                await _transport.OpenAsync(cancellationToken).ConfigureAwait(false);
                _logger.LogInformation(LogCategory, $"Opened ESC/POS printer on {_transport.DeviceName}.");
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task CloseAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await _transport.CloseAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task PrintAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ThrowIfDisposed();
                EnsureOpen();
                await _transport.WriteAsync(data, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<EscPosPrinterStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ThrowIfDisposed();
                EnsureOpen();

                var printerStatus = await QueryStatusByteAsync(1, cancellationToken).ConfigureAwait(false);
                var offlineStatus = await QueryStatusByteAsync(2, cancellationToken).ConfigureAwait(false);
                var errorStatus = await QueryStatusByteAsync(3, cancellationToken).ConfigureAwait(false);
                var paperStatus = await QueryStatusByteAsync(4, cancellationToken).ConfigureAwait(false);

                var status = EscPosStatusParser.ParseStandardDleEot(
                    printerStatus,
                    offlineStatus,
                    errorStatus,
                    paperStatus);

                if (_options.QueryVkp80PresenterStatus)
                {
                    var vkp80Raw = await QueryVkp80FullStatusAsync(cancellationToken).ConfigureAwait(false);
                    var vkp80 = EscPosStatusParser.ParseVkp80FullStatus(vkp80Raw);

                    return new EscPosPrinterStatus(
                        isOnline: status.IsOnline && vkp80.IsOnline,
                        isCoverOpen: status.IsCoverOpen || vkp80.IsCoverOpen,
                        isPaperNearEnd: status.IsPaperNearEnd || vkp80.IsPaperNearEnd,
                        isPaperOut: status.IsPaperOut || vkp80.IsPaperOut,
                        hasCutterError: status.HasCutterError || vkp80.HasCutterError,
                        hasPaperJamOrUnrecoverableError: status.HasPaperJamOrUnrecoverableError || vkp80.HasPaperJamOrUnrecoverableError,
                        hasRecoverableError: status.HasRecoverableError || vkp80.HasRecoverableError,
                        isTicketInPresenter: vkp80.IsTicketInPresenter,
                        rawPrinterStatus: status.RawPrinterStatus,
                        rawOfflineStatus: status.RawOfflineStatus,
                        rawErrorStatus: status.RawErrorStatus,
                        rawPaperSensorStatus: status.RawPaperSensorStatus,
                        rawVkp80FullStatus: vkp80Raw);
                }

                return status;
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task<byte> QueryStatusByteAsync(byte statusId, CancellationToken cancellationToken)
        {
            _transport.DiscardBuffers();
            await _transport.WriteAsync(new[] { Dle, Eot, statusId }, cancellationToken).ConfigureAwait(false);

            var buf = new byte[1];
            var read = await _transport.ReadAsync(buf, _options.StatusReadTimeout, cancellationToken).ConfigureAwait(false);
            if (read != 1)
            {
                throw new TimeoutException($"Timed out reading ESC/POS status byte DLE EOT {statusId}.");
            }

            return buf[0];
        }

        private async Task<byte[]> QueryVkp80FullStatusAsync(CancellationToken cancellationToken)
        {
            _transport.DiscardBuffers();
            await _transport.WriteAsync(new[] { Dle, Eot, Vkp80FullStatusCode }, cancellationToken).ConfigureAwait(false);

            var result = new byte[6];
            var received = 0;
            var sw = Stopwatch.StartNew();

            while (received < result.Length)
            {
                var remaining = _options.StatusReadTimeout - sw.Elapsed;
                if (remaining <= TimeSpan.Zero)
                    break;

                var read = await _transport.ReadAsync(
                    result.AsMemory(received, result.Length - received),
                    remaining,
                    cancellationToken).ConfigureAwait(false);

                if (read == 0)
                    break;

                if (received == 0)
                {
                    var startIndex = -1;
                    for (var i = 0; i < read; i++)
                    {
                        if (result[i] == Dle)
                        {
                            startIndex = i;
                            break;
                        }
                    }

                    if (startIndex < 0)
                    {
                        continue;
                    }

                    if (startIndex > 0)
                    {
                        var keep = read - startIndex;
                        Array.Copy(result, startIndex, result, 0, keep);
                        received = keep;
                        continue;
                    }
                }

                received += read;
            }

            if (received < result.Length)
            {
                throw new TimeoutException($"Timed out reading VKP80II full status (received {received}/6 bytes).");
            }

            return result;
        }

        private void EnsureOpen()
        {
            if (!_transport.IsOpen)
                throw new IOException($"Printer transport '{_transport.DeviceName}' is not open.");
        }

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposeState) != 0)
                throw new ObjectDisposedException(nameof(EscPosPrinterClient));
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposeState, 1) != 0)
                return;

            var lockAcquired = false;
            try
            {
                lockAcquired = _gate.Wait(TimeSpan.FromSeconds(5));
                try { _transport.Dispose(); } catch { }
            }
            finally
            {
                if (lockAcquired)
                {
                    _gate.Release();
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposeState, 1) != 0)
                return;

            var lockAcquired = false;
            try
            {
                lockAcquired = await _gate.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                try { await _transport.DisposeAsync().ConfigureAwait(false); } catch { }
            }
            finally
            {
                if (lockAcquired)
                {
                    _gate.Release();
                }
            }
        }
    }
}
