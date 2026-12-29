namespace KioskHardware.Puloon
{
    public enum PuloonStatus
    {
        NormalStop = 30,
        Good = 31,
        PickUpError = 32,
        UpperChkSensorJam = 33,
        OverflowBill = 34,
        ExitOrEjtSensorJam = 35,
        UpperBillEnd = 36,
        UndefinedCommand = 37,
        CountingErrorCheckAndDivSensor = 58,
        NoteRequestError = 59,
        CountingErrorDivAndEjtSensor = 60,
        CountingErrorEjtAndExitSensor = 61,
        SensorError = 62,
        RejectTrayIsOut = 63,
        LowerBillEnd = 40,
        MotorStop = 41,
        JamAtDivSensor = 42,
        TimeOut = 43,
        OverReject = 44,
        UpperCassetteOut = 45,
        LowerCassetteOut = 46,
        DispensingTimeOut = 47,
        JamAtEjtSensor = 48,
        DiverterOrSolSensorError = 49,
        SolSensorError = 74,
        DetectionBillError = 75,
        LowerChkSensorJam = 76,
        EjectExitCountMismatch = 77,
        PurgeError = 78,
        BillDetectedByAnotherSensor = 79,
        TimeOutCheckAndDivertSensor = 50,
        PortIsClosed = 90,
        NotAcceptableResponse = 91
    }

    public enum PuloonCassetteStatus
    {
        Normal = 0,
        NearEnd = 1
    }

    public enum PuloonSensor0Status
    {
        Good = 0,
        ChkSensor1 = 41,
        ChkSensor2 = 42,
        DivSensor1 = 43,
        DivSensor2 = 44,
        EjtSensor = 45,
        ExitSensor = 46,
        UpperNearEnd = 55
    }

    public enum PuloonSensor1Status
    {
        Good = 0,
        SolSensor = 47,
        UpperIsOut = 82,
        LowerIsOut = 84,
        ChkSensor3 = 50,
        ChkSensor4 = 51,
        LowerNearEnd = 55,
        RejectTrayIsOut = 81
    }
}
