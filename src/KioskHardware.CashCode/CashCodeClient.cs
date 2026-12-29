using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using KioskHardware.Abstractions;

namespace KioskHardware.CashCode
{
    public sealed class CashCodeClient : ICashCodeValidator
    {
        private const string LogCategory = "CashCode";
        private static readonly byte[] EnableAllWithEscrowMask = { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
        private static readonly byte[] EnableAllNoEscrowMask = { 0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00 };
        private static readonly byte[] DisableAllMask = { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
        private static readonly byte[] DefaultSecurityMask = { 0x00, 0x00, 0x00 };

        private readonly ISerialTransportFactory _transportFactory;
        private readonly CcNetOptions _options;
        private readonly IHardwareLogger _logger;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly object _pollingSync = new object();
        private readonly List<byte> _receiveBuffer = new List<byte>();
        private readonly AsyncLocal<bool> _isInsidePollingLoop = new AsyncLocal<bool>();

        private ISerialTransport? _transport;
        private CancellationTokenSource? _pollingCts;
        private Task? _pollingTask;
        private long _commandSequence;
        private int _disposeState;

        public bool IsConnected => Volatile.Read(ref _transport)?.IsOpen == true;
        public string? PortName => Volatile.Read(ref _transport)?.PortName;
        public CcNetCassetteStatus CassetteStatus { get; private set; } = CcNetCassetteStatus.InPlace;
        public CcNetBillTable BillTable => _options.BillTable;

        public event EventHandler<BillEscrowEventArgs>? BillInEscrow;
        public event EventHandler<BillReceivedEventArgs>? BillReceived;
        public event EventHandler<CassetteStatusChangedEventArgs>? CassetteStatusChanged;
        public event EventHandler<CashCodeErrorEventArgs>? CommunicationError;

        public CashCodeClient(
            ISerialTransportFactory transportFactory,
            CcNetOptions? options = null,
            IHardwareLogger? logger = null)
        {
            _transportFactory = transportFactory ?? throw new ArgumentNullException(nameof(transportFactory));
            _options = options ?? new CcNetOptions();
            _logger = logger ?? NullHardwareLogger.Instance;
        }

        public CashCodeClient(
            ISerialTransport transport,
            CcNetOptions? options = null,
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
                        writeTimeoutMs: 500);

                    await transport.OpenAsync(settings, cancellationToken).ConfigureAwait(false);
                    transport.DiscardBuffers();
                    _receiveBuffer.Clear();
                    _transport = transport;
                    CassetteStatus = CcNetCassetteStatus.InPlace;
                    Interlocked.Increment(ref _commandSequence);
                    _logger.LogInformation(LogCategory, $"Connected to CashCode validator on port {portName}.");
                }
                catch (Exception ex)
                {
                    _logger.LogError(LogCategory, $"Failed to connect CashCode on {portName}: {ex.Message}", ex);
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

        public async Task<bool> ResetAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var resetResponse = await SendCommandCoreAsync(CcNetCommand.Reset, null, cancellationToken)
                    .ConfigureAwait(false);

                if (resetResponse[3] != (byte)CcNetCommand.Ack)
                {
                    _logger.LogWarning(LogCategory, $"Reset command did not return ACK (0x{resetResponse[3]:X2}).");
                    return false;
                }

                var pollFrame = await SendCommandCoreAsync(CcNetCommand.Poll, null, cancellationToken)
                    .ConfigureAwait(false);
                var poll = ParsePollFrame(pollFrame);

                if (poll.IsError)
                {
                    await SendSignalCoreAsync(CcNetCommand.Nak, cancellationToken).ConfigureAwait(false);
                    _logger.LogError(LogCategory, $"Reset poll error ({poll.ErrorCode}): {poll.ErrorDescription}");
                    return false;
                }

                await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<bool> PowerUpAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var poll1 = ParsePollFrame(await SendCommandCoreAsync(CcNetCommand.Poll, null, cancellationToken).ConfigureAwait(false));
                if (poll1.IsError &&
                    poll1.ErrorCode != CcNetErrorCatalog.PowerUpBillInStackerErrorCode &&
                    poll1.ErrorCode != CcNetErrorCatalog.PowerUpBillInValidatorErrorCode)
                {
                    await SendSignalCoreAsync(CcNetCommand.Nak, cancellationToken).ConfigureAwait(false);
                    _logger.LogError(LogCategory, $"PowerUp initial poll failed ({poll1.ErrorCode}): {poll1.ErrorDescription}");
                    return false;
                }

                await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);

                var resetResponse = await SendCommandCoreAsync(CcNetCommand.Reset, null, cancellationToken).ConfigureAwait(false);
                if (resetResponse[3] != (byte)CcNetCommand.Ack)
                {
                    _logger.LogError(LogCategory, $"PowerUp RESET did not return ACK (0x{resetResponse[3]:X2}).");
                    return false;
                }

                if (!await PollAndAckIfHealthyCoreAsync(cancellationToken).ConfigureAwait(false))
                    return false;

                await SendCommandCoreAsync(CcNetCommand.GetStatus, null, cancellationToken).ConfigureAwait(false);
                await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);

