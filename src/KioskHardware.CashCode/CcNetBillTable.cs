using System;
using System.Collections.Generic;

namespace KioskHardware.CashCode
{
    public sealed class CcNetBillTable
    {
        private readonly Dictionary<byte, int> _denominations;

        public IReadOnlyDictionary<byte, int> Denominations => _denominations;

        public static CcNetBillTable Empty { get; } = new CcNetBillTable(Array.Empty<KeyValuePair<byte, int>>());

        public CcNetBillTable(IEnumerable<KeyValuePair<byte, int>> denominations)
        {
            if (denominations == null)
                throw new ArgumentNullException(nameof(denominations));

            _denominations = new Dictionary<byte, int>();
            foreach (var entry in denominations)
            {
                _denominations[entry.Key] = entry.Value;
            }
        }

        public static CcNetBillTable FromSequentialDenominations(params int[] denominations)
        {
            if (denominations == null)
                throw new ArgumentNullException(nameof(denominations));
            if (denominations.Length > 256)
                throw new ArgumentOutOfRangeException(nameof(denominations), denominations.Length, "CCNet bill table cannot exceed 256 entries.");

            var entries = new KeyValuePair<byte, int>[denominations.Length];
            for (var i = 0; i < denominations.Length; i++)
            {
                var value = denominations[i];
                if (value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(denominations), value, "Each denomination must be positive.");

                entries[i] = new KeyValuePair<byte, int>((byte)i, value);
            }

            return new CcNetBillTable(entries);
        }

        public bool TryGetDenomination(byte billTypeCode, out int denomination)
            => _denominations.TryGetValue(billTypeCode, out denomination);
    }
}
