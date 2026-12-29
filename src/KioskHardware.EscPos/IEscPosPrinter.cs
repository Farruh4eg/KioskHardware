using System;
using System.Threading;
using System.Threading.Tasks;

namespace KioskHardware.EscPos
{
    public interface IEscPosPrinter : IAsyncDisposable, IDisposable
    {
        bool IsOpen { get; }
        string? DeviceName { get; }

        Task OpenAsync(CancellationToken cancellationToken = default);
        Task CloseAsync(CancellationToken cancellationToken = default);
        Task PrintAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);
        Task<EscPosPrinterStatus> GetStatusAsync(CancellationToken cancellationToken = default);
    }
}
