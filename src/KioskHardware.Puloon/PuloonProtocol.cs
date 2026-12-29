using System;

namespace KioskHardware.Puloon
{
    public static class PuloonProtocol
    {
        public const byte Soh = 0x01;
        public const byte Stx = 0x02;
        public const byte Etx = 0x03;
        public const byte Eot = 0x04;
        public const byte Ack = 0x06;
        public const byte Nak = 0x15;
        public const byte DeviceId = 0x50;

        public const int DefaultMaxNotesPerDispenseCommand = 60;
        private const int DefaultCommandSendMaxAttempts = 2;

        /// <summary>
        /// Strictly 1 send attempt for all dispense commands to prevent double dispensing;
        /// 2 attempts for non-dispensing commands (PURGE, STATUS, ROM).
        /// </summary>
        public static int GetCommandSendMaxAttempts(PuloonCommand command) => command switch
        {
            PuloonCommand.UpperDispense => 1,
            PuloonCommand.LowerDispense => 1,
            PuloonCommand.UpperAndLowerDispense => 1,
            PuloonCommand.TestDispense => 1,
            PuloonCommand.LowerTestDispense => 1,
            _ => DefaultCommandSendMaxAttempts
        };

        public static int GetExpectedResponseLength(PuloonCommand command) => command switch
        {
            PuloonCommand.Purge => 7,
            PuloonCommand.Status => 10,
            PuloonCommand.RomVersion => 14,
            PuloonCommand.UpperDispense => 14,
            PuloonCommand.LowerDispense => 14,
            PuloonCommand.TestDispense => 14,
            PuloonCommand.LowerTestDispense => 14,
            PuloonCommand.UpperAndLowerDispense => 21,
            _ => 10
        };

        public static byte ComputeBcc(ReadOnlySpan<byte> data)
        {
            byte result = 0x00;
            for (var i = 0; i < data.Length; i++)
            {
                result ^= data[i];
            }

            return result;
        }

        public static byte[] BuildCommandFrame(PuloonCommand command, ReadOnlySpan<byte> data = default)
        {
            var frame = new byte[4 + data.Length + 2];
            frame[0] = Eot;
            frame[1] = DeviceId;
            frame[2] = Stx;
            frame[3] = (byte)command;

            if (!data.IsEmpty)
            {
                data.CopyTo(frame.AsSpan(4, data.Length));
            }

            frame[frame.Length - 2] = Etx;
            frame[frame.Length - 1] = ComputeBcc(frame.AsSpan(0, frame.Length - 1));
            return frame;
        }

        public static byte[] EncodeTwoAsciiDigits(int value)
        {
            if (value < 0 || value > 99)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Value must be between 0 and 99.");

            return new[]
            {
                (byte)('0' + (value / 10)),
                (byte)('0' + (value % 10))
            };
        }

        public static bool ValidateResponseFrame(ReadOnlySpan<byte> frame, PuloonCommand expectedCommand, int expectedLength)
        {
            if (expectedLength < 5 || frame.Length < expectedLength)
                return false;

            if (frame[0] != Soh || frame[1] != DeviceId || frame[2] != Stx || frame[3] != (byte)expectedCommand)
                return false;

            if (frame[expectedLength - 2] != Etx)
                return false;

            var expectedBcc = ComputeBcc(frame.Slice(0, expectedLength - 1));
            return frame[expectedLength - 1] == expectedBcc;
        }

        public static bool TryParseTwoAsciiDigits(byte tens, byte ones, out int value)
        {
            if (tens < (byte)'0' || tens > (byte)'9' || ones < (byte)'0' || ones > (byte)'9')
            {
                value = 0;
                return false;
            }

            value = ((tens - (byte)'0') * 10) + (ones - (byte)'0');
            return true;
        }

