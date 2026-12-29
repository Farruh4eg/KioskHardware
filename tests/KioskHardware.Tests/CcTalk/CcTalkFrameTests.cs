using KioskHardware.CcTalk;
using Xunit;

namespace KioskHardware.Tests.CcTalk
{
    public sealed class CcTalkFrameTests
    {
        [Fact]
        public void BuildAndVerifyChecksum_SimplePoll_MatchesSpec()
        {
            var frame = CcTalkFrame.Build(
                CcTalkFrame.DefaultDeviceAddress,
                CcTalkFrame.DefaultHostAddress,
                (byte)CcTalkCommand.SimplePoll);

            Assert.Equal(5, frame.Length);
            Assert.True(CcTalkFrame.VerifyChecksum(frame));
            Assert.True(CcTalkFrame.TryParse(frame, out var message));
            Assert.NotNull(message);
            Assert.Equal(CcTalkFrame.DefaultDeviceAddress, message!.Destination);
            Assert.Equal(CcTalkFrame.DefaultHostAddress, message.Source);
            Assert.Equal((byte)CcTalkCommand.SimplePoll, message.Header);
            Assert.Empty(message.Data);
        }

        [Fact]
        public void ComputeChecksum_WhenSumIsMultipleOf256_ReturnsZero()
        {
            // 0x80 + 0x00 + 0x40 + 0x40 = 256 -> checksum must be 0
            var bytes = new byte[] { 0x80, 0x00, 0x40, 0x40 };
            var checksum = CcTalkFrame.ComputeChecksum(bytes);
            Assert.Equal(0, checksum);
            Assert.True(CcTalkFrame.VerifyChecksum(new byte[] { 0x80, 0x00, 0x40, 0x40, 0x00 }));
        }

        [Fact]
        public void IsAck_ValidatesStandardAckFrame()
        {
            var ack = CcTalkFrame.Build(
                CcTalkFrame.DefaultHostAddress,
                CcTalkFrame.DefaultDeviceAddress,
                0x00);

            Assert.Equal(new byte[] { 1, 0, 2, 0, 253 }, ack);
            Assert.True(CcTalkFrame.IsAck(ack));
            Assert.False(CcTalkFrame.IsAck(new byte[] { 1, 0, 2, 1, 252 }));
        }

        [Fact]
        public void StripTxEcho_RemovesMatchingPrefixAndLeavesNonEchoUntouched()
        {
            var tx = CcTalkFrame.Build(2, 1, (byte)CcTalkCommand.SimplePoll);
            var rx = CcTalkFrame.Build(1, 2, 0x00);
            var combined = new byte[tx.Length + rx.Length];
            tx.CopyTo(combined, 0);
            rx.CopyTo(combined, tx.Length);

            Assert.Equal(rx, CcTalkFrame.StripTxEcho(combined, tx));
            Assert.Equal(rx, CcTalkFrame.StripTxEcho(rx, tx));
        }

        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(5, 5, 0)]
        [InlineData(5, 7, 2)]
        [InlineData(255, 1, 1)]
        [InlineData(254, 2, 3)]
        [InlineData(10, 0, 0)]
        public void CalculateNewEventCount_HandlesNormalWraparoundAndReset(byte previous, byte current, int expected)
        {
            Assert.Equal(expected, CcTalkFrame.CalculateNewEventCount(previous, current));
        }
    }
}
