namespace KioskHardware.EscPos
{
    public enum EscPosCodePage : byte
    {
        Pc437 = 0,
        Pc850 = 2,
        Wpc1252 = 16,
        Pc866 = 17,
        Wpc1251 = 73,
        Utf8 = 255
    }

    public enum EscPosAlignment : byte
    {
        Left = 0,
        Center = 1,
        Right = 2
    }

    public enum EscPosCutMode
    {
        Full = 0,
        Partial = 1
    }

    public enum EscPosQrErrorCorrection : byte
    {
        Low = 0x30,
        Medium = 0x31,
        Quartile = 0x32,
        High = 0x33
    }
}
