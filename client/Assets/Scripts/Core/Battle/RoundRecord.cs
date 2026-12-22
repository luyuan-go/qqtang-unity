using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Qqtang.Core.Protocol;

namespace Qqtang.Core.Battle
{
    /// <summary>
    /// A judged round as the server stored it (the layout stands at save() in server/internal/server/probe/judged_round.go).
    /// Run through <see cref="BattleJudge"/> it gives exactly what the players' clients decided.
    /// </summary>
    public sealed class RoundRecord
    {
        public ushort RulesVersion;
        public bool UsesFreeRule;
        public ushort RoomId;
        public DateTime StartedUtc;
        public uint LengthMs;
        public GameBeginData Begin;
        public List<(ushort id, uint uin)> Players = new List<(ushort, uint)>();
        public List<RoundEntry> Entries = new List<RoundEntry>();

        /// <summary>What some clients reported to the server but not enough of them, with the players who did.</summary>
        public List<(ushort[] reporters, ushort schema, byte[] body)> Disputed = new List<(ushort[], ushort, byte[])>();

        /// <exception cref="InvalidDataException">The file is no record, or is cut off.</exception>
        public static RoundRecord Parse(byte[] file)
        {
            var unpacked = new MemoryStream();
            using (var gzip = new GZipStream(new MemoryStream(file), CompressionMode.Decompress)) gzip.CopyTo(unpacked);
            try
            {
                var r = new BigEndianReader(unpacked.ToArray());
                if (r.ReadUInt32() != 0x51525231) throw new InvalidDataException("not a round record of version 1"); // "QRR1"
                var record = new RoundRecord { RulesVersion = r.ReadUInt16(), UsesFreeRule = r.ReadByte() != 0, RoomId = r.ReadUInt16() };
                record.StartedUtc = DateTimeOffset.FromUnixTimeMilliseconds(((long)r.ReadUInt32() << 32) | r.ReadUInt32()).UtcDateTime;
                record.LengthMs = r.ReadUInt32();
                record.Begin = GameBeginData.ParseLengthPrefixed(r.ReadBytes(r.ReadUInt16()));
                for (int n = r.ReadByte(); n > 0; n--) record.Players.Add((r.ReadUInt16(), r.ReadUInt32()));
                for (uint n = r.ReadUInt32(); n > 0; n--)
                {
                    var entry = new RoundEntry { Stamp = r.ReadUInt32(), From = r.ReadUInt16(), Schema = r.ReadUInt16() };
                    entry.Body = r.ReadBytes(r.ReadUInt16());
                    record.Entries.Add(entry);
                }
                for (int n = r.ReadUInt16(); n > 0; n--)
                {
                    var reporters = new ushort[r.ReadByte()];
                    for (int i = 0; i < reporters.Length; i++) reporters[i] = r.ReadUInt16();
                    record.Disputed.Add((reporters, r.ReadUInt16(), r.ReadBytes(r.ReadUInt16())));
                }
                return record;
            }
            catch (Exception e) when (!(e is InvalidDataException))
            {
                throw new InvalidDataException("damaged round record: " + e.Message, e);
            }
        }
    }
}