        public static SingleDispenseResult ParseSingleDispense(PuloonCommandResponse? response)
        {
            if (response == null)
            {
                return new SingleDispenseResult(
                    countersParsed: false,
                    success: false,
                    dispensedBills: 0,
                    exitSensorBills: 0,
                    rejectedBills: 0,
                    dispenserStatus: PuloonStatus.UndefinedCommand);
            }

            var frame = response.RawFrame;
            if (!PuloonErrorCatalog.IsHealthy(response.Status) || frame == null || frame.Length < 14)
            {
                return new SingleDispenseResult(
                    countersParsed: false,
                    success: false,
                    dispensedBills: 0,
                    exitSensorBills: 0,
                    rejectedBills: 0,
                    dispenserStatus: response.Status,
                    rawFrame: frame);
            }

            var echo = (PuloonCommand)frame[3];
            if (echo != PuloonCommand.UpperDispense &&
                echo != PuloonCommand.LowerDispense &&
                echo != PuloonCommand.TestDispense &&
                echo != PuloonCommand.LowerTestDispense)
            {
                return new SingleDispenseResult(
                    countersParsed: false,
                    success: false,
                    dispensedBills: 0,
                    exitSensorBills: 0,
                    rejectedBills: 0,
                    dispenserStatus: PuloonStatus.NotAcceptableResponse,
                    rawFrame: frame);
            }

            if (!ValidateResponseFrame(frame, echo, 14))
            {
                return new SingleDispenseResult(
                    countersParsed: false,
                    success: false,
                    dispensedBills: 0,
                    exitSensorBills: 0,
                    rejectedBills: 0,
                    dispenserStatus: PuloonStatus.NotAcceptableResponse,
                    rawFrame: frame);
            }

            if (!TryParseTwoAsciiDigits(frame[4], frame[5], out var dispensedBills) ||
                !TryParseTwoAsciiDigits(frame[6], frame[7], out var exitSensorBills) ||
                !TryParseTwoAsciiDigits(frame[10], frame[11], out var rejectedBills))
            {
                return new SingleDispenseResult(
                    countersParsed: false,
                    success: false,
                    dispensedBills: 0,
                    exitSensorBills: 0,
                    rejectedBills: 0,
                    dispenserStatus: PuloonStatus.NotAcceptableResponse,
                    rawFrame: frame);
            }

            var status = PuloonErrorCatalog.DecodeStatus(frame[8]).Status;
            var cassetteStatus = PuloonErrorCatalog.GetCassetteStatus(frame[9]);

            return new SingleDispenseResult(
                countersParsed: true,
                success: exitSensorBills > 0,
                dispensedBills: dispensedBills,
                exitSensorBills: exitSensorBills,
                rejectedBills: rejectedBills,
                dispenserStatus: status,
                cassetteStatus: cassetteStatus,
                rawFrame: frame);
        }

        public static DualDispenseResult ParseDualDispense(PuloonCommandResponse? response)
        {
            if (response == null)
            {
                return new DualDispenseResult(
                    countersParsed: false,
                    success: false,
                    0, 0, 0, 0, 0, 0,
                    PuloonCassetteStatus.Normal,
                    PuloonCassetteStatus.Normal,
                    PuloonStatus.UndefinedCommand);
            }

            var frame = response.RawFrame;
            if (!PuloonErrorCatalog.IsHealthy(response.Status) || frame == null || frame.Length < 21)
            {
                return new DualDispenseResult(
                    countersParsed: false,
                    success: false,
                    0, 0, 0, 0, 0, 0,
                    PuloonCassetteStatus.Normal,
                    PuloonCassetteStatus.Normal,
                    response.Status,
                    frame);
            }

            if (!ValidateResponseFrame(frame, PuloonCommand.UpperAndLowerDispense, 21))
            {
                return new DualDispenseResult(
                    countersParsed: false,
                    success: false,
                    0, 0, 0, 0, 0, 0,
                    PuloonCassetteStatus.Normal,
                    PuloonCassetteStatus.Normal,
                    PuloonStatus.NotAcceptableResponse,
                    frame);
            }

            if (!TryParseTwoAsciiDigits(frame[4], frame[5], out var upperDispensed) ||
                !TryParseTwoAsciiDigits(frame[6], frame[7], out var upperExit) ||
                !TryParseTwoAsciiDigits(frame[8], frame[9], out var lowerDispensed) ||
                !TryParseTwoAsciiDigits(frame[10], frame[11], out var lowerExit) ||
                !TryParseTwoAsciiDigits(frame[15], frame[16], out var upperRejected) ||
                !TryParseTwoAsciiDigits(frame[17], frame[18], out var lowerRejected))
            {
                return new DualDispenseResult(
                    countersParsed: false,
                    success: false,
                    0, 0, 0, 0, 0, 0,
                    PuloonCassetteStatus.Normal,
                    PuloonCassetteStatus.Normal,
                    PuloonStatus.NotAcceptableResponse,
                    frame);
            }

            var dispenserStatus = PuloonErrorCatalog.DecodeStatus(frame[12]).Status;
            var upperCassette = PuloonErrorCatalog.GetCassetteStatus(frame[13]);
            var lowerCassette = PuloonErrorCatalog.GetCassetteStatus(frame[14]);

            return new DualDispenseResult(
                countersParsed: true,
                success: upperExit > 0 || lowerExit > 0,
                upperDispensedBills: upperDispensed,
                upperExitSensorBills: upperExit,
                upperRejectedBills: upperRejected,
                lowerDispensedBills: lowerDispensed,
                lowerExitSensorBills: lowerExit,
                lowerRejectedBills: lowerRejected,
                upperCassetteStatus: upperCassette,
                lowerCassetteStatus: lowerCassette,
                dispenserStatus: dispenserStatus,
                rawFrame: frame);
        }

