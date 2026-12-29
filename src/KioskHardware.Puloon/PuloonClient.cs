using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using KioskHardware.Abstractions;

namespace KioskHardware.Puloon
{
    public sealed class PuloonClient : IPuloonDispenser
    {
        private const string LogCategory = "Puloon";

        private readonly ISerialTransportFactory _transportFactory;
        private readonly PuloonOptions _options;
        private readonly IHardwareLogger _logger;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly object _pollingSync = new object();
        private readonly AsyncLocal<bool> _isInsidePollingLoop = new AsyncLocal<bool>();

        private ISerialTransport? _transport;
        private CancellationTokenSource? _pollingCts;
        private Task? _pollingTask;
        private int _disposeState;

        public bool IsConnected => Volatile.Read(ref _transport)?.IsOpen == true;
        public string? PortName => Volatile.Read(ref _transport)?.PortName;

        public event EventHandler<PuloonStatusResult>? StatusUpdated;

        public PuloonClient(
            ISerialTransportFactory transportFactory,
            PuloonOptions? options = null,
            IHardwareLogger? logger = null)
        {
            _transportFactory = transportFactory ?? throw new ArgumentNullException(nameof(transportFactory));
            _options = options ?? new PuloonOptions();
            _logger = logger ?? NullHardwareLogger.Instance;
        }

        public PuloonClient(
            ISerialTransport transport,
            PuloonOptions? options = null,
            IHardwareLogger? logger = null)
            : this(new SingleTransportFactory(transport ?? throw new ArgumentNullException(nameof(transport))), options, logger)
        {
        }

        public async Task ConnectAsync(string portName, int? baudRate = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(portName))
                throw new ArgumentException("Port name must not be null or whitespace.", nameof(portName));

            await StopStatusPollingAsync().ConfigureAwait(false);

            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ThrowIfDisposed();
                await CloseTransportCoreAsync().ConfigureAwait(false);

