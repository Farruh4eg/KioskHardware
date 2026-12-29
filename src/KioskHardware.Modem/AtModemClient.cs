using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KioskHardware.Abstractions;

namespace KioskHardware.Modem
{
    public sealed class AtModemClient : IAtModem
    {
        private const string LogCategory = "Modem";

        private readonly ISerialTransportFactory _transportFactory;
        private readonly AtModemOptions _options;
        private readonly IHardwareLogger _logger;
        private readonly SemaphoreSlim _modemLock = new SemaphoreSlim(1, 1);

        private ISerialTransport? _transport;
        private int _disposeState;

        public bool IsConnected => Volatile.Read(ref _transport)?.IsOpen == true;
        public string? PortName => Volatile.Read(ref _transport)?.PortName;

        public AtModemClient(
            ISerialTransportFactory transportFactory,
            AtModemOptions? options = null,
            IHardwareLogger? logger = null)
        {
            _transportFactory = transportFactory ?? throw new ArgumentNullException(nameof(transportFactory));
            _options = options ?? new AtModemOptions();
            _logger = logger ?? NullHardwareLogger.Instance;
        }

        public AtModemClient(
            ISerialTransport transport,
            AtModemOptions? options = null,
            IHardwareLogger? logger = null)
            : this(new SingleTransportFactory(transport ?? throw new ArgumentNullException(nameof(transport))), options, logger)
        {
        }

        public async Task ConnectAsync(string portName, int? baudRate = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(portName))
                throw new ArgumentException("Port name must not be null or whitespace.", nameof(portName));

            await _modemLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ThrowIfDisposed();
                await CloseCurrentTransportSafeAsync().ConfigureAwait(false);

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
                        readTimeoutMs: 1000,
                        writeTimeoutMs: 1000);