        public static PuloonStatusResult ParseStatus(PuloonCommandResponse? response)
        {
            if (response == null)
            {
                return new PuloonStatusResult(
                    success: false,
                    status: PuloonStatus.UndefinedCommand,
                    sensor0Status: PuloonSensor0Status.Good,
                    sensor1Status: PuloonSensor1Status.Good,
                    description: "Null response.");
            }

            if (response.Status == PuloonStatus.PortIsClosed ||
                response.Status == PuloonStatus.NotAcceptableResponse)
            {
                return new PuloonStatusResult(
                    success: false,
                    status: response.Status,
                    sensor0Status: PuloonSensor0Status.Good,
                    sensor1Status: PuloonSensor1Status.Good,
                    description: $"Invalid status response: {response.Status}",
                    rawFrame: response.RawFrame);
            }

            var frame = response.RawFrame;
            if (frame == null || frame.Length < 8)
            {
                return new PuloonStatusResult(
                    success: false,
                    status: PuloonStatus.UndefinedCommand,
                    sensor0Status: PuloonSensor0Status.Good,
                    sensor1Status: PuloonSensor1Status.Good,
                    description: $"Invalid status response length: {frame?.Length ?? 0} (expected >= 8).",
                    rawFrame: frame);
            }

            var rawStatus = frame[5];
            var rawSensor0 = frame[6];
            var rawSensor1 = frame[7];

            var (status, description) = PuloonErrorCatalog.DecodeStatus(rawStatus);
            var (sensor0, sensor0Desc) = DecodeSensor0(rawSensor0);
            if (!string.IsNullOrEmpty(sensor0Desc))
            {
                description = sensor0Desc!;
            }

            var sensor1 = PuloonSensor1Status.Good;
            if (sensor0 == PuloonSensor0Status.Good || sensor0 == PuloonSensor0Status.UpperNearEnd)
            {
                var decoded1 = DecodeSensor1(rawSensor1);
                sensor1 = decoded1.Status;
                if (!string.IsNullOrEmpty(decoded1.Description))
                {
                    description = decoded1.Description!;
                }
            }

            return new PuloonStatusResult(
                success: true,
                status: status,
                sensor0Status: sensor0,
                sensor1Status: sensor1,
                description: description,
                rawStatusCode: rawStatus,
                rawSensor0: rawSensor0,
                rawSensor1: rawSensor1,
                rawFrame: frame);
        }

