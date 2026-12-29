using System;
using System.Threading;
using System.Threading.Tasks;

namespace KioskHardware.Puloon
{
    public interface IPuloonDispenser : IAsyncDisposable, IDisposable
    {
        bool IsConnected { get; }
        string? PortName { get; }

        event EventHandler<PuloonStatusResult>? StatusUpdated;

        Task ConnectAsync(string portName, int? baudRate = null, CancellationToken cancellationToken = default);
        Task DisconnectAsync(CancellationToken cancellationToken = default);

        Task<PuloonPurgeResult> PurgeAsync(CancellationToken cancellationToken = default);
        Task<PuloonRomInfo> GetRomVersionAsync(CancellationToken cancellationToken = default);
        Task<PuloonStatusResult> GetStatusAsync(CancellationToken cancellationToken = default);

        Task<SingleDispenseResult> DispenseUpperAsync(int count, CancellationToken cancellationToken = default);
        Task<SingleDispenseResult> DispenseLowerAsync(int count, CancellationToken cancellationToken = default);
        Task<DualDispenseResult> DispenseUpperAndLowerAsync(int upperCount, int lowerCount, CancellationToken cancellationToken = default);
        Task<SingleDispenseResult> TestDispenseAsync(CancellationToken cancellationToken = default);
        Task<SingleDispenseResult> TestDispenseLowerAsync(CancellationToken cancellationToken = default);

        void StartStatusPolling(TimeSpan? interval = null);
        Task StopStatusPollingAsync();
    }
}