                var securityResponse = await SendCommandCoreAsync(CcNetCommand.SetSecurity, DefaultSecurityMask, cancellationToken).ConfigureAwait(false);
                if (securityResponse[3] != (byte)CcNetCommand.Ack)
                {
                    _logger.LogError(LogCategory, $"PowerUp SET_SECURITY did not return ACK (0x{securityResponse[3]:X2}).");
                    return false;
                }

                await SendCommandCoreAsync(CcNetCommand.Identification, null, cancellationToken).ConfigureAwait(false);
                await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);

                if (!await PollAndAckIfHealthyCoreAsync(cancellationToken).ConfigureAwait(false))
                    return false;

                if (!await PollAndAckIfHealthyCoreAsync(cancellationToken).ConfigureAwait(false))
                    return false;

                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<CcNetIdentification> IdentifyAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var frame = await SendCommandCoreAsync(CcNetCommand.Identification, null, cancellationToken)
                    .ConfigureAwait(false);
                await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);

                var identification = CcNetIdentification.Parse(frame);
                if (!identification.IsValid)
                {
                    _logger.LogError(
                        LogCategory,
                        $"Identify failed: unexpected response length ({frame.Length}, expected >= {CcNetIdentification.MinResponseLength}).");
                }

                return identification;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<bool> EnableBillTypesAsync(ReadOnlyMemory<byte> mask, CancellationToken cancellationToken = default)
        {
            if (mask.Length != 6)
                throw new ArgumentException("CCNet ENABLE_BILL_TYPES mask must be exactly 6 bytes.", nameof(mask));

            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var response = await SendCommandCoreAsync(CcNetCommand.EnableBillTypes, mask.ToArray(), cancellationToken)
                    .ConfigureAwait(false);

                if (response[3] != (byte)CcNetCommand.Ack)
                {
                    _logger.LogWarning(LogCategory, $"ENABLE_BILL_TYPES did not return ACK (0x{response[3]:X2}).");
                    return false;
                }

                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        public Task<bool> EnableAllBillTypesAsync(bool withEscrow = true, CancellationToken cancellationToken = default)
            => EnableBillTypesAsync(withEscrow ? EnableAllWithEscrowMask : EnableAllNoEscrowMask, cancellationToken);

        public Task<bool> DisableBillTypesAsync(CancellationToken cancellationToken = default)
            => EnableBillTypesAsync(DisableAllMask, cancellationToken);

        public async Task<CcNetPollResult> PollAsync(CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var frame = await SendCommandCoreAsync(CcNetCommand.Poll, null, cancellationToken)
                    .ConfigureAwait(false);
                return ParsePollFrame(frame);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task PollOnceAndProcessAsync(CancellationToken cancellationToken = default)
        {
            BillEscrowEventArgs? escrowArgs = null;
            bool escrowBillMapped = false;
            long escrowSequence = 0;
            BillReceivedEventArgs? receivedArgs = null;
            CcNetCassetteStatus? changedCassetteStatus = null;
            CashCodeErrorEventArgs? errorArgs = null;

            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var frame = await SendCommandCoreAsync(CcNetCommand.Poll, null, cancellationToken)
                    .ConfigureAwait(false);
                var poll = ParsePollFrame(frame);

                switch (poll.State)
                {
                    case CcNetState.Idling:
                        break;

                    case CcNetState.Accepting:
                    case CcNetState.Stacking:
                    case CcNetState.Returning:
                    case CcNetState.BillReturned:
                        await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);
                        break;

                    case CcNetState.Rejecting:
                    {
                        await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);
                        var rejectCode = poll.SubCode ?? 0;
                        var reason = CcNetErrorCatalog.GetRejectReason(rejectCode);
                        receivedArgs = new BillReceivedEventArgs(BillReceivedStatus.Rejected, 0, rejectCode, reason);
                        break;
                    }

                    case CcNetState.EscrowPosition:
                    {
                        await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);
                        var billCode = poll.SubCode ?? 0;
                        escrowSequence = Volatile.Read(ref _commandSequence);
                        if (_options.BillTable.TryGetDenomination(billCode, out var denomination))
                        {
                            escrowBillMapped = true;
                            escrowArgs = new BillEscrowEventArgs(billCode, denomination, BillEscrowAction.Stack);
                        }
                        else
                        {
                            escrowBillMapped = false;
                            escrowArgs = new BillEscrowEventArgs(billCode, 0, BillEscrowAction.Return);
                        }

                        break;
                    }

                    case CcNetState.BillStacked:
                    {
                        await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);
                        var billCode = poll.SubCode ?? 0;
                        if (_options.BillTable.TryGetDenomination(billCode, out var denomination))
                        {
                            receivedArgs = new BillReceivedEventArgs(BillReceivedStatus.Accepted, denomination, billCode);
                        }
                        else
                        {
                            receivedArgs = new BillReceivedEventArgs(
                                BillReceivedStatus.Rejected,
                                0,
                                billCode,
                                $"Stacked bill type code 0x{billCode:X2} not found in bill table.");
                        }

                        break;
                    }

                    case CcNetState.DropCassetteOutOfPosition:
                        await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);
                        changedCassetteStatus = TryUpdateCassetteStatusLocked(CcNetCassetteStatus.Removed);
                        break;

                    case CcNetState.Initialize:
                        await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);
                        if (CassetteStatus == CcNetCassetteStatus.Removed)
                        {
                            changedCassetteStatus = TryUpdateCassetteStatusLocked(CcNetCassetteStatus.InPlace);
                        }

                        break;

                    case CcNetState.DropCassetteFull:
                        await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);
                        if (CassetteStatus != CcNetCassetteStatus.Removed)
                        {
                            changedCassetteStatus = TryUpdateCassetteStatusLocked(CcNetCassetteStatus.Full);
                        }

                        break;

                    case CcNetState.ValidatorJammed:
                        await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);
                        if (CassetteStatus != CcNetCassetteStatus.Removed)
                        {
                            changedCassetteStatus = TryUpdateCassetteStatusLocked(CcNetCassetteStatus.JammedInValidator);
                        }

                        break;

                    case CcNetState.DropCassetteJammed:
                        await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);
                        if (CassetteStatus != CcNetCassetteStatus.Removed)
                        {
                            changedCassetteStatus = TryUpdateCassetteStatusLocked(CcNetCassetteStatus.JammedInStacker);
                        }

                        break;

                    default:
                        if (poll.IsError)
                        {
                            await SendSignalCoreAsync(CcNetCommand.Nak, cancellationToken).ConfigureAwait(false);
                            errorArgs = new CashCodeErrorEventArgs(poll.ErrorDescription ?? "CashCode error.", errorCode: poll.ErrorCode);
                        }

                        break;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(LogCategory, $"CashCode communication error: {ex.Message}", ex);
                errorArgs = new CashCodeErrorEventArgs(ex.Message, ex);
            }
            finally
            {
                _gate.Release();
            }

            // All event invocations happen OUTSIDE _gate so subscribers can safely call client methods without deadlocking.
            if (changedCassetteStatus.HasValue)
            {
                InvokeEventSafe(CassetteStatusChanged, new CassetteStatusChangedEventArgs(changedCassetteStatus.Value));
            }

            if (escrowArgs != null)
            {
                InvokeEventSafe(BillInEscrow, escrowArgs);

                Exception? followUpError = null;
                bool sentUnmappedReturn = false;

                await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (Volatile.Read(ref _disposeState) == 0 &&
                        _transport != null &&
                        _transport.IsOpen &&
                        Volatile.Read(ref _commandSequence) == escrowSequence)
                    {
                        var command = escrowBillMapped
                            ? escrowArgs.Action switch
                            {
                                BillEscrowAction.Hold => CcNetCommand.Hold,
                                BillEscrowAction.Return => CcNetCommand.Return,
                                _ => CcNetCommand.Stack
                            }
                            : CcNetCommand.Return;

                        await SendCommandCoreAsync(command, null, cancellationToken).ConfigureAwait(false);
                        sentUnmappedReturn = !escrowBillMapped;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(LogCategory, $"CashCode escrow follow-up error: {ex.Message}", ex);
                    followUpError = ex;
                }
                finally
                {
                    _gate.Release();
                }

                if (sentUnmappedReturn)
                {
                    InvokeEventSafe(
                        BillReceived,
                        new BillReceivedEventArgs(
                            BillReceivedStatus.Rejected,
                            0,
                            escrowArgs.BillTypeCode,
                            $"Bill type code 0x{escrowArgs.BillTypeCode:X2} not found in bill table."));
                }

                if (followUpError != null)
                {
                    InvokeEventSafe(CommunicationError, new CashCodeErrorEventArgs(followUpError.Message, followUpError));
                }
            }

            if (receivedArgs != null)
            {
                InvokeEventSafe(BillReceived, receivedArgs);
            }

            if (errorArgs != null)
            {
                InvokeEventSafe(CommunicationError, errorArgs);
            }
        }

        public Task StackAsync(CancellationToken cancellationToken = default)
            => SendActionCommandAsync(CcNetCommand.Stack, cancellationToken);

        public Task ReturnAsync(CancellationToken cancellationToken = default)
            => SendActionCommandAsync(CcNetCommand.Return, cancellationToken);

        public Task HoldAsync(CancellationToken cancellationToken = default)
            => SendActionCommandAsync(CcNetCommand.Hold, cancellationToken);

        public void StartPolling()
        {
            lock (_pollingSync)
            {
                if (Volatile.Read(ref _disposeState) != 0 || _pollingCts != null)
                    return;

                var cts = new CancellationTokenSource();
                _pollingCts = cts;
                _pollingTask = Task.Run(() => RunPollingLoopAsync(cts));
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

        private async Task RunPollingLoopAsync(CancellationTokenSource cts)
        {
            _isInsidePollingLoop.Value = true;
            var cancellationToken = cts.Token;

            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        await PollOnceAndProcessAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(LogCategory, $"Unexpected error in CashCode polling loop: {ex.Message}", ex);
                    }

                    try
                    {
                        await Task.Delay(_options.PollInterval, cancellationToken).ConfigureAwait(false);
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

        private async Task SendActionCommandAsync(CcNetCommand command, CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await SendCommandCoreAsync(command, null, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task<bool> PollAndAckIfHealthyCoreAsync(CancellationToken cancellationToken)
        {
            var poll = ParsePollFrame(await SendCommandCoreAsync(CcNetCommand.Poll, null, cancellationToken).ConfigureAwait(false));
            if (poll.IsError)
            {
                await SendSignalCoreAsync(CcNetCommand.Nak, cancellationToken).ConfigureAwait(false);
                _logger.LogError(LogCategory, $"Poll error ({poll.ErrorCode}): {poll.ErrorDescription}");
                return false;
            }

            await SendSignalCoreAsync(CcNetCommand.Ack, cancellationToken).ConfigureAwait(false);
            return true;
        }

        private CcNetCassetteStatus? TryUpdateCassetteStatusLocked(CcNetCassetteStatus nextStatus)
        {
            if (CassetteStatus == nextStatus)
                return null;

            CassetteStatus = nextStatus;
            return nextStatus;
        }

        private CcNetPollResult ParsePollFrame(byte[] frame)
        {
            var stateByte = frame[3];
            // Data payload lives between byte 4 and frame.Length - 3 (before the 2-byte CRC).
            byte? subCode = frame.Length > 6 ? (byte?)frame[4] : null;
            var (isError, errorCode, errorDescription) = CcNetErrorCatalog.CheckPollError(stateByte, subCode);

            int? denomination = null;
            if ((stateByte == (byte)CcNetState.EscrowPosition || stateByte == (byte)CcNetState.BillStacked) &&
                subCode.HasValue &&
                _options.BillTable.TryGetDenomination(subCode.Value, out var value))
            {
                denomination = value;
            }

            return new CcNetPollResult(
                (CcNetState)stateByte,
                subCode,
                denomination,
                isError,
                errorCode,
                errorDescription,
                frame);
        }

        private async Task SendSignalCoreAsync(CcNetCommand signal, CancellationToken cancellationToken)
        {
            var transport = EnsureConnected();
            var bytes = signal == CcNetCommand.Ack
                ? CcNetFrame.BuildAck(_options.Address)
                : CcNetFrame.BuildNak(_options.Address);

            await transport.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        }

        private async Task<byte[]> SendCommandCoreAsync(
            CcNetCommand command,
            byte[]? data,
            CancellationToken cancellationToken)
        {
            var transport = EnsureConnected();
            if (command == CcNetCommand.Stack ||
                command == CcNetCommand.Return ||
                command == CcNetCommand.Hold ||
                command == CcNetCommand.Reset)
            {
                Interlocked.Increment(ref _commandSequence);
            }

            var requestBytes = CcNetFrame.BuildCommand(command, data == null ? ReadOnlySpan<byte>.Empty : data.AsSpan(), _options.Address);

            _receiveBuffer.Clear();
            transport.DiscardBuffers();
            await transport.WriteAsync(requestBytes, cancellationToken).ConfigureAwait(false);

            var frame = await ReadFrameCoreAsync(transport, cancellationToken).ConfigureAwait(false);
            if (!CcNetFrame.VerifyCrc(frame))
            {
                throw new InvalidDataException("CCNet response CRC mismatch.");
            }

            return frame;
        }

        private async Task<byte[]> ReadFrameCoreAsync(ISerialTransport transport, CancellationToken cancellationToken)
        {
            var sw = Stopwatch.StartNew();
            var temp = new byte[64];

            while (true)
            {
                if (CcNetFrame.TryExtractFrame(_receiveBuffer, out var frame, _options.Address) && frame != null)
                {
                    return frame;
                }

                var remaining = _options.ResponseTimeout - sw.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    throw new TimeoutException("Timed out waiting for CCNet response frame.");
                }

                var read = await transport.ReadAsync(temp, remaining, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new TimeoutException("Timed out waiting for CCNet response frame.");
                }

                for (var i = 0; i < read; i++)
                {
                    _receiveBuffer.Add(temp[i]);
                }
            }
        }

        private ISerialTransport EnsureConnected()
        {
            ThrowIfDisposed();

            var transport = _transport;
            if (transport == null || !transport.IsOpen)
                throw new IOException("Serial port is not open.");

            return transport;
        }

        private async Task CloseTransportCoreAsync()
        {
            var transport = Interlocked.Exchange(ref _transport, null);
            _receiveBuffer.Clear();
            CassetteStatus = CcNetCassetteStatus.InPlace;
            Interlocked.Increment(ref _commandSequence);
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
                throw new ObjectDisposedException(nameof(CashCodeClient));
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
                _receiveBuffer.Clear();
                CassetteStatus = CcNetCassetteStatus.InPlace;
                Interlocked.Increment(ref _commandSequence);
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