        public static PuloonRomInfo ParseRomVersion(PuloonCommandResponse? response)
        {
            if (response == null)
            {
                return new PuloonRomInfo(false, PuloonStatus.UndefinedCommand, string.Empty, string.Empty);
            }

            var frame = response.RawFrame;
            if (!PuloonErrorCatalog.IsHealthy(response.Status) || frame == null || frame.Length < 12)
            {
                return new PuloonRomInfo(false, response.Status, string.Empty, string.Empty, frame);
            }

            var romVersion = new string(new[]
            {
                (char)frame[4],
                (char)frame[5],
                (char)frame[6],
                (char)frame[7]
            });

            var checkSum = frame[8].ToString("X") +
                           (char)frame[9] +
                           (char)frame[10] +
                           frame[11].ToString("X");

            return new PuloonRomInfo(true, response.Status, romVersion, checkSum, frame);
        }

        public static PuloonPurgeResult ParsePurge(PuloonCommandResponse? response)
        {
            if (response == null)
            {
                return new PuloonPurgeResult(false, PuloonStatus.UndefinedCommand, "Null response.");
            }

            if (response.Status == PuloonStatus.PortIsClosed ||
                response.Status == PuloonStatus.NotAcceptableResponse)
            {
                return new PuloonPurgeResult(
                    false,
                    response.Status,
                    $"Purge failed: {response.Status}",
                    response.RawFrame);
            }

            var frame = response.RawFrame;
            if (frame == null || frame.Length < 7)
            {
                return new PuloonPurgeResult(
                    false,
                    PuloonStatus.NotAcceptableResponse,
                    $"Invalid purge response length: {frame?.Length ?? 0} (expected >= 7).",
                    frame);
            }

            var (status, description) = PuloonErrorCatalog.DecodeStatus(frame[4]);
            return new PuloonPurgeResult(
                PuloonErrorCatalog.IsHealthy(status),
                status,
                description,
                frame);
        }

        private static (PuloonSensor0Status Status, string? Description) DecodeSensor0(byte sensor0)
        {
            if (IsBitSet(sensor0, 0))
                return (PuloonSensor0Status.ChkSensor1, "Problem on Recognition & Length,Width & Slope checking of bill from Cash cassette (motor side)");
            if (IsBitSet(sensor0, 1))
                return (PuloonSensor0Status.ChkSensor2, "Recognition & Length,Width & Slope checking of bill from Cash cassette (solenoid side)");
            if (IsBitSet(sensor0, 2))
                return (PuloonSensor0Status.DivSensor1, "Recognition of bill location & role of divergence movement (motor side)");
            if (IsBitSet(sensor0, 3))
                return (PuloonSensor0Status.DivSensor2, "Recognition of bill location & role of divergence movement (solenoid side)");
            if (IsBitSet(sensor0, 4))
                return (PuloonSensor0Status.EjtSensor, "Recognition of normal bill location");
            if (IsBitSet(sensor0, 5))
                return (PuloonSensor0Status.ExitSensor, "Recognition of the location & the number of normal bill");
            if (IsBitSet(sensor0, 6))
                return (PuloonSensor0Status.UpperNearEnd, null);

            return (PuloonSensor0Status.Good, null);
        }

        private static (PuloonSensor1Status Status, string? Description) DecodeSensor1(byte sensor1)
        {
            if (IsBitSet(sensor1, 0))
                return (PuloonSensor1Status.SolSensor, "Checking the Diverter solenoid");
            if (IsBitSet(sensor1, 1))
                return (PuloonSensor1Status.UpperIsOut, "Checking the Upper Cash Cassette");
            if (IsBitSet(sensor1, 2))
                return (PuloonSensor1Status.LowerIsOut, "Checking the Lower Cash Cassette");
            if (IsBitSet(sensor1, 3))
                return (PuloonSensor1Status.ChkSensor3, "Recognition & Length,Width & Slope checking of bill from Cash cassette (motor side)");
            if (IsBitSet(sensor1, 4))
                return (PuloonSensor1Status.ChkSensor4, "Recognition & Length,Width & Slope checking of bill from Cash cassette (solenoid side)");
            if (IsBitSet(sensor1, 6))
                return (PuloonSensor1Status.RejectTrayIsOut, "Checking the status of Reject Tray");
            if (IsBitSet(sensor1, 5))
                return (PuloonSensor1Status.LowerNearEnd, null);

            return (PuloonSensor1Status.Good, null);
        }

        private static bool IsBitSet(byte value, int bitIndex) => (value & (1 << bitIndex)) != 0;
    }
}
