using System;
using System.Collections.Generic;

namespace KioskHardware.CashCode
{
    public static class CcNetFrame
    {
        public const byte Sync = 0x02;
        public const byte DefaultAddress = 0x03;
        public const ushort Polynomial = 0x8408;
        public const int MinFrameLength = 6;
        public const int MaxFrameLength = 1024;

        public static ushort ComputeCrc16(ReadOnlySpan<byte> data)
        {
            ushort crc = 0;

            for (var i = 0; i < data.Length; i++)
            {
                var tmp = crc ^ data[i];
                for (var bit = 0; bit < 8; bit++)
                {
                    if ((tmp & 0x0001) != 0)
                    {
                        tmp >>= 1;
                        tmp ^= Polynomial;
                    }
                    else
                    {
                        tmp >>= 1;
                    }
                }

                crc = (ushort)tmp;
            }

            return crc;
        }

        public static bool VerifyCrc(ReadOnlySpan<byte> frame)
        {
            if (frame.Length < MinFrameLength)
                return false;

            var expected = ComputeCrc16(frame.Slice(0, frame.Length - 2));
            var actual = (ushort)(frame[frame.Length - 2] | (frame[frame.Length - 1] << 8));
            return expected == actual;
        }

        public static byte[] BuildCommand(
            CcNetCommand command,
            ReadOnlySpan<byte> data = default,
            byte address = DefaultAddress)
        {
            var totalLength = data.Length + MinFrameLength;
            if (totalLength > 250)
                throw new ArgumentException($"CCNet standard frame length {totalLength} exceeds 250 bytes.", nameof(data));

            var frame = new byte[totalLength];
            frame[0] = Sync;
            frame[1] = address;
            frame[2] = (byte)totalLength;
            frame[3] = (byte)command;

            if (!data.IsEmpty)
            {
                data.CopyTo(frame.AsSpan(4, data.Length));
            }

            var crc = ComputeCrc16(frame.AsSpan(0, totalLength - 2));
            frame[totalLength - 2] = (byte)(crc & 0xFF);
            frame[totalLength - 1] = (byte)((crc >> 8) & 0xFF);
            return frame;
        }

        public static byte[] BuildAck(byte address = DefaultAddress)
            => BuildCommand(CcNetCommand.Ack, ReadOnlySpan<byte>.Empty, address);

        public static byte[] BuildNak(byte address = DefaultAddress)
            => BuildCommand(CcNetCommand.Nak, ReadOnlySpan<byte>.Empty, address);

        /// <summary>
        /// Scans <paramref name="buffer"/> for the next complete CCNet frame starting with SYNC (0x02)
        /// and optionally matching <paramref name="expectedAddress"/>.
        /// Supports standard and extended (length byte == 0) frames. Removes leading noise and consumed bytes.
        /// </summary>
        public static bool TryExtractFrame(List<byte> buffer, out byte[]? frame, byte? expectedAddress = null)
        {
            if (buffer == null)
                throw new ArgumentNullException(nameof(buffer));

            frame = null;

            while (buffer.Count > 0)
            {
                var start = buffer.IndexOf(Sync);
                if (start < 0)
                {
                    buffer.Clear();
                    return false;
                }

                if (start > 0)
                {
                    buffer.RemoveRange(0, start);
                }

                if (buffer.Count < 2)
                    return false;

                if (expectedAddress.HasValue && buffer[1] != expectedAddress.Value)
                {
                    buffer.RemoveAt(0);
                    continue;
                }

                if (buffer.Count < 3)
                    return false;

                int length = buffer[2];
                if (length == 0)
                {
                    // Extended CCNet frame: length is encoded as big-endian uint16 at offsets 4..5
                    if (buffer.Count < 6)
                        return false;

                    length = (buffer[4] << 8) | buffer[5];
                }

                if (length < MinFrameLength || length > MaxFrameLength)
                {
                    buffer.RemoveAt(0);
                    continue;
                }

                if (buffer.Count < length)
                    return false;

                frame = new byte[length];
                buffer.CopyTo(0, frame, 0, length);
                buffer.RemoveRange(0, length);
                return true;
            }

            return false;
        }
    }
}
