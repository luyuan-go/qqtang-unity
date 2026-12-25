"""Would the sync tests notice a fault? Breaks the judged-round code in a copy, one place at a time, and runs the tests on it.

    python tools/sync-breakages.py            every breakage, about two minutes
    python tools/sync-breakages.py name ...   only these

Each one must be noticed; "none" is the unbroken code and must pass. Nothing in the repository is changed. If a place to
break is no longer found, the code there was rewritten: name the new place here.
"""
import os
import shutil
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
SIM, ROUND, JUDGE = (f"Core/Battle/{name}.cs" for name in ("Rule1BattleSimulation", "JudgedRound", "BattleJudge"))
WALK, REVIEW = "Core/Battle/Rule1BattleSimulation.NativeMovement.cs", "RoundReview.cs"
SOAK_ROUNDS = 600

BREAKAGES = {
    "none": None,
    # The numbered stream and the pace.
    "gap-ignored": (ROUND, "while (_early.TryGetValue(_received + 1, out var next))",
                    "if (_early.Count > 0 && number - 1 > _received) while (!_early.ContainsKey(_received + 1)) _received++;\n            while (_early.TryGetValue(_received + 1, out var next))"),
    "no-pace-after-stall": (ROUND, "bool stalled = behind > StallMs;", "bool stalled = false;"),
    "clock-lead-ignored": (ROUND, "ClockLeadMs = Math.Max(ClockLeadMs, ServerMs - clockMs);", ""),
    "screen-before-judge": (ROUND, "                Judge.AdvanceTo(entry.Stamp);\n", ""),
    "replay-one-step-late": (ROUND, " + Rule1BattleSimulation.MovementProjectionStepMs - 1", ""),
    # Who decides.
    "forged-verdict-believed": (JUDGE, "if (Sim.IsFinished || (entry.From != ServerSender && !IsOwnStatement(entry, Sim.NativeRule))) return;", "if (Sim.IsFinished) return;"),
    "own-death-decided-here": (SIM, "|| (ArbitratorPlayerId == JudgePlayerId && !isJudge)) continue;", ") continue;"),
    "own-burst-decided-here": (SIM, "if (!authority && ArbitratorPlayerId == JudgePlayerId) return;", ""),
    "death-in-rule-7-not-believed": (SIM, "senderPlayerId != JudgePlayerId && !ApplyDurabilityDeathReport", "!ApplyDurabilityDeathReport"),
    "claimed-speed-believed": (WALK, "ArbitratorPlayerId != JudgePlayerId && ", ""),
    # What the screen shows.
    "stop-not-shown": (ROUND, "if (entry.From != _screen.LocalPlayerId) _screen.ApplyRemoteMessage(",
                       "if (entry.From != _screen.LocalPlayerId && (entry.Schema != GameEventSchemas.PlayerMove || (PlayerMoveMessage.Parse(entry.Body).Entries[0].Move.WalkAndDirection & 0x10) != 0)) _screen.ApplyRemoteMessage("),
    "never-put-right": (ROUND, "Corrected += _screen.FollowJudge(Judge.Sim);", ""),
    "put-right-too-early": (ROUND, " || Judge.Sim.ElapsedMs + StallMs < _screen.ElapsedMs", ""),
    "wall-hits-compared": (SIM, "(c.Durability > 0 ? 256 : 0)", "(c.Durability << 8)"),
    "push-unchecked": (SIM, "if (!(box.Pushable || box.PandaPushable) || way.Collision != CellCollision.Open || way.MapElementOccupied) return;", ""),
    "box-opens-when-heard-of": (SIM, "(ArbitratorPlayerId == JudgePlayerId ? hitAtMs : ElapsedMs)", "ElapsedMs"),
    "item-lands-at-once": (SIM, "LandsAtMs = bird.Time + PickupFlightMs(bird.Time, cell)", "LandsAtMs = bird.Time"),
    "item-in-the-air-lost": (SIM, "if (gone != 0 && ArbitratorPlayerId == JudgePlayerId &&", "if (gone == uint.MaxValue &&"),
    # A bubble that the server has not heard of yet.
    "unheard-bubble-burst": (SIM, "if ((onColumn || onRow) && !Bombs[i].OnItsWay) Bombs.RemoveAt(i);", "if (onColumn || onRow) Bombs.RemoveAt(i);"),
    "unheard-bubble-kicked": (SIM, "Bombs.Find(b => !b.OnItsWay && b.Cell.Row == mb.FromRow", "Bombs.Find(b => b.Cell.Row == mb.FromRow"),
    "unheard-bubble-thrown": (SIM, "Bombs.Find(b => !b.OnItsWay && b.Cell.Row == kick.FromRow", "Bombs.Find(b => b.Cell.Row == kick.FromRow"),
    "own-bubble-out-of-order": (ROUND, "                            _screen.Bombs.Remove(bubble);\n                            _screen.Bombs.Add(bubble);\n", ""),
    "unheard-bubble-stops-box": (SIM, "Bombs.Exists(b => !b.OnItsWay && b.Cell.Equals(dst))", "HasBombAt(dst)"),
    # The review of stored rounds.
    "review-after-the-end": (REVIEW, "if (judge.Sim.IsFinished) break;", ""),
    "review-forgets-revival": (REVIEW, "r.at + 10_000 > from", "r.at + 1 > from"),
    "review-forgets-late-report": (REVIEW, " || h.heard >= at", ""),
}

