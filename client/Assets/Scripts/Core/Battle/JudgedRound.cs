using System;
using System.Collections.Generic;
using Qqtang.Core.Protocol;

namespace Qqtang.Core.Battle
{
    /// <summary>
    /// This client's end of a judged round. The server numbers and stamps every message and sends it to everybody, its
    /// author included. In that one order the messages reach the screen and this client's own judge, and the judge's
    /// verdicts reach the screen, so nobody waits for another player's machine. What this player does shows at once.
    ///
    /// The client repeats in every datagram what the server has not confirmed, the server what is younger than 60 ms, and
    /// from the last confirmed one on when asked to: a lost datagram costs nothing but the time until the next.
    /// All numbers are big-endian.
    ///   client to server: 'Q' 'R', kind (1, or 3 = "the message after the last one received is missing, repeat it"),
    ///                     key (8 bytes), last number received without a gap (u32), number of the first own message (u32),
    ///                     count (u8), then per message: schema (u16), length (u16), body
    ///   server to client: 'Q' 'R', kind (2), key (8 bytes), round time up to which this and everything before it is
    ///                     complete (u32), number of the first message (u32), count (u8), then per message:
    ///                     stamp (u32), from (u16), schema (u16), length (u16), body
    /// </summary>
    public sealed class JudgedRound
    {
        // Game events that only this client and this server exchange; the original client never gets to see one.
        /// <summary>Client to server, once after login: the rules version (u16) this client can judge with.</summary>
        public const ushort AnnounceSchema = 0x7A00;
        /// <summary>Server to client, right before GAME_BEGIN: game id (u32) and this player's key (8 bytes).</summary>
        public const ushort StartSchema = 0x7A01;
        /// <summary>Both ways: one datagram as an ordinary event, for networks that let no UDP through.</summary>
        public const ushort DatagramSchema = 0x7A02;
        /// <summary>Client to server, during a judged round or until the next: game id (u32), who is reported (u16), round time (u32).</summary>
        public const ushort ReportSchema = 0x7A03;

        public const int KeyLength = 8;
        /// <summary>Send the next datagram after this time even if there is no news.</summary>
        public const long SendEveryMs = 33;
        private const int MaxDatagramLength = 1100;
        private const uint StallMs = 200;
        private const uint FollowEveryMs = 1000;

        private readonly Rule1BattleSimulation _screen;
        private readonly byte[] _key;
        private readonly List<(ushort schema, byte[] body)> _unconfirmed = new List<(ushort, byte[])>();
        private readonly Queue<RoundEntry> _waiting = new Queue<RoundEntry>();
        private readonly Dictionary<uint, RoundEntry> _early = new Dictionary<uint, RoundEntry>(); // one before them is missing
        private bool _missing;
        private int _unanswered;
        private uint _received;
        private uint _confirmed;
        private uint _followAtMs = FollowEveryMs;

        public BattleJudge Judge { get; }

        /// <summary>The server's round clock up to which everything has arrived.</summary>
        public uint ServerMs { get; private set; }

        /// <summary>
        /// Add it to this device's clock since GAME_BEGIN to get the scene time: a device that took long to load the map
        /// catches up during the ready countdown, and all screens follow the one clock of the server.
        /// </summary>
        public long ClockLeadMs { get; private set; }

        /// <summary>This player has said something since the last datagram: send the next one at once.</summary>
        public bool HasNews { get; private set; }

        /// <summary>
        /// About 1.5 seconds of datagrams went unanswered: this network lets no UDP through, send them over TCP. For the rest
        /// of the round, because the answers that then arrive over TCP say nothing about UDP.
        /// </summary>
        public bool UdpIsDead { get; private set; }

        /// <summary>
        /// Cells of the screen that had to be put right so far. A few in a round are two players at the same box or bubble at
        /// the same moment; more is a fault in this code or a client that sends nonsense.
        /// </summary>
        public int Corrected { get; private set; }

        /// <summary>
        /// What the server keeps accounts of (hits, deaths, rescues, items, buns, the result), in the judge's order. Every
        /// client reports it and the server books what most of them say.
        /// </summary>
        public List<(ushort schema, byte[] body)> Facts { get; } = new List<(ushort, byte[])>();

