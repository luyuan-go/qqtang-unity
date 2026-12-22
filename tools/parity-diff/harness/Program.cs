// Differential harness for tools/run-parity-diff.ps1: replays the vectors written by the reference Go engine
// (tools/parity-diff/battleengine and tools/parity-diff/probe, run inside a temp copy of server/) through the
// client's C# battle core and compares every case. The vectors arrive on standard input, piped from the two dump
// programs; a saved copy can be given as a file name instead.
// Exit code: 0 identical, 1 difference found, 2 batch unusable (a dump did not finish, a kind of case is missing, or
// the replay stopped on an error).
// The line formats and the two deliberate normalisations are described in docs/HANDOFF_CLAUDE_CODE.md ("两端对照工具").
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Qqtang.Core.Battle;
using Qqtang.Core.Protocol;

internal static class ParityHarness
{
    private const int CellSize = 40;

    private static int _w, _h;
    private static BattleCell[] _cells;
    private static readonly List<(int r, int c)> _bombs = new List<(int, int)>();
    private static Rule1BattleSimulation _probeSim;

    private static readonly List<string> Kinds = new List<string>();
    private static readonly Dictionary<string, int> Total = new Dictionary<string, int>();
    private static readonly Dictionary<string, int> Bad = new Dictionary<string, int>();
    private static readonly Dictionary<string, List<string>> Samples = new Dictionary<string, List<string>>();

    // What the reference vectors actually exercise. A comparison that never meets a case proves nothing about it.
    private static readonly Dictionary<string, long> Coverage = new Dictionary<string, long>
    {
        ["corner slides"] = 0, ["blocked moves"] = 0, ["moves next to bubbles"] = 0, ["bubbles placed"] = 0, ["explosions"] = 0,
        ["chain explosions"] = 0, ["blocks opened"] = 0, ["walls damaged, still standing"] = 0,
        ["steps entering a bubble's cell"] = 0, ["walks ending trapped"] = 0,
        ["remote packets accepted"] = 0, ["remote packets dropped"] = 0, ["movement packets sent"] = 0,
        ["random walks"] = 0, ["random-walk steps"] = 0
    };

    // Counted for the report only (may be zero in a batch): packet-walk steps in which a bubble pass ran out and the
    // reference snapshot was aligned to the native frame order (tools/parity-diff/battleengine/zz_parity_export.go).
    private static long _passExpiryAlignedSteps;
    // Also for the report only: a box caught by a second explosion during its countdown, seen on the other player's client.
    private static long _boxesHitAgain;

    private static string _section = "";   // set by a K line: which walks follow ("random walks" or "scripted walks")
    private static int _dumpsCompleted;    // "PASS" lines: a dump program prints one after all its tests succeeded

    private static void Count(string kind, bool ok, Func<string> describe)
    {
        if (!Total.ContainsKey(kind)) { Kinds.Add(kind); Total[kind] = 0; }
        Total[kind]++;
        if (ok) return;
        Bad[kind] = Bad.GetValueOrDefault(kind) + 1;
        if (!Samples.TryGetValue(kind, out var list)) Samples[kind] = list = new List<string>();
        if (list.Count < 5) list.Add(describe());
    }

    private static BattleDirection Dir(string s)
    {
        switch (s)
        {
            case "U": return BattleDirection.Up;
            case "R": return BattleDirection.Right;
            case "D": return BattleDirection.Down;
            case "L": return BattleDirection.Left;
            default: return BattleDirection.None;
        }
    }