                    await transport.OpenAsync(settings, cancellationToken).ConfigureAwait(false);
                    transport.DiscardBuffers();
                    _transport = transport;
                    _logger.LogInformation(LogCategory, $"Connected to AT modem on port {portName}.");
                }
                catch (Exception ex)
                {
                    _logger.LogError(LogCategory, $"Failed to connect modem on {portName}: {ex.Message}", ex);
                    await CloseTransportSafeAsync(transport, _logger).ConfigureAwait(false);
                    _transport = null;
                    throw;
                }
            }
            finally
            {
                _modemLock.Release();
            }
        }

        public async Task DisconnectAsync(CancellationToken cancellationToken = default)
        {
            await _modemLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await CloseCurrentTransportSafeAsync().ConfigureAwait(false);
            }
            finally
            {
                _modemLock.Release();
            }
        }

        public async Task<AtCommandResult> SendRawCommandAsync(
            string command,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(command))
                throw new ArgumentException("AT command must not be null or whitespace.", nameof(command));

            await _modemLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await SendRawCommandCoreAsync(command, timeout ?? _options.DefaultCommandTimeout, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                _modemLock.Release();
            }
        }

        public async Task<bool> PingAsync(CancellationToken cancellationToken = default)
        {
            var result = await SendRawCommandAsync("AT", _options.DefaultCommandTimeout, cancellationToken)
                .ConfigureAwait(false);
            return result.Success;
        }

        public async Task<ModemInfo> GetModemInfoAsync(CancellationToken cancellationToken = default)
        {
            await _modemLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var ati = await SendRawCommandCoreAsync("ATI", _options.DefaultCommandTimeout, cancellationToken).ConfigureAwait(false);
                var cgmi = await SendRawCommandCoreAsync("AT+CGMI", _options.DefaultCommandTimeout, cancellationToken).ConfigureAwait(false);
                var cgmm = await SendRawCommandCoreAsync("AT+CGMM", _options.DefaultCommandTimeout, cancellationToken).ConfigureAwait(false);
                var cgmr = await SendRawCommandCoreAsync("AT+CGMR", _options.DefaultCommandTimeout, cancellationToken).ConfigureAwait(false);

                return new ModemInfo(
                    FirstNonEmpty(AtResponseParser.FilterOutUnsolicitedLines(cgmi.Lines)),
                    FirstNonEmpty(AtResponseParser.FilterOutUnsolicitedLines(cgmm.Lines)),
                    FirstNonEmpty(AtResponseParser.FilterOutUnsolicitedLines(cgmr.Lines)),
                    string.Join(Environment.NewLine, AtResponseParser.FilterOutUnsolicitedLines(ati.Lines)));
            }
            finally
            {
                _modemLock.Release();
            }
        }

        public async Task<string?> GetImeiAsync(CancellationToken cancellationToken = default)
        {
            var result = await SendRawCommandAsync("AT+CGSN", _options.DefaultCommandTimeout, cancellationToken)
                .ConfigureAwait(false);
            return result.Success ? AtResponseParser.ParseImei(result.RawResponse) : null;
        }

        public async Task<string?> GetImsiAsync(CancellationToken cancellationToken = default)
        {
            var result = await SendRawCommandAsync("AT+CIMI", _options.DefaultCommandTimeout, cancellationToken)
                .ConfigureAwait(false);
            return result.Success ? AtResponseParser.ParseImsi(result.RawResponse) : null;
        }

        public async Task<string?> GetIccidAsync(CancellationToken cancellationToken = default)
        {
            await _modemLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var ccid = await SendRawCommandCoreAsync("AT+CCID", _options.DefaultCommandTimeout, cancellationToken)
                    .ConfigureAwait(false);
                if (ccid.Success)
                {
                    var parsed = AtResponseParser.ParseIccid(ccid.RawResponse);
                    if (!string.IsNullOrEmpty(parsed))
                        return parsed;
                }

                var vendorCcid = await SendRawCommandCoreAsync("AT^ICCID?", _options.DefaultCommandTimeout, cancellationToken)
                    .ConfigureAwait(false);
                return vendorCcid.Success ? AtResponseParser.ParseIccid(vendorCcid.RawResponse) : null;
            }
            finally
            {
                _modemLock.Release();
            }
        }

        public async Task<SignalQuality?> GetSignalQualityAsync(CancellationToken cancellationToken = default)
        {
            var result = await SendRawCommandAsync("AT+CSQ", _options.DefaultCommandTimeout, cancellationToken)
                .ConfigureAwait(false);
            return result.Success ? AtResponseParser.ParseSignalQuality(result.RawResponse) : null;
        }

        public async Task<ModemOperatorInfo?> GetOperatorAsync(CancellationToken cancellationToken = default)
        {
            var result = await SendRawCommandAsync("AT+COPS?", _options.DefaultCommandTimeout, cancellationToken)
                .ConfigureAwait(false);
            return result.Success ? AtResponseParser.ParseOperator(result.RawResponse) : null;
        }

        public async Task<ModemRegistrationInfo?> GetRegistrationStatusAsync(CancellationToken cancellationToken = default)
        {
            var result = await SendRawCommandAsync("AT+CREG?", _options.DefaultCommandTimeout, cancellationToken)
                .ConfigureAwait(false);
            return result.Success ? AtResponseParser.ParseRegistrationStatus(result.RawResponse) : null;
        }

        public async Task<UssdResponse> ExecuteUssdAsync(
            string code,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(code))
                throw new ArgumentException("USSD code must not be null or whitespace.", nameof(code));

            var sanitizedCode = SanitizeQuotedArgument(code);
            var command = $"AT+CUSD=1,\"{sanitizedCode}\",15";
            var effectiveTimeout = timeout ?? _options.UssdTimeout;

            await _modemLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var transport = EnsureConnected();
                var raw = await WriteAndReadUntilAsync(
                    transport,
                    command,
                    effectiveTimeout,
                    accumulated =>
                    {
                        if (AtResponseParser.HasCompleteUssdLine(accumulated))
                            return true;

                        return AtResponseParser.TryFindTerminalLine(accumulated, out var ok, out _, out _) && !ok;
                    },
                    cancellationToken).ConfigureAwait(false);

                return AtResponseParser.ParseUssd(raw);
            }
            finally
            {
                _modemLock.Release();
            }
        }

        public async Task<int?> GetActiveSimSlotAsync(CancellationToken cancellationToken = default)
        {
            var result = await SendRawCommandAsync("AT^SIMSWITCH?", _options.DefaultCommandTimeout, cancellationToken)
                .ConfigureAwait(false);
            return result.Success ? AtResponseParser.ParseActiveSimSlot(result.RawResponse) : null;
        }

        public async Task<bool> SwitchSimSlotAsync(int slot, CancellationToken cancellationToken = default)
        {
            if (slot < 0)
                throw new ArgumentOutOfRangeException(nameof(slot), slot, "SIM slot index must be non-negative.");

            var result = await SendRawCommandAsync($"AT^SIMSWITCH={slot}", _options.DefaultCommandTimeout, cancellationToken)
                .ConfigureAwait(false);
            return result.Success;
        }

        public async Task<bool> ConnectDataAsync(
            string apn,
            string? username = null,
            string? password = null,
            int authType = 0,
            int cid = 1,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(apn))
                throw new ArgumentException("APN must not be null or whitespace.", nameof(apn));

            var cleanApn = SanitizeQuotedArgument(apn);
            string command;
            if (!string.IsNullOrEmpty(username) || !string.IsNullOrEmpty(password) || authType != 0)
            {
                var cleanUser = SanitizeQuotedArgument(username ?? string.Empty);
                var cleanPass = SanitizeQuotedArgument(password ?? string.Empty);
                command = $"AT^NDISDUP={cid},1,\"{cleanApn}\",\"{cleanUser}\",\"{cleanPass}\",{authType}";
            }
            else
            {
                command = $"AT^NDISDUP={cid},1,\"{cleanApn}\"";
            }

            await _modemLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var transport = EnsureConnected();
                var raw = await WriteAndReadUntilAsync(
                    transport,
                    command,
                    _options.DataConnectTimeout,
                    accumulated =>
                    {
                        if (AtResponseParser.HasCompleteNdisLine(accumulated))
                        {
                            return true;
                        }

                        return AtResponseParser.TryFindTerminalLine(accumulated, out _, out _, out _);
                    },
                    cancellationToken).ConfigureAwait(false);

                if (AtResponseParser.IsNdisDisconnected(raw))
                    return false;
                if (AtResponseParser.IsNdisConnected(raw))
                    return true;

                return AtResponseParser.TryFindTerminalLine(raw, out var isSuccess, out _, out _) && isSuccess;
            }
            finally
            {
                _modemLock.Release();
            }
        }

        public async Task<bool> DisconnectDataAsync(int cid = 1, CancellationToken cancellationToken = default)
        {
            var result = await SendRawCommandAsync($"AT^NDISDUP={cid},0", _options.DefaultCommandTimeout, cancellationToken)
                .ConfigureAwait(false);
            return result.Success;
        }

        public async Task<ModemDhcpInfo> GetDhcpInfoAsync(CancellationToken cancellationToken = default)
        {
            var result = await SendRawCommandAsync("AT^DHCP?", _options.DefaultCommandTimeout, cancellationToken)
                .ConfigureAwait(false);
            return result.Success
                ? AtResponseParser.ParseDhcpInfo(result.RawResponse)
                : new ModemDhcpInfo(false, null, null, null, null, null, null, result.RawResponse);
        }

        public static async Task<string?> FindModemPortAsync(
            ISerialPortEnumerator portEnumerator,
            ISerialTransportFactory transportFactory,
            IEnumerable<string>? excludedPorts = null,
            AtModemOptions? options = null,
            IHardwareLogger? logger = null,
            CancellationToken cancellationToken = default)
        {
            if (portEnumerator == null)
                throw new ArgumentNullException(nameof(portEnumerator));
            if (transportFactory == null)
                throw new ArgumentNullException(nameof(transportFactory));

            var effectiveOptions = options ?? new AtModemOptions();
            var effectiveLogger = logger ?? NullHardwareLogger.Instance;

            var candidates = AtResponseParser.FilterAndOrderCandidatePorts(
                portEnumerator.GetAvailablePorts(),
                excludedPorts);

            foreach (var portName in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                ISerialTransport? transport = null;
                try
                {
                    transport = transportFactory.Create();
                    var settings = new SerialPortSettings(
                        portName,
                        effectiveOptions.DefaultBaudRate,
                        dataBits: 8,
                        parity: SerialParity.None,
                        stopBits: SerialStopBits.One,
                        handshake: SerialHandshake.None,
                        dtrEnable: false,
                        rtsEnable: false,
                        readTimeoutMs: 500,
                        writeTimeoutMs: 500);

                    await transport.OpenAsync(settings, cancellationToken).ConfigureAwait(false);
                    var raw = await WriteAndReadUntilAsync(
                        transport,
                        "AT",
                        effectiveOptions.ProbeTimeout,
                        accumulated => AtResponseParser.TryFindTerminalLine(accumulated, out _, out _, out _),
                        cancellationToken,
                        effectiveOptions.LineEnding).ConfigureAwait(false);

                    if (AtResponseParser.TryFindTerminalLine(raw, out var isSuccess, out _, out _) && isSuccess)
                    {
                        effectiveLogger.LogInformation(LogCategory, $"Detected AT modem on port {portName}.");
                        return portName;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    effectiveLogger.LogDebug(LogCategory, $"Probe failed on port {portName}: {ex.Message}");
                }
                finally
                {
                    await CloseTransportSafeAsync(transport, effectiveLogger).ConfigureAwait(false);
                }
            }

            return null;
        }

        private async Task<AtCommandResult> SendRawCommandCoreAsync(
            string command,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            var transport = EnsureConnected();
            var raw = await WriteAndReadUntilAsync(
                transport,
                command,
                timeout,
                accumulated => AtResponseParser.TryFindTerminalLine(accumulated, out _, out _, out _),
                cancellationToken,
                _options.LineEnding).ConfigureAwait(false);

            var hasTerminal = AtResponseParser.TryFindTerminalLine(raw, out var isSuccess, out var errorMessage, out var terminalLine);
            var lines = AtResponseParser.ExtractContentLines(raw, command);

            if (!hasTerminal)
            {
                return new AtCommandResult(false, raw, lines, "Timed out waiting for AT response.", terminalLine: null);
            }

            return new AtCommandResult(isSuccess, raw, lines, errorMessage, terminalLine);
        }

        private static async Task<string> WriteAndReadUntilAsync(
            ISerialTransport transport,
            string command,
            TimeSpan timeout,
            Func<string, bool> isComplete,
            CancellationToken cancellationToken,
            string lineEnding = "\r")
        {
            transport.DiscardBuffers();
            var requestBytes = Encoding.ASCII.GetBytes(command.TrimEnd('\r', '\n') + lineEnding);
            await transport.WriteAsync(requestBytes, cancellationToken).ConfigureAwait(false);

            var response = new StringBuilder();
            var temp = new byte[256];
            var sw = Stopwatch.StartNew();

            while (true)
            {
                var remaining = timeout - sw.Elapsed;
                if (remaining <= TimeSpan.Zero)
                    break;

                var read = await transport.ReadAsync(temp, remaining, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    break;

                response.Append(Encoding.ASCII.GetString(temp, 0, read));
                if (isComplete(response.ToString()))
                    break;
            }

            return response.ToString();
        }

        private ISerialTransport EnsureConnected()
        {
            ThrowIfDisposed();

            var transport = _transport;
            if (transport == null || !transport.IsOpen)
                throw new IOException("Modem serial port is not open.");

            return transport;
        }

        private async Task CloseCurrentTransportSafeAsync()
        {
            var transport = Interlocked.Exchange(ref _transport, null);
            await CloseTransportSafeAsync(transport, _logger).ConfigureAwait(false);
        }

        private static async Task CloseTransportSafeAsync(ISerialTransport? transport, IHardwareLogger logger)
        {
            if (transport == null)
                return;

            try
            {
                await transport.CloseAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogWarning(LogCategory, $"Safe close failed (ignored): {ex.Message}", ex);
            }

            try
            {
                await transport.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogWarning(LogCategory, $"Safe dispose failed (ignored): {ex.Message}", ex);
            }
        }

        private static string FirstNonEmpty(IReadOnlyList<string> lines)
            => lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? string.Empty;

        private static string SanitizeQuotedArgument(string value)
            => value.Replace("\"", string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposeState) != 0)
                throw new ObjectDisposedException(nameof(AtModemClient));
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposeState, 1) != 0)
                return;

            var lockAcquired = false;
            try
            {
                lockAcquired = _modemLock.Wait(TimeSpan.FromSeconds(5));
                var transport = Interlocked.Exchange(ref _transport, null);
                if (transport != null)
                {
                    try { transport.CloseAsync().GetAwaiter().GetResult(); } catch { }
                    try { transport.Dispose(); } catch { }
                }
            }
            finally
            {
                if (lockAcquired)
                {
                    _modemLock.Release();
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
                lockAcquired = await _modemLock.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                await CloseCurrentTransportSafeAsync().ConfigureAwait(false);
            }
            finally
            {
                if (lockAcquired)
                {
                    _modemLock.Release();
                }
                else
                {
                    await CloseCurrentTransportSafeAsync().ConfigureAwait(false);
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