        public JudgedRound(GameBeginData begin, LoadedMapData map, bool usesFreeRule, Rule1BattleSimulation screen, byte[] key)
        {
            _screen = screen;
            _key = key;
            Judge = new BattleJudge(begin, map, usesFreeRule, OnVerdict);
        }

        public static byte[] BuildReport(uint gameId, ushort suspect, uint atMs)
        {
            var w = new BigEndianBuffer(10);
            w.WriteUInt32(gameId);
            w.WriteUInt16(suspect);
            w.WriteUInt32(atMs);
            return w.ToArray();
        }

        /// <summary>Hands over what this player did. Messages the numbered stream does not carry are ignored.</summary>
        public void Say(uint schema, byte[] body)
        {
            if (!BattleJudge.IsStatement(schema)) return;
            _unconfirmed.Add(((ushort)schema, body));
            HasNews = true;
        }

        public byte[] BuildDatagram()
        {
            HasNews = false;
            if (++_unanswered > 45) UdpIsDead = true;
            int count = 0, length = 20;
            while (count < _unconfirmed.Count && count < 255 && length + 4 + _unconfirmed[count].body.Length <= MaxDatagramLength)
                length += 4 + _unconfirmed[count++].body.Length;
            var w = new BigEndianBuffer(length);
            w.WriteByte((byte)'Q');
            w.WriteByte((byte)'R');
            w.WriteByte((byte)(_missing ? 3 : 1));
            w.WriteBytes(_key);
            w.WriteUInt32(_received);
            w.WriteUInt32(_confirmed + 1);
            w.WriteByte((byte)count);
            for (int i = 0; i < count; i++)
            {
                w.WriteUInt16(_unconfirmed[i].schema);
                w.WriteUInt16((ushort)_unconfirmed[i].body.Length);
                w.WriteBytes(_unconfirmed[i].body);
            }
            return w.ToArray();
        }

        public static bool IsServerDatagram(byte[] data) =>
            data.Length >= 20 && data[0] == 'Q' && data[1] == 'R' && data[2] == 2;

        public void OnDatagram(byte[] data)
        {
            if (!IsServerDatagram(data)) return;
            for (int i = 0; i < KeyLength; i++)
                if (data[3 + i] != _key[i]) return; // another round's, or not from the server at all
            _unanswered = 0;
            var r = new BigEndianReader(data);
            r.ReadBytes(3 + KeyLength);
            uint completeUntil = r.ReadUInt32();
            uint number = r.ReadUInt32();
            for (int n = r.ReadByte(); n > 0; n--, number++)
            {
                var entry = new RoundEntry { Stamp = r.ReadUInt32(), From = r.ReadUInt16(), Schema = r.ReadUInt16() };
                entry.Body = r.ReadBytes(r.ReadUInt16());
                if (number > _received) _early[number] = entry;
            }
            while (_early.TryGetValue(_received + 1, out var next))
            {
                _early.Remove(++_received);
                _waiting.Enqueue(next);
                if (next.From != _screen.LocalPlayerId) continue;
                _unconfirmed.RemoveAt(0); // the server takes a player's messages in order
                _confirmed++;
            }
            bool missing = number > _received + 1;
            if (missing && !_missing) HasNews = true; // ask for it at once
            _missing = missing;
            if (!missing && completeUntil > ServerMs) ServerMs = completeUntil;
        }

        /// <summary>A stored round instead of messages from the network.</summary>
        public void Load(RoundRecord record)
        {
            foreach (var entry in record.Entries) _waiting.Enqueue(entry);
            ServerMs = record.LengthMs;
        }

