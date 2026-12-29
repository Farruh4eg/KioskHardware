using System;
using KioskHardware.Puloon;
using Xunit;

namespace KioskHardware.Tests.Puloon
{
    public sealed class PuloonProtocolTests
    {
        [Theory]
        [InlineData(PuloonCommand.UpperDispense, 1)]
        [InlineData(PuloonCommand.LowerDispense, 1)]
        [InlineData(PuloonCommand.UpperAndLowerDispense, 1)]
        [InlineData(PuloonCommand.TestDispense, 1)]
        [InlineData(PuloonCommand.LowerTestDispense, 1)]
        [InlineData(PuloonCommand.Purge, 2)]
        [InlineData(PuloonCommand.Status, 2)]
        [InlineData(PuloonCommand.RomVersion, 2)]
        public void GetCommandSendMaxAttempts_MatchesSafetyInvariant(PuloonCommand command, int expected)
        {
            Assert.Equal(expected, PuloonProtocol.GetCommandSendMaxAttempts(command));
        }

        [Fact]
        public void BuildCommandFrame_EncodesEnvelopeAndBcc()
        {
            var frame = PuloonProtocol.BuildCommandFrame(PuloonCommand.UpperDispense, new byte[] { 0x30, 0x35 });

            Assert.Equal(new byte[] { 0x04, 0x50, 0x02, 0x45, 0x30, 0x35, 0x03, PuloonProtocol.ComputeBcc(frame.AsSpan(0, frame.Length - 1)) }, frame);
        }

        [Fact]
        public void ValidateResponseFrame_RejectsBadBccOrWrongCommand()
        {
            var valid = BuildResponse(PuloonCommand.Status, 0x30, 0x30, 0x80, 0x00);
            Assert.True(PuloonProtocol.ValidateResponseFrame(valid, PuloonCommand.Status, 10));
            Assert.False(PuloonProtocol.ValidateResponseFrame(valid, PuloonCommand.RomVersion, 10));

            var corrupted = (byte[])valid.Clone();
            corrupted[corrupted.Length - 1] ^= 0xFF;
            Assert.False(PuloonProtocol.ValidateResponseFrame(corrupted, PuloonCommand.Status, 10));
        }

        [Fact]
        public void ParseSingleDispense_ShortEmptyOrNull_SetsCountersParsedFalseWithoutThrowing()
        {
            var nullResult = PuloonProtocol.ParseSingleDispense(null);
            Assert.False(nullResult.CountersParsed);
            Assert.False(nullResult.Success);

            var emptyResult = PuloonProtocol.ParseSingleDispense(
                new PuloonCommandResponse(PuloonStatus.NotAcceptableResponse, PuloonCommand.UpperDispense, Array.Empty<byte>()));
            Assert.False(emptyResult.CountersParsed);
            Assert.False(emptyResult.Success);
            Assert.Equal(PuloonStatus.NotAcceptableResponse, emptyResult.DispenserStatus);

            var shortResult = PuloonProtocol.ParseSingleDispense(
                new PuloonCommandResponse(PuloonStatus.PortIsClosed, PuloonCommand.UpperDispense, new byte[11]));
            Assert.False(shortResult.CountersParsed);
            Assert.False(shortResult.Success);
            Assert.Equal(PuloonStatus.PortIsClosed, shortResult.DispenserStatus);
        }

        [Fact]
        public void ParseSingleDispense_ValidFrame_ParsesAllFields()
        {
            // payload: dispensed=03, exit=02, status=0x31(Good), cassette=0x31(NearEnd), rejected=01
            var frame = BuildResponse(
                PuloonCommand.UpperDispense,
                (byte)'0', (byte)'3',
                (byte)'0', (byte)'2',
                0x31,
                0x31,
                (byte)'0', (byte)'1');

            var result = PuloonProtocol.ParseSingleDispense(
                new PuloonCommandResponse(PuloonStatus.Good, PuloonCommand.UpperDispense, frame));

            Assert.True(result.CountersParsed);
            Assert.True(result.Success);
            Assert.Equal(3, result.DispensedBills);
            Assert.Equal(2, result.ExitSensorBills);
            Assert.Equal(1, result.RejectedBills);
            Assert.Equal(PuloonStatus.Good, result.DispenserStatus);
            Assert.Equal(PuloonCassetteStatus.NearEnd, result.CassetteStatus);
        }

        [Fact]
        public void ParseDualDispense_ShortFrame_SetsCountersParsedFalse()
        {
            var result = PuloonProtocol.ParseDualDispense(
                new PuloonCommandResponse(PuloonStatus.Good, PuloonCommand.UpperAndLowerDispense, new byte[18]));

            Assert.False(result.CountersParsed);
            Assert.False(result.Success);
        }

