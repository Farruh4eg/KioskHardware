using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KioskHardware.Abstractions;
using KioskHardware.Modem;
using KioskHardware.Tests.Fakes;
using Xunit;

namespace KioskHardware.Tests.Modem
{
    public sealed class AtModemClientTests
    {
        private static AtModemOptions FastOptions() => new AtModemOptions
        {
            DefaultCommandTimeout = TimeSpan.FromMilliseconds(200),
            UssdTimeout = TimeSpan.FromMilliseconds(300),
            DataConnectTimeout = TimeSpan.FromMilliseconds(300),
            ProbeTimeout = TimeSpan.FromMilliseconds(100)
        };

        private static void ReplyAscii(FakeSerialTransport transport, string text)
            => transport.EnqueueBytes(Encoding.ASCII.GetBytes(text));

        [Fact]
        public async Task BasicQueries_ReturnParsedModemInformation()
        {
            var transport = new FakeSerialTransport();
            transport.OnWrite = (tx, t) =>
            {
                var cmd = Encoding.ASCII.GetString(tx).Trim();
                var response = cmd switch
                {
                    "AT" => "AT\r\nOK\r\n",
                    "ATI" => "ATI\r\nGeneric LTE Modem\r\nOK\r\n",
                    "AT+CGMI" => "AT+CGMI\r\nACME Corp\r\nOK\r\n",
                    "AT+CGMM" => "AT+CGMM\r\nMODEM-900\r\nOK\r\n",
                    "AT+CGMR" => "AT+CGMR\r\n1.0.4\r\nOK\r\n",
                    "AT+CGSN" => "AT+CGSN\r\n123456789012345\r\nOK\r\n",
                    "AT+CIMI" => "AT+CIMI\r\n001010123456789\r\nOK\r\n",
                    "AT+CCID" => "AT+CCID\r\n89001010000000000012\r\nOK\r\n",
                    "AT+CSQ" => "AT+CSQ\r\n+CSQ: 18,2\r\nOK\r\n",
                    "AT+COPS?" => "AT+COPS?\r\n+COPS: 0,0,\"TEST-NET\",7\r\nOK\r\n",
                    "AT+CREG?" => "AT+CREG?\r\n+CREG: 0,1\r\nOK\r\n",
                    _ => "ERROR\r\n"
                };
                ReplyAscii(t, response);
            };

            await using var modem = new AtModemClient(transport, FastOptions());
            await modem.ConnectAsync("/dev/ttyUSB2");

            Assert.True(await modem.PingAsync());

            var info = await modem.GetModemInfoAsync();
            Assert.Equal("ACME Corp", info.Manufacturer);
            Assert.Equal("MODEM-900", info.Model);
            Assert.Equal("1.0.4", info.Revision);

            Assert.Equal("123456789012345", await modem.GetImeiAsync());
            Assert.Equal("001010123456789", await modem.GetImsiAsync());
            Assert.Equal("89001010000000000012", await modem.GetIccidAsync());

            var signal = await modem.GetSignalQualityAsync();
            Assert.NotNull(signal);
            Assert.Equal(-77, signal!.RssiDbm);

            var op = await modem.GetOperatorAsync();
            Assert.NotNull(op);
            Assert.Equal("TEST-NET", op!.OperatorName);
            Assert.Equal(7, op.AccessTechnology);

            var reg = await modem.GetRegistrationStatusAsync();
            Assert.NotNull(reg);
            Assert.True(reg!.IsRegistered);
            Assert.Equal(NetworkRegistrationStatus.RegisteredHome, reg.Status);
        }

        [Fact]
        public async Task ExecuteUssdAsync_DecodesResponse()
        {
            var transport = new FakeSerialTransport();
            transport.OnWrite = (tx, t) =>
            {
                ReplyAscii(t, "OK\r\n+CUSD: 0,\"004F004B\",72\r\n");
            };

            await using var modem = new AtModemClient(transport, FastOptions());
            await modem.ConnectAsync("/dev/ttyUSB2");

            var ussd = await modem.ExecuteUssdAsync("*100#");
            Assert.True(ussd.Success);
            Assert.Equal("OK", ussd.Text);
        }

