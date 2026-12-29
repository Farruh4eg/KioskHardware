namespace KioskHardware.Puloon
{
    public enum PuloonCommand : byte
    {
        Purge = 0x44,
        UpperDispense = 0x45,
        Status = 0x46,
        RomVersion = 0x47,
        LowerDispense = 0x55,
        UpperAndLowerDispense = 0x56,
        TestDispense = 0x76,
        LowerTestDispense = 0x77
    }
}