    private static BattleCell Cell(string token)
    {
        string[] parts = token.Split(':');
        var cell = new BattleCell();
        switch (parts[0])
        {
            case "o": cell.Collision = CellCollision.Open; cell.FlamePassable = true; break;
            case "s": cell.Collision = CellCollision.Solid; break;
            default: cell.Collision = CellCollision.Breakable; cell.Durability = (byte)(parts[0][0] - 'a'); cell.MapElementOccupied = true; break;
        }
        if (parts.Length > 1)
        {
            cell.NativeGridAttr = Convert.ToUInt32(parts[1], 16);
            cell.NativeGridAttrSet = true;
            cell.MapElementOccupied = true;
            cell.FlamePassable = (cell.NativeGridAttr & 0xF00u) != 0;
        }
        if (parts.Length > 2)
        {
            cell.NativePlayerExitAttr = Convert.ToUInt32(parts[2], 16);
            cell.NativePlayerExitAttrSet = true;
        }
        return cell;
    }

    /// <summary>Player 1 is the arbitrator when online; the scene clock starts at the 3000 ms round start.</summary>
    private static Rule1BattleSimulation NewSim(bool online, ushort localId = 1)
    {
        var map = new LoadedMapData { MapId = 1, NativeRule = 1, Width = (ushort)_w, Height = (ushort)_h, Cells = (BattleCell[])_cells.Clone() };
        var begin = new GameBeginData { GameId = 9, MapId = 1, ArbitratorPlayerId = 1, GameTimeMs = 240_000 };
        begin.Players.Add(new PlayerGameInfoData { PlayerId = 1, RoleId = 1, TeamId = 1 });
        begin.Players.Add(new PlayerGameInfoData { PlayerId = 2, RoleId = 2, TeamId = 2 });
        var sim = new Rule1BattleSimulation { IsOfflineSoloMode = !online };
        sim.Initialize(begin, map, localId, false);
        sim.SetElapsedMsForTest(3000);
        return sim;
    }

    private static void Place(BattleActor a, int x, int y)
    {
        a.PosX = a.PreviousPosX = x;
        a.PosY = a.PreviousPosY = y;
    }

    private static void PlaceAtCell(BattleActor a, string row, string col) =>
        Place(a, int.Parse(col) * CellSize + CellSize / 2, int.Parse(row) * CellSize + CellSize / 2);

    // ---- M: one movement update ----

    private static string PassString(BattleActor a) =>
        $"{(a.NativePassCollisionValid ? 1 : 0)} {a.NativePassCollisionCell.Row} {a.NativePassCollisionCell.Col} {a.NativePassCollisionStartedAt} " +
        $"{a.NativePassCollisionLastAt} {(a.NativePassActive ? 1 : 0)} {a.NativePassStartedAt} {a.NativePassDurationMs}";

    private static void Probe(string line)
    {
        int bar = line.IndexOf(" | ", StringComparison.Ordinal);
        string[] p = line.Substring(0, bar).Split(' ');
        string want = line.Substring(bar + 3);
        if (_probeSim == null)
        {
            _probeSim = NewSim(false);
            var parked = _probeSim.Actors.First(x => x.PlayerId != 1);
            Place(parked, (_w - 1) * CellSize + 20, (_h - 1) * CellSize + 20);
            uint id = 1;
            foreach (var b in _bombs)
                _probeSim.Bombs.Add(new ActiveBomb { BombId = id++, OwnerId = 2, Cell = new GridCell(b.r, b.c), Power = 1, ExplodeAtMs = 4_000_000_000 });
        }
        var sim = _probeSim;
        var a = sim.LocalActor;
        BattleDirection dir = Dir(p[3]);
        int x = int.Parse(p[1]), y = int.Parse(p[2]);
        Place(a, x, y);
        a.MoveRemainder = 0;
        a.Facing = dir;
        a.State = ActorLifeState.Active;
        sim.SetElapsedMsForTest(uint.Parse(p[5]));
        a.NativePassCollisionValid = p[6] == "1";
        a.NativePassCollisionCell = new GridCell(int.Parse(p[7]), int.Parse(p[8]));
        a.NativePassCollisionStartedAt = uint.Parse(p[9]);
        a.NativePassCollisionLastAt = uint.Parse(p[10]);
        a.NativePassActive = p[11] == "1";
        a.NativePassStartedAt = uint.Parse(p[12]);
        a.NativePassDurationMs = uint.Parse(p[13]);
        // The reference caps one update at 40 px (one cell).
        bool moved = sim.ProbeResolveNativeDisplacement(a, dir, Math.Min(CellSize, int.Parse(p[4])), true);
        string got = $"{a.PosX} {a.PosY} {(moved ? 1 : 0)} {PassString(a)}";
        Count("one movement update (collision, corner slide, bubble contact)", got == want,
            () => $"grid {_w}x{_h} bubbles [{string.Join(" ", _bombs)}]\n      in  : {line.Substring(0, bar)}\n      go  : {want}\n      c#  : {got}");

        string[] r = want.Split(' ');
        bool horizontal = p[3] == "R" || p[3] == "L";
        if (r[2] == "0") Coverage["blocked moves"]++;
        else if (horizontal ? int.Parse(r[1]) != y : int.Parse(r[0]) != x) Coverage["corner slides"]++;
        if (_bombs.Count > 0) Coverage["moves next to bubbles"]++;
    }

