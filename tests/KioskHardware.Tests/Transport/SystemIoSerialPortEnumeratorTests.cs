using System.Collections.Generic;
using KioskHardware.Transport.SystemIO;
using Xunit;

namespace KioskHardware.Tests.Transport
{
    public sealed class SystemIoSerialPortEnumeratorTests
    {
        [Fact]
        public void FilterLinuxPorts_KeepsUsbAcmAndActiveTtySOnly()
        {
            var candidates = new[]
            {
                "/dev/tty0",
                "/dev/tty1",
                "/dev/ttyS0",
                "/dev/ttyS1",
                "/dev/ttyS2",
                "/dev/ttyUSB0",
                "/dev/ttyACM0",
                "/dev/ttyUSB0", // duplicate
                "COM3"
            };

            var sysfsTypes = new Dictionary<string, string?>
            {
                { "ttyS0", "4\n" },
                { "ttyS1", "0\n" },
                { "ttyS2", null }
            };

            var filtered = SystemIoSerialPortEnumerator.FilterLinuxPorts(
                candidates,
                name => sysfsTypes.TryGetValue(name, out var t) ? t : null);

            Assert.Equal(new[] { "/dev/ttyACM0", "/dev/ttyS0", "/dev/ttyUSB0" }, filtered);
        }
    }
}
