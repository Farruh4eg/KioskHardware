using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KioskHardware.Abstractions;

namespace KioskHardware.CcTalk
{
    public sealed class CcTalkClient : ICcTalkCoinAcceptor
    {
        private const string LogCategory = "CcTalk";
        private const int MaxBufferedEvents = 5;

        private readonly ISerialTransportFactory _transportFactory;
        private readonly CcTalkOptions _options;
        private readonly IHardwareLogger _logger;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly object _pollingSync = new object();
        private readonly AsyncLocal<bool> _isInsidePollingLoop = new AsyncLocal<bool>();

        private ISerialTransport? _transport;
        private CancellationTokenSource? _pollingCts;
        private Task? _pollingTask;
        private byte _lastEventCounter;
        private bool _counterInitialized;
        private int _disposeState;

        public bool IsConnected => Volatile.Read(ref _transport)?.IsOpen == true;
        public string? PortName => Volatile.Read(ref _transport)?.PortName;
        public CcTalkCoinTable CoinTable => _options.CoinTable;

        public event EventHandler<CcTalkCoinAcceptedEventArgs>? CoinAccepted;
        public event EventHandler<CcTalkErrorEventArgs>? ErrorOccurred;
        public event EventHandler<CcTalkConnectionLostEventArgs>? ConnectionLost;

        public CcTalkClient(
            ISerialTransportFactory transportFactory,
            CcTalkOptions? options = null,
            IHardwareLogger? logger = null)
        {
            _transportFactory = transportFactory ?? throw new ArgumentNullException(nameof(transportFactory));
            _options = options ?? new CcTalkOptions();
            _logger = logger ?? NullHardwareLogger.Instance;
        }

        public CcTalkClient(
            ISerialTransport transport,
            CcTalkOptions? options = null,
            IHardwareLogger? logger = null)
            : this(new SingleTransportFactory(transport ?? throw new ArgumentNullException(nameof(transport))), options, logger)
        {
        }

        public async Task ConnectAsync(string portName, int? baudRate = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(portName))
                throw new ArgumentException("Port name must not be null or whitespace.", nameof(portName));

