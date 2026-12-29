using System;
using System.Linq;
using System.Threading.Tasks;
using KioskHardware.Puloon;
using KioskHardware.Tests.Fakes;
using Xunit;

namespace KioskHardware.Tests.Puloon
{
    public sealed class PuloonClientTests
    {
        private static PuloonOptions FastOptions() => new PuloonOptions
        {
            PostOpenSettleDelay = TimeSpan.Zero,
            AckReadTimeout = TimeSpan.FromMilliseconds(50),
            CommandRetryDelay = TimeSpan.Zero,
            PostCommandDelay = TimeSpan.Zero,
            FastCommandTimeout = TimeSpan.FromMilliseconds(200),
            PurgeTimeout = TimeSpan.FromMilliseconds(200),
            SingleDispenseTimeout = TimeSpan.FromMilliseconds(200),
            DualDispenseTimeout = TimeSpan.FromMilliseconds(200),
            RetryResponseTimeout = TimeSpan.FromMilliseconds(100)
        };

        private static async Task<(PuloonClient Client, FakeSerialTransport Transport)> CreateConnectedClientAsync()
        {
            var transport = new FakeSerialTransport();
            var client = new PuloonClient(new FakeSerialTransportFactory(transport), FastOptions());
            await client.ConnectAsync("COM_TEST");
            return (client, transport);
        }

        [Fact]
        public async Task DispenseUpperAsync_AckTimeoutOnOpenPort_SendsStrictlyOneFrameAndReturnsNotAcceptable()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            transport.EnqueueTimeout();

            var result = await client.DispenseUpperAsync(2);

            Assert.Single(transport.WrittenFrames);
            Assert.False(result.CountersParsed);
            Assert.False(result.Success);
            Assert.Equal(PuloonStatus.NotAcceptableResponse, result.DispenserStatus);
        }

        [Fact]
        public async Task DispenseLowerAsync_NakOnOpenPort_SendsStrictlyOneFrameAndReturnsNotAcceptable()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            transport.EnqueueBytes(PuloonProtocol.Nak);

            var result = await client.DispenseLowerAsync(1);

