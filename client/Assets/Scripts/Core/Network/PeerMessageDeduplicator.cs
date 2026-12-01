using System.Collections.Generic;

namespace Qqtang.Core.Network
{
    /// <summary>
    /// Per-sender sliding receive window over QQT_DATA_PACKAGE message sequences (BattleMessageData.Sequence).
    /// QQTPPP Type-2 batches may repeat recent packages for loss tolerance (the server's own virtual-peer mirror
    /// applies the same exactly-once filter: competitive_ai_runtime.go filterNativeInbound), so every message is
    /// applied at most once even when datagrams arrive duplicated or reordered. Sequence 0 carries no ordering
    /// information and always passes through.
    /// </summary>
    public sealed class PeerMessageDeduplicator
    {
        private const int WindowSize = 256;

        private sealed class SenderWindow
        {
            public bool HasHighest;
            public uint Highest;
            public readonly bool[] Seen = new bool[WindowSize];
        }

        private readonly Dictionary<ushort, SenderWindow> _senders = new Dictionary<ushort, SenderWindow>();

        public void Reset() => _senders.Clear();

        public bool TryAccept(ushort senderPlayerId, uint sequence)
        {
            if (sequence == 0) return true;
            if (!_senders.TryGetValue(senderPlayerId, out var window))
            {
                window = new SenderWindow();
                _senders[senderPlayerId] = window;
            }
            if (!window.HasHighest)
            {
                window.HasHighest = true;
                window.Highest = sequence;
                window.Seen[sequence % WindowSize] = true;
                return true;
            }
            int diff = unchecked((int)(sequence - window.Highest));
            if (diff > 0)
            {
                if (diff >= WindowSize)
                {
                    System.Array.Clear(window.Seen, 0, WindowSize);
                }
                else
                {
                    for (uint s = unchecked(window.Highest + 1); s != sequence; s = unchecked(s + 1))
                        window.Seen[s % WindowSize] = false;
                }
                window.Highest = sequence;
                window.Seen[sequence % WindowSize] = true;
                return true;
            }
            if (-diff >= WindowSize) return false;
            uint slot = sequence % WindowSize;
            if (window.Seen[slot]) return false;
            window.Seen[slot] = true;
            return true;
        }
    }
}