    // ---- P: position on a PLAYER_MOVE path ----

    private static void PathPosition(string line)
    {
        int bar = line.IndexOf(" | ", StringComparison.Ordinal);
        string[] p = line.Substring(0, bar).Split(' ');
        string want = line.Substring(bar + 3);
        var move = new NativeRemoteMove
        {
            TimeMs = uint.Parse(p[1]),
            CurrentX = int.Parse(p[2]), CurrentY = int.Parse(p[3]),
            CornerX = int.Parse(p[4]), CornerY = int.Parse(p[5]),
            EndX = int.Parse(p[6]), EndY = int.Parse(p[7]),
            Direction = Dir(p[8]), Speed = byte.Parse(p[9]), Moving = p[10] == "1"
        };
        Rule1BattleSimulation.NativeHumanPathPosition(in move, uint.Parse(p[11]), out int x, out int y);
        string got = $"{x} {y}";
        Count("remote path position at a given time", got == want, () => $"in: {line.Substring(0, bar)}\n      go: {want}\n      c#: {got}");
    }

    // ---- D: pixels walked in one update ----

    private static Rule1BattleSimulation _distanceSim;
    private static MethodInfo _consume;

    private static void Distance(string line)
    {
        int bar = line.IndexOf(" | ", StringComparison.Ordinal);
        string[] p = line.Substring(0, bar).Split(' ');
        string want = line.Substring(bar + 3);
        if (_distanceSim == null)
        {
            var current = (_w, _h, _cells);
            _w = 3; _h = 3;
            _cells = Enumerable.Repeat(new BattleCell { Collision = CellCollision.Open, FlamePassable = true }, 9).ToArray();
            _distanceSim = NewSim(false);
            (_w, _h, _cells) = current;
            _consume = typeof(Rule1BattleSimulation).GetMethod("ConsumeNativeMovementDistance", BindingFlags.NonPublic | BindingFlags.Instance)
                       ?? throw new MissingMethodException("Rule1BattleSimulation.ConsumeNativeMovementDistance was renamed; update the harness");
        }
        var a = _distanceSim.LocalActor;
        a.SpeedRate = byte.Parse(p[1]);
        a.MovementStatus = (MovementStatusKind)byte.Parse(p[2]);
        a.MoveRemainder = uint.Parse(p[4]);
        int distance = (int)_consume.Invoke(_distanceSim, new object[] { a, BattleDirection.Right, uint.Parse(p[3]) });
        string got = $"{distance} {a.MoveRemainder}";
        Count("pixels walked per update (speed table, remainder, status)", got == want, () => $"in: {line.Substring(0, bar)}\n      go: {want}\n      c#: {got}");
    }

    // ---- S: whole steps ----

