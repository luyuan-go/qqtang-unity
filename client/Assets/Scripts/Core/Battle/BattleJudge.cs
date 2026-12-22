using System;
using System.Collections.Generic;
using Qqtang.Core.Protocol;

namespace Qqtang.Core.Battle
{
    /// <summary>One numbered message of a judged round, exactly as the server stamped, stored and forwarded it.</summary>
    public struct RoundEntry
    {
        /// <summary>Round time on the server's clock, in ms.</summary>
        public uint Stamp;
        /// <summary>The player it came from, or <see cref="BattleJudge.ServerSender"/>.</summary>
        public ushort From;
        public ushort Schema;
        public byte[] Body;
    }

    /// <summary>
    /// The referee of a judged round. The server only numbers, stores and forwards; every client, and later the replay
    /// tool, runs this code over the same messages in the same order and so reaches the same verdicts. Keep everything
    /// that can change a verdict in whole numbers: the platforms do not round floating point alike.
    /// </summary>
    public sealed class BattleJudge
    {
        /// <summary>Raise it with every change that can alter a verdict. Only clients with the same number judge a round together.</summary>
        public const ushort RulesVersion = 1;

        /// <summary>Sender of a message the server wrote itself (an item was used, a player left, ...).</summary>
        public const ushort ServerSender = 0xFFFF;

        private const uint StepMs = Rule1BattleSimulation.MovementProjectionStepMs;
        private readonly Action<ushort, byte[]> _verdict;

        public Rule1BattleSimulation Sim { get; } = new Rule1BattleSimulation();

        /// <param name="verdict">Called with every decision, in order: who exploded, who got an item, who died, the result.</param>
        public BattleJudge(GameBeginData begin, LoadedMapData map, bool usesFreeRule, Action<ushort, byte[]> verdict)
        {
            Sim.Initialize(begin, map, Rule1BattleSimulation.JudgePlayerId, usesFreeRule, judged: true);
            _verdict = verdict;
        }

        /// <summary>Runs the round up to a server time before which no further message can come.</summary>
        public void AdvanceTo(uint stamp)
        {
            while (!Sim.IsFinished && Sim.ElapsedMs + StepMs <= stamp)
            {
                Sim.Step(StepMs, BattleDirection.None, false);
                Deliver();
            }
        }

        /// <summary>Takes the next message in the server's order.</summary>
        public void Apply(in RoundEntry entry)
        {
            AdvanceTo(entry.Stamp);
            if (Sim.IsFinished || (entry.From != ServerSender && !IsOwnStatement(entry, Sim.NativeRule))) return;
            Sim.ApplyRemoteMessage(entry.From, entry.Schema, entry.Body);
            Deliver();
        }

        private void Deliver()
        {
            // The judge has no hands, so everything it says goes to peers and to the server alike; the result only to the server.
            for (int i = 0; i < Sim.OutgoingTcpEvents.Count; i++)
                _verdict(Sim.OutgoingTcpEvents[i].schemaId, Sim.OutgoingTcpEvents[i].body);
            Sim.OutgoingTcpEvents.Clear();
            Sim.OutgoingPeerEvents.Clear();
        }

        /// <summary>Everything a player may say besides PLAYER_MOVE: where its own id stands and the exact length.</summary>
        private static readonly Dictionary<ushort, (int idAt, int length)> Statements = new Dictionary<ushort, (int, int)>
        {
            [GameEventSchemas.PlayerUseBomb] = (0, 15),
            [GameEventSchemas.PlayerBeExploded] = (0, 11),
            [GameEventSchemas.RequestKillPlayer] = (0, 12),
            [GameEventSchemas.RequestSavePlayer] = (0, 12),
            [GameEventSchemas.RequestGetItem] = (0, 14),
            [ModeEventSchemas.RequestGetBun] = (0, 12),
            [ModeEventSchemas.RequestPutBun] = (0, 12),
            [ExtendedGameEventSchemas.RequestMoveBomb] = (0, 20),
            [ExtendedGameEventSchemas.RequestMoveMapElement] = (0, 15),
            [ModeEventSchemas.RequestPushMapElement] = (0, 16),
            [ModeEventSchemas.PlayerThrowBomb] = (9, 13),
            [ModeEventSchemas.RequestLaunchMachine] = (2, 8),
            [ModeEventSchemas.PlayerBeHarmed] = (0, 13),
            [GameEventSchemas.NotifyPlayerDie] = (0, 11)
        };

        /// <summary>Whether the numbered stream carries this kind of message. The rest (using an item, ...) is asked of the server as before.</summary>
        public static bool IsStatement(uint schema) =>
            schema == GameEventSchemas.PlayerMove || (schema <= ushort.MaxValue && Statements.ContainsKey((ushort)schema));

        /// <summary>
        /// What a player may say in a judged round: what it did and what happened to itself, under its own id. Outcomes come
        /// from the judge alone, so every client drops a forged one. A statement can still be a lie ("I was not hit"); that
        /// is what the stored record is reviewed for.
        /// </summary>
        public static bool IsOwnStatement(in RoundEntry entry, uint nativeRule)
        {
            byte[] body = entry.Body;
            if (entry.Schema == GameEventSchemas.PlayerMove)
            {
                if (body.Length < 7 || body.Length != 7 + body[2] * 22) return false;
                for (int i = 0; i < body[2]; i++)
                    if (((body[7 + i * 2] << 8) | body[8 + i * 2]) != entry.From) return false;
                return true;
            }
            if (!Statements.TryGetValue(entry.Schema, out var form) || body.Length != form.length) return false;
            if (((body[form.idAt] << 8) | body[form.idAt + 1]) != entry.From) return false;
            switch (entry.Schema)
            {
                case ModeEventSchemas.PlayerBeHarmed:
                    return nativeRule == 7 || nativeRule == 8;
                case GameEventSchemas.NotifyPlayerDie:
                    // Rules 7/8 report every lost layer this way. Without items: what falls down is not the victim's to say.
                    return (nativeRule == 7 || nativeRule == 8) && body[10] == 0;
                case ModeEventSchemas.PlayerThrowBomb:
                    return !PassiveFunctionProjectionData.IsProjectionBody(body); // the server's other use of this number
                default:
                    return true;
            }
        }
    }
}
