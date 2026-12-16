// TS 版（three.js プロトタイプ）で記録した「操作＋日ごとの状態」を C# で再生し、完全に一致することを確かめる。
// データの作り直し: tools/golden/run.sh
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using NUnit.Framework;

namespace GridCity.Sim.Tests
{
    public class GoldenTests
    {
        static string Dir => Path.Combine(TestContext.CurrentContext.TestDirectory, "Golden");

        public static IEnumerable<string> Files() =>
            Directory.Exists(Path.Combine(AppContext.BaseDirectory, "Golden"))
                ? Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Golden"), "*.json.gz").Select(Path.GetFileName).OrderBy(x => x)!
                : Array.Empty<string>();

        [SetUp]
        public void Setup()
        {
            Records.Storage = null;
            TickFn.AutoSave = null;
        }

        [TestCaseSource(nameof(Files))]
        public void Replay(string file)
        {
            JsonNode root;
            using (var fs = File.OpenRead(Path.Combine(Dir, file)))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
                root = JsonNode.Parse(gz)!;
            var ops = root["ops"]!.AsArray();
            GameState? s = null;
            int snaps = 0;
            for (int i = 0; i < ops.Count; i++)
            {
                var op = ops[i]!.AsArray();
                string name = op[0]!.GetValue<string>();
                string at = $"op#{i} {op.ToJsonString()}";
                if (name == "snap")
                {
                    Compare(op[1]!, GoldenSnapshot.Take(s!), $"snap#{snaps} (hour {s!.Hour})");
                    snaps++;
                    continue;
                }
                switch (name)
                {
                    case "gen":
                    {
                        int seed = op[1]!.GetValue<int>();
                        string mode = op[2]!.GetValue<string>();
                        if (mode == "endless") s = Endless.CreateEndlessGame(seed);
                        else
                        {
                            s = MapGen.GenerateRegion(seed);
                            s.Mode = GameMode.Career;
                        }
                        break;
                    }
                    case "place":
                    {
                        var f = Actions.PlaceFacility(s!, Config.KindFromId(op[1]!.GetValue<string>()), op[2]!.GetValue<int>(), op[3]!.GetValue<int>());
                        Assert.That(f?.Id, Is.EqualTo(IntOrNull(op[4])), at);
                        break;
                    }
                    case "connect":
                    {
                        var l = Actions.Connect(s!, s!.Facilities[op[1]!.GetValue<int>()], s.Facilities[op[2]!.GetValue<int>()]);
                        Assert.That(l?.Id, Is.EqualTo(IntOrNull(op[3])), at);
                        break;
                    }
                    case "autoAdj":
                    {
                        var l = Actions.AutoConnectAdjacent(s!, s!.Facilities[op[1]!.GetValue<int>()]);
                        Assert.That(l?.Id, Is.EqualTo(IntOrNull(op[2])), at);
                        break;
                    }
                    case "fiber":
                    {
                        var p = Actions.PlanFiber(s!, s!.Facilities[op[1]!.GetValue<int>()], s.Facilities[op[2]!.GetValue<int>()]);
                        Assert.That(p.Ok, Is.EqualTo(op[3]!.GetValue<bool>()), at + " ok");
                        Assert.That(p.Cost, Is.EqualTo(op[4]!.GetValue<double>()), at + " cost");
                        Assert.That(p.Hops.Count, Is.EqualTo(op[5]!.GetValue<int>()), at + " hops");
                        Assert.That(p.Opgw, Is.EqualTo(op[6]!.GetValue<bool>()), at + " opgw");
                        Actions.LayFiber(s, p);
                        break;
                    }
                    case "upgrade":
                    {
                        bool ok = Actions.ApplyUpgrade(s!, s!.Facilities[op[1]!.GetValue<int>()], Config.UpgradeFromKey(op[2]!.GetValue<string>()));
                        Assert.That(ok, Is.EqualTo(op[3]!.GetValue<bool>()), at);
                        break;
                    }
                    case "rawRush":
                    {
                        // ボットが状態を直接書き換える緊急修理（UI の緊急修理とは別の簡易版）
                        var f = s!.Facilities[op[1]!.GetValue<int>()];
                        s.Money -= op[2]!.GetValue<double>();
                        f.Fault = 1;
                        break;
                    }
                    case "rawStage":
                        s!.Stage = op[1]!.GetValue<int>();
                        break;
                    case "refresh":
                        TickFn.Refresh(s!);
                        break;
                    case "tick":
                    {
                        var r = TickFn.Tick(s!);
                        var got = new JsonArray("tick", s!.Hour, s.Seed, s.Money, s.Stage, r.Completed?.Title, r.NewDay, r.EndlessOver);
                        if (!JsonNode.DeepEquals(Normalize(op), Normalize(got)))
                        {
                            // どこで食い違ったかを細かく出すため、直後にスナップショットがあればそれと比べる
                            if (i + 1 < ops.Count && ops[i + 1]![0]!.GetValue<string>() == "snap")
                                Compare(ops[i + 1]![1]!, GoldenSnapshot.Take(s), $"{at}\n  C#: {got.ToJsonString()}\n  snap (hour {s.Hour})");
                            Assert.Fail($"{at}\n  C#: {got.ToJsonString()}");
                        }
                        break;
                    }
                    default:
                        Assert.Fail("unknown op " + name);
                        break;
                }
            }
            TestContext.WriteLine($"{file}: {ops.Count} ops, {snaps} snapshots, final hour {s!.Hour}, stage {s.Stage}");
        }

