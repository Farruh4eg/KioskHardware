using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using KioskHardware.CashCode;
using KioskHardware.Tests.Fakes;
using Xunit;

namespace KioskHardware.Tests.CashCode
{
    public sealed class CashCodeClientTests
    {
        private static CcNetOptions FastOptions(CcNetBillTable? billTable = null) => new CcNetOptions
        {
            ResponseTimeout = TimeSpan.FromMilliseconds(100),
            PollInterval = TimeSpan.FromMilliseconds(20),
            BillTable = billTable ?? CcNetBillTable.FromSequentialDenominations(1, 5, 10, 20, 50, 100)
        };

        private static byte[] BuildValidatorFrame(byte code, params byte[] data)
            => CcNetFrame.BuildCommand((CcNetCommand)code, data);

        private static async Task<(CashCodeClient Client, FakeSerialTransport Transport)> CreateConnectedClientAsync(
            CcNetBillTable? billTable = null)
        {
            var transport = new FakeSerialTransport();
            var client = new CashCodeClient(new FakeSerialTransportFactory(transport), FastOptions(billTable));
            await client.ConnectAsync("COM_CCNET");
            return (client, transport);
        }

        [Fact]
        public async Task IdentifyAsync_ShortFrameUnder18Bytes_ReturnsInvalidWithoutThrowing()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var shortFrame = BuildValidatorFrame(0x53, 0x4D, 0x2D, 0x31); // 9 bytes total, valid CRC
            transport.EnqueueBytes(shortFrame);

            var id = await client.IdentifyAsync();

            Assert.False(id.IsValid);
            Assert.Equal(string.Empty, id.PartNumber);
            Assert.Equal(string.Empty, id.SerialNumber);
            Assert.Equal(2, transport.WrittenFrames.Count); // IDENTIFICATION + ACK
        }

        [Fact]
        public async Task IdentifyAsync_ValidFrame_ParsesPartNumberAndSerialNumber()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var partBytes = Encoding.ASCII.GetBytes("SM-V1000       "); // 15 bytes
            var serialBytes = Encoding.ASCII.GetBytes("SN0001234567");  // 12 bytes
            var payload = partBytes.Concat(serialBytes).ToArray();      // offset 3..29

            // Build frame with part number starting at index 3
            var frame = new byte[3 + payload.Length + 2];
            frame[0] = CcNetFrame.Sync;
            frame[1] = CcNetFrame.DefaultAddress;
            frame[2] = (byte)frame.Length;
            Array.Copy(payload, 0, frame, 3, payload.Length);
            var crc = CcNetFrame.ComputeCrc16(frame.AsSpan(0, frame.Length - 2));
            frame[frame.Length - 2] = (byte)(crc & 0xFF);
            frame[frame.Length - 1] = (byte)(crc >> 8);

            transport.EnqueueBytes(frame);

            var id = await client.IdentifyAsync();