        [Fact]
        public async Task VendorCommands_SimSwitchAndNdisDup_WorkWithCallerApn()
        {
            var transport = new FakeSerialTransport();
            var sent = new List<string>();
            transport.OnWrite = (tx, t) =>
            {
                var cmd = Encoding.ASCII.GetString(tx).Trim();
                sent.Add(cmd);
                var reply = cmd switch
                {
                    "AT^SIMSWITCH?" => "^SIMSWITCH: 1\r\nOK\r\n",
                    "AT^SIMSWITCH=0" => "OK\r\n",
                    "AT^NDISDUP=1,1,\"custom.apn\"" => "OK\r\n^NDISSTAT: 1,,,\"IPV4\"\r\n",
                    "AT^NDISDUP=1,0" => "OK\r\n",
                    _ => "ERROR\r\n"
                };
                ReplyAscii(t, reply);
            };

            await using var modem = new AtModemClient(transport, FastOptions());
            await modem.ConnectAsync("/dev/ttyUSB2");

            Assert.Equal(1, await modem.GetActiveSimSlotAsync());
            Assert.True(await modem.SwitchSimSlotAsync(0));
            Assert.True(await modem.ConnectDataAsync("custom.apn"));
            Assert.True(await modem.DisconnectDataAsync());
            Assert.Contains("AT^NDISDUP=1,1,\"custom.apn\"", sent);
        }

        [Fact]
        public async Task DisconnectAsync_CloseThrowsIOException_StillReleasesModemLock()
        {
            var brokenTransport = new FakeSerialTransport
            {
                CloseException = new IOException("USB device disconnected")
            };
            var freshTransport = new FakeSerialTransport();
            freshTransport.OnWrite = (tx, t) => ReplyAscii(t, "OK\r\n");

            var queue = new Queue<ISerialTransport>(new[] { brokenTransport, freshTransport });
            var factory = new QueueTransportFactory(queue);

            await using var modem = new AtModemClient(factory, FastOptions());
            await modem.ConnectAsync("/dev/ttyUSB2");

            // Must not throw and must release _modemLock so subsequent ConnectAsync/PingAsync succeeds.
            await modem.DisconnectAsync();

            await modem.ConnectAsync("/dev/ttyUSB2");
            Assert.True(await modem.PingAsync());
            Assert.True(brokenTransport.IsDisposed);
        }

        private sealed class QueueTransportFactory : ISerialTransportFactory
        {
            private readonly Queue<ISerialTransport> _queue;

            public QueueTransportFactory(Queue<ISerialTransport> queue)
            {
                _queue = queue;
            }

            public ISerialTransport Create() => _queue.Dequeue();
        }

        [Fact]
        public async Task FindModemPortAsync_SkipsExcludedAndNonModemPorts()
        {
            var enumerator = new StaticPortEnumerator(new[]
            {
                "/dev/ttyS0",
                "/dev/ttyUSB0", // occupied by bill validator
                "/dev/ttyUSB1", // occupied by dispenser
                "/dev/ttyUSB2"  // modem
            });

            var probedPorts = new List<string>();
            var factory = new PerPortTransportFactory(portName =>
            {
                probedPorts.Add(portName);
                var t = new FakeSerialTransport();
                t.OnWrite = (_, fake) =>
                {
                    if (portName == "/dev/ttyUSB2")
                    {
                        ReplyAscii(fake, "OK\r\n");
                    }
                };
                return t;
            });

            var found = await AtModemClient.FindModemPortAsync(
                enumerator,
                factory,
                excludedPorts: new[] { "/dev/ttyUSB0", "/dev/ttyUSB1" },
                options: FastOptions());

            Assert.Equal("/dev/ttyUSB2", found);
            Assert.Equal(new[] { "/dev/ttyUSB2" }, probedPorts);
        }

