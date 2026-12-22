// Looks through stored rounds for cheating (docs/HANDOFF_CLAUDE_CODE.md, "对局同步的新办法"):
//   dotnet run --project tools/review-round [-- <record.qrr or folder> [map folder]]
// Without arguments: everything in local-runtime/battle-records. Rounds with a player's report come first, then those with findings.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Qqtang.Core.Battle;
using Qqtang.Core.State;
using Qqtang.Tools;

Console.OutputEncoding = Encoding.UTF8;
string repo = Path.GetFullPath(Path.Combine(ThisFolder(), "..", ".."));
string target = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(repo, "local-runtime", "battle-records"));
string maps = args.Length > 1 ? args[1] : Path.Combine(repo, "client", "Assets", "StreamingAssets", "LocalMaps");
string[] files = Directory.Exists(target) ? Directory.GetFiles(target, "*.qrr", SearchOption.AllDirectories) : new[] { target };
if (files.Length == 0) { Console.WriteLine($"{target} 里没有战报"); return; }

// The server writes reports.jsonl beside the folders of the days.
string reportFile = new[] { target, Path.GetDirectoryName(target), Path.GetDirectoryName(Path.GetDirectoryName(target)) }
    .Where(f => f != null).Select(f => Path.Combine(f, "reports.jsonl")).FirstOrDefault(File.Exists);
var reports = (reportFile == null ? Array.Empty<string>() : File.ReadAllLines(reportFile))
    .Where(line => line.StartsWith('{') && line.EndsWith('}')) // a crash can leave half a line
    .Select(line => JsonDocument.Parse(line).RootElement).ToLookup(r => r.GetProperty("record").GetString());

var catalogs = new StaticCatalogs();
catalogs.LoadFromDirectories(maps);
var elements = MapDataLoader.LoadMapElementsPy(Path.Combine(maps, "mapElem.py"));
var shown = new List<(int reports, int findings, string text)>();
foreach (string file in files)
{
    var text = new StringBuilder(Path.GetRelativePath(repo, file));
    var reported = reports.Where(r => r.Key != null && file.Replace('\\', '/').EndsWith(r.Key, StringComparison.Ordinal)).SelectMany(r => r).ToList();
    var findings = new List<Finding>();
    try
    {
        var record = RoundRecord.Parse(File.ReadAllBytes(file));
        string Name(ushort id) => $"{record.Players.Find(p => p.id == id).uin}（画面上的 P{id}）";
        text.Append($"\n  {record.StartedUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} 房间 {record.RoomId} 地图 {catalogs.GetMapName((ushort)record.Begin.MapId)}（{record.Begin.MapId}） 时长 {Clock(record.LengthMs)} 玩家 {string.Join(" ", record.Players.Select(p => p.uin))}");
        foreach (var r in reported) text.Append($"\n  举报：{r.GetProperty("reporter").GetUInt32()} 在 {Clock(r.GetProperty("at_ms").GetUInt32())} 举报 {r.GetProperty("suspect").GetUInt32()}");
        if (record.RulesVersion != BattleJudge.RulesVersion)
            text.Append($"\n  这份战报是判定规则第 {record.RulesVersion} 版打的，本工具是第 {BattleJudge.RulesVersion} 版：请用当时的版本复查");
        else
        {
            var map = MapDataLoader.ParseMapBytes(record.Begin.MapId, File.ReadAllBytes(Path.Combine(maps, catalogs.MapsById[(ushort)record.Begin.MapId].FileName)), elements);
            findings = RoundReview.Of(record, map);
            foreach (var same in findings.GroupBy(f => (f.MayBeJustLag, f.PlayerId, f.Kind)).OrderBy(g => g.Key))
                text.Append($"\n  {Name(same.Key.PlayerId)} {same.First().Text}" + (same.First().AtMs == 0 ? "" :
                    $"。共 {same.Count()} 次：{string.Join(" ", same.Take(12).Select(f => Clock(f.AtMs)))}{(same.Count() > 12 ? " …" : "")}"));
            if (findings.Count == 0) text.Append("\n  没有发现可疑的地方");
        }
        uint from = findings.Count > 0 ? findings.OrderBy(f => f.MayBeJustLag).FirstOrDefault(f => f.AtMs > 0).AtMs
            : reported.Count > 0 ? reported[0].GetProperty("at_ms").GetUInt32() : 0;
        if (findings.Count + reported.Count > 0) text.Append($"\n  看录像：& \"{Path.Combine(repo, "local-runtime", "build", "QqtangDaoistClient.exe")}\" -replay \"{file}\" -replay-from {(from > 5000 ? from / 1000 - 5 : 0)}");
    }
    catch (Exception e) when (e is IOException || e is InvalidDataException || e is KeyNotFoundException)
    {
        text.Append("\n  读不了：" + e.Message);
    }
    shown.Add((reported.Count, findings.Count(f => !f.MayBeJustLag), text.ToString()));
}
foreach (var (_, _, text) in shown.OrderByDescending(s => s.reports).ThenByDescending(s => s.findings)) Console.WriteLine(text + "\n");
Console.WriteLine($"共 {files.Length} 局：{shown.Count(s => s.reports > 0)} 局有人举报，{shown.Count(s => s.findings > 0)} 局有可疑的地方");

static string Clock(uint ms) => $"{ms / 60000}:{ms / 1000 % 60:00}";
static string ThisFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path);
