// マップ生成（TS 版 src/sim/mapgen.ts の移植）
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    public static class MapGen
    {
        static double ValueNoise(double x, double z, double scale, double seed)
        {
            double fx = x / scale;
            double fz = z / scale;
            double x0 = Math.Floor(fx);
            double z0 = Math.Floor(fz);
            double tx = fx - x0;
            double tz = fz - z0;
            static double S(double a) => a * a * (3 - 2 * a);
            double V(double i, double j) => Rng.Hash2(i * 7919 + seed, j * 104729 + seed);
            double a = V(x0, z0) * (1 - S(tx)) + V(x0 + 1, z0) * S(tx);
            double b = V(x0, z0 + 1) * (1 - S(tx)) + V(x0 + 1, z0 + 1) * S(tx);
            return a * (1 - S(tz)) + b * S(tz);
        }

        public static double DistToCenter(double x, double z) => Js.Hypot(x + 0.5 - Config.CITY_CENTER_X, z + 0.5 - Config.CITY_CENTER_Z);

        public static double CityDist(City c, double x, double z) => Js.Hypot(x + 0.5 - c.X, z + 0.5 - c.Z);

        /// <summary>開発済み（市街地）の範囲内か</summary>
        public static bool InDev(GameState s, double x, double z, double margin = 0)
        {
            foreach (var c in s.Cities) if (c.Active && CityDist(c, x, z) <= c.R + margin) return true;
            return false;
        }

        /// <summary>市街地範囲が変わったか判定するためのキー</summary>
        public static string DevKey(GameState s)
        {
            var parts = new List<string>();
            foreach (var c in s.Cities) parts.Add(c.Active ? Js.ToJsString(Math.Floor(c.R * 2)) : "-1");
            return string.Join(",", parts);
        }

        /// <summary>最も近い都市の番号</summary>
        public static int NearestCity(GameState s, double x, double z)
        {
            int best = 0;
            double bd = double.PositiveInfinity;
            for (int i = 0; i < s.Cities.Count; i++)
            {
                var c = s.Cities[i];
                double d = CityDist(c, x, z) / Math.Max(1, c.MaxR);
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        /// <summary>道路の格子: 6マスごと</summary>
        static bool IsRoadLine(int v) => ((v % 6) + 6) % 6 == 2;

        public static Zone ZoneFor(int x, int z, int seed)
        {
            double d = DistToCenter(x, z);
            if (d < 4.5) return Zone.C;
            // 南東側に工業地帯
            int dx = x - Config.CITY_CENTER_X;
            int dz = z - Config.CITY_CENTER_Z;
            if (d > 12 && dx > 2 && dz > 2) return Zone.I;
            if (d > 16 && dz < -10 && dx > 6) return Zone.I;
            double n = ValueNoise(x, z, 5, (double)seed + 3);
            if (d < 12 && n > 0.75) return Zone.C;
            return Zone.R;
        }

        public static GameState GenerateMap(int seed = 20261212)
        {
            var s = StateFn.CreateEmptyState(seed, Config.MAP_SIZE);
            var rng = new Rng(seed);
            int N = s.Size;
            s.Cities = new List<City> { new City { Name = "グリッド市", X = Config.CITY_CENTER_X, Z = Config.CITY_CENTER_Z, R = s.DevRadius, MaxR = 31, Active = true, UnlockStage = 0 } };

            // 川: 北から南へ蛇行
            for (int z = 0; z < N; z++)
            {
                double cx = 13 + Math.Sin(z / 9.0) * 3 + Math.Sin(z / 3.7 + 1) * 1.2;
                double w = 1.6 + ValueNoise(0, z, 6, seed) * 1.2;
                for (int x = 0; x < N; x++)
                    if (Math.Abs(x + 0.5 - cx) < w) s.TileAt(x, z)!.T = Terrain.Water;
            }
            // 北東の湖
            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                    if (Js.Hypot(x - 56, z - 7) < 4.5 + ValueNoise(x, z, 3, (double)seed + 9) * 2) s.TileAt(x, z)!.T = Terrain.Water;

            // 道路と区画
            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    var t = s.TileAt(x, z)!;
                    if (t.T == Terrain.Water) continue;
                    double d = DistToCenter(x, z);
                    if (x < 19)
                    {
                        // 川の西側は田園・森林
                        if (ValueNoise(x, z, 6, (double)seed + 1) > 0.55) t.T = Terrain.Forest;
                        continue;
                    }
                    if (d > 30)
                    {
                        if (ValueNoise(x, z, 6, (double)seed + 1) > 0.5) t.T = Terrain.Forest;
                        continue;
                    }
                    if (IsRoadLine(x) || IsRoadLine(z)) t.T = Terrain.Road;
                    else
                    {
                        t.Zone = ZoneFor(x, z, seed);
                        if (d > 24 && ValueNoise(x, z, 4, (double)seed + 2) > 0.7)
                        {
                            t.T = Terrain.Forest;
                            t.Zone = null;
                        }
                    }
                }

            // 初期の街並み
            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    var t = s.TileAt(x, z)!;
                    if (t.Zone == null || t.T != Terrain.Grass) continue;
                    if (DistToCenter(x, z) > s.DevRadius) continue;
                    if (!AdjacentRoad(s, x, z)) continue;
                    if (rng.Chance(0.55)) SpawnBuilding(s, x, z, t.Zone.Value, rng, DistToCenter(x, z) < 3 && t.Zone == Zone.C ? 2 : 1);
                }
            s.Seed = (int)Math.Floor(rng.Next() * 1e9);
            return s;
        }

        static readonly int[][] DIRS = { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } };

        public static bool AdjacentRoad(GameState s, int x, int z)
        {
            foreach (var d in DIRS)
            {
                var t = s.TileAt(x + d[0], z + d[1]);
                if (t != null && t.T == Terrain.Road) return true;
            }
            return false;
        }

        public static Building SpawnBuilding(GameState s, int x, int z, Zone zone, Rng rng, int level = 1, int city = 0)
        {
            var b = new Building
            {
                Id = s.NextId++, City = city, X = x, Z = z, Zone = zone, Level = level, Born = s.Hour, Demand = 0,
                Variant = rng.Int(1000),
            };
            s.Buildings.Set(b.Id, b);
            s.TileAt(x, z)!.Bld = b.Id;
            s.Dirty = true;
            return b;
        }

        // ---------------------------------------------------------------------------
        // 広域マップ（ストーリー／フリーモード）: 本店のある中央の街＋周りの4町・山脈・川・海
        // ---------------------------------------------------------------------------

        public const int REGION_SIZE = 128;

        /// <summary>中央の街（本店）を囲む4町。リング通信はこの順に隣どうしを結ぶ（北→東→南→西→北）</summary>
        public static readonly int[] RING_TOWNS = { 1, 4, 2, 3 };

        public static List<City> RegionCities(bool free) => new List<City>
        {
            new City { Name = "グリッド市", X = 64, Z = 64, R = 7, MaxR = 22, Active = true, UnlockStage = 0 },
            // free: unlockStage は「何日目に開発開始か」
            new City { Name = "山辺町", X = 64, Z = 19, R = 0, MaxR = 14, Active = false, UnlockStage = free ? 3 : 4 },
            new City { Name = "港湾市", X = 64, Z = 106, R = 0, MaxR = 15, Active = false, UnlockStage = free ? 6 : 5 },
            new City { Name = "川西町", X = 19, Z = 64, R = 0, MaxR = 13, Active = false, UnlockStage = free ? 10 : 5 },
            new City { Name = "風見町", X = 108, Z = 64, R = 0, MaxR = 13, Active = false, UnlockStage = free ? 14 : 6 },
        };

        /// <summary>中央の街と山辺町を隔てる山脈の中心線（z 座標）。x = 28〜100 に東西に伸びる</summary>
        public static double RidgeZ(double x) => 40 + Math.Sin(x / 8) * 2.2 + Math.Sin(x / 3.1) * 0.8;

        /// <summary>川（中央の街と川西町の間を南北に流れる）の中心線</summary>
        public static double RiverX(double z) => 46 + Math.Sin(z / 9) * 2.5 + Math.Sin(z / 3.7 + 1) * 1;

        static Zone RegionZone(City c, int ci, int x, int z, int seed)
        {
            double d = CityDist(c, x, z);
            if (d < 4.5) return Zone.C;
            double dx = x - c.X;
            double dz = z - c.Z;
            if (ci == 2)
            {
                // 港湾市: 海側は工業地帯
                if (d > 6 && dz > 3) return Zone.I;
            }
            else if (ci == 0)
            {
                if (d > 12 && dx > 2 && dz > 2) return Zone.I;
            }
            else if (ci == 4)
            {
                // 風見町: 東の外れに工場
                if (d > 8 && dx > 4) return Zone.I;
            }
            else if (ci == 1)
            {
                if (d > 9 && dz < -4) return Zone.I;
            }
            double n = ValueNoise(x, z, 5, (double)seed + 3 + ci);
            if (d < 10 && n > 0.75) return Zone.C;
            return Zone.R;
        }

        public static GameState GenerateRegion(int seed = 20261212, bool free = false)
        {
            var s = StateFn.CreateEmptyState(seed, REGION_SIZE);
            var rng = new Rng(seed);
            int N = s.Size;
            s.Cities = RegionCities(free);
            s.DevRadius = s.Cities[0].R;

            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    var t = s.TileAt(x, z)!;
                    // 海（南と南東）
                    double coast = 214 + Math.Sin(x / 7.0) * 3 + ValueNoise(x, 0, 5, (double)seed + 11) * 3;
                    if ((x + z > coast && z > 84) || z > 119 + Math.Sin(x / 6.0) * 1.5)
                    {
                        t.T = Terrain.Water;
                        continue;
                    }
                    // 川（中央の街と川西町の間を北から南の海へ）
                    double rw = 1.5 + ValueNoise(0, z, 6, seed) * 1.1;
                    if (Math.Abs(x + 0.5 - RiverX(z)) < rw)
                    {
                        t.T = Terrain.Water;
                        continue;
                    }
                    // 山脈（中央の街と山辺町の間）
                    if (x > 27 && x < 101)
                    {
                        double taper = Math.Max(0, Math.Abs(x - 64) - 30) * 0.35;
                        double w = 2.1 + ValueNoise(x, z, 4, (double)seed + 5) * 1.6 - taper;
                        if (Math.Abs(z + 0.5 - RidgeZ(x)) < w)
                        {
                            t.T = Terrain.Mountain;
                            continue;
                        }
                    }
                    // 北西の山塊（山辺町と川西町の間）・北東の高原（山辺町と風見町の間）
                    if (Js.Hypot(x - 22, z - 20) < 7 + ValueNoise(x, z, 4, (double)seed + 7) * 4)
                    {
                        t.T = Terrain.Mountain;
                        continue;
                    }
                    if (Js.Hypot(x - 104, z - 24) < 5 + ValueNoise(x, z, 4, (double)seed + 8) * 3.5)
                    {
                        t.T = Terrain.Mountain;
                        continue;
                    }
                }
            // 湖（グリッド市の北東）
            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                    if (Js.Hypot(x - 84, z - 48) < 3 + ValueNoise(x, z, 3, (double)seed + 9) * 1.5) s.TileAt(x, z)!.T = Terrain.Water;

            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    var t = s.TileAt(x, z)!;
                    if (t.T != Terrain.Grass) continue;
                    int ci = -1;
                    double best = double.PositiveInfinity;
                    for (int i = 0; i < s.Cities.Count; i++)
                    {
                        var cc = s.Cities[i];
                        double d = CityDist(cc, x, z);
                        if (d <= cc.MaxR && d / cc.MaxR < best)
                        {
                            best = d / cc.MaxR;
                            ci = i;
                        }
                    }
                    if (ci < 0)
                    {
                        if (ValueNoise(x, z, 6, (double)seed + 1) > 0.52) t.T = Terrain.Forest;
                        continue;
                    }
                    var c = s.Cities[ci];
                    if (IsRoadLine(x) || IsRoadLine(z)) t.T = Terrain.Road;
                    else
                    {
                        t.Zone = RegionZone(c, ci, x, z, seed);
                        if (CityDist(c, x, z) > c.MaxR * 0.8 && ValueNoise(x, z, 4, (double)seed + 2) > 0.72)
                        {
                            t.T = Terrain.Forest;
                            t.Zone = null;
                        }
                    }
                }
            SeedCity(s, 0, rng);
            s.Seed = (int)Math.Floor(rng.Next() * 1e9);
            Hq.EnsureHq(s);
            return s;
        }

        /// <summary>設備（または座標）がどの街の範囲にあるか。どの街にも入らなければ -1</summary>
        public static int TownAt(GameState s, double x, double z)
        {
            int ci = -1;
            double best = double.PositiveInfinity;
            for (int i = 0; i < s.Cities.Count; i++)
            {
                var c = s.Cities[i];
                double d = Js.Hypot(x - c.X, z - c.Z);
                if (d <= c.MaxR && d / c.MaxR < best)
                {
                    best = d / c.MaxR;
                    ci = i;
                }
            }
            return ci;
        }

        /// <summary>都市の初期市街地を建てる</summary>
        public static int SeedCity(GameState s, int ci, Rng rng)
        {
            var c = s.Cities[ci];
            int n = 0;
            double R = Math.Ceiling(c.R);
            for (int z = (int)Math.Floor(c.Z - R); z <= c.Z + R; z++)
                for (int x = (int)Math.Floor(c.X - R); x <= c.X + R; x++)
                {
                    var t = s.TileAt(x, z);
                    if (t == null || t.Zone == null || t.T != Terrain.Grass || t.Bld >= 0 || t.Fac >= 0) continue;
                    double d = CityDist(c, x, z);
                    if (d > c.R || !AdjacentRoad(s, x, z)) continue;
                    if (!rng.Chance(0.55)) continue;
                    SpawnBuilding(s, x, z, t.Zone.Value, rng, d < 3 && t.Zone == Zone.C ? 2 : 1, ci);
                    n++;
                }
            return n;
        }
    }
}
