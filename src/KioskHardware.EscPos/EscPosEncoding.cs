using System;
using System.Text;

namespace KioskHardware.EscPos
{
    /// <summary>
    /// Dependency-free text encoder for common ESC/POS single-byte code pages (including Cyrillic CP866 and CP1251)
    /// and UTF-8. Works consistently on netstandard2.0 without requiring System.Text.Encoding.CodePages.
    /// </summary>
    public static class EscPosEncoding
    {
        public static byte[] Encode(string text, EscPosCodePage codePage)
        {
            if (string.IsNullOrEmpty(text))
                return Array.Empty<byte>();

            switch (codePage)
            {
                case EscPosCodePage.Utf8:
                    return Encoding.UTF8.GetBytes(text);

                case EscPosCodePage.Pc866:
                    return EncodeSingleByte(text, MapPc866);

                case EscPosCodePage.Wpc1251:
                    return EncodeSingleByte(text, MapWpc1251);

                case EscPosCodePage.Wpc1252:
                    return EncodeSingleByte(text, MapWpc1252);

                case EscPosCodePage.Pc437:
                case EscPosCodePage.Pc850:
                default:
                    return EncodeSingleByte(text, MapAsciiFallback);
            }
        }

        private static byte[] EncodeSingleByte(string text, Func<char, byte> mapper)
        {
            var result = new byte[text.Length];
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                result[i] = c < 0x80 ? (byte)c : mapper(c);
            }

            return result;
        }

        private static byte MapPc866(char c)
        {
            // Cyrillic capital А..Я (U+0410..U+042F) -> 0x80..0x9F
            if (c >= '\u0410' && c <= '\u042F')
                return (byte)(0x80 + (c - '\u0410'));

            // Cyrillic small а..п (U+0430..U+043F) -> 0xA0..0xAF
            if (c >= '\u0430' && c <= '\u043F')
                return (byte)(0xA0 + (c - '\u0430'));

            // Cyrillic small р..я (U+0440..U+044F) -> 0xE0..0xEF
            if (c >= '\u0440' && c <= '\u044F')
                return (byte)(0xE0 + (c - '\u0440'));

            return c switch
            {
                '\u0401' => 0xF0, // Ё
                '\u0451' => 0xF1, // ё
                '\u0404' => 0xF2, // Є
                '\u0454' => 0xF3, // є
                '\u0407' => 0xF4, // Ї
                '\u0457' => 0xF5, // ї
                '\u040E' => 0xF6, // Ў
                '\u045E' => 0xF7, // ў
                '\u00B0' => 0xF8, // °
                '\u2116' => 0xFC, // №
                '\u00A0' => 0xFF, // NBSP
                '\u2013' => (byte)'-', // –
                '\u2014' => (byte)'-', // —
                '\u00AB' => (byte)'"', // «
                '\u00BB' => (byte)'"', // »
                '\u2500' => 0xC4, // ─
                '\u2502' => 0xB3, // │
                _ => (byte)'?'
            };
        }

        private static byte MapWpc1251(char c)
        {
            // Cyrillic А..я (U+0410..U+044F) -> 0xC0..0xFF
            if (c >= '\u0410' && c <= '\u044F')
                return (byte)(0xC0 + (c - '\u0410'));

            return c switch
            {
                '\u0401' => 0xA8, // Ё
                '\u0451' => 0xB8, // ё
                '\u0404' => 0xAA, // Є
                '\u0454' => 0xBA, // є
                '\u0406' => 0xB2, // І
                '\u0456' => 0xB3, // і
                '\u0407' => 0xAF, // Ї
                '\u0457' => 0xBF, // ї
                '\u040E' => 0xA1, // Ў
                '\u045E' => 0xA2, // ў
                '\u2116' => 0xB9, // №
                '\u00AB' => 0xAB, // «
                '\u00BB' => 0xBB, // »
                '\u00A0' => 0xA0, // NBSP
                '\u2013' => 0x96, // –
                '\u2014' => 0x97, // —
                '\u00B0' => 0xB0, // °
                '\u00A9' => 0xA9, // ©
                '\u00AE' => 0xAE, // ®
                _ => (byte)'?'
            };
        }

        private static byte MapWpc1252(char c)
        {
            if (c >= 0xA0 && c <= 0xFF)
                return (byte)c;

            return c switch
            {
                '\u20AC' => 0x80, // €
                '\u2013' => 0x96, // –
                '\u2014' => 0x97, // —
                _ => (byte)'?'
            };
        }

        private static byte MapAsciiFallback(char c)
            => c == '\u00A0' ? (byte)' ' : (byte)'?';
    }
}
