// 街の成長（TS 版 src/sim/city.ts）
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    public static class CityGrowth
    {
        /// <summary>都市の開発開始条件（ストーリー: ステージ / フリー: 経過日数）</summary>
        public static bool CityUnlocked(GameState s, City c)
        {
            if (s.IsOpenWorld) return s.Hour / 24 >= c.UnlockStage;
            if (s.Mode == GameMode.Scenario) return c.Active;
            return s.Stage >= c.UnlockStage;
        }

        /// <summary>新しい都市の開発を開始する</summary>
        public static void ActivateCities(GameState s, Rng rng)
        {
            for (int i = 0; i < s.Cities.Count; i++)
            {
                var c = s.Cities[i];
                if (c.Active || !CityUnlocked(s, c)) continue;
                c.Active = true;
                c.R = Math.Max(c.R, 5);
                int n = MapGen.SeedCity(s, i, rng);
                s.Dirty = true;
                s.AddLog($"🏙️ {c.Name}の開発が始まりました（{n}棟）。送電線と通信網を延ばして電気を届けましょう！", LogLevel.Good, LogCat.City);
            }
        }

        /// <summary>1日ごとの街の成長（新築・高層化・空き家化）</summary>
        public static void GrowCity(GameState s, Rng rng)
        {
            ActivateCities(s, rng);
            var st = s.Stats;
            double sat = st.Satisfaction / 100;
            int added = 0;
            var pn = new int[s.Cities.Count];
            var pp = new int[s.Cities.Count];
            foreach (var b in s.Buildings.Values)
            {
                int ci = b.City >= 0 && b.City < pn.Length ? b.City : 0;
                pn[ci]++;
                if (b.Powered) pp[ci]++;
            }
            bool boom = Missions.StoryBoom(s);
            double growthMul = s.IsOpenWorld ? 1.4 : boom ? Missions.BOOM_MUL : 1;
            if (boom && s.BoomNoted != s.Stage)
            {
                s.BoomNoted = s.Stage;
                s.AddLog("📈 電気が安定した街に企業や住民が集まり、好景気になりました！ 街の成長が早まります。", LogLevel.Good, LogCat.City);
            }

            for (int ci = 0; ci < s.Cities.Count; ci++)
            {
                var c = s.Cities[ci];
                if (!c.Active) continue;
                double elect = pn[ci] != 0 ? (double)pp[ci] / pn[ci] : 0;
                // 開発範囲の拡大（電化率が低い町は伸びない）
                double grow = (0.15 + 0.9 * sat * elect) * growthMul;
                c.R = Math.Min(c.MaxR, c.R + grow);

                double r = Math.Ceiling(c.R);
                var candidates = new List<(int x, int z)>();
                for (int z = (int)Math.Floor(c.Z - r); z <= c.Z + r; z++)
                    for (int x = (int)Math.Floor(c.X - r); x <= c.X + r; x++)
                    {
                        var t = s.TileAt(x, z);
                        if (t == null || t.Zone == null || t.T != Terrain.Grass || t.Bld >= 0 || t.Fac >= 0) continue;
                        if (MapGen.CityDist(c, x, z) > c.R) continue;
                        if (!MapGen.AdjacentRoad(s, x, z)) continue;
                        candidates.Add((x, z));
                    }
                double maxNew = Js.Round((4 + 14 * sat) * growthMul);
                int cAdded = 0;
                for (int i = candidates.Count - 1; i > 0; i--)
                {
                    int j = rng.Int(i + 1);
                    var tmp = candidates[i];
                    candidates[i] = candidates[j];
                    candidates[j] = tmp;
                }
                foreach (var p in candidates)
                {
                    if (cAdded >= maxNew) break;
                    bool cov = Power.HasPoleNearby(s, p.x, p.z);
                    double pr = (cov ? 0.22 : 0.05) * (0.3 + 0.7 * sat);
                    if (!rng.Chance(pr)) continue;
                    MapGen.SpawnBuilding(s, p.x, p.z, s.TileAt(p.x, p.z)!.Zone!.Value, rng, 1, ci);
                    cAdded++;
                }
                added += cAdded;
            }
            s.DevRadius = s.Cities.Count > 0 ? s.Cities[0].R : s.DevRadius;

            // 高層化 / 空き家化
            int upgraded = 0;
            int abandoned = 0;
            foreach (var b in s.Buildings.ValueList())
            {
                if (b.Powered && b.OutToday == 0 && b.Level < Config.MaxLevel(b.Zone))
                {
                    var c = b.City >= 0 && b.City < s.Cities.Count ? s.Cities[b.City] : (s.Cities.Count > 0 ? s.Cities[0] : null);
                    double d = c != null ? MapGen.CityDist(c, b.X, b.Z) : 99;
                    double p = (b.Zone == Zone.C ? 0.05 : 0.025) * (d < 10 ? 1.6 : 1) * sat * (b.Level == 1 ? 1 : 0.4) * growthMul;
                    if (rng.Chance(p))
                    {
                        b.Level++;
                        upgraded++;
                        s.Dirty = true;
                    }
                }
                double age = (s.Hour - b.Born) / 24.0;
                bool leave =
                    (b.EverPowered && b.OutStreak >= 48 && rng.Chance(0.25)) ||
                    (!b.EverPowered && age > 12 && rng.Chance(0.08));
                if (leave)
                {
                    s.Buildings.Remove(b.Id);
                    s.TileAt(b.X, b.Z)!.Bld = -1;
                    abandoned++;
                    s.Dirty = true;
                }
                b.OutToday = 0;
            }
            if (added != 0 || upgraded != 0) s.AddLog($"🏘️ 新築{added}棟・建て替え{upgraded}棟。街が成長しています。", LogLevel.Info, LogCat.City);
            if (abandoned != 0) s.AddLog($"🏚️ 電気が来ないため{abandoned}棟が街を去りました…", LogLevel.Bad, LogCat.City);
        }

        /// <summary>都市ごとの電化率</summary>
        public static double CityElectrification(GameState s, int ci)
        {
            int n = 0, p = 0;
            foreach (var b in s.Buildings.Values)
            {
                if (b.City != ci) continue;
                n++;
                if (b.Powered) p++;
            }
            return n != 0 ? (double)p / n : 0;
        }
    }
}
