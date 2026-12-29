using System.Collections.Generic;

namespace KioskHardware.Abstractions
{
    public interface ISerialPortEnumerator
    {
        IReadOnlyList<string> GetAvailablePorts();
    }
}