                var transport = _transportFactory.Create();
                try
                {
                    var settings = new SerialPortSettings(
                        portName,
                        baudRate ?? _options.DefaultBaudRate,
                        dataBits: 8,
                        parity: SerialParity.None,
                        stopBits: SerialStopBits.One,
                        handshake: SerialHandshake.None,
                        dtrEnable: false,
                        rtsEnable: false,
                        readTimeoutMs: 500,
                        writeTimeoutMs: 400);

                    await transport.OpenAsync(settings, cancellationToken).ConfigureAwait(false);

                    if (_options.PostOpenSettleDelay > TimeSpan.Zero)
                    {
                        await Task.Delay(_options.PostOpenSettleDelay, cancellationToken).ConfigureAwait(false);
                    }

                    transport.DiscardBuffers();
                    _transport = transport;
                    _logger.LogInformation(LogCategory, $"Connected to Puloon dispenser on port {portName}.");
                }
                catch (Exception ex)
                {
                    _logger.LogError(LogCategory, $"Failed to connect on port {portName}: {ex.Message}", ex);
                    CloseTransportSafe(transport);
                    _transport = null;
                    throw;
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task DisconnectAsync(CancellationToken cancellationToken = default)
        {
            await StopStatusPollingAsync().ConfigureAwait(false);

            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await CloseTransportCoreAsync().ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<PuloonPurgeResult> PurgeAsync(CancellationToken cancellationToken = default)
        {
            var response = await SendCommandAsync(
                PuloonCommand.Purge,
                PuloonProtocol.GetExpectedResponseLength(PuloonCommand.Purge),
                data: null,
                cancellationToken).ConfigureAwait(false);

            return PuloonProtocol.ParsePurge(response);
        }

        public async Task<PuloonRomInfo> GetRomVersionAsync(CancellationToken cancellationToken = default)
        {
            var response = await SendCommandAsync(
                PuloonCommand.RomVersion,
                PuloonProtocol.GetExpectedResponseLength(PuloonCommand.RomVersion),
                data: null,
                cancellationToken).ConfigureAwait(false);

            return PuloonProtocol.ParseRomVersion(response);
        }

        public async Task<PuloonStatusResult> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            var response = await SendCommandAsync(
                PuloonCommand.Status,
                PuloonProtocol.GetExpectedResponseLength(PuloonCommand.Status),
                data: null,
                cancellationToken).ConfigureAwait(false);

            return PuloonProtocol.ParseStatus(response);
        }

        public async Task<SingleDispenseResult> DispenseUpperAsync(int count, CancellationToken cancellationToken = default)
        {
            if (!IsBillCountValid(count))
            {
                _logger.LogWarning(LogCategory, $"DispenseUpper rejected invalid count: {count}.");
                return new SingleDispenseResult(false, false, 0, 0, 0, PuloonStatus.NoteRequestError);
            }

            var response = await SendCommandAsync(
                PuloonCommand.UpperDispense,
                PuloonProtocol.GetExpectedResponseLength(PuloonCommand.UpperDispense),
                PuloonProtocol.EncodeTwoAsciiDigits(count),
                cancellationToken).ConfigureAwait(false);

            return PuloonProtocol.ParseSingleDispense(response);
        }

        public async Task<SingleDispenseResult> DispenseLowerAsync(int count, CancellationToken cancellationToken = default)
        {
            if (!IsBillCountValid(count))
            {
                _logger.LogWarning(LogCategory, $"DispenseLower rejected invalid count: {count}.");
                return new SingleDispenseResult(false, false, 0, 0, 0, PuloonStatus.NoteRequestError);
            }

            var response = await SendCommandAsync(
                PuloonCommand.LowerDispense,
                PuloonProtocol.GetExpectedResponseLength(PuloonCommand.LowerDispense),
                PuloonProtocol.EncodeTwoAsciiDigits(count),
                cancellationToken).ConfigureAwait(false);

            return PuloonProtocol.ParseSingleDispense(response);
        }

        public async Task<DualDispenseResult> DispenseUpperAndLowerAsync(
            int upperCount,
            int lowerCount,
            CancellationToken cancellationToken = default)
        {
            if (!IsBillCountValid(upperCount) || !IsBillCountValid(lowerCount))
            {
                _logger.LogWarning(LogCategory, $"DispenseUpperAndLower rejected invalid counts: upper={upperCount}, lower={lowerCount}.");
                return new DualDispenseResult(
                    false, false, 0, 0, 0, 0, 0, 0,
                    PuloonCassetteStatus.Normal,
                    PuloonCassetteStatus.Normal,
                    PuloonStatus.NoteRequestError);
            }

            var upperDigits = PuloonProtocol.EncodeTwoAsciiDigits(upperCount);
            var lowerDigits = PuloonProtocol.EncodeTwoAsciiDigits(lowerCount);
            var payload = new[] { upperDigits[0], upperDigits[1], lowerDigits[0], lowerDigits[1] };

            var response = await SendCommandAsync(
                PuloonCommand.UpperAndLowerDispense,
                PuloonProtocol.GetExpectedResponseLength(PuloonCommand.UpperAndLowerDispense),
                payload,
                cancellationToken).ConfigureAwait(false);

            return PuloonProtocol.ParseDualDispense(response);
        }

        public async Task<SingleDispenseResult> TestDispenseAsync(CancellationToken cancellationToken = default)
        {
            var response = await SendCommandAsync(
                PuloonCommand.TestDispense,
                PuloonProtocol.GetExpectedResponseLength(PuloonCommand.TestDispense),
                data: null,
                cancellationToken).ConfigureAwait(false);

            return PuloonProtocol.ParseSingleDispense(response);
        }

        public async Task<SingleDispenseResult> TestDispenseLowerAsync(CancellationToken cancellationToken = default)
        {
            var response = await SendCommandAsync(
                PuloonCommand.LowerTestDispense,
                PuloonProtocol.GetExpectedResponseLength(PuloonCommand.LowerTestDispense),
                data: null,
                cancellationToken).ConfigureAwait(false);

            return PuloonProtocol.ParseSingleDispense(response);
        }

        public async Task<PuloonCommandResponse> SendCommandAsync(
            PuloonCommand command,
            int expectedResponseLength,
            byte[]? data = null,
            CancellationToken cancellationToken = default)
        {
            using var gateCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (_options.GateTimeout > TimeSpan.Zero && _options.GateTimeout != Timeout.InfiniteTimeSpan)
            {
                gateCts.CancelAfter(_options.GateTimeout);
            }

            var lockAcquired = false;
            try
            {
                await _gate.WaitAsync(gateCts.Token).ConfigureAwait(false);
                lockAcquired = true;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(LogCategory, $"Timed out waiting for command gate for {command}.");
                throw new TimeoutException($"Timed out waiting for Puloon command gate for {command}.");
            }

            try
            {
                ThrowIfDisposed();

                var transport = _transport;
                if (transport == null || !transport.IsOpen)
                {
                    _logger.LogError(LogCategory, $"SendCommand({command}): port is closed.");
                    return new PuloonCommandResponse(PuloonStatus.PortIsClosed, command);
                }

                var frame = PuloonProtocol.BuildCommandFrame(command, data);
                var maxSendAttempts = PuloonProtocol.GetCommandSendMaxAttempts(command);
                var acked = false;

                for (var sendAttempt = 0; sendAttempt < maxSendAttempts; sendAttempt++)
                {
                    if (sendAttempt > 0 && _options.CommandRetryDelay > TimeSpan.Zero)
                    {
                        await Task.Delay(_options.CommandRetryDelay, cancellationToken).ConfigureAwait(false);
                    }

                    if (!transport.IsOpen)
                    {
                        return new PuloonCommandResponse(PuloonStatus.PortIsClosed, command);
                    }

                    try
                    {
                        transport.DiscardBuffers();
                        await transport.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex) when (IsTransportException(ex))
                    {
                        _logger.LogError(LogCategory, $"SendCommand({command}) write failed on {transport.PortName}: {ex.Message}", ex);
                        return new PuloonCommandResponse(PuloonStatus.PortIsClosed, command);
                    }

                    var ackResult = await ReadAckAsync(transport, cancellationToken).ConfigureAwait(false);
                    if (ackResult.TransportBroken)
                    {
                        return new PuloonCommandResponse(PuloonStatus.PortIsClosed, command);
                    }

                    if (ackResult.Acked)
                    {
                        acked = true;
                        break;
                    }

                    if (sendAttempt + 1 < maxSendAttempts)
                    {
                        _logger.LogWarning(
                            LogCategory,
                            $"No ACK for {command} on {transport.PortName} (attempt {sendAttempt + 1}/{maxSendAttempts}); retrying frame.");
                    }
                }

                if (!acked)
                {
                    var stillOpen = transport.IsOpen;
                    _logger.LogError(
                        LogCategory,
                        $"NAK or ACK timeout for {command} on {transport.PortName}. IsOpen={stillOpen}.");

                    return new PuloonCommandResponse(
                        stillOpen ? PuloonStatus.NotAcceptableResponse : PuloonStatus.PortIsClosed,
                        command);
                }

                var buffer = new List<byte>(Math.Max(expectedResponseLength, 1));
                var temp = new byte[Math.Max(expectedResponseLength, 1)];
                var maxFrameRetries = Math.Max(1, _options.MaxFrameRetries);

                for (var attempt = 0; attempt < maxFrameRetries; attempt++)
                {
                    if (attempt > 0)
                    {
                        buffer.Clear();
                        if (!transport.IsOpen)
                        {
                            return new PuloonCommandResponse(PuloonStatus.PortIsClosed, command);
                        }

                        try
                        {
                            transport.DiscardBuffers();
                            await transport.WriteAsync(new[] { PuloonProtocol.Nak }, cancellationToken).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex) when (IsTransportException(ex))
                        {
                            _logger.LogError(LogCategory, $"Failed sending NAK for {command}: {ex.Message}", ex);
                            return new PuloonCommandResponse(PuloonStatus.PortIsClosed, command);
                        }
                    }

                    var responseTimeout = attempt == 0 ? GetResponseTimeout(command) : _options.RetryResponseTimeout;
                    var sw = Stopwatch.StartNew();
                    var leadingNoiseSkipped = 0;

                    while (buffer.Count < expectedResponseLength)
                    {
                        var remaining = responseTimeout - sw.Elapsed;
                        if (remaining <= TimeSpan.Zero)
                            break;

                        var toRead = Math.Min(temp.Length, expectedResponseLength - buffer.Count);
                        int read;
                        try
                        {
                            read = await transport.ReadAsync(temp.AsMemory(0, toRead), remaining, cancellationToken)
                                .ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex) when (IsTransportException(ex))
                        {
                            _logger.LogError(LogCategory, $"Read failed for {command}: {ex.Message}", ex);
                            return new PuloonCommandResponse(PuloonStatus.PortIsClosed, command);
                        }

                        if (read == 0)
                            break;

                        for (var i = 0; i < read; i++)
                        {
                            var b = temp[i];
                            if (buffer.Count == 0 && b != PuloonProtocol.Soh)
                            {
                                leadingNoiseSkipped++;
                                if (leadingNoiseSkipped > _options.MaxUnexpectedAckBytes)
                                    break;
                                continue;
                            }

                            buffer.Add(b);
                        }

                        if (leadingNoiseSkipped > _options.MaxUnexpectedAckBytes && buffer.Count == 0)
                            break;
                    }

                    var rawBytes = buffer.ToArray();
                    if (PuloonProtocol.ValidateResponseFrame(rawBytes, command, expectedResponseLength))
                    {
                        try
                        {
                            await transport.WriteAsync(new[] { PuloonProtocol.Ack }, cancellationToken).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex) when (IsTransportException(ex))
                        {
                            _logger.LogWarning(LogCategory, $"Failed sending trailing ACK for {command}: {ex.Message}", ex);
                        }

                        if (_options.PostCommandDelay > TimeSpan.Zero)
                        {
                            await Task.Delay(_options.PostCommandDelay, cancellationToken).ConfigureAwait(false);
                        }

                        byte? rawStatusCode = rawBytes.Length > 4 ? (byte?)rawBytes[4] : null;
                        return new PuloonCommandResponse(PuloonStatus.Good, command, rawBytes, rawStatusCode);
                    }

                    _logger.LogWarning(
                        LogCategory,
                        $"Invalid or incomplete frame on attempt {attempt + 1}/{maxFrameRetries} for {command}. Received {buffer.Count}/{expectedResponseLength} bytes.");
                }

                return new PuloonCommandResponse(
                    transport.IsOpen ? PuloonStatus.NotAcceptableResponse : PuloonStatus.PortIsClosed,
                    command);
            }
            finally
            {
                if (lockAcquired)
                {
                    _gate.Release();
                }
            }
        }

        public void StartStatusPolling(TimeSpan? interval = null)
        {
            var pollInterval = interval ?? TimeSpan.FromSeconds(1);
            if (pollInterval <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(interval), interval, "Polling interval must be positive.");

            lock (_pollingSync)
            {
                if (Volatile.Read(ref _disposeState) != 0 || _pollingCts != null)
                    return;

                var cts = new CancellationTokenSource();
                _pollingCts = cts;
                _pollingTask = Task.Run(() => RunStatusPollingLoopAsync(pollInterval, cts));
            }
        }

        public async Task StopStatusPollingAsync()
        {
            CancellationTokenSource? cts;
            Task? task;
            lock (_pollingSync)
            {
                cts = _pollingCts;
                task = _pollingTask;
                _pollingCts = null;
                _pollingTask = null;
            }

            if (cts == null)
                return;

            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            if (task != null && !_isInsidePollingLoop.Value)
            {
                try
                {
                    await task.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }

        private async Task RunStatusPollingLoopAsync(TimeSpan interval, CancellationTokenSource cts)
        {
            _isInsidePollingLoop.Value = true;
            var ct = cts.Token;

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        var status = await GetStatusAsync(ct).ConfigureAwait(false);
                        InvokeEventSafe(StatusUpdated, status);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(LogCategory, $"Status polling error: {ex.Message}", ex);
                    }

                    try
                    {
                        await Task.Delay(interval, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(LogCategory, $"Status polling loop terminated unexpectedly: {ex.Message}", ex);
            }
            finally
            {
                lock (_pollingSync)
                {
                    if (ReferenceEquals(_pollingCts, cts))
                    {
                        _pollingCts = null;
                        _pollingTask = null;
                    }
                }

                cts.Dispose();
            }
        }

        private void InvokeEventSafe<TEventArgs>(EventHandler<TEventArgs>? handler, TEventArgs args)
        {
            if (handler == null)
                return;

            foreach (EventHandler<TEventArgs> subscriber in handler.GetInvocationList())
            {
                try
                {
                    subscriber(this, args);
                }
                catch (Exception ex)
                {
                    _logger.LogError(LogCategory, $"Unhandled exception in {typeof(TEventArgs).Name} event subscriber: {ex.Message}", ex);
                }
            }
        }

        private async Task<(bool Acked, bool TransportBroken)> ReadAckAsync(
            ISerialTransport transport,
            CancellationToken cancellationToken)
        {
            var sw = Stopwatch.StartNew();
            var unexpectedCount = 0;
            var buf = new byte[1];

            while (true)
            {
                var remaining = _options.AckReadTimeout - sw.Elapsed;
                if (remaining <= TimeSpan.Zero)
                    break;

                int read;
                try
                {
                    read = await transport.ReadAsync(buf, remaining, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (IsTransportException(ex))
                {
                    _logger.LogError(LogCategory, $"Error waiting for ACK on {transport.PortName}: {ex.Message}", ex);
                    return (false, true);
                }

                if (read == 0)
                    break;

                var b = buf[0];
                if (b == PuloonProtocol.Ack)
                {
                    return (true, false);
                }

                _logger.LogWarning(LogCategory, $"Unexpected byte while waiting for ACK on {transport.PortName}: 0x{b:X2}");

                if (b == PuloonProtocol.Nak)
                {
                    return (false, false);
                }

                unexpectedCount++;
                if (unexpectedCount >= _options.MaxUnexpectedAckBytes)
                {
                    _logger.LogError(LogCategory, $"Too many unexpected bytes ({unexpectedCount}) while waiting for ACK on {transport.PortName}.");
                    return (false, false);
                }
            }

            _logger.LogError(LogCategory, $"Timeout waiting for ACK ({_options.AckReadTimeout.TotalMilliseconds}ms) on {transport.PortName}.");
            return (false, false);
        }

        private TimeSpan GetResponseTimeout(PuloonCommand command) => command switch
        {
            PuloonCommand.Status => _options.FastCommandTimeout,
            PuloonCommand.RomVersion => _options.FastCommandTimeout,
            PuloonCommand.Purge => _options.PurgeTimeout,
            PuloonCommand.UpperDispense => _options.SingleDispenseTimeout,
            PuloonCommand.LowerDispense => _options.SingleDispenseTimeout,
            PuloonCommand.TestDispense => _options.SingleDispenseTimeout,
            PuloonCommand.LowerTestDispense => _options.SingleDispenseTimeout,
            PuloonCommand.UpperAndLowerDispense => _options.DualDispenseTimeout,
            _ => _options.FastCommandTimeout
        };

        private bool IsBillCountValid(int count)
            => count > 0 && count <= _options.MaxNotesPerDispenseCommand;

        private async Task CloseTransportCoreAsync()
        {
            var transport = Interlocked.Exchange(ref _transport, null);
            if (transport == null)
                return;

            try
            {
                await transport.CloseAsync().ConfigureAwait(false);
            }
            catch
            {
            }

            try
            {
                await transport.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }
        }

        private static void CloseTransportSafe(ISerialTransport transport)
        {
            try
            {
                transport.Dispose();
            }
            catch
            {
            }
        }

        private static bool IsTransportException(Exception ex)
            => ex is IOException || ex is InvalidOperationException || ex is ObjectDisposedException;

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposeState) != 0)
                throw new ObjectDisposedException(nameof(PuloonClient));
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposeState, 1) != 0)
                return;

            StopStatusPollingAsync().GetAwaiter().GetResult();

            var lockAcquired = false;
            try
            {
                lockAcquired = _gate.Wait(TimeSpan.FromSeconds(5));
                var transport = Interlocked.Exchange(ref _transport, null);
                if (transport != null)
                {
                    CloseTransportSafe(transport);
                }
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

            await StopStatusPollingAsync().ConfigureAwait(false);

            var lockAcquired = false;
            try
            {
                lockAcquired = await _gate.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                await CloseTransportCoreAsync().ConfigureAwait(false);
            }
            finally
            {
                if (lockAcquired)
                {
                    _gate.Release();
                }
                else
                {
                    var transport = Interlocked.Exchange(ref _transport, null);
                    if (transport != null)
                    {
                        CloseTransportSafe(transport);
                    }
                }
            }
        }

        private sealed class SingleTransportFactory : ISerialTransportFactory
        {
            private readonly ISerialTransport _transport;

            public SingleTransportFactory(ISerialTransport transport)
            {
                _transport = transport;
            }

            public ISerialTransport Create() => _transport;
        }
    }
}