        [Fact]
        public async Task GetModemInfoAsync_IgnoresInterleavedUrcLines()
        {
            var transport = new FakeSerialTransport();
            transport.OnWrite = (tx, t) =>
            {
                var cmd = Encoding.ASCII.GetString(tx).Trim();
                var reply = cmd switch
                {
                    "ATI" => "ATI\r\n^RSSI: 18\r\nGeneric LTE Modem\r\nOK\r\n",
                    "AT+CGMI" => "AT+CGMI\r\n+CREG: 1\r\nACME\r\nOK\r\n",
                    "AT+CGMM" => "AT+CGMM\r\n^MODE: 5,4\r\nM-100\r\nOK\r\n",
                    "AT+CGMR" => "AT+CGMR\r\nFW-2.1\r\nOK\r\n",
                    _ => "OK\r\n"
                };
                ReplyAscii(t, reply);
            };

            await using var modem = new AtModemClient(transport, FastOptions());
            await modem.ConnectAsync("/dev/ttyUSB2");

            var info = await modem.GetModemInfoAsync();
            Assert.Equal("ACME", info.Manufacturer);
            Assert.Equal("M-100", info.Model);
            Assert.Equal("FW-2.1", info.Revision);
            Assert.Equal("Generic LTE Modem", info.RawInfo);
        }

        [Fact]
        public async Task FragmentedAtAndUssdResponses_AreReassembledCompletely()
        {
            var transport = new FakeSerialTransport();
            transport.OnWrite = (tx, t) =>
            {
                var cmd = Encoding.ASCII.GetString(tx).Trim();
                if (cmd == "AT+CGMM")
                {
                    t.EnqueueChunked(
                        Encoding.ASCII.GetBytes("AT+CGMM\r\nOK"),
                        Encoding.ASCII.GetBytes("-MODEM\r\nOK\r\n"));
                }
                else if (cmd.StartsWith("AT+CUSD=", StringComparison.Ordinal))
                {
                    t.EnqueueChunked(
                        Encoding.ASCII.GetBytes("OK\r\n+CUSD: 0,\"004F"),
                        Encoding.ASCII.GetBytes("004B\",72\r\n"));
                }
            };

            await using var modem = new AtModemClient(transport, FastOptions());
            await modem.ConnectAsync("/dev/ttyUSB2");

            var modelResp = await modem.SendRawCommandAsync("AT+CGMM");
            Assert.True(modelResp.Success);
            Assert.Equal("OK-MODEM", modelResp.Lines[0]);

            var ussd = await modem.ExecuteUssdAsync("*100#");
            Assert.True(ussd.Success);
            Assert.Equal("OK", ussd.Text);
        }

        private sealed class StaticPortEnumerator : ISerialPortEnumerator
        {
            private readonly IReadOnlyList<string> _ports;

            public StaticPortEnumerator(IReadOnlyList<string> ports)
            {
                _ports = ports;
            }

            public IReadOnlyList<string> GetAvailablePorts() => _ports;
        }

        private sealed class PerPortTransportFactory : ISerialTransportFactory
        {
            private readonly Func<string, FakeSerialTransport> _creator;

            public PerPortTransportFactory(Func<string, FakeSerialTransport> creator)
            {
                _creator = creator;
            }

            public ISerialTransport Create() => new DeferredNamedFakeTransport(_creator);
        }

        private sealed class DeferredNamedFakeTransport : ISerialTransport
        {
            private readonly Func<string, FakeSerialTransport> _creator;
            private FakeSerialTransport? _inner;

            public string? PortName => _inner?.PortName;
            public bool IsOpen => _inner?.IsOpen ?? false;

            public DeferredNamedFakeTransport(Func<string, FakeSerialTransport> creator)
            {
                _creator = creator;
            }

            public Task OpenAsync(SerialPortSettings settings, CancellationToken cancellationToken = default)
            {
                _inner = _creator(settings.PortName);
                return _inner.OpenAsync(settings, cancellationToken);
            }

            public Task CloseAsync(CancellationToken cancellationToken = default)
                => _inner?.CloseAsync(cancellationToken) ?? Task.CompletedTask;

            public Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
                => _inner!.WriteAsync(buffer, cancellationToken);

            public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken cancellationToken = default)
                => _inner!.ReadAsync(buffer, timeout, cancellationToken);

            public void DiscardBuffers() => _inner?.DiscardBuffers();

            public void Dispose() => _inner?.Dispose();

            public ValueTask DisposeAsync() => _inner?.DisposeAsync() ?? default;
        }
    }
}
