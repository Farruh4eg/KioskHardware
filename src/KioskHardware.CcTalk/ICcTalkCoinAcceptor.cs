using System;
using System.Threading;
using System.Threading.Tasks;

namespace KioskHardware.CcTalk
{
    public interface ICcTalkCoinAcceptor : IAsyncDisposable, IDisposable
    {
        bool IsConnected { get; }
        string? PortName { get; }
        CcTalkCoinTable CoinTable { get; }

        event EventHandler<CcTalkCoinAcceptedEventArgs>? CoinAccepted;
        event EventHandler<CcTalkErrorEventArgs>? ErrorOccurred;
        event EventHandler<CcTalkConnectionLostEventArgs>? ConnectionLost;

        Task ConnectAsync(string portName, int? baudRate = null, CancellationToken cancellationToken = default);
        Task DisconnectAsync(CancellationToken cancellationToken = default);

        Task<bool> SimplePollAsync(CancellationToken cancellationToken = default);
        Task<CcTalkDeviceInfo> GetDeviceInfoAsync(CancellationToken cancellationToken = default);

        Task<bool> EnableAcceptanceAsync(ushort inhibitMask = 0xFFFF, CancellationToken cancellationToken = default);
        Task<bool> DisableAcceptanceAsync(CancellationToken cancellationToken = default);

        Task<CcTalkPollResult> PollOnceAsync(CancellationToken cancellationToken = default);

        Task StartPollingAsync(TimeSpan? interval = null, CancellationToken cancellationToken = default);
        Task StopPollingAsync();
    }
}
