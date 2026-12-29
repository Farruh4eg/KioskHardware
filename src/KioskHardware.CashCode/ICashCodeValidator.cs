using System;
using System.Threading;
using System.Threading.Tasks;

namespace KioskHardware.CashCode
{
    public interface ICashCodeValidator : IAsyncDisposable, IDisposable
    {
        bool IsConnected { get; }
        string? PortName { get; }
        CcNetCassetteStatus CassetteStatus { get; }
        CcNetBillTable BillTable { get; }

        event EventHandler<BillEscrowEventArgs>? BillInEscrow;
        event EventHandler<BillReceivedEventArgs>? BillReceived;
        event EventHandler<CassetteStatusChangedEventArgs>? CassetteStatusChanged;
        event EventHandler<CashCodeErrorEventArgs>? CommunicationError;

        Task ConnectAsync(string portName, int? baudRate = null, CancellationToken cancellationToken = default);
        Task DisconnectAsync(CancellationToken cancellationToken = default);

        Task<bool> ResetAsync(CancellationToken cancellationToken = default);
        Task<bool> PowerUpAsync(CancellationToken cancellationToken = default);
        Task<CcNetIdentification> IdentifyAsync(CancellationToken cancellationToken = default);

        Task<bool> EnableBillTypesAsync(ReadOnlyMemory<byte> mask, CancellationToken cancellationToken = default);
        Task<bool> EnableAllBillTypesAsync(bool withEscrow = true, CancellationToken cancellationToken = default);
        Task<bool> DisableBillTypesAsync(CancellationToken cancellationToken = default);

        Task<CcNetPollResult> PollAsync(CancellationToken cancellationToken = default);
        Task PollOnceAndProcessAsync(CancellationToken cancellationToken = default);

        Task StackAsync(CancellationToken cancellationToken = default);
        Task ReturnAsync(CancellationToken cancellationToken = default);
        Task HoldAsync(CancellationToken cancellationToken = default);

        void StartPolling();
        Task StopPollingAsync();
    }
}
