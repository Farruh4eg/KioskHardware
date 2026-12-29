using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using KioskHardware.CcTalk;
using KioskHardware.Tests.Fakes;
using Xunit;

namespace KioskHardware.Tests.CcTalk
{
    public sealed class CcTalkClientTests
    {
        private static CcTalkOptions DefaultOptions(bool expectEcho = true) => new CcTalkOptions
        {
            ExpectTxEcho = expectEcho,
            ResponseTimeout = TimeSpan.FromMilliseconds(200),
            PollInterval = TimeSpan.FromMilliseconds(15),
            CoinTable = CcTalkCoinTable.FromSequentialChannels(0.5m, 1m, 2m, 5m)
        };

        private static byte[] BuildDeviceReply(byte header, params byte[] data)
            => CcTalkFrame.Build(CcTalkFrame.DefaultHostAddress, CcTalkFrame.DefaultDeviceAddress, header, data);

        private static void EnqueueWithOptionalEcho(FakeSerialTransport transport, byte[] tx, byte[] reply, bool withEcho)
        {
            if (withEcho)
            {
                var combined = new byte[tx.Length + reply.Length];
                tx.CopyTo(combined, 0);
                reply.CopyTo(combined, tx.Length);
                transport.EnqueueBytes(combined);
            }
            else
            {
                transport.EnqueueBytes(reply);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task SimplePollAsync_HandlesEchoAndNoEcho(bool expectEcho)
        {
            var transport = new FakeSerialTransport();
            var ack = BuildDeviceReply(0x00);
            transport.OnWrite = (tx, t) => EnqueueWithOptionalEcho(t, tx, ack, expectEcho);

            await using var client = new CcTalkClient(transport, DefaultOptions(expectEcho));
            await client.ConnectAsync("COM_CCTALK");

            Assert.True(await client.SimplePollAsync());
        }

        [Fact]
        public async Task GetDeviceInfoAsync_ReturnsAllFields()
        {
            var transport = new FakeSerialTransport();
            transport.OnWrite = (tx, t) =>
            {
                var cmd = (CcTalkCommand)tx[3];
                var text = cmd switch
                {
                    CcTalkCommand.RequestManufacturerId => "ACME",
                    CcTalkCommand.RequestEquipmentCategoryId => "Coin Acceptor",
                    CcTalkCommand.RequestProductCode => "CA-100",
                    CcTalkCommand.RequestSoftwareRevision => "v2.4",
                    _ => ""
                };
                EnqueueWithOptionalEcho(t, tx, BuildDeviceReply(0x00, Encoding.ASCII.GetBytes(text)), withEcho: true);
            };

            await using var client = new CcTalkClient(transport, DefaultOptions());
            await client.ConnectAsync("COM_CCTALK");

            var info = await client.GetDeviceInfoAsync();

            Assert.Equal("ACME", info.Manufacturer);
            Assert.Equal("Coin Acceptor", info.EquipmentCategory);
            Assert.Equal("CA-100", info.ProductCode);
            Assert.Equal("v2.4", info.SoftwareRevision);
        }

        [Fact]
        public async Task EnableAndDisableAcceptanceAsync_SendsInhibitAndMasterCommands()
        {
            var transport = new FakeSerialTransport();
            var ack = BuildDeviceReply(0x00);
            transport.OnWrite = (tx, t) => EnqueueWithOptionalEcho(t, tx, ack, withEcho: true);

            await using var client = new CcTalkClient(transport, DefaultOptions());
            await client.ConnectAsync("COM_CCTALK");

            Assert.True(await client.EnableAcceptanceAsync(0x000F));
            Assert.True(await client.DisableAcceptanceAsync());

            Assert.Equal((byte)CcTalkCommand.ModifyInhibitStatus, transport.WrittenFrames[0][3]);
            Assert.Equal(0x0F, transport.WrittenFrames[0][4]);
            Assert.Equal(0x00, transport.WrittenFrames[0][5]);
            Assert.Equal((byte)CcTalkCommand.ModifyMasterInhibitStatus, transport.WrittenFrames[1][3]);
            Assert.Equal(0x01, transport.WrittenFrames[1][4]);

            Assert.Equal((byte)CcTalkCommand.ModifyMasterInhibitStatus, transport.WrittenFrames[2][3]);
            Assert.Equal(0x00, transport.WrittenFrames[2][4]);
            Assert.Equal((byte)CcTalkCommand.ModifyInhibitStatus, transport.WrittenFrames[3][3]);
        }

        [Fact]
        public async Task PollOnceAsync_TracksWraparoundAndEmitsEventsInChronologicalOrder()
        {
            var transport = new FakeSerialTransport();
            var accepted = new List<CcTalkCoinAcceptedEventArgs>();
            var errors = new List<CcTalkErrorEventArgs>();

            var pollResponses = new Queue<byte[]>();
            // Initial poll: counter = 254 (baseline only, no events emitted)
            pollResponses.Enqueue(BuildDeviceReply(0x00, 254, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
            // Next poll: counter wrapped 254 -> 2 (3 new events: oldest=channel 1, middle=error 17, newest=channel 4)
            pollResponses.Enqueue(BuildDeviceReply(0x00, 2, 4, 1, 0, 17, 1, 2, 0, 0, 0, 0));
            // Reset poll: counter = 0
            pollResponses.Enqueue(BuildDeviceReply(0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));

            transport.OnWrite = (tx, t) => EnqueueWithOptionalEcho(t, tx, pollResponses.Dequeue(), withEcho: true);

            await using var client = new CcTalkClient(transport, DefaultOptions());
            client.CoinAccepted += (_, e) => accepted.Add(e);
            client.ErrorOccurred += (_, e) => errors.Add(e);
            await client.ConnectAsync("COM_CCTALK");

            var first = await client.PollOnceAsync();
            Assert.Equal(254, first.EventCounter);
            Assert.Empty(accepted);
            Assert.Empty(errors);

            var second = await client.PollOnceAsync();
            Assert.Equal(3, second.NewEventsCount);
            Assert.Equal(0, second.LostEventsCount);
            Assert.Equal(2, accepted.Count);
            Assert.Equal(1, accepted[0].Channel);
            Assert.Equal(0.5m, accepted[0].Denomination);
            Assert.Equal(4, accepted[1].Channel);
            Assert.Equal(5m, accepted[1].Denomination);

            Assert.Single(errors);
            Assert.Equal(17, errors[0].ErrorCode);

            var third = await client.PollOnceAsync();
            Assert.True(third.CounterResetDetected);
        }

        [Fact]
        public async Task PollOnceAsync_MoreThan5NewEvents_ReportsLostEventsError()
        {
            var transport = new FakeSerialTransport();
            CcTalkErrorEventArgs? overflow = null;

            var pollResponses = new Queue<byte[]>();
            pollResponses.Enqueue(BuildDeviceReply(0x00, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
            pollResponses.Enqueue(BuildDeviceReply(0x00, 8, 2, 1, 2, 1, 2, 1, 2, 1, 2, 1));
            transport.OnWrite = (tx, t) => EnqueueWithOptionalEcho(t, tx, pollResponses.Dequeue(), withEcho: true);

            await using var client = new CcTalkClient(transport, DefaultOptions());
            client.ErrorOccurred += (_, e) =>
            {
                if (e.LostEventsCount > 0) overflow = e;
            };
            await client.ConnectAsync("COM_CCTALK");

            await client.PollOnceAsync();
            var result = await client.PollOnceAsync();

            Assert.Equal(7, result.NewEventsCount);
            Assert.Equal(2, result.LostEventsCount);
            Assert.NotNull(overflow);
            Assert.Equal(2, overflow!.LostEventsCount);
        }

        [Fact]
        public async Task StartPollingAsync_RepeatedStartAndDispose_StopsCleanlyWithoutLeaking()
        {
            var transport = new FakeSerialTransport();
            var pollCount = 0;
            transport.OnWrite = (tx, t) =>
            {
                System.Threading.Interlocked.Increment(ref pollCount);
                EnqueueWithOptionalEcho(t, tx, BuildDeviceReply(0x00, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), withEcho: true);
            };

            var client = new CcTalkClient(transport, DefaultOptions());
            await client.ConnectAsync("COM_CCTALK");

            await client.StartPollingAsync(TimeSpan.FromMilliseconds(15));
            await client.StartPollingAsync(TimeSpan.FromMilliseconds(15));
            await Task.Delay(60);
            await client.DisposeAsync();

            var countAfterDispose = System.Threading.Volatile.Read(ref pollCount);
            await Task.Delay(60);
            Assert.Equal(countAfterDispose, System.Threading.Volatile.Read(ref pollCount));
            Assert.True(countAfterDispose >= 1);
        }

        [Fact]
        public async Task CoinAcceptedHandler_CallingDisableAndStopPolling_DoesNotDeadlock()
        {
            var transport = new FakeSerialTransport();
            var ack = BuildDeviceReply(0x00);
            var responses = new Queue<byte[]>();
            responses.Enqueue(BuildDeviceReply(0x00, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
            responses.Enqueue(BuildDeviceReply(0x00, 2, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0));

            transport.OnWrite = (tx, t) =>
            {
                var cmd = (CcTalkCommand)tx[3];
                if (cmd == CcTalkCommand.ReadBufferedCreditOrErrorCodes && responses.Count > 0)
                {
                    EnqueueWithOptionalEcho(t, tx, responses.Dequeue(), withEcho: true);
                }
                else
                {
                    EnqueueWithOptionalEcho(t, tx, ack, withEcho: true);
                }
            };

            var handled = new TaskCompletionSource<bool>();
            var client = new CcTalkClient(transport, DefaultOptions());
            client.CoinAccepted += (_, _) =>
            {
                var stopped = client.StopPollingAsync().Wait(TimeSpan.FromSeconds(2));
                var disabled = client.DisableAcceptanceAsync().GetAwaiter().GetResult();
                handled.TrySetResult(stopped && disabled);
            };

            await client.ConnectAsync("COM_CCTALK");
            await client.StartPollingAsync(TimeSpan.FromMilliseconds(15));

            var completed = await Task.WhenAny(handled.Task, Task.Delay(TimeSpan.FromSeconds(3)));
            Assert.Same(handled.Task, completed);
            Assert.True(await handled.Task);

            await client.DisposeAsync();
            await client.DisposeAsync(); // idempotent
        }

        [Fact]
        public async Task SimplePollAsync_WithGlitchByteAndFragmentedEchoAndTrailingByte_Succeeds()
        {
            var transport = new FakeSerialTransport();
            var ack = BuildDeviceReply(0x00);
            transport.OnWrite = (tx, t) =>
            {
                t.EnqueueBytes(0xFF); // leading glitch
                foreach (var b in tx)
                {
                    t.EnqueueBytes(b); // 1-byte fragmented echo
                }
                foreach (var b in ack)
                {
                    t.EnqueueBytes(b); // 1-byte fragmented response
                }
                t.EnqueueBytes(0xEE); // trailing noise
            };

            await using var client = new CcTalkClient(transport, DefaultOptions(expectEcho: true));
            await client.ConnectAsync("COM_CCTALK");

            Assert.True(await client.SimplePollAsync());
        }

        [Fact]
        public async Task PollOnceAsync_HardwarePowerCycleWithCoinsBeforeNextPoll_DetectsResetWithoutFalseWraparoundOverflow()
        {
            var transport = new FakeSerialTransport();
            byte counter = 10;
            var slots = new (byte Credit, byte Route)[] { (2, 1), (1, 1), (2, 1), (3, 1), (1, 1) };

            transport.OnWrite = (tx, t) =>
            {
                var payload = new byte[11];
                payload[0] = counter;
                for (var i = 0; i < 5; i++)
                {
                    payload[1 + (i * 2)] = slots[i].Credit;
                    payload[2 + (i * 2)] = slots[i].Route;
                }
                EnqueueWithOptionalEcho(t, tx, BuildDeviceReply(0x00, payload), withEcho: true);
            };

            var acceptedChannels = new List<byte>();
            var errors = new List<CcTalkErrorEventArgs>();
            await using var client = new CcTalkClient(transport, DefaultOptions(expectEcho: true));
            client.CoinAccepted += (_, e) => acceptedChannels.Add(e.Channel);
            client.ErrorOccurred += (_, e) => errors.Add(e);

            await client.ConnectAsync("COM_CCTALK");
            var baseline = await client.PollOnceAsync();
            Assert.Equal(10, baseline.EventCounter);

            // Simulate power-cycle on 12V rail followed by 2 coins accepted before next host poll.
            counter = 2;
            slots = new (byte Credit, byte Route)[] { (4, 1), (2, 1), (0, 0), (0, 0), (0, 0) };

            var afterReset = await client.PollOnceAsync();
            Assert.True(afterReset.CounterResetDetected);
            Assert.Equal(2, afterReset.EventCounter);
            Assert.Equal(2, afterReset.NewEventsCount);
            Assert.Equal(0, afterReset.LostEventsCount);
            Assert.Empty(errors);
            Assert.Equal(new byte[] { 2, 4 }, acceptedChannels);
        }
    }
}