    private static string Snapshot(Rule1BattleSimulation sim, uint tick)
    {
        var b = new StringBuilder();
        foreach (var actor in sim.Actors.OrderBy(x => x.PlayerId))
            b.Append(actor.PosX).Append(',').Append(actor.PosY).Append(',').Append((int)actor.State).Append(';');
        b.Append('b');
        foreach (int cell in sim.Bombs.Select(x => x.Cell.Row * sim.Map.Width + x.Cell.Col).OrderBy(x => x)) b.Append('.').Append(cell);
        b.Append(";f");
        // The reference keeps one flame record per cell; the client keeps one per bubble arm. Compare covered cells.
        foreach (int cell in sim.Flames.Select(x => x.Cell.Row * sim.Map.Width + x.Cell.Col).Distinct().OrderBy(x => x)) b.Append('.').Append(cell);
        b.Append(";g");
        // The reference opens a destroyed block at the end of a step (step.go: clock advance, then expireMapRetirements);
        // the client does it first thing in the next Step, before placement, explosions and movement. A block that is
        // due on the next step is therefore reported as already open.
        foreach (var cell in sim.Map.Cells)
            b.Append(cell.RetireAtMs != 0 && cell.RetireAtMs <= sim.ElapsedMs + tick ? 'o'
                : cell.Collision == CellCollision.Breakable ? (char)('a' + cell.Durability) : "obs"[(int)cell.Collision]);
        return b.ToString();
    }

    private static string DropOtherActor(string snapshot)
    {
        int first = snapshot.IndexOf(';');
        return snapshot.Substring(0, first + 1) + snapshot.Substring(snapshot.IndexOf(';', first + 1));
    }

    /// <summary>The map part of a snapshot, open or not. Other clients are only told of a box when it is destroyed.</summary>
    private static string StandingCells(string snapshot) =>
        string.Concat(snapshot.Substring(snapshot.LastIndexOf('g') + 1).Select(c => c == 'o' ? 'o' : 'x'));

    private static string FirstDifference(string want, string got)
    {
        string[] w = want.Split(';'), g = got.Split(';');
        if (w.Length != g.Length) return "shape";
        if (w[0] != g[0]) return w[0].Split(',')[2] != g[0].Split(',')[2] ? "local player state" : "local player position";
        if (w[1] != g[1]) return "other player";
        if (w[2] != g[2]) return "bubbles";
        if (w[3] != g[3]) return "flames";
        return "map cells";
    }

    private static int _walkIndex;

    private static void Walk(string header, TextReader reader)
    {
        var steps = new List<string[]>();
        string line;
        while ((line = reader.ReadLine()) != null && line != "E") steps.Add(line.Split(' '));
        _walkIndex++;
        CountWalkCoverage(steps);
        ReplayWalk(header, steps, online: false);
        ReplayWalk(header, steps, online: true);
    }