        [Fact]
        public void ParseStatus_ZeroMsbSensorBytes_DecodesSafelyWithoutIndexError()
        {
            // sensor0 = 0x40 (bit 6 = UpperNearEnd), sensor1 = 0x04 (bit 2 = LowerIsOut)
            var frame = BuildResponse(PuloonCommand.Status, 0x30, 0x31, 0x40, 0x04);
            var status = PuloonProtocol.ParseStatus(new PuloonCommandResponse(PuloonStatus.Good, PuloonCommand.Status, frame));

            Assert.True(status.Success);
            Assert.Equal(PuloonStatus.Good, status.Status);
            Assert.Equal(PuloonSensor0Status.UpperNearEnd, status.Sensor0Status);
            Assert.Equal(PuloonSensor1Status.LowerIsOut, status.Sensor1Status);
        }

        [Fact]
        public void ParseStatus_RejectTrayBit_DecodesCorrectly()
        {
            var frame = BuildResponse(PuloonCommand.Status, 0x30, 0x30, 0x00, 0x40);
            var status = PuloonProtocol.ParseStatus(new PuloonCommandResponse(PuloonStatus.Good, PuloonCommand.Status, frame));

            Assert.True(status.Success);
            Assert.Equal(PuloonSensor0Status.Good, status.Sensor0Status);
            Assert.Equal(PuloonSensor1Status.RejectTrayIsOut, status.Sensor1Status);
        }

        [Fact]
        public void ParseSingleAndDualDispense_CorruptBccOrNonAsciiOrTruncated_SetsCountersParsedFalse()
        {
            var validSingle = BuildResponse(
                PuloonCommand.UpperDispense,
                (byte)'0', (byte)'1', (byte)'0', (byte)'1', 0x31, 0x30, (byte)'0', (byte)'0');

            var badBccSingle = (byte[])validSingle.Clone();
            badBccSingle[badBccSingle.Length - 1] ^= 0xFF;
            Assert.False(PuloonProtocol.ParseSingleDispense(
                new PuloonCommandResponse(PuloonStatus.Good, PuloonCommand.UpperDispense, badBccSingle)).CountersParsed);

            var truncated12 = validSingle[..12];
            Assert.False(PuloonProtocol.ParseSingleDispense(
                new PuloonCommandResponse(PuloonStatus.Good, PuloonCommand.UpperDispense, truncated12)).CountersParsed);

            var nonAsciiSingle = BuildResponse(
                PuloonCommand.UpperDispense,
                (byte)'A', (byte)'1', (byte)'0', (byte)'1', 0x31, 0x30, (byte)'0', (byte)'0');
            Assert.False(PuloonProtocol.ParseSingleDispense(
                new PuloonCommandResponse(PuloonStatus.Good, PuloonCommand.UpperDispense, nonAsciiSingle)).CountersParsed);

            var validDual = BuildResponse(
                PuloonCommand.UpperAndLowerDispense,
                (byte)'0', (byte)'1', (byte)'0', (byte)'1',
                (byte)'0', (byte)'1', (byte)'0', (byte)'1',
                0x31, 0x30, 0x30,
                (byte)'0', (byte)'0', (byte)'0', (byte)'0');

            var badBccDual = (byte[])validDual.Clone();
            badBccDual[badBccDual.Length - 1] ^= 0x0F;
            Assert.False(PuloonProtocol.ParseDualDispense(
                new PuloonCommandResponse(PuloonStatus.Good, PuloonCommand.UpperAndLowerDispense, badBccDual)).CountersParsed);

            var truncated19 = validDual[..19];
            Assert.False(PuloonProtocol.ParseDualDispense(
                new PuloonCommandResponse(PuloonStatus.Good, PuloonCommand.UpperAndLowerDispense, truncated19)).CountersParsed);

            var nonAsciiDual = BuildResponse(
                PuloonCommand.UpperAndLowerDispense,
                (byte)'0', (byte)'1', (byte)'0', (byte)'1',
                (byte)'0', 0xFF, (byte)'0', (byte)'1',
                0x31, 0x30, 0x30,
                (byte)'0', (byte)'0', (byte)'0', (byte)'0');
            Assert.False(PuloonProtocol.ParseDualDispense(
                new PuloonCommandResponse(PuloonStatus.Good, PuloonCommand.UpperAndLowerDispense, nonAsciiDual)).CountersParsed);
        }

        public static byte[] BuildResponse(PuloonCommand command, params byte[] payload)
        {
            var frame = new byte[4 + payload.Length + 2];
            frame[0] = PuloonProtocol.Soh;
            frame[1] = PuloonProtocol.DeviceId;
            frame[2] = PuloonProtocol.Stx;
            frame[3] = (byte)command;
            Array.Copy(payload, 0, frame, 4, payload.Length);
            frame[frame.Length - 2] = PuloonProtocol.Etx;
            frame[frame.Length - 1] = PuloonProtocol.ComputeBcc(frame.AsSpan(0, frame.Length - 1));
            return frame;
        }
    }
}