        static int? IntOrNull(JsonNode? n) => n == null ? (int?)null : n.GetValue<int>();

        /// <summary>数値を double に揃える（TS の JSON は整数と小数を区別しない）</summary>
        static JsonNode? Normalize(JsonNode? n)
        {
            switch (n)
            {
                case null: return null;
                case JsonArray a: return new JsonArray(a.Select(Normalize).ToArray());
                case JsonObject o:
                {
                    var r = new JsonObject();
                    foreach (var kv in o) r[kv.Key] = Normalize(kv.Value);
                    return r;
                }
                case JsonValue v:
                    if (v.TryGetValue<double>(out var d)) return JsonValue.Create(d);
                    return JsonNode.Parse(v.ToJsonString());
            }
            return n;
        }

        /// <summary>最初の食い違いをパス付きで報告する</summary>
        static void Compare(JsonNode expected, JsonNode actual, string where)
        {
            var diffs = new List<string>();
            Diff(Normalize(expected), Normalize(actual), "$", diffs);
            var filter = Environment.GetEnvironmentVariable("GOLDEN_DIFF_FILTER");
            if (!string.IsNullOrEmpty(filter)) diffs = diffs.FindAll(d => d.StartsWith(filter));
            if (diffs.Count > 0) Assert.Fail($"{where}: {diffs.Count}件の差分\n" + string.Join("\n", diffs.Take(45)));
        }

        static void Diff(JsonNode? e, JsonNode? a, string path, List<string> diffs)
        {
            if (diffs.Count > 400) return;
            if (e == null || a == null)
            {
                if (e != a) diffs.Add($"{path}: TS={Show(e)} C#={Show(a)}");
                return;
            }
            if (e is JsonObject eo && a is JsonObject ao)
            {
                foreach (var kv in eo) Diff(kv.Value, ao[kv.Key], $"{path}.{kv.Key}", diffs);
                foreach (var kv in ao) if (!eo.ContainsKey(kv.Key)) diffs.Add($"{path}.{kv.Key}: TSになし");
                return;
            }
            if (e is JsonArray ea && a is JsonArray aa)
            {
                if (ea.Count != aa.Count) diffs.Add($"{path}: 長さ TS={ea.Count} C#={aa.Count}");
                for (int i = 0; i < Math.Min(ea.Count, aa.Count); i++) Diff(ea[i], aa[i], $"{path}[{i}]", diffs);
                return;
            }
            if (path.EndsWith(".tiles") && e is JsonValue && a is JsonValue)
            {
                var et = e.GetValue<string>().Split(',');
                var at = a.GetValue<string>().Split(',');
                for (int i = 0; i < Math.Min(et.Length, at.Length); i++)
                    if (et[i] != at[i]) diffs.Add($"{path}[{i}] (x={i % 128},z={i / 128}): TS={et[i]} C#={at[i]}");
                if (et.Length != at.Length) diffs.Add($"{path}: 長さ TS={et.Length} C#={at.Length}");
                return;
            }
            if (!JsonNode.DeepEquals(e, a)) diffs.Add($"{path}: TS={Show(e)} C#={Show(a)}");
        }

        static readonly System.Text.Json.JsonSerializerOptions Pretty = new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        static string Show(JsonNode? n)
        {
            var s = n?.ToJsonString(Pretty) ?? "null";
            return s.Length > 160 ? s.Substring(0, 160) + "…" : s;
        }
    }
}
