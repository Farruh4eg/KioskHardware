using System;
using System.Text;

namespace KioskHardware.CashCode
{
    public sealed class CcNetOptions
    {
        public int DefaultBaudRate { get; set; } = 9600;
        public byte Address { get; set; } = CcNetFrame.DefaultAddress;
        public TimeSpan ResponseTimeout { get; set; } = TimeSpan.FromMilliseconds(3000);
        public TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(200);
        public CcNetBillTable BillTable { get; set; } = CcNetBillTable.Empty;
    }

    public sealed class CcNetIdentification
    {
        public const int MinResponseLength = 18;
        public const int PartNumberOffset = 3;
        public const int PartNumberLength = 15;
        public const int SerialNumberOffset = 18;
        public const int SerialNumberLength = 12;

        public bool IsValid { get; }
        public string PartNumber { get; }
        public string SerialNumber { get; }
        public byte[] RawFrame { get; }

        public CcNetIdentification(bool isValid, string partNumber, string serialNumber, byte[]? rawFrame = null)
        {
            IsValid = isValid;
            PartNumber = partNumber ?? string.Empty;
            SerialNumber = serialNumber ?? string.Empty;
            RawFrame = rawFrame ?? Array.Empty<byte>();
        }

        public static CcNetIdentification Parse(byte[]? frame)
        {
            if (frame == null || frame.Length < MinResponseLength)
            {
                return new CcNetIdentification(false, string.Empty, string.Empty, frame);
            }

            var partNumber = Encoding.ASCII
                .GetString(frame, PartNumberOffset, PartNumberLength)
                .TrimEnd('\0', ' ');

            var serialNumber = frame.Length >= SerialNumberOffset + SerialNumberLength
                ? Encoding.ASCII.GetString(frame, SerialNumberOffset, SerialNumberLength).TrimEnd('\0', ' ')
                : string.Empty;

            return new CcNetIdentification(true, partNumber, serialNumber, frame);
        }
    }

    public sealed class CcNetPollResult
    {
        public CcNetState State { get; }
        public byte? SubCode { get; }
        public int? Denomination { get; }
        public bool IsError { get; }
        public int ErrorCode { get; }
        public string? ErrorDescription { get; }
        public byte[] RawFrame { get; }

        public CcNetPollResult(
            CcNetState state,
            byte? subCode,
            int? denomination,
            bool isError,
            int errorCode,
            string? errorDescription,
            byte[] rawFrame)
        {
            State = state;
            SubCode = subCode;
            Denomination = denomination;
            IsError = isError;
            ErrorCode = errorCode;
            ErrorDescription = errorDescription;
            RawFrame = rawFrame ?? Array.Empty<byte>();
        }
    }
}
