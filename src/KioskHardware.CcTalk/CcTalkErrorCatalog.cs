using System.Collections.Generic;

namespace KioskHardware.CcTalk
{
    public static class CcTalkErrorCatalog
    {
        private static readonly Dictionary<byte, string> Errors = new Dictionary<byte, string>
        {
            { 1, "Reject coin" },
            { 2, "Inhibited coin" },
            { 3, "Multiple window" },
            { 4, "Wake-up timeout" },
            { 5, "Validation timeout" },
            { 6, "Credit sensor timeout" },
            { 7, "Sorter opto timeout" },
            { 8, "Second close coin error" },
            { 9, "Accept gate not ready" },
            { 10, "Credit sensor not ready" },
            { 11, "Sorter not ready" },
            { 12, "Reject coin not cleared" },
            { 13, "Validation sensor not ready" },
            { 14, "Credit sensor blocked" },
            { 15, "Sorter opto blocked" },
            { 16, "Credit sequence error" },
            { 17, "Coin going backwards" },
            { 18, "Coin too fast (over credit sensor)" },
            { 19, "Coin too slow (over credit sensor)" },
            { 20, "C.O.S. mechanism activated (coin-on-string)" },
            { 21, "DCE opto timeout" },
            { 22, "DCE opto not seen" },
            { 23, "Credit sensor reached too early" },
            { 24, "Reject coin (repeated sequential trip)" },
            { 25, "Reject slug" },
            { 26, "Reject sensor blocked" },
            { 27, "Games overload" },
            { 28, "Max. coin meter pulses exceeded" },
            { 29, "Accept gate open not closed" },
            { 30, "Accept gate closed not open" },
            { 31, "Manifold opto timeout" },
            { 32, "Manifold opto blocked" },
            { 33, "Manifold not ready" },
            { 34, "Security status changed" },
            { 35, "Motor exception" },
            { 253, "Data block request" },
            { 254, "Coin return mechanism activated" },
            { 255, "Unspecified alarm code" }
        };

        public static string GetDescription(byte errorCode)
        {
            if (Errors.TryGetValue(errorCode, out var description))
                return description;

            if (errorCode >= 128 && errorCode <= 159)
                return $"Inhibited coin (type {errorCode - 127})";

            return $"Unknown coin acceptor error ({errorCode})";
        }
    }
}
