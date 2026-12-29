using System;

namespace KioskHardware.CashCode
{
    public sealed class BillEscrowEventArgs : EventArgs
    {
        public byte BillTypeCode { get; }
        public int Denomination { get; }
        public BillEscrowAction Action { get; set; }

        public BillEscrowEventArgs(byte billTypeCode, int denomination, BillEscrowAction defaultAction = BillEscrowAction.Stack)
        {
            BillTypeCode = billTypeCode;
            Denomination = denomination;
            Action = defaultAction;
        }
    }

    public sealed class BillReceivedEventArgs : EventArgs
    {
        public BillReceivedStatus Status { get; }
        public int Denomination { get; }
        public byte BillTypeCode { get; }
        public string? RejectReason { get; }

        public BillReceivedEventArgs(
            BillReceivedStatus status,
            int denomination,
            byte billTypeCode = 0,
            string? rejectReason = null)
        {
            Status = status;
            Denomination = denomination;
            BillTypeCode = billTypeCode;
            RejectReason = rejectReason;
        }
    }

    public sealed class CassetteStatusChangedEventArgs : EventArgs
    {
        public CcNetCassetteStatus Status { get; }

        public CassetteStatusChangedEventArgs(CcNetCassetteStatus status)
        {
            Status = status;
        }
    }

    public sealed class CashCodeErrorEventArgs : EventArgs
    {
        public string Message { get; }
        public Exception? Exception { get; }
        public int? ErrorCode { get; }

        public CashCodeErrorEventArgs(string message, Exception? exception = null, int? errorCode = null)
        {
            Message = message;
            Exception = exception;
            ErrorCode = errorCode;
        }
    }
}
