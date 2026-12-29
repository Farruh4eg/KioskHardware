using System;
using System.Threading.Tasks;
using KioskHardware.EscPos;
using KioskHardware.Tests.Fakes;
using Xunit;

namespace KioskHardware.Tests.EscPos
{
    public sealed class EscPosPrinterClientTests
    {
        [Fact]
        public void ParseStandardDleEot_AllFlags_DecodedProperly()
        {
            var ok = EscPosStatusParser.ParseStandardDleEot(0x12, 0x12, 0x12, 0x12);
            Assert.True(ok.IsReady);
            Assert.True(ok.IsOnline);
            Assert.False(ok.IsCoverOpen);
            Assert.False(ok.IsPaperNearEnd);
            Assert.False(ok.IsPaperOut);
            Assert.False(ok.HasCutterError);

            var issues = EscPosStatusParser.ParseStandardDleEot(0x1A, 0x16, 0x1A, 0x7E);
            Assert.False(issues.IsReady);
            Assert.False(issues.IsOnline);
            Assert.True(issues.IsCoverOpen);
            Assert.True(issues.HasCutterError);
            Assert.True(issues.IsPaperNearEnd);
            Assert.True(issues.IsPaperOut);
        }

        [Fact]
        public void ParseVkp80FullStatus_DecodesTicketInPresenterAndErrors()
        {
            // Real Custom VKP80II 6-byte response: [0x10, 0x0F, paperByte, userByte, recoverable, unrecoverable]
            var healthy = EscPosStatusParser.ParseVkp80FullStatus(new byte[] { 0x10, 0x0F, 0x00, 0x00, 0x00, 0x00 });
            Assert.True(healthy.IsReady);
            Assert.False(healthy.IsCoverOpen);
            Assert.False(healthy.IsPaperNearEnd);
            Assert.False(healthy.IsPaperOut);
            Assert.Equal(false, healthy.IsTicketInPresenter);

            var status = EscPosStatusParser.ParseVkp80FullStatus(new byte[] { 0x10, 0x0F, 0x24, 0x00, 0x00, 0x00 });
            Assert.True(status.IsReady);
            Assert.True(status.IsPaperNearEnd);
            Assert.False(status.IsPaperOut);
            Assert.Equal(true, status.IsTicketInPresenter);

            var fault = EscPosStatusParser.ParseVkp80FullStatus(new byte[] { 0x10, 0x0F, 0x01, 0x01, 0x00, 0x01 });
            Assert.False(fault.IsReady);
            Assert.True(fault.IsPaperOut);
            Assert.True(fault.IsCoverOpen);
            Assert.True(fault.HasCutterError);

            Assert.Throws<ArgumentException>(() => EscPosStatusParser.ParseVkp80FullStatus(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }));
            Assert.Throws<ArgumentException>(() => EscPosStatusParser.ParseVkp80FullStatus(new byte[] { 0x10, 0x0F, 0x00, 0x00 }));
        }

        [Fact]
        public async Task EscPosPrinterClient_OverByteTransport_PrintsAndQueriesVkp80Status()
        {
            var transport = new FakeByteTransport();
            transport.OnWrite = (chunk, t) =>
            {
                if (chunk.Length == 3 && chunk[0] == 0x10 && chunk[1] == 0x04)
                {
                    switch (chunk[2])
                    {
                        case 1: t.EnqueueBytes(0x12); break;
                        case 2: t.EnqueueBytes(0x12); break;
                        case 3: t.EnqueueBytes(0x12); break;
                        case 4: t.EnqueueBytes(0x1E); break; // paper near-end
                        case 20: t.EnqueueBytes(0xFF, 0x10, 0x0F, 0x24, 0x00, 0x00, 0x00); break; // stray byte + 6-byte packet
                    }
                }
            };

            var options = new EscPosPrinterOptions
            {
                StatusReadTimeout = TimeSpan.FromMilliseconds(200),
                QueryVkp80PresenterStatus = true
            };

            await using var printer = new EscPosPrinterClient(transport, options);
            await printer.OpenAsync();

            var receipt = new EscPosReceiptBuilder().Initialize().Line("TEST").Cut().Build();
            await printer.PrintAsync(receipt);

            var status = await printer.GetStatusAsync();
            Assert.True(status.IsReady);
            Assert.True(status.IsPaperNearEnd);
            Assert.False(status.IsPaperOut);
            Assert.Equal(true, status.IsTicketInPresenter);
            Assert.Equal(receipt, transport.WrittenChunks[0]);
        }

        [Fact]
        public async Task EscPosPrinterClient_OverSerialTransport_WorksViaAdapter()
        {
            var serial = new FakeSerialTransport();
            serial.OnWrite = (chunk, t) =>
            {
                if (chunk.Length == 3 && chunk[0] == 0x10 && chunk[1] == 0x04)
                {
                    t.EnqueueBytes(0x12);
                }
            };

            var settings = new KioskHardware.Abstractions.SerialPortSettings("COM_PRINTER");
            await using var printer = new EscPosPrinterClient(serial, settings);
            await printer.OpenAsync();

            var status = await printer.GetStatusAsync();
            Assert.True(status.IsReady);
            Assert.True(serial.IsOpen);
        }

        [Fact]
        public async Task EscPosPrinterClient_ConcurrentPrintAndStatus_AreSerialized()
        {
            var transport = new FakeByteTransport();
            transport.OnWrite = (chunk, t) =>
            {
                if (chunk.Length == 3 && chunk[0] == 0x10 && chunk[1] == 0x04)
                {
                    t.EnqueueBytes(0x12);
                }
            };

            await using var printer = new EscPosPrinterClient(transport);
            await printer.OpenAsync();

            var receipt = new EscPosReceiptBuilder().Initialize().Line("PARALLEL").Cut().Build();
            var printTask = printer.PrintAsync(receipt);
            var statusTask = printer.GetStatusAsync();
            await Task.WhenAll(printTask, statusTask);

            var status = await statusTask;
            Assert.True(status.IsReady);
            Assert.Contains(transport.WrittenChunks, c => c.Length == receipt.Length);
        }
    }
}
