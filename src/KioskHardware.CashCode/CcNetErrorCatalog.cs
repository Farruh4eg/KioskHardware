using System.Collections.Generic;

namespace KioskHardware.CashCode
{
    public static class CcNetErrorCatalog
    {
        public const int PortNotOpenErrorCode = 100020;
        public const int MissingAckErrorCode = 100050;
        public const int IllegalCommandErrorCode = 100040;
        public const int DropCassetteOutErrorCode = 100070;
        public const int DropCassetteFullErrorCode = 100080;
        public const int ValidatorJammedErrorCode = 100090;
        public const int DropCassetteJammedErrorCode = 100100;
        public const int CheatedErrorCode = 100110;
        public const int PauseErrorCode = 100120;
        public const int PowerUpBillInStackerErrorCode = 100210;
        public const int PowerUpBillInValidatorErrorCode = 100220;

        private static readonly Dictionary<byte, string> RejectReasons = new Dictionary<byte, string>
        {
            { (byte)CcNetRejectReason.Insertion, "Rejecting due to Insertion" },
            { (byte)CcNetRejectReason.Magnetic, "Rejecting due to Magnetic" },
            { (byte)CcNetRejectReason.RemainedBillInHead, "Rejecting due to Remained bill in head" },
            { (byte)CcNetRejectReason.Multiplying, "Rejecting due to Multiplying" },
            { (byte)CcNetRejectReason.Conveying, "Rejecting due to Conveying" },
            { (byte)CcNetRejectReason.Identification, "Rejecting due to Identification" },
            { (byte)CcNetRejectReason.Verification, "Rejecting due to Verification" },
            { (byte)CcNetRejectReason.Optic, "Rejecting due to Optic" },
            { (byte)CcNetRejectReason.Inhibit, "Rejecting due to Inhibit" },
            { (byte)CcNetRejectReason.Capacity, "Rejecting due to Capacity" },
            { (byte)CcNetRejectReason.Operation, "Rejecting due to Operation" },
            { (byte)CcNetRejectReason.Length, "Rejecting due to Length" }
        };

        public static string GetRejectReason(byte code)
            => RejectReasons.TryGetValue(code, out var reason)
                ? reason
                : $"Unknown reject reason (0x{code:X2})";

        public static (bool IsError, int ErrorCode, string? Description) CheckPollError(byte stateByte, byte? subCode)
        {
            switch ((CcNetState)stateByte)
            {
                case CcNetState.IllegalCommand:
                    return (true, IllegalCommandErrorCode, "Illegal command.");
                case CcNetState.DropCassetteFull:
                    return (true, DropCassetteFullErrorCode, "Drop cassette full.");
                case CcNetState.DropCassetteOutOfPosition:
                    return (true, DropCassetteOutErrorCode, "Drop cassette out of position.");
                case CcNetState.ValidatorJammed:
                    return (true, ValidatorJammedErrorCode, "Validator jammed.");
                case CcNetState.DropCassetteJammed:
                    return (true, DropCassetteJammedErrorCode, "Drop cassette jammed.");
                case CcNetState.Cheated:
                    return (true, CheatedErrorCode, "Cheated condition detected.");
                case CcNetState.Pause:
                    return (true, PauseErrorCode, "Validator paused.");
                case CcNetState.PowerUpWithBillInStacker:
                    return (true, PowerUpBillInStackerErrorCode, "Power up with bill in stacker.");
                case CcNetState.PowerUpWithBillInValidator:
                    return (true, PowerUpBillInValidatorErrorCode, "Power up with bill in validator; reset required.");
                case CcNetState.GenericFailure:
                    return DecodeGenericFailure(subCode);
                default:
                    return (false, 0, null);
            }
        }

        private static (bool IsError, int ErrorCode, string Description) DecodeGenericFailure(byte? subCode)
        {
            return subCode switch
            {
                0x50 => (true, 100130, "Stack motor failure."),
                0x51 => (true, 100140, "Transport motor speed failure."),
                0x52 => (true, 100150, "Transport motor failure."),
                0x53 => (true, 100160, "Aligning motor failure."),
                0x54 => (true, 100170, "Initial cassette status failure."),
                0x55 => (true, 100180, "Optic canal failure."),
                0x56 => (true, 100190, "Magnetic canal failure."),
                0x5F => (true, 100200, "Capacitance canal failure."),
                _ => (true, 100000, subCode.HasValue
                    ? $"Generic failure (0x{subCode.Value:X2})."
                    : "Generic failure.")
            };
        }
    }
}
