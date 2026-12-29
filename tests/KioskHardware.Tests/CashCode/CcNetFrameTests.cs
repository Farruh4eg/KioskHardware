using System.Collections.Generic;
using KioskHardware.CashCode;
using Xunit;

namespace KioskHardware.Tests.CashCode
{
    public sealed class CcNetFrameTests
    {
        [Fact]
        public void BuildCommandAndVerifyCrc_ValidAndCorrupted()
        {
            var poll = CcNetFrame.BuildCommand(CcNetCommand.Poll);
            Assert.Equal(6, poll.Length);
            Assert.Equal(CcNetFrame.Sync, poll[0]);
            Assert.Equal(CcNetFrame.DefaultAddress, poll[1]);
            Assert.Equal(6, poll[2]);
            Assert.Equal((byte)CcNetCommand.Poll, poll[3]);
            Assert.True(CcNetFrame.VerifyCrc(poll));

            var corrupted = (byte[])poll.Clone();
            corrupted[corrupted.Length - 1] ^= 0x01;
            Assert.False(CcNetFrame.VerifyCrc(corrupted));
        }

        [Fact]
        public void VerifyCrc_RejectsShortFrames()
        {
            Assert.False(CcNetFrame.VerifyCrc(new byte[] { 0x02, 0x03, 0x05, 0x00, 0x00 }));
        }

        [Fact]
        public void TryExtractFrame_HandlesLeadingNoiseAndConsecutiveFrames()
        {
            var frame1 = CcNetFrame.BuildCommand(CcNetCommand.Ack);
            var frame2 = CcNetFrame.BuildCommand(CcNetCommand.Poll);
            var buffer = new List<byte> { 0xAA, 0xBB, 0xCC };
            buffer.AddRange(frame1);
            buffer.AddRange(frame2);

            Assert.True(CcNetFrame.TryExtractFrame(buffer, out var extracted1));
            Assert.Equal(frame1, extracted1);

            Assert.True(CcNetFrame.TryExtractFrame(buffer, out var extracted2));
            Assert.Equal(frame2, extracted2);

            Assert.Empty(buffer);
            Assert.False(CcNetFrame.TryExtractFrame(buffer, out _));
        }

        [Fact]
        public void TryExtractFrame_HandlesPartialChunks()
        {
            var frame = CcNetFrame.BuildCommand(CcNetCommand.EnableBillTypes, new byte[] { 1, 2, 3, 4, 5, 6 });
            var buffer = new List<byte>();

            buffer.AddRange(frame[..4]);
            Assert.False(CcNetFrame.TryExtractFrame(buffer, out _));

            buffer.AddRange(frame[4..]);
            Assert.True(CcNetFrame.TryExtractFrame(buffer, out var extracted));
            Assert.Equal(frame, extracted);
        }

        [Fact]
        public void TryExtractFrame_SkipsWrongAddressAndCorruptExtendedLength()
        {
            var ack = CcNetFrame.BuildAck(address: 0x03);
            var buffer = new List<byte>
            {
                0x02, 0x99, 0xFA,                   // false SYNC with wrong address
                0x02, 0x03, 0x00, 0x33, 0xFF, 0xFF, // corrupted extended length > MaxFrameLength
                0x02, 0x03, 0x02, 0x33              // invalid length < MinFrameLength
            };
            buffer.AddRange(ack);

            Assert.True(CcNetFrame.TryExtractFrame(buffer, out var extracted, expectedAddress: 0x03));
            Assert.Equal(ack, extracted);
            Assert.Empty(buffer);
        }
    }
}