            Assert.True(id.IsValid);
            Assert.Equal("SM-V1000", id.PartNumber);
            Assert.Equal("SN0001234567", id.SerialNumber);
        }

        [Fact]
        public async Task ResetAsync_AckAndHealthyPoll_ReturnsTrue()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            transport.EnqueueBytes(CcNetFrame.BuildAck());
            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.Initialize));

            var ok = await client.ResetAsync();

            Assert.True(ok);
            Assert.Equal((byte)CcNetCommand.Reset, transport.WrittenFrames[0][3]);
            Assert.Equal((byte)CcNetCommand.Poll, transport.WrittenFrames[1][3]);
            Assert.Equal((byte)CcNetCommand.Ack, transport.WrittenFrames[2][3]);
        }

        [Fact]
        public async Task EnableAndDisableBillTypes_SendsExpectedMasks()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            transport.EnqueueBytes(CcNetFrame.BuildAck());
            transport.EnqueueBytes(CcNetFrame.BuildAck());

            Assert.True(await client.EnableAllBillTypesAsync(withEscrow: true));
            Assert.True(await client.DisableBillTypesAsync());

            Assert.Equal(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, transport.WrittenFrames[0][4..10]);
            Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, transport.WrittenFrames[1][4..10]);
        }

        [Fact]
        public async Task PollOnceAndProcess_FullBillAcceptanceFlow_StacksAndRaisesAccepted()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var received = new List<BillReceivedEventArgs>();
            var escrowed = new List<BillEscrowEventArgs>();

            client.BillInEscrow += (_, e) => escrowed.Add(e);
            client.BillReceived += (_, e) => received.Add(e);

            // 1. Accepting
            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.Accepting));
            await client.PollOnceAndProcessAsync();

            // 2. EscrowPosition (0x04 = 50 units) -> client sends ACK, then STACK, waits for ACK response
            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.EscrowPosition, 0x04));
            transport.EnqueueBytes(CcNetFrame.BuildAck());
            await client.PollOnceAndProcessAsync();

            // 3. Stacking
            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.Stacking));
            await client.PollOnceAndProcessAsync();

            // 4. BillStacked (0x04 = 50 units)
            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.BillStacked, 0x04));
            await client.PollOnceAndProcessAsync();

            Assert.Single(escrowed);
            Assert.Equal(50, escrowed[0].Denomination);

            Assert.Single(received);
            Assert.Equal(BillReceivedStatus.Accepted, received[0].Status);
            Assert.Equal(50, received[0].Denomination);

            Assert.Contains(transport.WrittenFrames, f => f[3] == (byte)CcNetCommand.Stack);
        }

        [Fact]
        public async Task PollOnceAndProcess_EscrowReturnAction_SendsReturn()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            client.BillInEscrow += (_, e) => e.Action = BillEscrowAction.Return;

            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.EscrowPosition, 0x04));
            transport.EnqueueBytes(CcNetFrame.BuildAck());

            await client.PollOnceAndProcessAsync();

            Assert.Contains(transport.WrittenFrames, f => f[3] == (byte)CcNetCommand.Return);
        }

        [Fact]
        public async Task PollOnceAndProcess_RejectedBill_RaisesRejectedWithReason()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            BillReceivedEventArgs? captured = null;
            client.BillReceived += (_, e) => captured = e;

            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.Rejecting, (byte)CcNetRejectReason.Magnetic));
            await client.PollOnceAndProcessAsync();

            Assert.NotNull(captured);
            Assert.Equal(BillReceivedStatus.Rejected, captured!.Status);
            Assert.Equal(0, captured.Denomination);
            Assert.Contains("Magnetic", captured.RejectReason);
        }

        [Fact]
        public async Task PollOnceAndProcess_CassetteRemovedThenRestored_RaisesStatusEvents()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var statuses = new List<CcNetCassetteStatus>();
            client.CassetteStatusChanged += (_, e) => statuses.Add(e.Status);

            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.DropCassetteOutOfPosition));
            await client.PollOnceAndProcessAsync();

            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.Initialize));
            await client.PollOnceAndProcessAsync();

            Assert.Equal(new[] { CcNetCassetteStatus.Removed, CcNetCassetteStatus.InPlace }, statuses);
        }

        [Fact]
        public async Task PollOnceAndProcess_TimeoutOrDisconnect_RaisesCommunicationError()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var errors = new List<CashCodeErrorEventArgs>();
            client.CommunicationError += (_, e) => errors.Add(e);

            transport.EnqueueTimeout();
            await client.PollOnceAndProcessAsync();

            transport.SimulateDisconnect();
            await client.PollOnceAndProcessAsync();

            Assert.Equal(2, errors.Count);
        }

        [Fact]
        public async Task PollOnceAndProcess_UnmappedBillCodeWithEmptyTable_ReturnsAndRaisesRejected()
        {
            var (client, transport) = await CreateConnectedClientAsync(CcNetBillTable.Empty);
            BillReceivedEventArgs? captured = null;
            client.BillReceived += (_, e) => captured = e;

            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.EscrowPosition, 0x02));
            transport.EnqueueBytes(CcNetFrame.BuildAck());

            await client.PollOnceAndProcessAsync();

            Assert.Contains(transport.WrittenFrames, f => f[3] == (byte)CcNetCommand.Return);
            Assert.NotNull(captured);
            Assert.Equal(BillReceivedStatus.Rejected, captured!.Status);
            Assert.Equal(0, captured.Denomination);
            Assert.Equal(0x02, captured.BillTypeCode);
        }

        [Fact]
        public void BillTable_FromSequentialDenominations_MapsByIndex()
        {
            var table = CcNetBillTable.FromSequentialDenominations(10, 20, 50);

            Assert.True(table.TryGetDenomination(0x00, out var first));
            Assert.Equal(10, first);
            Assert.True(table.TryGetDenomination(0x02, out var third));
            Assert.Equal(50, third);
            Assert.False(table.TryGetDenomination(0x03, out _));
        }

        [Fact]
        public async Task BillReceivedHandler_CallingDisableBillTypesAsync_DoesNotDeadlock()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var disableCompleted = false;

            client.BillReceived += (_, _) =>
            {
                transport.EnqueueBytes(CcNetFrame.BuildAck());
                disableCompleted = client.DisableBillTypesAsync().Wait(TimeSpan.FromSeconds(2));
            };

            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.BillStacked, 0x04));
            await client.PollOnceAndProcessAsync();

            Assert.True(disableCompleted);
            Assert.Contains(transport.WrittenFrames, f => f[3] == (byte)CcNetCommand.EnableBillTypes);
        }

        [Fact]
        public async Task BillInEscrowHandler_CallingReturnAsyncDirectly_DoesNotDeadlockOrDuplicateCommand()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var returnCompleted = false;

            client.BillInEscrow += (_, _) =>
            {
                transport.EnqueueBytes(CcNetFrame.BuildAck());
                returnCompleted = client.ReturnAsync().Wait(TimeSpan.FromSeconds(2));
            };

            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.EscrowPosition, 0x04));
            await client.PollOnceAndProcessAsync();

            Assert.True(returnCompleted);
            Assert.Single(transport.WrittenFrames, f => f[3] == (byte)CcNetCommand.Return);
            Assert.DoesNotContain(transport.WrittenFrames, f => f[3] == (byte)CcNetCommand.Stack);
        }

        [Fact]
        public async Task BillReceivedHandler_ThrowingException_DoesNotRaiseCommunicationError()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var errors = new List<CashCodeErrorEventArgs>();
            client.BillReceived += (_, _) => throw new InvalidOperationException("subscriber boom");
            client.CommunicationError += (_, e) => errors.Add(e);

            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.BillStacked, 0x04));
            await client.PollOnceAndProcessAsync();

            Assert.Empty(errors);
        }

        [Fact]
        public async Task BillInEscrow_ConcurrentDisableBillTypesAsync_StillExecutesEscrowStackOrReturnAction()
        {
            var (client, transport) = await CreateConnectedClientAsync();
            var disableCompleted = false;

            client.BillInEscrow += (_, e) =>
            {
                e.Action = BillEscrowAction.Return;
                transport.EnqueueBytes(CcNetFrame.BuildAck()); // ACK for ENABLE_BILL_TYPES
                transport.EnqueueBytes(CcNetFrame.BuildAck()); // ACK for follow-up RETURN
                disableCompleted = client.DisableBillTypesAsync().Wait(TimeSpan.FromSeconds(2));
            };

            transport.EnqueueBytes(BuildValidatorFrame((byte)CcNetState.EscrowPosition, 0x04));
            await client.PollOnceAndProcessAsync();

            Assert.True(disableCompleted);
            Assert.Contains(transport.WrittenFrames, f => f[3] == (byte)CcNetCommand.EnableBillTypes);
            Assert.Single(transport.WrittenFrames, f => f[3] == (byte)CcNetCommand.Return);
            Assert.DoesNotContain(transport.WrittenFrames, f => f[3] == (byte)CcNetCommand.Stack);
        }
    }
}