            await StopPollingAsync().ConfigureAwait(false);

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
                    transport.DiscardBuffers();
                    _transport = transport;
                    _lastEventCounter = 0;
                    _counterInitialized = false;
                    _logger.LogInformation(LogCategory, $"Connected to ccTalk coin acceptor on port {portName}.");
                }
                catch (Exception ex)
                {
                    _logger.LogError(LogCategory, $"Failed to connect ccTalk on {portName}: {ex.Message}", ex);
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
            await StopPollingAsync().ConfigureAwait(false);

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

        public async Task<bool> SimplePollAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var response = await SendCommandCoreAsync(CcTalkCommand.SimplePoll, null, cancellationToken)
                    .ConfigureAwait(false);

                return CcTalkFrame.IsAck(response.RawFrame, _options.HostAddress, _options.DeviceAddress);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<CcTalkDeviceInfo> GetDeviceInfoAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var manufacturer = DecodeAscii((await SendCommandCoreAsync(CcTalkCommand.RequestManufacturerId, null, cancellationToken).ConfigureAwait(false)).Data);
                var category = DecodeAscii((await SendCommandCoreAsync(CcTalkCommand.RequestEquipmentCategoryId, null, cancellationToken).ConfigureAwait(false)).Data);
                var product = DecodeAscii((await SendCommandCoreAsync(CcTalkCommand.RequestProductCode, null, cancellationToken).ConfigureAwait(false)).Data);
                var software = DecodeAscii((await SendCommandCoreAsync(CcTalkCommand.RequestSoftwareRevision, null, cancellationToken).ConfigureAwait(false)).Data);

                return new CcTalkDeviceInfo(manufacturer, category, product, software);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<bool> EnableAcceptanceAsync(ushort inhibitMask = 0xFFFF, CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var inhibitPayload = new[] { (byte)(inhibitMask & 0xFF), (byte)((inhibitMask >> 8) & 0xFF) };
                var inhibitResp = await SendCommandCoreAsync(CcTalkCommand.ModifyInhibitStatus, inhibitPayload, cancellationToken)
                    .ConfigureAwait(false);

                if (!CcTalkFrame.IsAck(inhibitResp.RawFrame, _options.HostAddress, _options.DeviceAddress))
                    return false;

                var masterResp = await SendCommandCoreAsync(CcTalkCommand.ModifyMasterInhibitStatus, new byte[] { 0x01 }, cancellationToken)
                    .ConfigureAwait(false);

                return CcTalkFrame.IsAck(masterResp.RawFrame, _options.HostAddress, _options.DeviceAddress);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<bool> DisableAcceptanceAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var masterResp = await SendCommandCoreAsync(CcTalkCommand.ModifyMasterInhibitStatus, new byte[] { 0x00 }, cancellationToken)
                    .ConfigureAwait(false);

                if (!CcTalkFrame.IsAck(masterResp.RawFrame, _options.HostAddress, _options.DeviceAddress))
                    return false;

                var inhibitResp = await SendCommandCoreAsync(CcTalkCommand.ModifyInhibitStatus, new byte[] { 0x00, 0x00 }, cancellationToken)
                    .ConfigureAwait(false);

                return CcTalkFrame.IsAck(inhibitResp.RawFrame, _options.HostAddress, _options.DeviceAddress);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<CcTalkPollResult> PollOnceAsync(CancellationToken cancellationToken = default)
        {
            List<CcTalkEventEntry> newEvents = new List<CcTalkEventEntry>();
            byte eventCounter;
            int newEventsCount;
            int lostEventsCount;
            bool counterResetDetected;

            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var response = await SendCommandCoreAsync(
                    CcTalkCommand.ReadBufferedCreditOrErrorCodes,
                    null,
                    cancellationToken).ConfigureAwait(false);

                if (response.Data.Length < 11)
                {
                    throw new InvalidDataException(
                        $"Unexpected ccTalk event buffer length: {response.Data.Length} (expected >= 11).");
                }

                eventCounter = response.Data[0];
                var entries = new CcTalkEventEntry[MaxBufferedEvents];
                for (var i = 0; i < MaxBufferedEvents; i++)
                {
                    entries[i] = new CcTalkEventEntry(
                        response.Data[1 + (i * 2)],
                        response.Data[2 + (i * 2)]);
                }

                var populatedSlots = 0;
                for (var i = 0; i < MaxBufferedEvents; i++)
                {
                    if (entries[i].CreditOrErrorCode == 0 && entries[i].ErrorOrRouteCode == 0)
                        break;

                    populatedSlots++;
                }

                if (!_counterInitialized)
                {
                    _counterInitialized = true;
                    _lastEventCounter = eventCounter;
                    return new CcTalkPollResult(eventCounter, 0, 0, Array.Empty<CcTalkEventEntry>(), counterResetDetected: false);
                }

                var rawDelta = CcTalkFrame.CalculateNewEventCount(_lastEventCounter, eventCounter);

                if (eventCounter == 0 && _lastEventCounter != 0)
                {
                    _lastEventCounter = 0;
                    counterResetDetected = true;
                    newEventsCount = 0;
                    lostEventsCount = 0;
                }
                else if (populatedSlots < MaxBufferedEvents &&
                         eventCounter < _lastEventCounter &&
                         eventCounter == populatedSlots &&
                         rawDelta > populatedSlots)
                {
                    // Hardware power-cycle reset EventCounter to 0 and cleared empty slots to (0, 0),
                    // then accepted <= 4 coins before the next host poll.
                    counterResetDetected = true;
                    newEventsCount = Math.Min((int)eventCounter, populatedSlots);
                    lostEventsCount = 0;
                    _lastEventCounter = eventCounter;

                    for (var i = newEventsCount - 1; i >= 0; i--)
                    {
                        newEvents.Add(entries[i]);
                    }
                }
                else
                {
                    counterResetDetected = false;
                    newEventsCount = rawDelta;
                    _lastEventCounter = eventCounter;
                    lostEventsCount = Math.Max(0, newEventsCount - MaxBufferedEvents);

                    var countToEmit = Math.Min(newEventsCount, MaxBufferedEvents);
                    // Buffered entries are ordered newest-first (index 0 is most recent); emit oldest-first.
                    for (var i = countToEmit - 1; i >= 0; i--)
                    {
                        if (entries[i].CreditOrErrorCode == 0 && entries[i].ErrorOrRouteCode == 0)
                            continue;

                        newEvents.Add(entries[i]);
                    }
                }
            }
            finally
            {
                _gate.Release();
            }

            if (lostEventsCount > 0)
            {
                InvokeEventSafe(
                    ErrorOccurred,
                    new CcTalkErrorEventArgs(
                        255,
                        $"Coin acceptor event buffer overflow: {lostEventsCount} event(s) lost.",
                        lostEventsCount));
            }

            foreach (var entry in newEvents)
            {
                if (entry.IsError)
                {
                    var errorCode = entry.ErrorOrRouteCode;
                    InvokeEventSafe(
                        ErrorOccurred,
                        new CcTalkErrorEventArgs(errorCode, CcTalkErrorCatalog.GetDescription(errorCode)));
                }
                else
                {
                    var isMapped = _options.CoinTable.TryGetDenomination(entry.CreditOrErrorCode, out var denomination);
                    InvokeEventSafe(
                        CoinAccepted,
                        new CcTalkCoinAcceptedEventArgs(
                            entry.CreditOrErrorCode,
                            isMapped ? denomination : 0m,
                            entry.ErrorOrRouteCode,
                            isMapped));
                }
            }

            return new CcTalkPollResult(eventCounter, newEventsCount, lostEventsCount, newEvents, counterResetDetected);
        }

        public async Task StartPollingAsync(TimeSpan? interval = null, CancellationToken cancellationToken = default)
        {
            var pollInterval = interval ?? _options.PollInterval;
            if (pollInterval <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(interval), interval, "Polling interval must be positive.");

            ThrowIfDisposed();

            while (true)
            {
                await StopPollingAsync().ConfigureAwait(false);

                lock (_pollingSync)
                {
                    ThrowIfDisposed();
                    if (_pollingCts != null)
                        continue;

                    var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    _pollingCts = cts;
                    _pollingTask = Task.Run(() => RunPollingLoopAsync(pollInterval, cts));
                    return;
                }
            }
        }

        public async Task StopPollingAsync()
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

        private async Task RunPollingLoopAsync(TimeSpan interval, CancellationTokenSource cts)
        {
            _isInsidePollingLoop.Value = true;
            var cancellationToken = cts.Token;

            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        await PollOnceAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(LogCategory, $"ccTalk polling error: {ex.Message}", ex);
                        InvokeEventSafe(ConnectionLost, new CcTalkConnectionLostEventArgs(ex.Message, ex));
                    }

                    try
                    {
                        await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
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

        private async Task<CcTalkMessage> SendCommandCoreAsync(
            CcTalkCommand command,
            byte[]? data,
            CancellationToken cancellationToken)
        {
            ThrowIfDisposed();

            var transport = _transport;
            if (transport == null || !transport.IsOpen)
                throw new IOException("Serial port is not open.");

            var request = CcTalkFrame.Build(
                _options.DeviceAddress,
                _options.HostAddress,
                (byte)command,
                data == null ? ReadOnlySpan<byte>.Empty : data.AsSpan());

            transport.DiscardBuffers();
            await transport.WriteAsync(request, cancellationToken).ConfigureAwait(false);

            var buffer = new List<byte>(request.Length + 16);
            var temp = new byte[64];
            const int maxLeadingGlitchBytes = 16;
            var echoHandled = !_options.ExpectTxEcho;
            var leadingNoiseSkipped = 0;
            var sw = Stopwatch.StartNew();

            while (true)
            {
                if (!echoHandled)
                {
                    var echoIndex = FindSubsequence(buffer, request, maxLeadingGlitchBytes);
                    if (echoIndex >= 0)
                    {
                        buffer.RemoveRange(0, echoIndex + request.Length);
                        echoHandled = true;
                    }
                    else if (!CouldStillMatchSubsequence(buffer, request, maxLeadingGlitchBytes) &&
                             buffer.Count > 0 &&
                             buffer[0] == _options.HostAddress &&
                             _options.HostAddress != _options.DeviceAddress)
                    {
                        // Adapter did not echo TX on this line.
                        echoHandled = true;
                    }
                }

                if (echoHandled)
                {
                    while (buffer.Count > 0 && buffer[0] != _options.HostAddress && leadingNoiseSkipped < maxLeadingGlitchBytes)
                    {
                        buffer.RemoveAt(0);
                        leadingNoiseSkipped++;
                    }

                    if (buffer.Count >= 2 && buffer[0] == _options.HostAddress)
                    {
                        var frameLength = CcTalkFrame.MinFrameLength + buffer[1];
                        if (buffer.Count >= frameLength)
                        {
                            var responseSlice = new byte[frameLength];
                            buffer.CopyTo(0, responseSlice, 0, frameLength);

                            if (!CcTalkFrame.TryParse(responseSlice, out var message) || message == null)
                                throw new InvalidDataException($"Invalid ccTalk frame or checksum mismatch for {command}.");

                            return message;
                        }
                    }
                }

                var remaining = _options.ResponseTimeout - sw.Elapsed;
                if (remaining <= TimeSpan.Zero)
                    throw new TimeoutException($"Timed out waiting for ccTalk response to {command}.");

                var read = await transport.ReadAsync(temp, remaining, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    throw new TimeoutException($"Timed out waiting for ccTalk response to {command}.");

                for (var i = 0; i < read; i++)
                {
                    buffer.Add(temp[i]);
                }
            }
        }

        private static int FindSubsequence(List<byte> buffer, byte[] pattern, int maxOffset)
        {
            if (pattern.Length == 0 || buffer.Count < pattern.Length)
                return -1;

            var limit = Math.Min(maxOffset, buffer.Count - pattern.Length);
            for (var start = 0; start <= limit; start++)
            {
                var matched = true;
                for (var i = 0; i < pattern.Length; i++)
                {
                    if (buffer[start + i] != pattern[i])
                    {
                        matched = false;
                        break;
                    }
                }

                if (matched)
                    return start;
            }

            return -1;
        }

        private static bool CouldStillMatchSubsequence(List<byte> buffer, byte[] pattern, int maxOffset)
        {
            if (pattern.Length == 0)
                return false;

            var limit = Math.Min(maxOffset, buffer.Count);
            for (var start = 0; start < limit; start++)
            {
                var checkLen = Math.Min(pattern.Length, buffer.Count - start);
                var matched = true;
                for (var i = 0; i < checkLen; i++)
                {
                    if (buffer[start + i] != pattern[i])
                    {
                        matched = false;
                        break;
                    }
                }

                if (matched)
                    return true;
            }

            return false;
        }

        private static string DecodeAscii(byte[] data)
        {
            if (data == null || data.Length == 0)
                return string.Empty;

            return Encoding.ASCII.GetString(data, 0, data.Length).Trim('\0', ' ', '\r', '\n');
        }

        private async Task CloseTransportCoreAsync()
        {
            var transport = Interlocked.Exchange(ref _transport, null);
            _lastEventCounter = 0;
            _counterInitialized = false;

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

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposeState) != 0)
                throw new ObjectDisposedException(nameof(CcTalkClient));
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposeState, 1) != 0)
                return;

            StopPollingAsync().GetAwaiter().GetResult();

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

            await StopPollingAsync().ConfigureAwait(false);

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
