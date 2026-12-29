# KioskHardware

Platform-independent .NET serial and raw-device protocol libraries for kiosk payment hardware, targeting `netstandard2.0` (compatible with `.NET 5`, `.NET 8+`, `.NET 10`, and Android/MAUI).

## Packages

| Project | Target | Description |
| --- | --- | --- |
| `src/KioskHardware.Abstractions` | `netstandard2.0` | Transport contracts (`ISerialTransport`, `ISerialTransportFactory`, `ISerialPortEnumerator`, `IByteTransport`, `SerialByteTransportAdapter`), `SerialPortSettings`, `IHardwareLogger`, and `NullHardwareLogger`. |
| `src/KioskHardware.Transport.SystemIO` | `netstandard2.0` | `System.IO.Ports` transport and Linux port enumerator for Linux/Windows (`CloseSafe`), plus `RawFileDeviceTransport` for raw character devices such as `/dev/usb/lp0`. |
| `src/KioskHardware.Puloon` | `netstandard2.0` | Puloon LCDM-2000 (T30T) dispenser protocol: `PurgeAsync`, `GetRomVersionAsync`, `GetStatusAsync`, `DispenseUpperAsync`, `DispenseLowerAsync`, `DispenseUpperAndLowerAsync`, `TestDispenseAsync`. |
| `src/KioskHardware.CashCode` | `netstandard2.0` | CashCode CCNet bill validator protocol: `ResetAsync`, `PowerUpAsync`, `IdentifyAsync`, `EnableBillTypesAsync`, `DisableBillTypesAsync`, `PollAsync`, `PollOnceAndProcessAsync`, `StackAsync`, `ReturnAsync`, `HoldAsync`, and lifecycle events. |
| `src/KioskHardware.CcTalk` | `netstandard2.0` | ccTalk coin acceptor protocol: framing, simple checksum, single-wire TX-echo stripping, buffered event polling with `255 -> 1` wraparound, configurable `CcTalkCoinTable`. |
| `src/KioskHardware.Modem` | `netstandard2.0` | Generic 3GPP AT cellular modem client (+ optional Huawei/iRZ `AT^SIMSWITCH`, `AT^NDISDUP`, `AT^DHCP?` extensions), USSD ASCII/UCS-2 decoding, and safe port discovery with exclusion lists. |
| `src/KioskHardware.EscPos` | `netstandard2.0` | ESC/POS receipt builder (CP866, CP1251, UTF-8, QR code, cut) and status client (`DLE EOT`) with Custom VKP80II presenter commands and status support. |
| `tests/KioskHardware.Tests` | `net10.0` | xUnit unit tests with in-memory `FakeSerialTransport` and `FakeByteTransport`. |

## Quick Start

### Puloon LCDM-2000 Dispenser

```csharp
using KioskHardware.Puloon;
using KioskHardware.Transport.SystemIO;

var factory = new SystemIoSerialTransportFactory();
await using var dispenser = new PuloonClient(factory);
await dispenser.ConnectAsync("/dev/ttyUSB0"); // or "COM3" on Windows

var purge = await dispenser.PurgeAsync();
var rom = await dispenser.GetRomVersionAsync();
var status = await dispenser.GetStatusAsync();
var result = await dispenser.DispenseUpperAsync(2);

if (!result.CountersParsed)
{
    // Empty, truncated (< 12 bytes), or corrupted frame: do not treat counters as valid zeros.
}
```

### CashCode CCNet Bill Validator

```csharp
using System;
using KioskHardware.CashCode;
using KioskHardware.Transport.SystemIO;

var factory = new SystemIoSerialTransportFactory();
var billTable = CcNetBillTable.FromSequentialDenominations(1, 5, 10, 20, 50, 100);
var options = new CcNetOptions { BillTable = billTable };

await using var validator = new CashCodeClient(factory, options);
validator.BillInEscrow += (_, e) => { /* e.Action = BillEscrowAction.Return; */ };
validator.BillReceived += (_, e) => Console.WriteLine($"{e.Status}: {e.Denomination}");
validator.CommunicationError += (_, e) => Console.WriteLine($"Error: {e.Message}");

await validator.ConnectAsync("/dev/ttyUSB1");
var id = await validator.IdentifyAsync();
await validator.PowerUpAsync();
await validator.EnableAllBillTypesAsync(withEscrow: true);
validator.StartPolling();
```

### ccTalk Coin Acceptor

```csharp
using System;
using KioskHardware.CcTalk;
using KioskHardware.Transport.SystemIO;

var factory = new SystemIoSerialTransportFactory();
var options = new CcTalkOptions
{
    ExpectTxEcho = true,
    CoinTable = CcTalkCoinTable.FromSequentialChannels(0.5m, 1m, 2m, 5m)
};

await using var coinAcceptor = new CcTalkClient(factory, options);
coinAcceptor.CoinAccepted += (_, e) => Console.WriteLine($"Channel {e.Channel}: {e.Denomination}");
coinAcceptor.ErrorOccurred += (_, e) => Console.WriteLine($"Error {e.ErrorCode}: {e.Description}");
coinAcceptor.ConnectionLost += (_, e) => Console.WriteLine($"Lost: {e.Message}");

await coinAcceptor.ConnectAsync("/dev/ttyUSB2");
await coinAcceptor.SimplePollAsync();
await coinAcceptor.EnableAcceptanceAsync();
await coinAcceptor.StartPollingAsync();
```

