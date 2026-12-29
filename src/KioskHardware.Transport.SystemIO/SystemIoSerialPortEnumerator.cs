using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Runtime.InteropServices;
using KioskHardware.Abstractions;

namespace KioskHardware.Transport.SystemIO
{
    public sealed class SystemIoSerialPortEnumerator : ISerialPortEnumerator
    {
        public IReadOnlyList<string> GetAvailablePorts()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                return GetLinuxPorts(EnumerateDevTtyEntries, GetSerialPortNamesSafe, ReadSysfsTtyType);
            }

            return GetSerialPortNamesSafe()
                .Where(port => !string.IsNullOrWhiteSpace(port))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(port => port, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public static IReadOnlyList<string> GetLinuxPorts(
            Func<IEnumerable<string>>? devEntriesProvider,
            Func<IEnumerable<string>>? serialPortNamesProvider,
            Func<string, string?>? ttyTypeReader = null)
        {
            var candidates = new List<string>();

            var devEntries = devEntriesProvider?.Invoke();
            if (devEntries != null)
            {
                candidates.AddRange(devEntries);
            }

            var serialPortNames = serialPortNamesProvider?.Invoke();
            if (serialPortNames != null)
            {
                candidates.AddRange(serialPortNames);
            }

            return FilterLinuxPorts(candidates, ttyTypeReader ?? ReadSysfsTtyType);
        }

        public static IReadOnlyList<string> FilterLinuxPorts(
            IEnumerable<string>? portNames,
            Func<string, string?>? ttyTypeReader = null)
        {
            if (portNames == null)
            {
                return Array.Empty<string>();
            }

            var reader = ttyTypeReader ?? ReadSysfsTtyType;
            return portNames
                .Where(port => IsUsableLinuxSerialPort(port, reader))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(port => port, StringComparer.Ordinal)
                .ToArray();
        }

        public static bool IsUsableLinuxSerialPort(
            string? port,
            Func<string, string?>? ttyTypeReader = null)
        {
            if (string.IsNullOrWhiteSpace(port))
            {
                return false;
            }

            if (port!.StartsWith("/dev/ttyUSB", StringComparison.Ordinal) ||
                port.StartsWith("/dev/ttyACM", StringComparison.Ordinal))
            {
                return true;
            }

            if (!port.StartsWith("/dev/ttyS", StringComparison.Ordinal))
            {
                return false;
            }

            var ttyName = port.Substring("/dev/".Length);
            if (string.IsNullOrEmpty(ttyName) || ttyName.IndexOf('/') >= 0)
            {
                return false;
            }

            try
            {
                var reader = ttyTypeReader ?? ReadSysfsTtyType;
                var typeValue = reader(ttyName)?.Trim();
                return !string.IsNullOrEmpty(typeValue) && !string.Equals(typeValue, "0", StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }

        private static IEnumerable<string> EnumerateDevTtyEntries()
        {
            try
            {
                if (!Directory.Exists("/dev"))
                {
                    return Array.Empty<string>();
                }

                return Directory.EnumerateFileSystemEntries("/dev", "tty*").ToArray();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        private static IEnumerable<string> GetSerialPortNamesSafe()
        {
            try
            {
                return SerialPort.GetPortNames();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        private static string? ReadSysfsTtyType(string ttyName)
        {
            var typePath = $"/sys/class/tty/{ttyName}/type";
            return File.Exists(typePath) ? File.ReadAllText(typePath) : null;
        }
    }
}