            Assert.Single(transport.WrittenFrames);
            Assert.False(result.CountersParsed);
            Assert.False(result.Success);
            Assert.Equal(PuloonStatus.NotAcceptableResponse, result.DispenserStatus);
        }

        [Fact]
        public async Task DispenseUpperAndLowerAsync_AckTimeout_SendsStrictlyOneFrame()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            transport.EnqueueTimeout();

            var result = await client.DispenseUpperAndLowerAsync(1, 2);

            Assert.Single(transport.WrittenFrames);
            Assert.False(result.CountersParsed);
            Assert.Equal(PuloonStatus.NotAcceptableResponse, result.DispenserStatus);
        }

        [Fact]
        public async Task TestDispenseAsync_AckTimeout_SendsStrictlyOneFrame()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            transport.EnqueueTimeout();

            var result = await client.TestDispenseAsync();

            Assert.Single(transport.WrittenFrames);
            Assert.Equal((byte)PuloonCommand.TestDispense, transport.WrittenFrames[0][3]);
            Assert.False(result.CountersParsed);
            Assert.Equal(PuloonStatus.NotAcceptableResponse, result.DispenserStatus);
        }

        [Fact]
        public async Task GetStatusAsync_AckTimeoutThenSuccess_RetriesTwice()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var statusFrame = PuloonProtocolTests.BuildResponse(PuloonCommand.Status, 0x30, 0x31, 0x80, 0x00);

            transport.EnqueueTimeout();
            transport.EnqueueBytes(PuloonProtocol.Ack);
            transport.EnqueueBytes(statusFrame);

            var result = await client.GetStatusAsync();

            Assert.True(result.Success);
            Assert.Equal(PuloonStatus.Good, result.Status);
            // 2 command frames + 1 trailing ACK
            var commandFrames = transport.WrittenFrames.Where(f => f.Length > 1).ToArray();
            Assert.Equal(2, commandFrames.Length);
        }

        [Fact]
        public async Task GetRomVersionAsync_BothAttemptsFail_SendsTwoCommandFrames()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            transport.EnqueueTimeout();
            transport.EnqueueTimeout();

            var result = await client.GetRomVersionAsync();

            Assert.False(result.Success);
            Assert.Equal(PuloonStatus.NotAcceptableResponse, result.Status);
            Assert.Equal(2, transport.WrittenFrames.Count);
        }

        [Fact]
        public async Task PurgeAsync_ValidResponse_ParsesSuccess()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            transport.EnqueueBytes(PuloonProtocol.Ack);
            transport.EnqueueBytes(PuloonProtocolTests.BuildResponse(PuloonCommand.Purge, 0x31));

            var result = await client.PurgeAsync();

            Assert.True(result.Success);
            Assert.Equal(PuloonStatus.Good, result.Status);
        }

        [Fact]
        public async Task SendCommand_ClosedPort_ReturnsPortIsClosed()
        {
            var transport = new FakeSerialTransport();
            var client = new PuloonClient(new FakeSerialTransportFactory(transport), FastOptions());

            var result = await client.DispenseUpperAsync(1);

            Assert.False(result.CountersParsed);
            Assert.Equal(PuloonStatus.PortIsClosed, result.DispenserStatus);
            Assert.Empty(transport.WrittenFrames);
        }

        [Fact]
        public async Task SendCommand_PortDisconnectedDuringAck_ReturnsPortIsClosed()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            transport.EnqueueDisconnect(throwOnRead: false);

            var result = await client.DispenseUpperAsync(1);

            Assert.False(result.CountersParsed);
            Assert.Equal(PuloonStatus.PortIsClosed, result.DispenserStatus);
        }

        [Fact]
        public async Task ReadAck_SkipsStrayBytesAndAcceptsAckWithoutSendingNak()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            transport.EnqueueBytes(0x00, 0xFE, 0x11, PuloonProtocol.Ack);
            transport.EnqueueBytes(PuloonProtocolTests.BuildResponse(PuloonCommand.Status, 0x30, 0x31, 0x80, 0x00));

            var result = await client.GetStatusAsync();

            Assert.True(result.Success);
            Assert.DoesNotContain(transport.WrittenFrames, f => f.Length == 1 && f[0] == PuloonProtocol.Nak);
        }

        [Fact]
        public async Task SendCommand_CorruptResponseBcc_SendsNakAndSucceedsOnRetry()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var good = PuloonProtocolTests.BuildResponse(PuloonCommand.Status, 0x30, 0x31, 0x80, 0x00);
            var bad = (byte[])good.Clone();
            bad[bad.Length - 1] ^= 0x55;

            transport.EnqueueBytes(PuloonProtocol.Ack);
            transport.EnqueueBytes(bad);
            transport.EnqueueBytes(good);

            var result = await client.GetStatusAsync();

            Assert.True(result.Success);
            Assert.Contains(transport.WrittenFrames, f => f.Length == 1 && f[0] == PuloonProtocol.Nak);
            Assert.Contains(transport.WrittenFrames, f => f.Length == 1 && f[0] == PuloonProtocol.Ack);
        }

        [Fact]
        public async Task DispenseUpperAndLowerAsync_Valid21ByteResponse_ParsesBothCassettes()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            // 21-byte frame: 4 header + 15 payload + 2 trailer
            var frame = PuloonProtocolTests.BuildResponse(
                PuloonCommand.UpperAndLowerDispense,
                (byte)'0', (byte)'4', // upper dispensed
                (byte)'0', (byte)'3', // upper exit
                (byte)'0', (byte)'2', // lower dispensed
                (byte)'0', (byte)'2', // lower exit
                0x31,                 // status: Good
                0x30,                 // upper cassette: Normal
                0x31,                 // lower cassette: NearEnd
                (byte)'0', (byte)'1', // upper rejected
                (byte)'0', (byte)'0'  // lower rejected
            );

            Assert.Equal(21, frame.Length);
            transport.EnqueueBytes(PuloonProtocol.Ack);
            transport.EnqueueBytes(frame);

            var result = await client.DispenseUpperAndLowerAsync(3, 2);

            Assert.True(result.CountersParsed);
            Assert.True(result.Success);
            Assert.Equal(4, result.UpperDispensedBills);
            Assert.Equal(3, result.UpperExitSensorBills);
            Assert.Equal(1, result.UpperRejectedBills);
            Assert.Equal(2, result.LowerDispensedBills);
            Assert.Equal(2, result.LowerExitSensorBills);
            Assert.Equal(0, result.LowerRejectedBills);
            Assert.Equal(PuloonCassetteStatus.Normal, result.UpperCassetteStatus);
            Assert.Equal(PuloonCassetteStatus.NearEnd, result.LowerCassetteStatus);
            Assert.Equal(PuloonStatus.Good, result.DispenserStatus);
        }

        [Fact]
        public async Task TestDispenseAsync_ValidFrame_ParsesCounters()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var frame = PuloonProtocolTests.BuildResponse(
                PuloonCommand.TestDispense,
                (byte)'0', (byte)'1',
                (byte)'0', (byte)'0',
                0x31,
                0x30,
                (byte)'0', (byte)'1');

            transport.EnqueueBytes(PuloonProtocol.Ack);
            transport.EnqueueBytes(frame);

            var result = await client.TestDispenseAsync();

            Assert.True(result.CountersParsed);
            Assert.Equal(1, result.DispensedBills);
            Assert.Equal(0, result.ExitSensorBills);
            Assert.Equal(1, result.RejectedBills);
        }

        [Fact]
        public async Task GetRomVersionAsync_T30T_ReturnsTwoCassettes()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var frame = PuloonProtocolTests.BuildResponse(
                PuloonCommand.RomVersion,
                (byte)'T', (byte)'3', (byte)'0', (byte)'T',
                0x1A, (byte)'2', (byte)'3', 0x4B);

            transport.EnqueueBytes(PuloonProtocol.Ack);
            transport.EnqueueBytes(frame);

            var rom = await client.GetRomVersionAsync();

            Assert.True(rom.Success);
            Assert.Equal("T30T", rom.RomVersion);
            Assert.Equal("1A234B", rom.CheckSum);
            Assert.Equal(2, rom.CassetteCount);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(61)]
        public async Task DispenseUpperAsync_InvalidCount_RejectedWithoutWriting(int invalidCount)
        {
            var (client, transport) = await CreateConnectedClientAsync();

            var result = await client.DispenseUpperAsync(invalidCount);

            Assert.False(result.CountersParsed);
            Assert.False(result.Success);
            Assert.Equal(PuloonStatus.NoteRequestError, result.DispenserStatus);
            Assert.Empty(transport.WrittenFrames);
        }

        [Fact]
        public async Task ConcurrentStatusAndDispense_AreSerializedByGate()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var statusFrame = PuloonProtocolTests.BuildResponse(PuloonCommand.Status, 0x30, 0x31, 0x80, 0x00);
            var dispenseFrame = PuloonProtocolTests.BuildResponse(
                PuloonCommand.UpperDispense,
                (byte)'0', (byte)'1',
                (byte)'0', (byte)'1',
                0x31,
                0x30,
                (byte)'0', (byte)'0');

            transport.OnWrite = (frame, t) =>
            {
                if (frame.Length == 1) return;
                var cmd = (PuloonCommand)frame[3];
                if (cmd == PuloonCommand.Status)
                {
                    t.EnqueueBytes(PuloonProtocol.Ack);
                    t.EnqueueBytes(statusFrame);
                }
                else if (cmd == PuloonCommand.UpperDispense)
                {
                    t.EnqueueBytes(PuloonProtocol.Ack);
                    t.EnqueueBytes(dispenseFrame);
                }
            };

            var statusTask = client.GetStatusAsync();
            var dispenseTask = client.DispenseUpperAsync(1);
            await Task.WhenAll(statusTask, dispenseTask);

            var statusResult = await statusTask;
            var dispenseResult = await dispenseTask;

            Assert.True(statusResult.Success);
            Assert.True(dispenseResult.CountersParsed);
            Assert.True(dispenseResult.Success);
        }

        [Fact]
        public async Task TestDispenseLowerAsync_AckTimeout_SendsStrictlyOneFrame()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            transport.EnqueueTimeout();

            var result = await client.TestDispenseLowerAsync();

            Assert.Single(transport.WrittenFrames);
            Assert.Equal((byte)PuloonCommand.LowerTestDispense, transport.WrittenFrames[0][3]);
            Assert.False(result.CountersParsed);
            Assert.Equal(PuloonStatus.NotAcceptableResponse, result.DispenserStatus);
        }

        [Fact]
        public async Task SendCommand_LeadingNoiseBeforeSoh_SkipsNoiseWithoutNakRetry()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var statusFrame = PuloonProtocolTests.BuildResponse(PuloonCommand.Status, 0x30, 0x31, 0x80, 0x00);
            var noisyFrame = new byte[] { 0x00, 0xFE }.Concat(statusFrame).ToArray();

            transport.EnqueueBytes(PuloonProtocol.Ack);
            transport.EnqueueBytes(noisyFrame);

            var result = await client.GetStatusAsync();

            Assert.True(result.Success);
            Assert.DoesNotContain(transport.WrittenFrames, f => f.Length == 1 && f[0] == PuloonProtocol.Nak);
        }

        [Fact]
        public async Task StatusUpdatedHandler_CallingStopStatusPolling_DoesNotDeadlock()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var statusFrame = PuloonProtocolTests.BuildResponse(PuloonCommand.Status, 0x30, 0x31, 0x80, 0x00);
            transport.OnWrite = (frame, t) =>
            {
                if (frame.Length > 1)
                {
                    t.EnqueueBytes(PuloonProtocol.Ack);
                    t.EnqueueBytes(statusFrame);
                }
            };

            var stoppedTcs = new TaskCompletionSource<bool>();
            client.StatusUpdated += (_, _) =>
            {
                var ok = client.StopStatusPollingAsync().Wait(TimeSpan.FromSeconds(2));
                stoppedTcs.TrySetResult(ok);
            };

            client.StartStatusPolling(TimeSpan.FromMilliseconds(15));

            var completed = await Task.WhenAny(stoppedTcs.Task, Task.Delay(TimeSpan.FromSeconds(3)));
            Assert.Same(stoppedTcs.Task, completed);
            Assert.True(await stoppedTcs.Task);

            await client.DisposeAsync();
            await client.DisposeAsync(); // idempotent
        }
    }
}
