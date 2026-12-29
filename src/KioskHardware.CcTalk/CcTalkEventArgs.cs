using System;

namespace KioskHardware.CcTalk
{
    public sealed class CcTalkCoinAcceptedEventArgs : EventArgs
    {
        public byte Channel { get; }
        public decimal Denomination { get; }
        public byte RouteCode { get; }
        public bool IsMapped { get; }

        public CcTalkCoinAcceptedEventArgs(byte channel, decimal denomination, byte routeCode, bool isMapped)
        {
            Channel = channel;
            Denomination = denomination;
            RouteCode = routeCode;
            IsMapped = isMapped;
        }
    }

    public sealed class CcTalkErrorEventArgs : EventArgs
    {
        public byte ErrorCode { get; }
        public string Description { get; }
        public int LostEventsCount { get; }

        public CcTalkErrorEventArgs(byte errorCode, string description, int lostEventsCount = 0)
        {
            ErrorCode = errorCode;
            Description = description ?? string.Empty;
            LostEventsCount = lostEventsCount;
        }
    }

    public sealed class CcTalkConnectionLostEventArgs : EventArgs
    {
        public string Message { get; }
        public Exception? Exception { get; }

        public CcTalkConnectionLostEventArgs(string message, Exception? exception = null)
        {
            Message = message ?? string.Empty;
            Exception = exception;
        }
    }
}
