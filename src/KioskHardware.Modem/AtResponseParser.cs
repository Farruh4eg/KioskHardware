using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace KioskHardware.Modem
{
    public static class AtResponseParser
    {
        private static readonly Regex CsqRegex = new Regex("\\+CSQ:\\s*(\\d+)\\s*,\\s*(\\d+)", RegexOptions.IgnoreCase);
        private static readonly Regex CregRegex = new Regex("\\+C(?:G)?REG:\\s*(\\d+)\\s*,\\s*(\\d+)", RegexOptions.IgnoreCase);
        private static readonly Regex CopsRegex = new Regex("\\+COPS:\\s*(\\d+)(?:\\s*,\\s*(\\d+)\\s*,\\s*\"([^\"]*)\"(?:\\s*,\\s*(\\d+))?)?", RegexOptions.IgnoreCase);
        private static readonly Regex CusdRegex = new Regex("\\+CUSD:\\s*(\\d+)(?:\\s*,\\s*\"([^\"]*)\"(?:\\s*,\\s*(\\d+))?)?", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        private static readonly Regex SimSwitchRegex = new Regex("\\^SIMSWITCH:\\s*(\\d+)", RegexOptions.IgnoreCase);
        private static readonly Regex DhcpRegex = new Regex("\\^DHCP:\\s*(.+)", RegexOptions.IgnoreCase);
        private static readonly Regex NdisConnectedRegex = new Regex("\\^NDISSTAT(?:QRY)?\\s*:\\s*1(?:\\s*,|\\s|$)", RegexOptions.IgnoreCase);
        private static readonly Regex NdisDisconnectedRegex = new Regex("\\^NDISSTAT(?:QRY)?\\s*:\\s*0(?:\\s*,|\\s|$)", RegexOptions.IgnoreCase);
        private static readonly Regex DigitsRegex = new Regex("\\b(\\d{10,22})\\b");
        private static readonly Regex IccidRegex = new Regex("\\b(\\d{18,22}[A-Fa-f]?)\\b");

        public static bool TryFindTerminalLine(
            string accumulated,
            out bool isSuccess,
            out string? errorMessage,
            out string? terminalLine)
        {
            isSuccess = false;
            errorMessage = null;
            terminalLine = null;

            if (string.IsNullOrEmpty(accumulated))
                return false;

            var lines = GetCompleteLines(accumulated);
            for (var i = lines.Length - 1; i >= 0; i--)
            {
                var line = lines[i].Trim();
                if (line.Length == 0)
                    continue;

                if (string.Equals(line, "OK", StringComparison.Ordinal))
                {
                    isSuccess = true;
                    terminalLine = line;
                    return true;
                }

                if (string.Equals(line, "ERROR", StringComparison.Ordinal) ||
                    string.Equals(line, "NO CARRIER", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(line, "COMMAND NOT SUPPORT", StringComparison.OrdinalIgnoreCase))
                {
                    isSuccess = false;
                    errorMessage = line;
                    terminalLine = line;
                    return true;
                }

                if (line.StartsWith("+CME ERROR:", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("+CMS ERROR:", StringComparison.OrdinalIgnoreCase))
                {
                    isSuccess = false;
                    errorMessage = line;
                    terminalLine = line;
                    return true;
                }
            }

            return false;
        }

        public static bool HasCompleteUssdLine(string accumulated)
        {
            if (string.IsNullOrEmpty(accumulated))
                return false;

            var lines = GetCompleteLines(accumulated);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (line.StartsWith("+CUSD:", StringComparison.OrdinalIgnoreCase) && CusdRegex.IsMatch(line))
                    return true;
            }

            return false;
        }

        public static bool HasCompleteNdisLine(string accumulated)
        {
            if (string.IsNullOrEmpty(accumulated))
                return false;

            var lines = GetCompleteLines(accumulated);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (NdisConnectedRegex.IsMatch(line) || NdisDisconnectedRegex.IsMatch(line))
                    return true;
            }

            return false;
        }

        public static IReadOnlyList<string> FilterOutUnsolicitedLines(IReadOnlyList<string> lines)
        {
            if (lines == null || lines.Count == 0)
                return Array.Empty<string>();

            var filtered = new List<string>(lines.Count);
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                var trimmed = line.Trim();
                if (trimmed.StartsWith("+", StringComparison.Ordinal) ||
                    trimmed.StartsWith("^", StringComparison.Ordinal))
                {
                    continue;
                }

                filtered.Add(trimmed);
            }

            return filtered;
        }

        public static IReadOnlyList<string> ExtractContentLines(string raw, string? sentCommand)
        {
            if (string.IsNullOrEmpty(raw))
                return Array.Empty<string>();

            var normalizedCommand = sentCommand?.Trim();
            var result = new List<string>();
            var lines = SplitLines(raw);

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (line.Length == 0)
                    continue;

                if (!string.IsNullOrEmpty(normalizedCommand) &&
                    string.Equals(line, normalizedCommand, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.Equals(line, "OK", StringComparison.Ordinal) ||
                    string.Equals(line, "ERROR", StringComparison.Ordinal) ||
                    string.Equals(line, "NO CARRIER", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(line, "COMMAND NOT SUPPORT", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("+CME ERROR:", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("+CMS ERROR:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                result.Add(line);
            }

            return result;
        }

        public static SignalQuality? ParseSignalQuality(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var match = CsqRegex.Match(raw);
            if (!match.Success)
                return null;

            if (!int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rssi) ||
                !int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ber))
            {
                return null;
            }

            if (rssi == 99 || rssi < 0 || rssi > 31)
            {
                return new SignalQuality(rssi, ber, rssiDbm: null, percent: null, isKnown: false);
            }

            var dbm = -113 + (2 * rssi);
            var percent = (int)Math.Round((rssi / 31.0) * 100.0);
            return new SignalQuality(rssi, ber, dbm, percent, isKnown: true);
        }

        public static ModemRegistrationInfo? ParseRegistrationStatus(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var match = CregRegex.Match(raw);
            if (!match.Success)
                return null;

            if (!int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mode) ||
                !int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stat))
            {
                return null;
            }

            var status = stat >= 0 && stat <= 5
                ? (NetworkRegistrationStatus)stat
                : NetworkRegistrationStatus.Unknown;

            return new ModemRegistrationInfo(mode, status);
        }

        public static ModemOperatorInfo? ParseOperator(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var match = CopsRegex.Match(raw);
            if (!match.Success)
                return null;

            if (!int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mode))
                return null;

            var format = 0;
            if (match.Groups[2].Success)
            {
                int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out format);
            }

            var name = match.Groups[3].Success ? match.Groups[3].Value : string.Empty;
            int? act = null;
            if (match.Groups[4].Success &&
                int.TryParse(match.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedAct))
            {
                act = parsedAct;
            }

            return new ModemOperatorInfo(mode, format, name, act);
        }

        public static string? ParseImei(string raw) => ExtractDigits(raw, minLength: 14, maxLength: 17);

        public static string? ParseImsi(string raw) => ExtractDigits(raw, minLength: 14, maxLength: 16);

        public static string? ParseIccid(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var match = IccidRegex.Match(raw);
            return match.Success ? match.Groups[1].Value : null;
        }

        public static UssdResponse ParseUssd(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return new UssdResponse(false, -1, string.Empty, 0, raw ?? string.Empty);

            var match = CusdRegex.Match(raw);
            if (!match.Success)
                return new UssdResponse(false, -1, string.Empty, 0, raw);

            var status = 0;
            int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out status);

            var payload = match.Groups[2].Success ? match.Groups[2].Value : string.Empty;
            var dcs = 15;
            if (match.Groups[3].Success)
            {
                int.TryParse(match.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out dcs);
            }

            var decoded = payload;
            if (!string.IsNullOrEmpty(payload) && (dcs == 72 || LooksLikeUcs2Hex(payload)))
            {
                if (TryDecodeUcs2Hex(payload, out var ucs2Text))
                {
                    decoded = ucs2Text;
                }
            }

            return new UssdResponse(true, status, decoded, dcs, raw);
        }

        public static bool TryDecodeUcs2Hex(string hex, out string decoded)
        {
            decoded = string.Empty;
            if (string.IsNullOrEmpty(hex))
                return true;

            var cleaned = hex.Trim();
            if (cleaned.Length % 4 != 0)
                return false;

            var byteCount = cleaned.Length / 2;
            var bytes = new byte[byteCount];
            for (var i = 0; i < byteCount; i++)
            {
                var segment = cleaned.Substring(i * 2, 2);
                if (!byte.TryParse(segment, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
                {
                    return false;
                }
            }

            decoded = Encoding.BigEndianUnicode.GetString(bytes, 0, bytes.Length);
            return true;
        }

        public static int? ParseActiveSimSlot(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var match = SimSwitchRegex.Match(raw);
            if (!match.Success)
                return null;

            return int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var slot)
                ? (int?)slot
                : null;
        }

        public static bool IsNdisConnected(string raw)
            => !string.IsNullOrWhiteSpace(raw) && NdisConnectedRegex.IsMatch(raw);

        public static bool IsNdisDisconnected(string raw)
            => !string.IsNullOrWhiteSpace(raw) && NdisDisconnectedRegex.IsMatch(raw);

        public static ModemDhcpInfo ParseDhcpInfo(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return new ModemDhcpInfo(false, null, null, null, null, null, null, raw ?? string.Empty);

            var match = DhcpRegex.Match(raw);
            if (!match.Success)
                return new ModemDhcpInfo(false, null, null, null, null, null, null, raw);

            var parts = match.Groups[1].Value
                .Split(',')
                .Select(p => p.Trim())
                .ToArray();

            string? ParsePart(int index)
                => index < parts.Length ? ParseDhcpIpAddress(parts[index]) : null;

            var ip = ParsePart(0);
            var mask = ParsePart(1);
            var gateway = ParsePart(2);
            var server = ParsePart(3);
            var dns1 = ParsePart(4);
            var dns2 = ParsePart(5);

            return new ModemDhcpInfo(!string.IsNullOrEmpty(ip), ip, mask, gateway, server, dns1, dns2, raw);
        }

        public static bool IsCandidateModemPort(string? portName)
        {
            if (string.IsNullOrWhiteSpace(portName))
                return false;

            var trimmed = portName!.Trim();
            return trimmed.StartsWith("/dev/ttyUSB", StringComparison.Ordinal) ||
                   trimmed.StartsWith("/dev/ttyACM", StringComparison.Ordinal) ||
                   trimmed.StartsWith("COM", StringComparison.OrdinalIgnoreCase);
        }

        public static IReadOnlyList<string> FilterAndOrderCandidatePorts(
            IEnumerable<string>? availablePorts,
            IEnumerable<string>? excludedPorts)
        {
            if (availablePorts == null)
                return Array.Empty<string>();

            var comparer = PortNameEqualityComparer.Instance;
            var excluded = new HashSet<string>(
                (excludedPorts ?? Enumerable.Empty<string>()).Where(p => !string.IsNullOrWhiteSpace(p)),
                comparer);

            return availablePorts
                .Where(p => IsCandidateModemPort(p) && !excluded.Contains(p))
                .Distinct(comparer)
                .OrderBy(GetPortPriority)
                .ThenBy(p => p, StringComparer.Ordinal)
                .ToArray();
        }

        private sealed class PortNameEqualityComparer : IEqualityComparer<string>
        {
            public static PortNameEqualityComparer Instance { get; } = new PortNameEqualityComparer();

            public bool Equals(string? x, string? y)
            {
                if (ReferenceEquals(x, y))
                    return true;
                if (x == null || y == null)
                    return false;

                // Linux /dev/* device paths are case-sensitive; Windows COM* port names are case-insensitive.
                var comparison = x.StartsWith("/", StringComparison.Ordinal) || y.StartsWith("/", StringComparison.Ordinal)
                    ? StringComparison.Ordinal
                    : StringComparison.OrdinalIgnoreCase;

                return string.Equals(x, y, comparison);
            }

            public int GetHashCode(string obj)
            {
                if (obj == null)
                    return 0;

                return obj.StartsWith("/", StringComparison.Ordinal)
                    ? StringComparer.Ordinal.GetHashCode(obj)
                    : StringComparer.OrdinalIgnoreCase.GetHashCode(obj);
            }
        }

        private static int GetPortPriority(string portName)
        {
            if (portName.StartsWith("/dev/ttyUSB", StringComparison.Ordinal)) return 0;
            if (portName.StartsWith("/dev/ttyACM", StringComparison.Ordinal)) return 1;
            if (portName.StartsWith("COM", StringComparison.OrdinalIgnoreCase)) return 2;
            return 3;
        }

        private static string? ParseDhcpIpAddress(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
                return null;

            var cleaned = token.Trim();
            if (cleaned.IndexOf('.') >= 0)
                return cleaned;

            // Huawei AT^DHCP? encodes IPv4 addresses as little-endian 8-hex-digit values.
            if (cleaned.Length == 8 &&
                uint.TryParse(cleaned, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            {
                var b0 = value & 0xFF;
                var b1 = (value >> 8) & 0xFF;
                var b2 = (value >> 16) & 0xFF;
                var b3 = (value >> 24) & 0xFF;
                return $"{b0}.{b1}.{b2}.{b3}";
            }

            return null;
        }

        private static string? ExtractDigits(string raw, int minLength, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            foreach (Match match in DigitsRegex.Matches(raw))
            {
                var value = match.Groups[1].Value;
                if (value.Length >= minLength && value.Length <= maxLength)
                    return value;
            }

            return null;
        }

        private static bool LooksLikeUcs2Hex(string value)
        {
            if (value.Length < 4 || value.Length % 4 != 0)
                return false;

            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                var isHex = (c >= '0' && c <= '9') ||
                            (c >= 'A' && c <= 'F') ||
                            (c >= 'a' && c <= 'f');
                if (!isHex)
                    return false;
            }

            return true;
        }

        private static string[] GetCompleteLines(string text)
        {
            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            var lastNewline = normalized.LastIndexOf('\n');
            if (lastNewline < 0)
                return Array.Empty<string>();

            return normalized.Substring(0, lastNewline).Split('\n');
        }

        private static string[] SplitLines(string text)
            => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
    }
}
