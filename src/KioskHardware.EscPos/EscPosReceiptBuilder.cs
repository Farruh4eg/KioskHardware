using System;
using System.Collections.Generic;
using System.Text;

namespace KioskHardware.EscPos
{
    public sealed class EscPosReceiptBuilder
    {
        private readonly List<byte> _buffer = new List<byte>();
        private EscPosCodePage _codePage = EscPosCodePage.Pc437;

        public EscPosReceiptBuilder Initialize()
        {
            _buffer.Add(0x1B);
            _buffer.Add(0x40);
            _codePage = EscPosCodePage.Pc437;
            return this;
        }

        public EscPosReceiptBuilder SelectCodePage(EscPosCodePage codePage)
        {
            _codePage = codePage;
            if (codePage != EscPosCodePage.Utf8)
            {
                _buffer.Add(0x1B);
                _buffer.Add(0x74);
                _buffer.Add((byte)codePage);
            }

            return this;
        }

        public EscPosReceiptBuilder Align(EscPosAlignment alignment)
        {
            _buffer.Add(0x1B);
            _buffer.Add(0x61);
            _buffer.Add((byte)alignment);
            return this;
        }

        public EscPosReceiptBuilder Bold(bool enabled)
        {
            _buffer.Add(0x1B);
            _buffer.Add(0x45);
            _buffer.Add(enabled ? (byte)0x01 : (byte)0x00);
            return this;
        }

        public EscPosReceiptBuilder DoubleSize(bool enabled)
        {
            _buffer.Add(0x1D);
            _buffer.Add(0x21);
            _buffer.Add(enabled ? (byte)0x11 : (byte)0x00);
            return this;
        }

        public EscPosReceiptBuilder Text(string text)
        {
            if (!string.IsNullOrEmpty(text))
            {
                var bytes = EscPosEncoding.Encode(text, _codePage);
                _buffer.AddRange(bytes);
            }

            return this;
        }

        public EscPosReceiptBuilder Line(string text = "")
        {
            Text(text);
            _buffer.Add(0x0A);
            return this;
        }

        public EscPosReceiptBuilder Feed(byte lines = 1)
        {
            _buffer.Add(0x1B);
            _buffer.Add(0x64);
            _buffer.Add(lines);
            return this;
        }

        public EscPosReceiptBuilder QrCode(
            string data,
            byte moduleSize = 6,
            EscPosQrErrorCorrection ecLevel = EscPosQrErrorCorrection.Medium)
        {
            if (string.IsNullOrEmpty(data))
                throw new ArgumentException("QR code data must not be null or empty.", nameof(data));
            if (moduleSize < 1 || moduleSize > 16)
                throw new ArgumentOutOfRangeException(nameof(moduleSize), moduleSize, "QR module size must be between 1 and 16.");

            var payload = Encoding.UTF8.GetBytes(data);
            if (payload.Length > 7089)
                throw new ArgumentException($"QR code UTF-8 payload ({payload.Length} bytes) exceeds ESC/POS maximum of 7089 bytes.", nameof(data));

            var storeLen = payload.Length + 3;

            // Function 165: Select Model 2
            _buffer.AddRange(new byte[] { 0x1D, 0x28, 0x6B, 0x04, 0x00, 0x31, 0x41, 0x32, 0x00 });

            // Function 167: Set module size
            _buffer.AddRange(new byte[] { 0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x43, moduleSize });

            // Function 169: Set error correction level
            _buffer.AddRange(new byte[] { 0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x45, (byte)ecLevel });

            // Function 180: Store data in symbol storage area
            _buffer.Add(0x1D);
            _buffer.Add(0x28);
            _buffer.Add(0x6B);
            _buffer.Add((byte)(storeLen & 0xFF));
            _buffer.Add((byte)((storeLen >> 8) & 0xFF));
            _buffer.Add(0x31);
            _buffer.Add(0x50);
            _buffer.Add(0x30);
            _buffer.AddRange(payload);

            // Function 181: Print symbol
            _buffer.AddRange(new byte[] { 0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x51, 0x30 });

            return this;
        }

        public EscPosReceiptBuilder Cut(EscPosCutMode mode = EscPosCutMode.Full, byte feedLines = 0)
        {
            _buffer.Add(0x1D);
            _buffer.Add(0x56);

            if (feedLines == 0)
            {
                _buffer.Add(mode == EscPosCutMode.Partial ? (byte)0x01 : (byte)0x00);
            }
            else
            {
                _buffer.Add(mode == EscPosCutMode.Partial ? (byte)0x42 : (byte)0x41);
                _buffer.Add(feedLines);
            }

            return this;
        }

        /// <summary>
        /// Custom VKP80II presenter command: eject printed ticket by <paramref name="steps"/> steps (GS e 3 n).
        /// </summary>
        public EscPosReceiptBuilder Vkp80PresenterEject(byte steps = 5)
        {
            _buffer.Add(0x1D);
            _buffer.Add(0x65);
            _buffer.Add(0x03);
            _buffer.Add(steps);
            return this;
        }

        /// <summary>
        /// Custom VKP80II presenter command: retract uncollected ticket (GS e 2).
        /// </summary>
        public EscPosReceiptBuilder Vkp80PresenterRetract()
        {
            _buffer.Add(0x1D);
            _buffer.Add(0x65);
            _buffer.Add(0x02);
            return this;
        }

        public EscPosReceiptBuilder Raw(ReadOnlySpan<byte> bytes)
        {
            for (var i = 0; i < bytes.Length; i++)
            {
                _buffer.Add(bytes[i]);
            }

            return this;
        }

        public byte[] Build() => _buffer.ToArray();
    }
}
