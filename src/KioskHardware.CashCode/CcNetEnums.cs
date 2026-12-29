namespace KioskHardware.CashCode
{
    public enum CcNetCommand : byte
    {
        Ack = 0x00,
        Reset = 0x30,
        GetStatus = 0x31,
        SetSecurity = 0x32,
        Poll = 0x33,
        EnableBillTypes = 0x34,
        Stack = 0x35,
        Return = 0x36,
        Identification = 0x37,
        Hold = 0x38,
        GetBillTable = 0x41,
        Nak = 0xFF
    }

    public enum CcNetState : byte
    {
        PowerUp = 0x10,
        PowerUpWithBillInValidator = 0x11,
        PowerUpWithBillInStacker = 0x12,
        Initialize = 0x13,
        Idling = 0x14,
        Accepting = 0x15,
        Stacking = 0x17,
        Returning = 0x18,
        UnitDisabled = 0x19,
        Holding = 0x1A,
        DeviceBusy = 0x1B,
        Rejecting = 0x1C,
        IllegalCommand = 0x30,
        DropCassetteFull = 0x41,
        DropCassetteOutOfPosition = 0x42,
        ValidatorJammed = 0x43,
        DropCassetteJammed = 0x44,
        Cheated = 0x45,
        Pause = 0x46,
        GenericFailure = 0x47,
        EscrowPosition = 0x80,
        BillStacked = 0x81,
        BillReturned = 0x82
    }

    public enum CcNetFailureCode : byte
    {
        StackMotorFailure = 0x50,
        TransportMotorSpeedFailure = 0x51,
        TransportMotorFailure = 0x52,
        AligningMotorFailure = 0x53,
        InitialCassetteStatusFailure = 0x54,
        OpticCanalFailure = 0x55,
        MagneticCanalFailure = 0x56,
        CapacitanceCanalFailure = 0x5F
    }

    public enum CcNetRejectReason : byte
    {
        Insertion = 0x60,
        Magnetic = 0x61,
        RemainedBillInHead = 0x62,
        Multiplying = 0x63,
        Conveying = 0x64,
        Identification = 0x65,
        Verification = 0x66,
        Optic = 0x67,
        Inhibit = 0x68,
        Capacity = 0x69,
        Operation = 0x6A,
        Length = 0x6C
    }

    public enum BillReceivedStatus
    {
        Accepted = 0,
        Rejected = 1
    }

    public enum BillEscrowAction
    {
        Stack = 0,
        Return = 1,
        Hold = 2
    }

    public enum CcNetCassetteStatus
    {
        InPlace = 0,
        Removed = 1,
        Full = 2,
        JammedInValidator = 3,
        JammedInStacker = 4
    }
}