    private static void ReplayWalk(string header, List<string[]> steps, bool online)
    {
        string[] p = header.Split(' ');
        uint tick = uint.Parse(p[1]);
        var sim = NewSim(online);
        var a = sim.LocalActor;
        var other = sim.Actors.First(x => x.PlayerId != 1);
        PlaceAtCell(a, p[5], p[6]);
        PlaceAtCell(other, p[7], p[8]);
        a.SpeedRate = byte.Parse(p[2]);
        a.BombCapacity = byte.Parse(p[3]);
        a.BombPower = byte.Parse(p[4]);
        a.MoveRemainder = 0;
        other.SpeedRate = 1;
        other.BombCapacity = 1;
        other.BombPower = 1;
        // The idle player's own client. It gets every message of the arbitrating player in the same step.
        var peer = online && _cells.Any(c => c.Collision == CellCollision.Breakable) ? NewSim(true, localId: 2) : null;
        var peerDue = new uint[_cells.Length];
        string detail = null, peerDetail = null;
        for (int step = 0; step < steps.Count && detail == null; step++)
        {
            string[] t = steps[step];
            sim.Step(tick, Dir(t[1]), t[2] == "1");
            string got = Snapshot(sim, tick), want = t[3];
            // Online, the idle peer is a remote human: only its own client reports its hits, so it is left out.
            if (online) { got = DropOtherActor(got); want = DropOtherActor(want); }
            if (got != want)
                detail = $"walk #{_walkIndex} (S tick rate capacity power startRow startCol: {header.Substring(2)}) grid {_w}x{_h}, " +
                         $"first difference at step {step} [{FirstDifference(want, got)}], input {t[1]} place={t[2]}\n      go: {want}\n      c#: {got}";
            if (peer == null || peerDetail != null) continue;
            peer.Step(tick, BattleDirection.None, false);
            foreach (var e in sim.OutgoingPeerEvents) peer.ApplyRemoteMessage(1, e.schemaId, e.body);
            string peerCells = StandingCells(Snapshot(peer, tick)), wantCells = StandingCells(t[3]);
            if (peerCells != wantCells)
                peerDetail = $"walk #{_walkIndex} grid {_w}x{_h}, first difference at step {step}\n      go: {wantCells}\n      c#: {peerCells}";
            for (int i = 0; i < peerDue.Length; i++)
            {
                uint due = peer.Map.Cells[i].RetireAtMs;
                if (peerDue[i] != 0 && due > peerDue[i]) _boxesHitAgain++;
                peerDue[i] = due;
            }
        }
        if (peer != null) Count("boxes standing on the other player's client", peerDetail == null, () => peerDetail);
        Count(_section + (online ? ": whole steps, online code path (local player arbitrates)" : ": whole steps, offline code path"), detail == null, () => detail);
    }

    private static void CountWalkCoverage(List<string[]> steps)
    {
        if (_section == "random walks")
        {
            Coverage["random walks"]++;
            Coverage["random-walk steps"] += steps.Count;
        }
        HashSet<string> previousBombs = null;
        string previousGrid = null;
        bool wasOnBubble = false;
        string[] last = null;
        foreach (string[] t in steps)
        {
            string[] s = t[3].Split(';');
            string[] actor = s[0].Split(',');
            var bombs = new HashSet<string>(s[2].Split('.').Skip(1));
            bool onBubble = bombs.Contains((int.Parse(actor[1]) / CellSize * _w + int.Parse(actor[0]) / CellSize).ToString());
            if (previousBombs != null)
            {
                Coverage["bubbles placed"] += bombs.Count(b => !previousBombs.Contains(b));
                int gone = previousBombs.Count(b => !bombs.Contains(b));
                if (gone > 0) Coverage["explosions"]++;
                if (gone > 1) Coverage["chain explosions"]++;
                if (s[4] != previousGrid)
                    Coverage[s[4].Count(c => c == 'o') > previousGrid.Count(c => c == 'o') ? "blocks opened" : "walls damaged, still standing"]++;
                // The centre enters a cell that already held a bubble (a pass, or stepping back onto the own bubble).
                if (onBubble && !wasOnBubble && bombs.SetEquals(previousBombs)) Coverage["steps entering a bubble's cell"]++;
            }
            previousBombs = bombs;
            previousGrid = s[4];
            wasOnBubble = onBubble;
            last = actor;
        }
        if (last != null && last[2] != "0") Coverage["walks ending trapped"]++;
    }

    // ---- R: receiver side ----

