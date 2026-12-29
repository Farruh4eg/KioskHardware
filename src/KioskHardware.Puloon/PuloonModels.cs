using System;

namespace KioskHardware.Puloon
{
    public sealed class PuloonOptions
    {
        public int DefaultBaudRate { get; set; } = 9600;
        public int MaxNotesPerDispenseCommand { get; set; } = 60;
        public TimeSpan PostOpenSettleDelay { get; set; } = TimeSpan.FromMilliseconds(50);
        public TimeSpan AckReadTimeout { get; set; } = TimeSpan.FromMilliseconds(800);
        public TimeSpan CommandRetryDelay { get; set; } = TimeSpan.FromMilliseconds(150);
        public TimeSpan PostCommandDelay { get; set; } = TimeSpan.FromMilliseconds(150);
        public TimeSpan FastCommandTimeout { get; set; } = TimeSpan.FromMilliseconds(3000);
        public TimeSpan PurgeTimeout { get; set; } = TimeSpan.FromMilliseconds(20000);
        public TimeSpan SingleDispenseTimeout { get; set; } = TimeSpan.FromMilliseconds(30000);
        public TimeSpan DualDispenseTimeout { get; set; } = TimeSpan.FromMilliseconds(45000);
        public TimeSpan RetryResponseTimeout { get; set; } = TimeSpan.FromMilliseconds(2000);
        public TimeSpan GateTimeout { get; set; } = TimeSpan.FromSeconds(60);
        public int MaxFrameRetries { get; set; } = 3;
        public int MaxUnexpectedAckBytes { get; set; } = 32;
    }

    public sealed class PuloonCommandResponse
    {
        public PuloonStatus Status { get; }
        public PuloonCommand Command { get; }
        public byte[]? RawFrame { get; }
        public byte? RawStatusCode { get; }

        public PuloonCommandResponse(
            PuloonStatus status,
            PuloonCommand command,
            byte[]? rawFrame = null,
            byte? rawStatusCode = null)
        {
            Status = status;
            Command = command;
            RawFrame = rawFrame;
            RawStatusCode = rawStatusCode;
        }
    }

    public sealed class PuloonPurgeResult
    {
        public bool Success { get; }
        public PuloonStatus Status { get; }
        public string Description { get; }
        public byte[]? RawFrame { get; }

        public PuloonPurgeResult(bool success, PuloonStatus status, string description, byte[]? rawFrame = null)
        {
            Success = success;
            Status = status;
            Description = description;
            RawFrame = rawFrame;
        }
    }

    public sealed class PuloonRomInfo
    {
        public bool Success { get; }
        public PuloonStatus Status { get; }
        public string RomVersion { get; }
        public string CheckSum { get; }
        public int CassetteCount { get; }
        public byte[]? RawFrame { get; }

        public PuloonRomInfo(
            bool success,
            PuloonStatus status,
            string romVersion,
            string checkSum,
            byte[]? rawFrame = null)
        {
            Success = success;
            Status = status;
            RomVersion = romVersion ?? string.Empty;
            CheckSum = checkSum ?? string.Empty;
            CassetteCount = string.IsNullOrEmpty(RomVersion)
                ? 0
                : (RomVersion.StartsWith("T", StringComparison.Ordinal) ? 2 : 1);
            RawFrame = rawFrame;
        }
    }

    public sealed class PuloonStatusResult
    {
        public bool Success { get; }
        public PuloonStatus Status { get; }
        public PuloonSensor0Status Sensor0Status { get; }
        public PuloonSensor1Status Sensor1Status { get; }
        public string Description { get; }
        public byte? RawStatusCode { get; }
        public byte? RawSensor0 { get; }
        public byte? RawSensor1 { get; }
        public byte[]? RawFrame { get; }

        public PuloonStatusResult(
            bool success,
            PuloonStatus status,
            PuloonSensor0Status sensor0Status,
            PuloonSensor1Status sensor1Status,
            string description,
            byte? rawStatusCode = null,
            byte? rawSensor0 = null,
            byte? rawSensor1 = null,
            byte[]? rawFrame = null)
        {
            Success = success;
            Status = status;
            Sensor0Status = sensor0Status;
            Sensor1Status = sensor1Status;
            Description = description;
            RawStatusCode = rawStatusCode;
            RawSensor0 = rawSensor0;
            RawSensor1 = rawSensor1;
            RawFrame = rawFrame;
        }
    }

    public sealed class SingleDispenseResult
    {
        public bool CountersParsed { get; }
        public bool Success { get; }
        public int DispensedBills { get; }
        public int ExitSensorBills { get; }
        public int RejectedBills { get; }
        public PuloonStatus DispenserStatus { get; }
        public PuloonCassetteStatus CassetteStatus { get; }
        public byte[]? RawFrame { get; }

        public SingleDispenseResult(
            bool countersParsed,
            bool success,
            int dispensedBills,
            int exitSensorBills,
            int rejectedBills,
            PuloonStatus dispenserStatus,
            PuloonCassetteStatus cassetteStatus = PuloonCassetteStatus.Normal,
            byte[]? rawFrame = null)
        {
            CountersParsed = countersParsed;
            Success = success;
            DispensedBills = dispensedBills;
            ExitSensorBills = exitSensorBills;
            RejectedBills = rejectedBills;
            DispenserStatus = dispenserStatus;
            CassetteStatus = cassetteStatus;
            RawFrame = rawFrame;
        }
    }

    public sealed class DualDispenseResult
    {
        public bool CountersParsed { get; }
        public bool Success { get; }
        public int UpperDispensedBills { get; }
        public int UpperExitSensorBills { get; }
        public int UpperRejectedBills { get; }
        public int LowerDispensedBills { get; }
        public int LowerExitSensorBills { get; }
        public int LowerRejectedBills { get; }
        public PuloonCassetteStatus UpperCassetteStatus { get; }
        public PuloonCassetteStatus LowerCassetteStatus { get; }
        public PuloonStatus DispenserStatus { get; }
        public byte[]? RawFrame { get; }

        public DualDispenseResult(
            bool countersParsed,
            bool success,
            int upperDispensedBills,
            int upperExitSensorBills,
            int upperRejectedBills,
            int lowerDispensedBills,
            int lowerExitSensorBills,
            int lowerRejectedBills,
            PuloonCassetteStatus upperCassetteStatus,
            PuloonCassetteStatus lowerCassetteStatus,
            PuloonStatus dispenserStatus,
            byte[]? rawFrame = null)
        {
            CountersParsed = countersParsed;
            Success = success;
            UpperDispensedBills = upperDispensedBills;
            UpperExitSensorBills = upperExitSensorBills;
            UpperRejectedBills = upperRejectedBills;
            LowerDispensedBills = lowerDispensedBills;
            LowerExitSensorBills = lowerExitSensorBills;
            LowerRejectedBills = lowerRejectedBills;
            UpperCassetteStatus = upperCassetteStatus;
            LowerCassetteStatus = lowerCassetteStatus;
            DispenserStatus = dispenserStatus;
            RawFrame = rawFrame;
        }
    }
}
