using System.Collections.Generic;

namespace KioskHardware.Puloon
{
    public static class PuloonErrorCatalog
    {
        private static readonly Dictionary<byte, string> StatusDescriptions = new Dictionary<byte, string>
        {
            { 0x30, "Normal stop" },
            { 0x31, "Good" },
            { 0x32, "Pickup error" },
            { 0x33, "Upper Check sensor JAM" },
            { 0x34, "Overflow bill" },
            { 0x35, "Exit or Eject sensor JAM" },
            { 0x36, "Divert sensor JAM" },
            { 0x37, "Undefined command" },
            { 0x38, "Upper Bill End" },
            { 0x3A, "Counting Error (between CHK3,4 Sensor and DIV Sensor)" },
            { 0x3B, "Invalid requested bill count (0, over limit, or corrupted bill count)" },
            { 0x3C, "Counting Error (between DIV Sensor and EJT Sensor)" },
            { 0x3D, "Counting Error (between EJT Sensor and EXIT Sensor)" },
            { 0x3E, "Sensor error" },
            { 0x3F, "Reject Tray is not recognized" },
            { 0x40, "Lower Bill End" },
            { 0x41, "Motor running too slow or stopped" },
            { 0x42, "JAM at Div Sensor" },
            { 0x43, "Timeout between Divert sensors and Eject sensor" },
            { 0x44, "Over Reject" },
            { 0x45, "Upper Cassette is not recognized" },
            { 0x46, "Lower Cassette is not recognized" },
            { 0x47, "Dispensing timeout" },
            { 0x48, "JAM at EJT Sensor" },
            { 0x49, "Diverter solenoid or SOL Sensor error" },
            { 0x4A, "SOL Sensor error" },
            { 0x4B, "Different quantity of detected bill between Check Sensor and Divert Sensor" },
            { 0x4C, "JAM at CHK3,4 Sensor" },
            { 0x4D, "Counting bills on Eject and Exit sensor are mismatched" },
            { 0x4E, "Purge error (Jam at Div Sensor)" },
            { 0x4F, "Bill dispensed from wrong Cash Box" },
            { 0x50, "Timeout between Check and Divert sensor" }
        };

        public static (PuloonStatus Status, string Description) DecodeStatus(byte code)
        {
            var description = StatusDescriptions.TryGetValue(code, out var text)
                ? text
                : $"Unrecognized status code 0x{code:X2}";

            var status = code switch
            {
                0x30 => PuloonStatus.NormalStop,
                0x31 => PuloonStatus.Good,
                0x32 => PuloonStatus.PickUpError,
                0x33 => PuloonStatus.UpperChkSensorJam,
                0x34 => PuloonStatus.OverflowBill,
                0x35 => PuloonStatus.ExitOrEjtSensorJam,
                0x36 => PuloonStatus.JamAtDivSensor,
                0x37 => PuloonStatus.UndefinedCommand,
                0x38 => PuloonStatus.UpperBillEnd,
                0x3A => PuloonStatus.CountingErrorCheckAndDivSensor,
                0x3B => PuloonStatus.NoteRequestError,
                0x3C => PuloonStatus.CountingErrorDivAndEjtSensor,
                0x3D => PuloonStatus.CountingErrorEjtAndExitSensor,
                0x3E => PuloonStatus.SensorError,
                0x3F => PuloonStatus.RejectTrayIsOut,
                0x40 => PuloonStatus.LowerBillEnd,
                0x41 => PuloonStatus.MotorStop,
                0x42 => PuloonStatus.JamAtDivSensor,
                0x43 => PuloonStatus.TimeOut,
                0x44 => PuloonStatus.OverReject,
                0x45 => PuloonStatus.UpperCassetteOut,
                0x46 => PuloonStatus.LowerCassetteOut,
                0x47 => PuloonStatus.DispensingTimeOut,
                0x48 => PuloonStatus.JamAtEjtSensor,
                0x49 => PuloonStatus.DiverterOrSolSensorError,
                0x4A => PuloonStatus.SolSensorError,
                0x4B => PuloonStatus.DetectionBillError,
                0x4C => PuloonStatus.LowerChkSensorJam,
                0x4D => PuloonStatus.EjectExitCountMismatch,
                0x4E => PuloonStatus.PurgeError,
                0x4F => PuloonStatus.BillDetectedByAnotherSensor,
                0x50 => PuloonStatus.TimeOutCheckAndDivertSensor,
                _ => PuloonStatus.UndefinedCommand
            };

            return (status, description);
        }

        public static PuloonCassetteStatus GetCassetteStatus(byte code)
            => code == 0x30 ? PuloonCassetteStatus.Normal : PuloonCassetteStatus.NearEnd;

        public static bool IsHealthy(PuloonStatus status)
            => status == PuloonStatus.Good || status == PuloonStatus.NormalStop;
    }
}