    private static void RemoteStream(string header, TextReader reader)
    {
        string[] h = header.Split(' ');
        uint tick = uint.Parse(h[1]);
        var sim = NewSim(online: true);
        var remote = sim.Actors.First(x => x.PlayerId != 1);
        Place(sim.LocalActor, 20, 20);
        PlaceAtCell(remote, h[2], h[3]);
        string acceptDetail = null, positionDetail = null;
        int step = 0;
        string line;
        while ((line = reader.ReadLine()) != null && line != "E")
        {
            string[] t = line.Split(' ');
            if (t[0] == "m")
            {
                var move = new NativeRemoteMove
                {
                    Sequence = ushort.Parse(t[1]), TimeMs = uint.Parse(t[2]),
                    CurrentX = int.Parse(t[3]), CurrentY = int.Parse(t[4]), CornerX = int.Parse(t[5]), CornerY = int.Parse(t[6]),
                    EndX = int.Parse(t[7]), EndY = int.Parse(t[8]), Direction = Dir(t[9]), Speed = byte.Parse(t[10]),
                    Moving = t[11] == "1", Forced = t[12] == "1"
                };
                bool got = sim.ReconcileRemoteMovementPath(remote, move);
                Coverage[t[14] == "1" ? "remote packets accepted" : "remote packets dropped"]++;
                if (acceptDetail == null && got != (t[14] == "1"))
                    acceptDetail = $"step {step}: {line} (0 dropped, 1 accepted, 2 invalid) -> c# accepted={got}";
            }
            else
            {
                sim.Step(tick, BattleDirection.None, false);
                if (positionDetail == null && (remote.PosX != int.Parse(t[1]) || remote.PosY != int.Parse(t[2])))
                    positionDetail = $"step {step}: go {t[1]},{t[2]}  c# {remote.PosX},{remote.PosY}";
                step++;
            }
        }
        Count("remote packets: accepted or dropped (stale, reordered, duplicate)", acceptDetail == null, () => acceptDetail);
        Count("remote player position per step", positionDetail == null, () => positionDetail);
    }

    // ---- V: sender side ----

    private static void MoveSamples(string header, TextReader reader)
    {
        string[] p = header.Split(' ');
        uint tick = uint.Parse(p[1]);
        var sim = NewSim(online: true);
        var a = sim.LocalActor;
        PlaceAtCell(a, p[5], p[6]);
        PlaceAtCell(sim.Actors.First(x => x.PlayerId != 1), p[7], p[8]);
        a.SpeedRate = byte.Parse(p[2]);
        a.BombCapacity = byte.Parse(p[3]);
        a.BombPower = byte.Parse(p[4]);
        a.MoveRemainder = 0;
        string detail = null;
        int step = 0;
        string line;
        while ((line = reader.ReadLine()) != null && line != "E")
        {
            if (line == "X") { _passExpiryAlignedSteps++; continue; }
            if (detail != null) continue;
            string[] t = line.Split(' ');
            sim.Step(tick, Dir(t[1]), t[2] == "1");
            if (t[3] == "-1") continue; // the step the player is hit: the reference dump does not cover the hit checkpoint
            var got = new StringBuilder();
            int n = 0;
            foreach (var e in sim.OutgoingPeerEvents)
            {
                if (e.schemaId != GameEventSchemas.PlayerMove) continue;
                foreach (var entry in PlayerMoveMessage.Parse(e.body).Entries)
                {
                    var m = entry.Move;
                    got.Append(' ').Append(m.Sequence).Append(' ').Append(m.TimeStamp).Append(' ').Append(m.CurrentPosX).Append(' ').Append(m.CurrentPosY)
                       .Append(' ').Append(m.CornerPosX).Append(' ').Append(m.CornerPosY).Append(' ').Append(m.EndPosX).Append(' ').Append(m.EndPosY)
                       .Append(' ').Append(m.WalkAndDirection).Append(' ').Append(m.Speed);
                    n++;
                }
            }
            Coverage["movement packets sent"] += n;
            string gotLine = n + got.ToString(), wantLine = string.Join(" ", t.Skip(3));
            if (gotLine != wantLine)
                detail = $"(V tick rate capacity power startRow startCol: {header.Substring(2)}) grid {_w}x{_h}, first difference at step {step}, " +
                         $"input {t[1]} place={t[2]}\n      fields: count [sequence time currentX currentY cornerX cornerY endX endY walk speed]\n      go: {wantLine}\n      c#: {gotLine}";
            step++;
        }
        Count("movement packets sent per step (every field)", detail == null, () => detail);
    }

