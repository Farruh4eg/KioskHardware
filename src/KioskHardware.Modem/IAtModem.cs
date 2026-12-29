using System;
using System.Threading;
using System.Threading.Tasks;

namespace KioskHardware.Modem
{
    public interface IAtModem : IAsyncDisposable, IDisposable
    {
        bool IsConnected { get; }
        string? PortName { get; }

        Task ConnectAsync(string portName, int? baudRate = null, CancellationToken cancellationToken = default);
        Task DisconnectAsync(CancellationToken cancellationToken = default);

        Task<AtCommandResult> SendRawCommandAsync(
            string command,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default);

        Task<bool> PingAsync(CancellationToken cancellationToken = default);
        Task<ModemInfo> GetModemInfoAsync(CancellationToken cancellationToken = default);
        Task<string?> GetImeiAsync(CancellationToken cancellationToken = default);
        Task<string?> GetImsiAsync(CancellationToken cancellationToken = default);
        Task<string?> GetIccidAsync(CancellationToken cancellationToken = default);
        Task<SignalQuality?> GetSignalQualityAsync(CancellationToken cancellationToken = default);
        Task<ModemOperatorInfo?> GetOperatorAsync(CancellationToken cancellationToken = default);
        Task<ModemRegistrationInfo?> GetRegistrationStatusAsync(CancellationToken cancellationToken = default);

        Task<UssdResponse> ExecuteUssdAsync(
            string code,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default);

        // Vendor-specific extensions (Huawei / iRZ)
        Task<int?> GetActiveSimSlotAsync(CancellationToken cancellationToken = default);
        Task<bool> SwitchSimSlotAsync(int slot, CancellationToken cancellationToken = default);
        Task<bool> ConnectDataAsync(
            string apn,
            string? username = null,
            string? password = null,
            int authType = 0,
            int cid = 1,
            CancellationToken cancellationToken = default);
        Task<bool> DisconnectDataAsync(int cid = 1, CancellationToken cancellationToken = default);
        Task<ModemDhcpInfo> GetDhcpInfoAsync(CancellationToken cancellationToken = default);
    }
}