PROJECT = """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
<Nullable>disable</Nullable><NoWarn>$(NoWarn);CS0649;CS0168;CS0219;CS0162</NoWarn></PropertyGroup></Project>"""
MAIN = """using System;
string maps = args[0];
void Try(string name, Action test)
{
    try { test(); }
    catch (Exception e) { Console.Out.Flush(); Console.WriteLine("NOTICED by " + name + ": " + e.Message.Split('\\n')[0]); Environment.Exit(1); }
}
Try("the judge's tests", () => Qqtang.Core.Tests.BattleJudgeTests.RunAll(_ => { }));
Try("the round tests", () => Qqtang.Core.Tests.JudgedRoundTests.RunAll(_ => { }, maps));
Try("the many rounds", () => Qqtang.Core.Tests.JudgedRoundTests.Soak(int.Parse(args[1]), 1, maps));
"""


def run(command, folder):
    return subprocess.run(command, cwd=folder, capture_output=True, text=True, encoding="utf-8", errors="replace")


def check(name, base):
    folder = os.path.join(base, name)
    scripts = os.path.join(ROOT, "client", "Assets", "Scripts", "Core")
    shutil.copytree(scripts, os.path.join(folder, "Core"), ignore=shutil.ignore_patterns("*.meta"))
    for path in ("client/CoreTests/JudgedRoundTests.cs", "client/CoreTests/BattleJudgeTests.cs", "tools/review-round/RoundReview.cs"):
        shutil.copy(os.path.join(ROOT, path), folder)
    if BREAKAGES[name]:
        file, old, new = BREAKAGES[name]
        path = os.path.join(folder, file)
        with open(path, encoding="utf-8-sig") as f:
            text = f.read()
        if text.count(old) != 1:
            return False, f"the place to break is there {text.count(old)} times"
        with open(path, "w", encoding="utf-8") as f:
            f.write(text.replace(old, new))
    for file, text in (("broken.csproj", PROJECT), ("Main.cs", MAIN)):
        with open(os.path.join(folder, file), "w", encoding="utf-8") as f:
            f.write(text)
    built = run(["dotnet", "build", "-c", "Release", "-v", "q", "--nologo"], folder)
    if built.returncode:
        return False, "does not compile: " + next((line for line in built.stdout.splitlines() if "error" in line), "")[:300]
    maps = os.path.join(ROOT, "client", "Assets", "StreamingAssets", "LocalMaps")
    tests = run(["dotnet", os.path.join(folder, "bin", "Release", "net10.0", "broken.dll"), maps, str(SOAK_ROUNDS)], folder)
    said = [line for line in (tests.stdout + tests.stderr).splitlines() if line.strip()]
    noticed = next((line for line in said if line.startswith("NOTICED")), None)
    if name == "none":
        return tests.returncode == 0, noticed or "passes"
    if tests.returncode and not noticed:
        noticed = "NOTICED, it crashes: " + said[-1]
    return noticed is not None, (noticed or "NOT NOTICED")[:260]


def main():
    names = sys.argv[1:] or list(BREAKAGES)
    base = tempfile.mkdtemp(prefix="qqtang-sync-breakages-")
    try:
        with ThreadPoolExecutor(6) as pool:
            results = list(pool.map(lambda name: check(name, base), names))
    finally:
        shutil.rmtree(base, ignore_errors=True)
    for name, (good, what) in zip(names, results):
        print(f"{'ok ' if good else 'BAD'} {name}: {what}")
    bad = sum(not good for good, _ in results)
    print(f"{len(names) - bad} of {len(names)} as they should be")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