    private static void ReadVectors(TextReader reader)
    {
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line == "PASS") { _dumpsCompleted++; continue; }
            if (line.Length == 0) continue;
            switch (line[0])
            {
                case 'G':
                {
                    string[] p = line.Split(' ');
                    _w = int.Parse(p[1]);
                    _h = int.Parse(p[2]);
                    _cells = new BattleCell[_w * _h];
                    for (int i = 0; i < _cells.Length; i++) _cells[i] = Cell(p[3 + i]);
                    _probeSim = null;
                    break;
                }
                case 'B':
                {
                    string[] p = line.Split(' ');
                    _bombs.Clear();
                    for (int i = 0; i < int.Parse(p[1]); i++) _bombs.Add((int.Parse(p[2 + i * 2]), int.Parse(p[3 + i * 2])));
                    _probeSim = null;
                    break;
                }
                case 'K': _section = line.Substring(2); break;
                case 'M': Probe(line); break;
                case 'P': PathPosition(line); break;
                case 'D': Distance(line); break;
                case 'S': Walk(line, reader); break;
                case 'V': MoveSamples(line, reader); break;
                case 'R': RemoteStream(line, reader); break;
            }
        }
    }

    private static int Main(string[] args)
    {
        try
        {
            using (TextReader reader = args.Length == 1
                       ? new StreamReader(args[0])
                       : new StreamReader(Console.OpenStandardInput(), Encoding.ASCII, false, 1 << 20))
                ReadVectors(reader);
        }
        catch (Exception e)
        {
            // Vectors cut off in mid-line (a dump program was stopped), or an exception inside the client core.
            // Either way this batch proves nothing. Running it again tells the two apart: only the second one repeats.
            Console.WriteLine("UNUSABLE: stopped on an error while replaying the vectors: " + e);
            return 2;
        }

        int failures = 0;
        foreach (string kind in Kinds)
        {
            int bad = Bad.GetValueOrDefault(kind);
            failures += bad;
            Console.WriteLine($"{(bad == 0 ? "MATCH   " : "MISMATCH")} {kind}: {Total[kind] - bad:N0}/{Total[kind]:N0} identical");
            if (Samples.TryGetValue(kind, out var list))
                foreach (string s in list) Console.WriteLine("    - " + s);
        }
        Console.WriteLine("covered: " + string.Join(", ", Coverage.Select(kv => $"{kv.Key} {kv.Value:N0}")) +
                          $", packet steps aligned for pass expiry {_passExpiryAlignedSteps:N0}, boxes hit again during their countdown {_boxesHitAgain:N0}");
        // One tab-separated line for tools/run-parity-diff.ps1 to add up across batches.
        Console.WriteLine("TOTALS\t" + string.Join("\t", Kinds.Select(k => $"{k}={Total[k]}").Concat(Coverage.Select(kv => $"{kv.Key}={kv.Value}"))
            .Append($"packet steps aligned for pass expiry={_passExpiryAlignedSteps}").Append($"boxes hit again during their countdown={_boxesHitAgain}")));

        var missing = Coverage.Where(kv => kv.Value == 0).Select(kv => kv.Key).ToList();
        if (_dumpsCompleted != 2 || Kinds.Count != 11 || missing.Count > 0)
        {
            Console.WriteLine($"UNUSABLE: {_dumpsCompleted} of 2 reference dumps finished, {Kinds.Count} of 11 comparison groups seen, " +
                              $"cases never exercised: [{string.Join(", ", missing)}]");
            return 2;
        }
        Console.WriteLine(failures == 0 ? "RESULT: client core is identical to the reference engine on every case." : $"RESULT: {failures} case(s) differ.");
        return failures == 0 ? 0 : 1;
    }
}
