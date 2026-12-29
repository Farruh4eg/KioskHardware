namespace KioskHardware.Abstractions
{
    public interface ISerialTransportFactory
    {
        ISerialTransport Create();
    }
}
