using System;

namespace KioskHardware.CcTalk
{
    public static class CcTalkFrame
    {
        public const byte DefaultHostAddress = 0x01;
        public const byte DefaultDeviceAddress = 0x02;
        public const int MinFrameLength = 5;

        /// <summary>
        /// Computes the ccTalk simple 8-bit checksum such that the sum of all frame bytes modulo 256 equals 0.
        /// </summary>
        public static byte ComputeChecksum(ReadOnlySpan<byte> frameWithoutChecksum)
        {
            var sum = 0;
            for (var i = 0; i < frameWithoutChecksum.Length; i++)
            {
                sum += frameWithoutChecksum[i];
            }

            return (byte)((256 - (sum % 256)) % 256);
        }

        public static bool VerifyChecksum(ReadOnlySpan<byte> frame)
        {
            if (frame.Length < MinFrameLength)
                return false;

            var sum = 0;
            for (var i = 0; i < frame.Length; i++)
            {
                sum += frame[i];
            }

            return (sum % 256) == 0;
        }

        public static byte[] Build(
            byte destination,
            byte source,
            byte header,
            ReadOnlySpan<byte> data = default)
        {
            if (data.Length > 252)
                throw new ArgumentException($"ccTalk payload length {data.Length} exceeds 252 bytes.", nameof(data));

            var frame = new byte[MinFrameLength + data.Length];
            frame[0] = destination;
            frame[1] = (byte)data.Length;
            frame[2] = source;
            frame[3] = header;

            if (!data.IsEmpty)
            {
                data.CopyTo(frame.AsSpan(4, data.Length));
            }

            frame[frame.Length - 1] = ComputeChecksum(frame.AsSpan(0, frame.Length - 1));
            return frame;
        }

        public static bool IsAck(
            ReadOnlySpan<byte> frame,
            byte expectedHostAddress = DefaultHostAddress,
            byte expectedDeviceAddress = DefaultDeviceAddress)
        {
            return frame.Length == MinFrameLength &&
                   frame[0] == expectedHostAddress &&
                   frame[1] == 0x00 &&
                   frame[2] == expectedDeviceAddress &&
                   frame[3] == 0x00 &&
                   VerifyChecksum(frame);
        }

        public static bool TryParse(ReadOnlySpan<byte> raw, out CcTalkMessage? message)
        {
            message = null;
            if (raw.Length < MinFrameLength)
                return false;

            var expectedLength = MinFrameLength + raw[1];
            if (raw.Length != expectedLength)
                return false;

            if (!VerifyChecksum(raw))
                return false;

            var data = raw.Length > MinFrameLength
                ? raw.Slice(4, raw[1]).ToArray()
                : Array.Empty<byte>();

            message = new CcTalkMessage(raw[0], raw[2], raw[3], data, raw.ToArray());
            return true;
        }

        /// <summary>
        /// Strips the single-wire bus TX echo prefix if <paramref name="received"/> begins with <paramref name="transmitted"/>.
        /// </summary>
        public static byte[] StripTxEcho(ReadOnlySpan<byte> received, ReadOnlySpan<byte> transmitted)
        {
            if (transmitted.Length > 0 && received.Length >= transmitted.Length)
            {
                var matches = true;
                for (var i = 0; i < transmitted.Length; i++)
                {
                    if (received[i] != transmitted[i])
                    {
                        matches = false;
                        break;
                    }
                }

                if (matches)
                {
                    return received.Slice(transmitted.Length).ToArray();
                }
            }

            return received.ToArray();
        }

        /// <summary>
        /// Computes how many new buffered events occurred between two ccTalk event counters.
        /// Handles the standard 255 -> 1 wraparound and treats 0 as a counter reset.
        /// </summary>
        public static int CalculateNewEventCount(byte previousCounter, byte currentCounter)
        {
            if (currentCounter == 0)
                return 0;

            return currentCounter >= previousCounter
                ? currentCounter - previousCounter
                : (255 - previousCounter) + currentCounter;
        }
    }
}
