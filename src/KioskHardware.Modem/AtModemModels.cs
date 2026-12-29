using System;
using System.Collections.Generic;

namespace KioskHardware.Modem
{
    public sealed class AtModemOptions
    {
        public int DefaultBaudRate { get; set; } = 9600;
        public TimeSpan DefaultCommandTimeout { get; set; } = TimeSpan.FromSeconds(3);
        public TimeSpan UssdTimeout { get; set; } = TimeSpan.FromSeconds(15);
        public TimeSpan DataConnectTimeout { get; set; } = TimeSpan.FromSeconds(10);
        public TimeSpan ProbeTimeout { get; set; } = TimeSpan.FromMilliseconds(1500);
        public string LineEnding { get; set; } = "\r";
    }

    public sealed class AtCommandResult
    {
        public bool Success { get; }
        public string RawResponse { get; }
        public IReadOnlyList<string> Lines { get; }
        public string? ErrorMessage { get; }
        public string? TerminalLine { get; }

        public AtCommandResult(
            bool success,
            string rawResponse,
            IReadOnlyList<string> lines,
            string? errorMessage = null,
            string? terminalLine = null)
        {
            Success = success;
            RawResponse = rawResponse ?? string.Empty;
            Lines = lines ?? Array.Empty<string>();
            ErrorMessage = errorMessage;
            TerminalLine = terminalLine;
        }
    }

    public sealed class ModemInfo
    {
        public string Manufacturer { get; }
        public string Model { get; }
        public string Revision { get; }
        public string RawInfo { get; }

        public ModemInfo(string manufacturer, string model, string revision, string rawInfo)
        {
            Manufacturer = manufacturer ?? string.Empty;
            Model = model ?? string.Empty;
            Revision = revision ?? string.Empty;
            RawInfo = rawInfo ?? string.Empty;
        }
    }

    public sealed class SignalQuality
    {
        public int RawRssi { get; }
        public int RawBer { get; }
        public int? RssiDbm { get; }
        public int? Percent { get; }
        public bool IsKnown { get; }

        public SignalQuality(int rawRssi, int rawBer, int? rssiDbm, int? percent, bool isKnown)
        {
            RawRssi = rawRssi;
            RawBer = rawBer;
            RssiDbm = rssiDbm;
            Percent = percent;
            IsKnown = isKnown;
        }
    }

    public enum NetworkRegistrationStatus
    {
        NotRegistered = 0,
        RegisteredHome = 1,
        Searching = 2,
        RegistrationDenied = 3,
        Unknown = 4,
        RegisteredRoaming = 5
    }

    public sealed class ModemRegistrationInfo
    {
        public int Mode { get; }
        public NetworkRegistrationStatus Status { get; }
        public bool IsRegistered =>
            Status == NetworkRegistrationStatus.RegisteredHome ||
            Status == NetworkRegistrationStatus.RegisteredRoaming;

        public ModemRegistrationInfo(int mode, NetworkRegistrationStatus status)
        {
            Mode = mode;
            Status = status;
        }
    }

    public sealed class ModemOperatorInfo
    {
        public int Mode { get; }
        public int Format { get; }
        public string OperatorName { get; }
        public int? AccessTechnology { get; }

        public ModemOperatorInfo(int mode, int format, string operatorName, int? accessTechnology)
        {
            Mode = mode;
            Format = format;
            OperatorName = operatorName ?? string.Empty;
            AccessTechnology = accessTechnology;
        }
    }

    public sealed class UssdResponse
    {
        public bool Success { get; }
        public int Status { get; }
        public string Text { get; }
        public int DataCodingScheme { get; }
        public string RawResponse { get; }

        public UssdResponse(bool success, int status, string text, int dataCodingScheme, string rawResponse)
        {
            Success = success;
            Status = status;
            Text = text ?? string.Empty;
            DataCodingScheme = dataCodingScheme;
            RawResponse = rawResponse ?? string.Empty;
        }
    }

    public sealed class ModemDhcpInfo
    {
        public bool Success { get; }
        public string? IpAddress { get; }
        public string? SubnetMask { get; }
        public string? Gateway { get; }
        public string? DhcpServer { get; }
        public string? PrimaryDns { get; }
        public string? SecondaryDns { get; }
        public string RawResponse { get; }

        public ModemDhcpInfo(
            bool success,
            string? ipAddress,
            string? subnetMask,
            string? gateway,
            string? dhcpServer,
            string? primaryDns,
            string? secondaryDns,
            string rawResponse)
        {
            Success = success;
            IpAddress = ipAddress;
            SubnetMask = subnetMask;
            Gateway = gateway;
            DhcpServer = dhcpServer;
            PrimaryDns = primaryDns;
            SecondaryDns = secondaryDns;
            RawResponse = rawResponse ?? string.Empty;
        }
    }
}
