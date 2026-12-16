// 潮流計算（TS 版 src/sim/power.ts）
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    public sealed class UnionFind
    {
        readonly Dictionary<int, int> _p = new Dictionary<int, int>();

        public int Find(int a)
        {
            if (!_p.TryGetValue(a, out int r))
            {
                _p[a] = a;
                return a;
            }
            if (r == a) return a;
            r = Find(r);
            _p[a] = r;
            return r;
        }

        public void Union(int a, int b)
        {
            int ra = Find(a);
            int rb = Find(b);
            if (ra != rb) _p[ra] = rb;
        }
    }

    public sealed class PowerResult
    {
        public double Demand, Served, SupplyAvail, Generation;
        /// <summary>燃料費 (この1時間)</summary>
        public double FuelCost;
        /// <summary>料金収入 (この1時間)</summary>
        public double Revenue;
        public int Covered, Powered, ShortageIslands;
    }

    public static class Power
    {
        public static double BuildingDemand(Building b, int hourOfDay) =>
            Config.BuildingDemand(b.Zone)[b.Level - 1] * Config.LoadCurve(b.Zone)[hourOfDay];

        public static bool IsActive(Facility? f) => f != null && f.Fault <= 0;

        /// <summary>電柱からの供給範囲内で最も近い健全な電柱を探す</summary>
        public static Facility? FindServingPole(GameState s, int x, int z)
        {
            Facility? best = null;
            double bestD = double.PositiveInfinity;
            for (int dz = -Config.SERVICE_RADIUS; dz <= Config.SERVICE_RADIUS; dz++)
                for (int dx = -Config.SERVICE_RADIUS; dx <= Config.SERVICE_RADIUS; dx++)
                {
                    var t = s.TileAt(x + dx, z + dz);
                    if (t == null || t.Fac < 0) continue;
                    var f = s.Facilities.Get(t.Fac);
                    if (f == null || f.Kind != FacilityKind.Pole || f.Fault > 0) continue;
                    int d = dx * dx + dz * dz;
                    if (d < bestD)
                    {
                        bestD = d;
                        best = f;
                    }
                }
            return best;
        }

        /// <summary>電柱が（故障の有無に関係なく）範囲内にあるか</summary>
        public static bool HasPoleNearby(GameState s, int x, int z)
        {
            for (int dz = -Config.SERVICE_RADIUS; dz <= Config.SERVICE_RADIUS; dz++)
                for (int dx = -Config.SERVICE_RADIUS; dx <= Config.SERVICE_RADIUS; dx++)
                {
                    var t = s.TileAt(x + dx, z + dz);
                    if (t != null && t.Fac >= 0 && s.Facilities.Get(t.Fac)?.Kind == FacilityKind.Pole) return true;
                }
            return false;
        }

        public static double PlantAvailability(GameState s, Facility f)
        {
            var def = Config.FACILITIES[f.Kind];
            if (!def.IsGen || f.Fault > 0 || f.Trip > 0) return 0;
            double cap = def.Capacity ?? 0;
            int h = s.Hour % 24;
            switch (def.Gen)
            {
                case GenType.Solar:
                {
                    double sun = h >= 6 && h <= 18 ? Math.Sin((Math.PI * (h - 6)) / 12) : 0;
                    return cap * sun * Config.WeatherSolar(s.Weather);
                }
                case GenType.Wind:
                {
                    double w = s.Weather == Weather.Typhoon ? 0 : s.Wind; // 台風時はカットアウト
                    return cap * w;
                }
                case GenType.Hydro:
                    return cap * (s.Weather == Weather.Rain || s.Weather == Weather.Typhoon ? 1 : 0.85);
                default:
                    return cap;
            }
        }

        static double SubCap(Facility f) => f.Lockout > 0 ? 0 : Config.FACILITIES[f.Kind].Capacity ?? 0;

        sealed class Isl
        {
            public double Demand, Avail;
            public List<Facility> Plants = new List<Facility>();
            public List<int> MvKeys = new List<int>();
        }

        /// <summary>
        /// 1時間分の潮流計算（簡易モデル）。
        /// - 送電線(HV)・配電線(MV)でつながったまとまりを「系統（島）」とみなす
        /// - 配電線のまとまりごとに、変電所の変圧器容量までしか送れない
        /// - 系統内の発電可能量が需要を下回れば、輪番で一部の需要家を停電させる
        /// </summary>
        public static PowerResult ComputePower(GameState s, Func<Building, double> tariff)
        {
            int hod = s.Hour % 24;
            int day = s.Hour / 24;
            var facs = s.Facilities;

            var island = new UnionFind();
            var mv = new UnionFind();
            foreach (var l in s.Links.Values)
            {
                if (l.Type == LinkType.Fiber || l.Fault > 0) continue;
                var a = facs.Get(l.A);
                var b = facs.Get(l.B);
                if (!IsActive(a) || !IsActive(b)) continue;
                island.Union(a!.Id, b!.Id);
                if (l.Type == LinkType.Mv) mv.Union(a.Id, b.Id);
            }

            // 建物を電柱に割り当て
            var mvBuildings = new JsMap<int, List<Building>>();
            int covered = 0;
            double demandTotal = 0;
            foreach (var b in s.Buildings.Values)
            {
                b.Demand = BuildingDemand(b, hod) * s.DemandScale;
                demandTotal += b.Demand;
                var pole = FindServingPole(s, b.X, b.Z);
                b.Covered = pole != null || HasPoleNearby(s, b.X, b.Z);
                if (b.Covered) covered++;
                b.Powered = false;
                if (pole == null) continue;
                int key = mv.Find(pole.Id);
                mvBuildings.GetOrAddList(key).Add(b);
            }

            // 変電所の容量を配電系統ごとに集計
            var mvCap = new Dictionary<int, double>();
            var mvSubs = new JsMap<int, List<Facility>>();
            foreach (var f in facs.Values)
            {
                f.Overload = false;
                f.Energized = false;
                var def = Config.FACILITIES[f.Kind];
                if (def.Mv && f.Kind != FacilityKind.Pole)
                {
                    f.Output = 0;
                    if (!IsActive(f)) continue;
                    int key = mv.Find(f.Id);
                    double cap = SubCap(f);
                    mvCap[key] = (mvCap.TryGetValue(key, out var c0) ? c0 : 0) + cap;
                    mvSubs.GetOrAddList(key).Add(f);
                }
            }

            // 系統（島）ごとの需要と供給
            var islands = new JsMap<int, Isl>();
            Isl GetIsl(int k)
            {
                if (!islands.TryGetValue(k, out var i)) { i = new Isl(); islands.Set(k, i); }
                return i;
            }
            var mvServed = new Dictionary<int, double>();
            foreach (var kv in mvBuildings)
            {
                int key = kv.Key;
                var blds = kv.Value;
                double d = 0;
                foreach (var b in blds) d += b.Demand;
                double cap = mvCap.TryGetValue(key, out var cv) ? cv : 0;
                double served0 = Math.Min(d, cap);
                mvServed[key] = served0;
                var subs = mvSubs.Get(key) ?? new List<Facility>();
                if (d > cap + 1e-9 && cap > 0) foreach (var sub in subs) sub.Overload = true;
                // 島の決定: 変電所が属する島（電柱のみの系統は電源なし）
                if (subs.Count == 0) continue;
                var isl = GetIsl(island.Find(subs[0].Id));
                isl.Demand += served0;
                isl.MvKeys.Add(key);
            }
            foreach (var f in facs.Values)
            {
                var def = Config.FACILITIES[f.Kind];
                if (!def.IsGen) continue;
                f.Avail = PlantAvailability(s, f);
                f.Output = 0;
                if (!IsActive(f)) continue;
                var isl = GetIsl(island.Find(f.Id));
                isl.Avail += f.Avail;
                isl.Plants.Add(f);
            }

            double served = 0, generation = 0, fuelCost = 0, revenue = 0, supplyAvail = 0;
            int powered = 0, shortageIslands = 0;

            foreach (var isl in islands.Values)
            {
                supplyAvail += isl.Avail;
                if (isl.Avail <= 0) continue;
                double ratio = isl.Demand <= isl.Avail ? 1 : isl.Avail / isl.Demand;
                if (ratio < 1) shortageIslands++;
                // 給電: メリットオーダー順
                double remaining = isl.Demand * ratio;
                var plants = Js.Sorted(isl.Plants, (a, b) =>
                    Config.MeritRank(Config.FACILITIES[a.Kind].Gen) - Config.MeritRank(Config.FACILITIES[b.Kind].Gen));
                foreach (var p in plants)
                {
                    p.Energized = true;
                    double o = Math.Min(p.Avail, remaining);
                    p.Output = o;
                    remaining -= o;
                    generation += o;
                    fuelCost += o * (Config.FACILITIES[p.Kind].Fuel ?? 0);
                }
                foreach (int key in isl.MvKeys)
                {
                    var blds = mvBuildings[key];
                    double d = 0;
                    foreach (var b in blds) d += b.Demand;
                    double target = (mvServed.TryGetValue(key, out var ms) ? ms : 0) * ratio;
                    var subs = mvSubs.Get(key) ?? new List<Facility>();
                    double capSum = 0;
                    foreach (var f in subs) capSum += SubCap(f);
                    foreach (var sub in subs)
                    {
                        sub.Energized = true;
                        double c = SubCap(sub);
                        sub.Output = capSum > 0 ? (target * c) / capSum : 0;
                    }
                    if (d <= 0) continue;
                    // 輪番停電: 日替わりの優先順位で、目標量に達するまで送電
                    var order = target >= d - 1e-9 ? blds : Js.Sorted(blds, (a, b) => Rng.Hash2(a.Id, day) - Rng.Hash2(b.Id, day));
                    double acc = 0;
                    foreach (var b in order)
                    {
                        if (acc + b.Demand > target + 1e-9) continue;
                        acc += b.Demand;
                        b.Powered = true;
                        b.EverPowered = true;
                        powered++;
                        served += b.Demand;
                        revenue += b.Demand * tariff(b);
                    }
                }
            }
            // 電源のある系統につながっている設備は「充電中」
            foreach (var f in facs.Values)
            {
                if (!IsActive(f) || Config.FACILITIES[f.Kind].Category == Category.Comm) continue;
                bool live = islands.TryGetValue(island.Find(f.Id), out var isl) && isl.Avail > 0;
                if (Config.FACILITIES[f.Kind].Category == Category.Sub && f.Lockout > 0) continue;
                f.Energized = f.Energized || live;
            }

            return new PowerResult
            {
                Demand = demandTotal, Served = served, SupplyAvail = supplyAvail, Generation = generation,
                FuelCost = fuelCost, Revenue = revenue, Covered = covered, Powered = powered, ShortageIslands = shortageIslands,
            };
        }
    }
}