        /// <summary>Takes what has arrived, once per frame before the screen's own steps.</summary>
        /// <param name="clockMs">This device's clock since GAME_BEGIN.</param>
        public void Pump(long clockMs)
        {
            ClockLeadMs = Math.Max(ClockLeadMs, ServerMs - clockMs);
            uint behind = (uint)Math.Max(0L, clockMs + ClockLeadMs - _screen.ElapsedMs);
            _screen.ClockBehindMs = behind;
            // After a stall the messages that piled up are taken at the pace at which the screen catches up, not all at once:
            // before each of its steps all that the judge knew before the same one.
            bool stalled = behind > StallMs;
            uint until = !stalled ? ServerMs : ServerMs > behind ? ServerMs - behind + Rule1BattleSimulation.MovementProjectionStepMs - 1 : 0;
            while (_waiting.Count > 0 && _waiting.Peek().Stamp <= until)
            {
                RoundEntry entry = _waiting.Dequeue();
                Judge.AdvanceTo(entry.Stamp);
                if (entry.From == BattleJudge.ServerSender || BattleJudge.IsOwnStatement(entry, _screen.NativeRule))
                {
                    if (entry.From != _screen.LocalPlayerId) _screen.ApplyRemoteMessage(entry.From, entry.Schema, entry.Body);
                    else if (entry.Schema == GameEventSchemas.PlayerUseBomb)
                    {
                        uint putAt = PlayerUseBombMessage.Parse(entry.Body).ClientTime;
                        var bubble = _screen.Bombs.Find(b => b.OwnerId == entry.From && b.PlacedAtMs == putAt);
                        if (bubble != null)
                        {
                            bubble.OnItsWay = false;
                            // In the server's order, as at the judge: of two bubbles put into one cell at once a kick takes the first.
                            _screen.Bombs.Remove(bubble);
                            _screen.Bombs.Add(bubble);
                        }
                    }
                    if (entry.From != BattleJudge.ServerSender) Report(entry.Schema, entry.Body);
                }
                Judge.Apply(entry);
            }
            Judge.AdvanceTo(until);

            foreach (var boss in Judge.Sim.Bosses)
            {
                var shown = _screen.Bosses.Find(b => b.BossId == boss.BossId);
                if (shown == null) continue;
                shown.PosX = boss.PosX;
                shown.PosY = boss.PosY;
            }
            // Only while both are at the same moment: a judge that still waits for the network does not know yet what has landed.
            if (stalled || ServerMs < _followAtMs || Judge.Sim.ElapsedMs + StallMs < _screen.ElapsedMs) return;
            _followAtMs = ServerMs + FollowEveryMs;
            Corrected += _screen.FollowJudge(Judge.Sim);
        }

        private void OnVerdict(ushort schema, byte[] body)
        {
            Report(schema, body);
            if (schema == GameEventSchemas.NotifyGameOver) return; // the round ends on the screen when the server says so
            _screen.ApplyRemoteMessage(Rule1BattleSimulation.JudgePlayerId, schema, body);
            if (schema != GameEventSchemas.NotifyBombExplode) return;
            // If two players kicked a bubble at the same moment it stands elsewhere on this screen. Gone is gone.
            foreach (var burst in BombExplodeMessage.Parse(body).Bombs)
            {
                bool Same(ActiveBomb b) => b.OwnerId == burst.PlayerId && b.PlacedAtMs == burst.ClientTime;
                if (!Judge.Sim.Bombs.Exists(Same)) _screen.Bombs.RemoveAll(Same);
            }
        }

        private void Report(ushort schema, byte[] body)
        {
            switch (schema)
            {
                case GameEventSchemas.NotifyBombExplode:
                    if (_screen.NativeRule != 6) return; // only the sculptures are counted by explosions
                    break;
                case GameEventSchemas.PlayerBeExploded:
                case GameEventSchemas.NotifyPlayerDie:
                case GameEventSchemas.NotifyPlayerKilled:
                case GameEventSchemas.NotifyPlayerSaved:
                case GameEventSchemas.NotifyPlayerGetItem:
                case GameEventSchemas.NotifyGameOver:
                case ExtendedGameEventSchemas.NotifyPlayerRelive:
                case ModeEventSchemas.NotifyPlayerGetBun:
                case ModeEventSchemas.NotifyPlayerPutBun:
                case ModeEventSchemas.PlayerBeHarmed:
                case ModeEventSchemas.NotifyNpcDropItem:
                    break;
                default:
                    return;
            }
            Facts.Add((schema, body));
        }
    }
}
