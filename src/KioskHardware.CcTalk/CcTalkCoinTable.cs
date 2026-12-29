using System;
using System.Collections.Generic;

namespace KioskHardware.CcTalk
{
    public sealed class CcTalkCoinTable
    {
        private readonly Dictionary<byte, decimal> _channels;

        public IReadOnlyDictionary<byte, decimal> Channels => _channels;

        public static CcTalkCoinTable Empty { get; } = new CcTalkCoinTable(Array.Empty<KeyValuePair<byte, decimal>>());

        public CcTalkCoinTable(IEnumerable<KeyValuePair<byte, decimal>> channels)
        {
            if (channels == null)
                throw new ArgumentNullException(nameof(channels));

            _channels = new Dictionary<byte, decimal>();
            foreach (var entry in channels)
            {
                if (entry.Key == 0)
                    throw new ArgumentOutOfRangeException(nameof(channels), entry.Key, "Coin channel numbers must be in the range 1..255.");
                if (entry.Value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(channels), entry.Value, "Coin denomination must be positive.");

                _channels[entry.Key] = entry.Value;
            }
        }

        public static CcTalkCoinTable FromSequentialChannels(params decimal[] denominations)
        {
            if (denominations == null)
                throw new ArgumentNullException(nameof(denominations));
            if (denominations.Length > 255)
                throw new ArgumentOutOfRangeException(nameof(denominations), denominations.Length, "ccTalk supports at most 255 coin channels.");

            var entries = new KeyValuePair<byte, decimal>[denominations.Length];
            for (var i = 0; i < denominations.Length; i++)
            {
                var value = denominations[i];
                if (value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(denominations), value, "Each coin denomination must be positive.");

                entries[i] = new KeyValuePair<byte, decimal>((byte)(i + 1), value);
            }

            return new CcTalkCoinTable(entries);
        }

        public bool TryGetDenomination(byte channel, out decimal denomination)
            => _channels.TryGetValue(channel, out denomination);
    }
}
