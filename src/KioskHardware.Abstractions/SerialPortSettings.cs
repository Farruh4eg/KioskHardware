using System;

namespace KioskHardware.Abstractions
{
    public enum SerialParity
    {
        None = 0,
        Odd = 1,
        Even = 2,
        Mark = 3,
        Space = 4
    }

    public enum SerialStopBits
    {
        One = 1,
        Two = 2,
        OnePointFive = 3
    }

    public enum SerialHandshake
    {
        None = 0,
        XOnXOff = 1,
        RequestToSend = 2,
        RequestToSendXOnXOff = 3
    }

    public sealed class SerialPortSettings
    {
        public string PortName { get; }
        public int BaudRate { get; }
        public int DataBits { get; }
        public SerialParity Parity { get; }
        public SerialStopBits StopBits { get; }
        public SerialHandshake Handshake { get; }
        public bool DtrEnable { get; }
        public bool RtsEnable { get; }
        public int ReadTimeoutMs { get; }
        public int WriteTimeoutMs { get; }

        public SerialPortSettings(
            string portName,
            int baudRate = 9600,
            int dataBits = 8,
            SerialParity parity = SerialParity.None,
            SerialStopBits stopBits = SerialStopBits.One,
            SerialHandshake handshake = SerialHandshake.None,
            bool dtrEnable = false,
            bool rtsEnable = false,
            int readTimeoutMs = 500,
            int writeTimeoutMs = 500)
        {
            if (string.IsNullOrWhiteSpace(portName))
                throw new ArgumentException("Port name must not be null or whitespace.", nameof(portName));
            if (baudRate <= 0)
                throw new ArgumentOutOfRangeException(nameof(baudRate), baudRate, "Baud rate must be positive.");
            if (dataBits < 5 || dataBits > 8)
                throw new ArgumentOutOfRangeException(nameof(dataBits), dataBits, "Data bits must be between 5 and 8.");
            if (readTimeoutMs <= 0)
                throw new ArgumentOutOfRangeException(nameof(readTimeoutMs), readTimeoutMs, "Read timeout must be positive.");
            if (writeTimeoutMs <= 0)
                throw new ArgumentOutOfRangeException(nameof(writeTimeoutMs), writeTimeoutMs, "Write timeout must be positive.");

            PortName = portName;
            BaudRate = baudRate;
            DataBits = dataBits;
            Parity = parity;
            StopBits = stopBits;
            Handshake = handshake;
            DtrEnable = dtrEnable;
            RtsEnable = rtsEnable;
            ReadTimeoutMs = readTimeoutMs;
            WriteTimeoutMs = writeTimeoutMs;
        }
    }
}