### AT Cellular Modem

```csharp
using System;
using KioskHardware.Modem;
using KioskHardware.Transport.SystemIO;

var enumerator = new SystemIoSerialPortEnumerator();
var factory = new SystemIoSerialTransportFactory();

// Exclude ports already used by bill validator, dispenser, and coin acceptor.
var modemPort = await AtModemClient.FindModemPortAsync(
    enumerator,
    factory,
    excludedPorts: new[] { "/dev/ttyUSB0", "/dev/ttyUSB1", "/dev/ttyUSB2" });

if (modemPort != null)
{
    await using var modem = new AtModemClient(factory);
    await modem.ConnectAsync(modemPort);

    var signal = await modem.GetSignalQualityAsync();
    var op = await modem.GetOperatorAsync();
    var ussd = await modem.ExecuteUssdAsync("*100#"); // caller-supplied USSD code
    var connected = await modem.ConnectDataAsync("your.apn"); // caller-supplied APN
    var dhcp = await modem.GetDhcpInfoAsync();
}
```

### ESC/POS & Custom VKP80II Printer (`/dev/usb/lp0` or Serial)

```csharp
using KioskHardware.EscPos;
using KioskHardware.Transport.SystemIO;

// Linux USB character device (/dev/usb/lp0); or pass an ISerialTransport + SerialPortSettings.
await using var transport = new RawFileDeviceTransport("/dev/usb/lp0");
var options = new EscPosPrinterOptions { QueryVkp80PresenterStatus = true };

await using var printer = new EscPosPrinterClient(transport, options);
await printer.OpenAsync();

var status = await printer.GetStatusAsync();
if (status.IsReady)
{
    var receipt = new EscPosReceiptBuilder()
        .Initialize()
        .SelectCodePage(EscPosCodePage.Pc866)
        .Align(EscPosAlignment.Center)
        .Bold(true)
        .Line("RECEIPT")
        .Bold(false)
        .QrCode("https://example.invalid/r/123")
        .Feed(3)
        .Cut(EscPosCutMode.Partial)
        .Vkp80PresenterEject()
        .Build();

    await printer.PrintAsync(receipt);
}
```

## Custom Transport (e.g., Android `UsbSerial`)

Implement `ISerialTransport` and `ISerialTransportFactory` over your platform driver and pass the factory to `PuloonClient`, `CashCodeClient`, `CcTalkClient`, `AtModemClient`, or `EscPosPrinterClient`:

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using KioskHardware.Abstractions;

public sealed class AndroidUsbSerialTransport : ISerialTransport
{
    public string? PortName { get; private set; }
    public bool IsOpen { get; private set; }

    public Task OpenAsync(SerialPortSettings settings, CancellationToken cancellationToken = default)
    {
        PortName = settings.PortName;
        IsOpen = true;
        return Task.CompletedTask;
    }

    public Task CloseAsync(CancellationToken cancellationToken = default)
    {
        IsOpen = false;
        return Task.CompletedTask;
    }

    public Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken = default)
        => Task.FromResult(0);

    public void DiscardBuffers() { }
    public void Dispose() => IsOpen = false;
    public ValueTask DisposeAsync() { Dispose(); return default; }
}
```

## Key Safety & Protocol Invariants

- **Puloon LCDM-2000**: Strictly 1 send attempt for all dispense commands (`UpperDispense`, `LowerDispense`, `UpperAndLowerDispense`, `TestDispense`, `LowerTestDispense`), 2 attempts for `Purge`/`Status`/`RomVersion`; distinguishes open-port ACK timeout/NAK (`NotAcceptableResponse`) from closed/broken port (`PortIsClosed`); explicit `CountersParsed` flag on short/empty responses; bitmask sensor decoding; single `SemaphoreSlim` gate.
- **CashCode CCNet**: CRC-16 (`0x8408`) verification, fragmented frame extraction, `< 18`-byte guard on `IdentifyAsync`, currency-neutral `CcNetBillTable` (defaults to `Empty`).
- **ccTalk**: Simple 8-bit checksum (`256 - (sum % 256)`), single-wire TX-echo stripping, `255 -> 1` counter wraparound and overflow reporting, dedicated `SemaphoreSlim` and full stop/dispose of previous polling loop before restart.
- **Modem**: Safe close wrapper in `finally` prevents semaphore deadlock on USB disconnect (`IOException`); no hardcoded carrier APNs or USSD codes; `FindModemPortAsync` skips occupied ports.
- **ESC/POS & VKP80II**: Dependency-free CP866/CP1251/UTF-8 encoder, `GS ( k` QR codes, `DLE EOT 1..4` and VKP80II `DLE EOT 20` status parsing, and presenter eject/retract commands.

## Build and Test

```bash
dotnet restore KioskHardware.sln
dotnet build KioskHardware.sln --no-restore
dotnet test tests/KioskHardware.Tests/KioskHardware.Tests.csproj --no-build --no-restore
```

## License

MIT — see [LICENSE](LICENSE).
