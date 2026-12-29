using KioskHardware.Abstractions;

namespace KioskHardware.Transport.SystemIO
{
    public sealed class SystemIoSerialTransportFactory : ISerialTransportFactory
    {
        public ISerialTransport Create() => new SystemIoSerialTransport();
    }
}
