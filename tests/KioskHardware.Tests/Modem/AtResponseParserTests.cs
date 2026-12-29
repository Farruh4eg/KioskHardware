using KioskHardware.Modem;
using Xunit;

namespace KioskHardware.Tests.Modem
{
    public sealed class AtResponseParserTests
    {
        [Fact]
        public void TryFindTerminalLine_RecognizesOkErrorCmeAndCms()
        {
            Assert.True(AtResponseParser.TryFindTerminalLine("AT\r\nOK\r\n", out var ok, out var err, out var term));
            Assert.True(ok);
            Assert.Null(err);
            Assert.Equal("OK", term);

            Assert.True(AtResponseParser.TryFindTerminalLine("AT+XYZ\r\nERROR\r\n", out ok, out err, out term));
            Assert.False(ok);
            Assert.Equal("ERROR", err);

            Assert.True(AtResponseParser.TryFindTerminalLine("\r\n+CME ERROR: 10\r\n", out ok, out err, out term));
            Assert.False(ok);
            Assert.Equal("+CME ERROR: 10", err);

            Assert.True(AtResponseParser.TryFindTerminalLine("\r\n+CMS ERROR: 500\r\n", out ok, out err, out term));
            Assert.False(ok);
            Assert.Equal("+CMS ERROR: 500", err);

            Assert.False(AtResponseParser.TryFindTerminalLine("AT+COPS?\r\n+COPS: 0", out _, out _, out _));
        }

        [Fact]
        public void ExtractContentLines_StripsEchoAndTerminalLine()
        {
            var lines = AtResponseParser.ExtractContentLines("AT+CGMM\r\nMODEL-X\r\n\r\nOK\r\n", "AT+CGMM");
            Assert.Single(lines);
            Assert.Equal("MODEL-X", lines[0]);
        }

        [Theory]
        [InlineData("+CSQ: 20,0\r\nOK\r\n", true, -73, 65)]
        [InlineData("+CSQ: 0,99\r\nOK\r\n", true, -113, 0)]
        [InlineData("+CSQ: 31,0\r\nOK\r\n", true, -51, 100)]
        [InlineData("+CSQ: 99,99\r\nOK\r\n", false, null, null)]
        public void ParseSignalQuality_ComputesDbmAndPercent(string raw, bool expectedKnown, int? expectedDbm, int? expectedPercent)
        {
            var signal = AtResponseParser.ParseSignalQuality(raw);
            Assert.NotNull(signal);
            Assert.Equal(expectedKnown, signal!.IsKnown);
            Assert.Equal(expectedDbm, signal.RssiDbm);
            Assert.Equal(expectedPercent, signal.Percent);
        }

        [Fact]
        public void ParseUssd_HandlesAsciiAndUcs2Hex()
        {
            var ascii = AtResponseParser.ParseUssd("OK\r\n+CUSD: 0,\"Balance: 42.50\",15\r\n");
            Assert.True(ascii.Success);
            Assert.Equal(0, ascii.Status);
            Assert.Equal("Balance: 42.50", ascii.Text);
            Assert.Equal(15, ascii.DataCodingScheme);

            // UCS-2BE hex for "Hi" (0048 0069)
            var ucs2 = AtResponseParser.ParseUssd("+CUSD: 0,\"00480069\",72\r\n");
            Assert.True(ucs2.Success);
            Assert.Equal("Hi", ucs2.Text);
            Assert.Equal(72, ucs2.DataCodingScheme);
        }

        [Fact]
        public void ParseDhcpInfo_SupportsLittleEndianHexAndDottedQuad()
        {
            // 0x0A00A8C0 in little-endian => 192.168.0.10
            var hex = AtResponseParser.ParseDhcpInfo("^DHCP: 0A00A8C0,00FFFFFF,0100A8C0,0100A8C0,08080808,04040808\r\nOK\r\n");
            Assert.True(hex.Success);
            Assert.Equal("192.168.0.10", hex.IpAddress);
            Assert.Equal("255.255.255.0", hex.SubnetMask);
            Assert.Equal("192.168.0.1", hex.Gateway);
            Assert.Equal("8.8.8.8", hex.PrimaryDns);
            Assert.Equal("8.8.4.4", hex.SecondaryDns);

            var dotted = AtResponseParser.ParseDhcpInfo("^DHCP: 10.0.0.5,255.255.255.0,10.0.0.1,10.0.0.1,1.1.1.1,9.9.9.9\r\nOK\r\n");
            Assert.True(dotted.Success);
            Assert.Equal("10.0.0.5", dotted.IpAddress);
            Assert.Equal("10.0.0.1", dotted.Gateway);
        }

        [Fact]
        public void TryFindTerminalLine_IgnoresUnterminatedFragmentEndingWithOk()
        {
            Assert.False(AtResponseParser.TryFindTerminalLine("OK", out _, out _, out _));
            Assert.False(AtResponseParser.TryFindTerminalLine("AT+CGMM\r\nOK", out _, out _, out _));
            Assert.True(AtResponseParser.TryFindTerminalLine("AT+CGMM\r\nOK-MODEM\r\nOK\r\n", out var ok, out _, out var term));
            Assert.True(ok);
            Assert.Equal("OK", term);
        }

        [Fact]
        public void ParseUssd_MalformedOrOddHexUcs2_DoesNotThrowFormatException()
        {
            var badHex = AtResponseParser.ParseUssd("+CUSD: 0,\"0048ZZ\",72\r\n");
            Assert.True(badHex.Success);
            Assert.Equal("0048ZZ", badHex.Text);

            var oddHex = AtResponseParser.ParseUssd("+CUSD: 0,\"123\",72\r\n");
            Assert.True(oddHex.Success);
            Assert.Equal("123", oddHex.Text);
        }

        [Fact]
        public void FilterAndOrderCandidatePorts_LinuxCaseSensitive_WindowsCaseInsensitive()
        {
            var filtered = AtResponseParser.FilterAndOrderCandidatePorts(
                new[] { "/dev/ttyUSB0", "/dev/ttyusb0", "COM3", "com4" },
                new[] { "/dev/ttyusb0", "com3" });

            Assert.Equal(new[] { "/dev/ttyUSB0", "com4" }, filtered);
        }
    }
}
