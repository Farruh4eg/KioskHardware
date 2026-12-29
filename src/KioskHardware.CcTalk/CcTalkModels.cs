using System;
using System.Collections.Generic;

namespace KioskHardware.CcTalk
{
    public sealed class CcTalkOptions
    {
        public int DefaultBaudRate { get; set; } = 9600;
        public byte HostAddress { get; set; } = CcTalkFrame.DefaultHostAddress;
        public byte DeviceAddress { get; set; } = CcTalkFrame.DefaultDeviceAddress;
        public bool ExpectTxEcho { get; set; } = true;
        public TimeSpan ResponseTimeout { get; set; } = TimeSpan.FromMilliseconds(800);
        public TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(500);
        public CcTalkCoinTable CoinTable { get; set; } = CcTalkCoinTable.Empty;
    }

    public sealed class CcTalkMessage
    {
        public byte Destination { get; }
        public byte Source { get; }
        public byte Header { get; }
        public byte[] Data { get; }
        public byte[] RawFrame { get; }

        public CcTalkMessage(byte destination, byte source, byte header, byte[] data, byte[] rawFrame)
        {
            Destination = destination;
            Source = source;
            Header = header;
            Data = data ?? Array.Empty<byte>();
            RawFrame = rawFrame ?? Array.Empty<byte>();
        }
    }

    public sealed class CcTalkDeviceInfo
    {
        public string Manufacturer { get; }
        public string EquipmentCategory { get; }
        public string ProductCode { get; }
        public string SoftwareRevision { get; }

        public CcTalkDeviceInfo(
            string manufacturer,
            string equipmentCategory,
            string productCode,
            string softwareRevision)
        {
            Manufacturer = manufacturer ?? string.Empty;
            EquipmentCategory = equipmentCategory ?? string.Empty;
            ProductCode = productCode ?? string.Empty;
            SoftwareRevision = softwareRevision ?? string.Empty;
        }
    }

    public readonly struct CcTalkEventEntry
    {
        public byte CreditOrErrorCode { get; }
        public byte ErrorOrRouteCode { get; }
        public bool IsError => CreditOrErrorCode == 0;

        public CcTalkEventEntry(byte creditOrErrorCode, byte errorOrRouteCode)
        {
            CreditOrErrorCode = creditOrErrorCode;
            ErrorOrRouteCode = errorOrRouteCode;
        }
    }

    public sealed class CcTalkPollResult
    {
        public byte EventCounter { get; }
        public int NewEventsCount { get; }
        public int LostEventsCount { get; }
        public IReadOnlyList<CcTalkEventEntry> NewEvents { get; }
        public bool CounterResetDetected { get; }

        public CcTalkPollResult(
            byte eventCounter,
            int newEventsCount,
            int lostEventsCount,
            IReadOnlyList<CcTalkEventEntry> newEvents,
            bool counterResetDetected)
        {
            EventCounter = eventCounter;
            NewEventsCount = newEventsCount;
            LostEventsCount = lostEventsCount;
            NewEvents = newEvents ?? Array.Empty<CcTalkEventEntry>();
            CounterResetDetected = counterResetDetected;
        }
    }
}
