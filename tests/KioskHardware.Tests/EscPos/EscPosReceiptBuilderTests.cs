using KioskHardware.EscPos;
using Xunit;

namespace KioskHardware.Tests.EscPos
{
    public sealed class EscPosReceiptBuilderTests
    {
        [Fact]
        public void Builder_ProducesExpectedFormattingAndCp866CyrillicBytes()
        {
            var bytes = new EscPosReceiptBuilder()
                .Initialize()
                .SelectCodePage(EscPosCodePage.Pc866)
                .Align(EscPosAlignment.Center)
                .Bold(true)
                .DoubleSize(true)
                .Text("Ая")
                .Bold(false)
                .DoubleSize(false)
                .Feed(2)
                .Cut(EscPosCutMode.Partial)
                .Build();

            Assert.Equal(new byte[]
            {
                0x1B, 0x40,       // ESC 0x40 (Initialize)
                0x1B, 0x74, 17,   // ESC t 17 (PC866)
                0x1B, 0x61, 0x01, // ESC a 1 (Center)
                0x1B, 0x45, 0x01, // ESC E 1 (Bold on)
                0x1D, 0x21, 0x11, // GS ! 0x11 (Double size)
                0x80, 0xEF,       // CP866 "Ая"
                0x1B, 0x45, 0x00, // ESC E 0 (Bold off)
                0x1D, 0x21, 0x00, // GS ! 0x00 (Normal size)
                0x1B, 0x64, 0x02, // ESC d 2
                0x1D, 0x56, 0x01  // GS V 1 (Partial cut)
            }, bytes);
        }

        [Fact]
        public void Builder_Cp1251EncodesCyrillicCorrectly()
        {
            var bytes = new EscPosReceiptBuilder()
                .SelectCodePage(EscPosCodePage.Wpc1251)
                .Text("АЯаяЁё")
                .Build();

            Assert.Equal(new byte[]
            {
                0x1B, 0x74, 73,
                0xC0, 0xDF, 0xE0, 0xFF, 0xA8, 0xB8
            }, bytes);
        }

        [Fact]
        public void Builder_QrCodeAndCutWithFeed_EmitsExpectedGsSequences()
        {
            var bytes = new EscPosReceiptBuilder()
                .QrCode("AB", moduleSize: 5, EscPosQrErrorCorrection.High)
                .Cut(EscPosCutMode.Full, feedLines: 4)
                .Build();

            Assert.Equal(new byte[]
            {
                0x1D, 0x28, 0x6B, 0x04, 0x00, 0x31, 0x41, 0x32, 0x00,
                0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x43, 0x05,
                0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x45, 0x33,
                0x1D, 0x28, 0x6B, 0x05, 0x00, 0x31, 0x50, 0x30, (byte)'A', (byte)'B',
                0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x51, 0x30,
                0x1D, 0x56, 0x41, 0x04
            }, bytes);
        }

        [Fact]
        public void Builder_Vkp80PresenterCommands_EmitExpectedBytes()
        {
            var bytes = new EscPosReceiptBuilder()
                .Vkp80PresenterEject(steps: 6)
                .Vkp80PresenterRetract()
                .Build();

            Assert.Equal(new byte[]
            {
                0x1D, 0x65, 0x03, 0x06,
                0x1D, 0x65, 0x02
            }, bytes);
        }

        [Fact]
        public void Builder_FullCyrillicReceipt_EncodesWithoutCodePagesProvider()
        {
            var text = "ЧЕК ОПЛАТЫ №123 — ИТОГО: Ёлка 100°";
            var cp866 = EscPosEncoding.Encode(text, EscPosCodePage.Pc866);
            var cp1251 = EscPosEncoding.Encode(text, EscPosCodePage.Wpc1251);

            Assert.Equal(text.Length, cp866.Length);
            Assert.Equal(text.Length, cp1251.Length);
            Assert.DoesNotContain((byte)'?', cp866);
            Assert.DoesNotContain((byte)'?', cp1251);
        }

        [Fact]
        public void Builder_MultiByteUtf8QrCodeOver252Bytes_EncodesStoreLengthCorrectly()
        {
            // 140 Cyrillic chars => 280 UTF-8 bytes => storeLen = 283 (0x011B => pL=0x1B, pH=0x01)
            var data = new string('Я', 140);
            var bytes = new EscPosReceiptBuilder().QrCode(data).Build();

            // Offset 25 (9 + 8 + 8): Function 180 header = 1D 28 6B pL pH 31 50 30
            Assert.Equal(0x1D, bytes[25]);
            Assert.Equal(0x28, bytes[26]);
            Assert.Equal(0x6B, bytes[27]);
            Assert.Equal(0x1B, bytes[28]);
            Assert.Equal(0x01, bytes[29]);
            Assert.Equal(0x31, bytes[30]);
            Assert.Equal(0x50, bytes[31]);
            Assert.Equal(0x30, bytes[32]);
        }

        [Fact]
        public void Builder_QrCodeExceedingMaxPayload_ThrowsArgumentException()
        {
            var tooLong = new string('A', 7090);
            Assert.Throws<System.ArgumentException>(() => new EscPosReceiptBuilder().QrCode(tooLong));
        }
    }
}
