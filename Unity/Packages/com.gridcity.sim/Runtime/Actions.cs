// プレイヤーの操作（建設・接続・光ファイバ・付帯工事・撤去）（TS 版 src/game/actions.ts）
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    public struct Check
    {
        public bool Ok;
        public string? Reason;
        public double Cost;
        /// <summary>canConnect のときの線種</summary>
        public LinkType? Type;
        public static Check No(string reason, double cost) => new Check { Ok = false, Reason = reason, Cost = cost };
        public static Check Yes(double cost) => new Check { Ok = true, Cost = cost };
    }

    public sealed class FiberPlan
    {
        public bool Ok;
        public string? Reason;
        public double Cost;
        public List<(int a, int b)> Hops = new List<(int, int)>();
        public bool Opgw;
    }

    public static class Actions
    {
        /// <summary>山地に建設できる設備</summary>
        public static bool MountainOk(FacilityKind k) => k == FacilityKind.Tower || k == FacilityKind.Microwave || k == FacilityKind.Reflector;

        public static bool IsUnlocked(GameState s, FacilityKind kind) => s.Stage >= Config.FACILITIES[kind].UnlockStage;

        /// <summary>ホバー位置から設備の左上座標を求める</summary>
        public static (int x, int z) AnchorFor(FacilityKind kind, int hx, int hz)
        {
            var d = Config.FACILITIES[kind];
            return (hx - (d.W - 1) / 2, hz - (d.H - 1) / 2);
        }

        public static Check CanPlace(GameState s, FacilityKind kind, int x, int z)
        {
            var def = Config.FACILITIES[kind];
            if (!IsUnlocked(s, kind)) return Check.No("まだ解禁されていません", def.Cost);
            if (s.Money < def.Cost) return Check.No("資金不足", def.Cost);
            bool nearWater = false;
            for (int dz = 0; dz < def.H; dz++)
                for (int dx = 0; dx < def.W; dx++)
                {
                    var t = s.TileAt(x + dx, z + dz);
                    if (t == null) return Check.No("マップ外", def.Cost);
                    if (t.T == Terrain.Water) return Check.No("水上には建設できません", def.Cost);
                    if (t.Bld >= 0) return Check.No("建物があります", def.Cost);
                    if (t.Fac >= 0) return Check.No("設備があります", def.Cost);
                    if (t.T == Terrain.Road && kind != FacilityKind.Pole) return Check.No("道路上には電柱しか建てられません", def.Cost);
                    if (t.T == Terrain.Mountain && !MountainOk(kind))
                        return Check.No("山地には鉄塔・無線中継所・反射板しか建てられません", def.Cost);
                }
            if (def.NeedsWater)
            {
                for (int dz = -1; dz <= def.H; dz++)
                    for (int dx = -1; dx <= def.W; dx++)
                        if (s.TileAt(x + dx, z + dz)?.T == Terrain.Water) nearWater = true;
                if (!nearWater) return Check.No("川・湖に隣接させてください", def.Cost);
            }
            if (kind == FacilityKind.Nuclear && s.Stats.RedundantRatio < 1)
                return Check.No("全設備の保安通信二重化が必要です", def.Cost);
            return Check.Yes(def.Cost);
        }

        public static Facility? PlaceFacility(GameState s, FacilityKind kind, int x, int z)
        {
            var c = CanPlace(s, kind, x, z);
            if (!c.Ok) return null;
            var f = StateFn.NewFacility(s, kind, x, z);
            s.Facilities.Set(f.Id, f);
            for (int dz = 0; dz < f.H; dz++)
                for (int dx = 0; dx < f.W; dx++)
                {
                    var t = s.TileAt(x + dx, z + dz)!;
                    t.Fac = f.Id;
                    if (t.T == Terrain.Forest) t.T = Terrain.Grass;
                }
            s.Money -= c.Cost;
            s.Dirty = true;
            return f;
        }

        public static Link? LinkBetween(GameState s, int a, int b, LinkType? type = null)
        {
            foreach (var l in s.Links.Values)
            {
                if (type != null && l.Type != type) continue;
                if ((l.A == a && l.B == b) || (l.A == b && l.B == a)) return l;
            }
            return null;
        }

        /// <summary>2設備間の電力線種別（つなげない場合 null）</summary>
        public static LinkType? PowerLinkType(Facility a, Facility b)
        {
            var da = Config.FACILITIES[a.Kind];
            var db = Config.FACILITIES[b.Kind];
            if (a.Kind == FacilityKind.Pole || b.Kind == FacilityKind.Pole) return da.Mv && db.Mv ? LinkType.Mv : (LinkType?)null;
            if (da.Hv && db.Hv) return LinkType.Hv;
            return null;
        }

        /// <summary>径間: 設備の大きさ分だけ余裕を持たせる</summary>
        public static double SpanLimit(LinkType type, Facility a, Facility b)
        {
            double b0 = type == LinkType.Hv ? Config.SPAN_HV : type == LinkType.Mv ? Config.SPAN_MV : Config.SPAN_FIBER;
            return b0 + (Math.Max(a.W, a.H) - 1) / 2.0 + (Math.Max(b.W, b.H) - 1) / 2.0;
        }

        public static double LinkCost(LinkType type, double len, bool opgw = false)
        {
            if (type == LinkType.Fiber) return Math.Ceiling(len * (opgw ? Config.LINE_COST_OPGW : Config.LINE_COST_FIBER));
            return Math.Ceiling(len * (type == LinkType.Hv ? Config.LINE_COST_HV : Config.LINE_COST_MV));
        }

        public static Check CanConnect(GameState s, Facility a, Facility b)
        {
            if (a.Id == b.Id) return Check.No("同じ設備です", 0);
            var type = PowerLinkType(a, b);
            if (type == null) return Check.No("この組み合わせは接続できません（送電: 発電所/鉄塔/変電所、配電: 変電所/電柱）", 0);
            double d = StateFn.FacDist(a, b);
            if (d > SpanLimit(type.Value, a, b)) return Check.No($"径間が長すぎます（最大{Js.ToJsString(type == LinkType.Hv ? Config.SPAN_HV : Config.SPAN_MV)}マス）", 0);
            if (LinkBetween(s, a.Id, b.Id, type) != null) return Check.No("既に接続されています", 0);
            double cost = LinkCost(type.Value, d);
            if (s.Money < cost) return Check.No("資金不足", cost);
            return new Check { Ok = true, Cost = cost, Type = type };
        }

        public static Link AddLink(GameState s, int a, int b, LinkType type, double cost)
        {
            var l = new Link { Id = s.NextId++, A = a, B = b, Type = type, Fault = 0 };
            s.Links.Set(l.Id, l);
            s.Money -= cost;
            s.Dirty = true;
            return l;
        }

        public static Link? Connect(GameState s, Facility a, Facility b)
        {
            var c = CanConnect(s, a, b);
            if (!c.Ok || c.Type == null) return null;
            return AddLink(s, a.Id, b.Id, c.Type.Value, c.Cost);
        }

        /// <summary>新しく置いた鉄塔/電柱の自動接続先を探す（直前に置いたものを優先）</summary>
        public static Facility? AutoConnectTarget(GameState s, Facility f, int? prev, bool excludeSelf = true)
        {
            if (f.Kind != FacilityKind.Tower && f.Kind != FacilityKind.Pole) return null;
            if (prev != null)
            {
                var p = s.Facilities.Get(prev.Value);
                if (p != null && p.Id != f.Id && CanConnect(s, f, p).Ok) return p;
            }
            Facility? best = null;
            double bestD = double.PositiveInfinity;
            foreach (var o in s.Facilities.Values)
            {
                if (excludeSelf && o.Id == f.Id) continue;
                var type = PowerLinkType(f, o);
                if (type == null) continue;
                if (f.Kind == FacilityKind.Tower && type != LinkType.Hv) continue;
                double d = StateFn.FacDist(f, o);
                if (d > SpanLimit(type.Value, f, o)) continue;
                if (LinkBetween(s, f.Id, o.Id, type) != null) continue;
                // 電柱は電柱・変電所、鉄塔は鉄塔・発電所・変電所
                if (d < bestD)
                {
                    bestD = d;
                    best = o;
                }
            }
            return best;
        }

        // ---- 光ファイバ ----

        public static bool CommCapable(Facility f) => Config.FACILITIES[f.Kind].Comm;

        /// <summary>電力線に沿ったルート探索（OPGW・添架）</summary>
        public static List<int>? PowerPath(GameState s, int from, int to, int maxHops = 60)
        {
            var adj = new JsMap<int, List<int>>();
            foreach (var l in s.Links.Values)
            {
                if (l.Type == LinkType.Fiber) continue;
                adj.GetOrAddList(l.A).Add(l.B);
                adj.GetOrAddList(l.B).Add(l.A);
            }
            var prev = new Dictionary<int, int> { [from] = from };
            var frontier = new List<int> { from };
            for (int hop = 0; hop < maxHops && frontier.Count > 0; hop++)
            {
                var next = new List<int>();
                foreach (int v in frontier)
                {
                    if (!adj.TryGetValue(v, out var ns)) continue;
                    foreach (int n in ns)
                    {
                        if (prev.ContainsKey(n)) continue;
                        prev[n] = v;
                        if (n == to)
                        {
                            var path = new List<int> { to };
                            int c = to;
                            while (c != from)
                            {
                                c = prev[c];
                                path.Add(c);
                            }
                            path.Reverse();
                            return path;
                        }
                        next.Add(n);
                    }
                }
                frontier = next;
            }
            return null;
        }

        static FiberPlan NoPlan(string reason) => new FiberPlan { Ok = false, Reason = reason, Cost = 0, Opgw = false };

        /// <summary>電力線ルートに沿って張る区間を hops に足し、費用を返す</summary>
        static double Along(GameState s, List<int> path, List<(int, int)> hops)
        {
            double cost = 0;
            for (int i = 0; i + 1 < path.Count; i++)
            {
                if (LinkBetween(s, path[i], path[i + 1], LinkType.Fiber) != null) continue;
                hops.Add((path[i], path[i + 1]));
                cost += LinkCost(LinkType.Fiber, StateFn.FacDist(s.Facilities[path[i]], s.Facilities[path[i + 1]]), true);
            }
            return cost;
        }

        public static FiberPlan PlanFiber(GameState s, Facility a, Facility b)
        {
            if (!IsUnlocked(s, FacilityKind.Control)) return NoPlan("STAGE 3 で解禁されます");
            if (a.Id == b.Id) return NoPlan("同じ設備です");
            if (!CommCapable(a) || !CommCapable(b)) return NoPlan("通信端末のない設備です");
            // 電力線ルートに沿って張れるならOPGW/添架
            var path = PowerPath(s, a.Id, b.Id);
            if (path != null)
            {
                var hops = new List<(int, int)>();
                double cost = Along(s, path, hops);
                if (hops.Count == 0) return NoPlan("既に光ファイバが通っています");
                if (s.Money < cost) return new FiberPlan { Ok = false, Reason = "資金不足", Cost = cost, Hops = hops, Opgw = true };
                return new FiberPlan { Ok = true, Cost = cost, Hops = hops, Opgw = true };
            }
            // 指令所・駐在所・中継所など電力線のない設備は、近くの電柱・鉄塔・変電所まで引込線を張ってから電力線に沿わせる
            var drop = DropPlan(s, a, b);
            if (drop != null && drop.Value.hops.Count == 0) return NoPlan("既に光ファイバが通っています");
            if (drop != null)
            {
                if (s.Money < drop.Value.cost) return new FiberPlan { Ok = false, Reason = "資金不足", Cost = drop.Value.cost, Hops = drop.Value.hops, Opgw = true };
                return new FiberPlan { Ok = true, Cost = drop.Value.cost, Hops = drop.Value.hops, Opgw = true };
            }
            double d = StateFn.FacDist(a, b);
            if (d > SpanLimit(LinkType.Fiber, a, b)) return NoPlan($"電力線ルートがなく、直線距離が{Js.ToJsString(Config.SPAN_FIBER)}マスを超えています");
            if (LinkBetween(s, a.Id, b.Id, LinkType.Fiber) != null) return NoPlan("既に接続されています");
            double c2 = LinkCost(LinkType.Fiber, d);
            if (s.Money < c2) return new FiberPlan { Ok = false, Reason = "資金不足", Cost = c2, Opgw = false };
            return new FiberPlan { Ok = true, Cost = c2, Hops = new List<(int, int)> { (a.Id, b.Id) }, Opgw = false };
        }

        /// <summary>電力線につながった設備か</summary>
        static bool OnPowerLine(GameState s, Facility f)
        {
            foreach (var l in s.Links.Values) if (l.Type != LinkType.Fiber && (l.A == f.Id || l.B == f.Id)) return true;
            return false;
        }

        /// <summary>引込線の候補: 光ファイバの径間内にある、電力線につながった通信対応設備（近い順に数か所）</summary>
        static List<(Facility f, double d)> DropCandidates(GameState s, Facility f)
        {
            if (OnPowerLine(s, f)) return new List<(Facility, double)> { (f, 0) };
            var o = new List<(Facility f, double d)>();
            foreach (var x in s.Facilities.Values)
            {
                if (x.Id == f.Id || !CommCapable(x)) continue;
                double d = StateFn.FacDist(f, x);
                if (d > SpanLimit(LinkType.Fiber, f, x) || !OnPowerLine(s, x)) continue;
                o.Add((x, d));
            }
            Js.StableSort(o, (p, q) => p.d - q.d);
            return o.GetRange(0, Math.Min(4, o.Count));
        }

        /// <summary>引込線＋電力線沿いのルート（最も安いもの）</summary>
        static (double cost, List<(int, int)> hops)? DropPlan(GameState s, Facility a, Facility b)
        {
            (double cost, List<(int, int)> hops)? best = null;
            var ca = DropCandidates(s, a);
            var cb = DropCandidates(s, b);
            if (ca.Count == 1 && ca[0].f == a && cb.Count == 1 && cb[0].f == b) return null;
            foreach (var x in ca)
                foreach (var y in cb)
                {
                    var path = x.f.Id == y.f.Id ? new List<int> { x.f.Id } : PowerPath(s, x.f.Id, y.f.Id);
                    if (path == null) continue;
                    var hops = new List<(int, int)>();
                    double cost = 0;
                    foreach (var (from, to) in new[] { (a, x.f), (y.f, b) })
                    {
                        if (from.Id == to.Id || LinkBetween(s, from.Id, to.Id, LinkType.Fiber) != null) continue;
                        hops.Add((from.Id, to.Id));
                        cost += LinkCost(LinkType.Fiber, StateFn.FacDist(from, to));
                    }
                    cost += Along(s, path, hops);
                    if (best == null || (best.Value.hops.Count > 0 && (hops.Count == 0 || cost < best.Value.cost))) best = (cost, hops);
                }
            return best;
        }

        public static void LayFiber(GameState s, FiberPlan plan)
        {
            if (!plan.Ok) return;
            foreach (var (a, b) in plan.Hops) AddLink(s, a, b, LinkType.Fiber, 0);
            s.Money -= plan.Cost;
            s.AddLog($"🧵 光ファイバ{(plan.Opgw ? "（OPGW・添架）" : "")}を{plan.Hops.Count}区間敷設しました。", LogLevel.Info);
        }

        // ---- 設備の付帯工事（予備電源・ITV） ----

        public static Check CanUpgrade(GameState s, Facility f, UpgradeId id)
        {
            var u = Config.UPGRADES[id];
            var def = Config.FACILITIES[f.Kind];
            if (!def.Comm || f.Kind == FacilityKind.Tower || f.Kind == FacilityKind.Pole || f.Kind == FacilityKind.Reflector) return Check.No("対象外の設備です", u.Cost);
            if (!IsUnlocked(s, FacilityKind.Control)) return Check.No("STAGE 3 で解禁されます", u.Cost);
            if (id == UpgradeId.Battery && f.BatteryCap >= Config.BATTERY_UPGRADED) return Check.No("設置済み", u.Cost);
            if (id == UpgradeId.Generator && f.Generator) return Check.No("設置済み", u.Cost);
            if (id == UpgradeId.Itv)
            {
                if (def.Category != Category.Sub && def.Category != Category.Gen) return Check.No("変電所・発電所のみ", u.Cost);
                if (f.Itv) return Check.No("設置済み", u.Cost);
                if (!f.Ip) return Check.No("先に IP ルータが必要です", u.Cost);
            }
            if (id == UpgradeId.Ip && f.Ip) return Check.No("設置済み", u.Cost);
            if (id == UpgradeId.Wdm && f.Wdm) return Check.No("設置済み", u.Cost);
            if (s.Money < u.Cost) return Check.No("資金不足", u.Cost);
            return Check.Yes(u.Cost);
        }

        public static bool ApplyUpgrade(GameState s, Facility f, UpgradeId id)
        {
            var c = CanUpgrade(s, f, id);
            if (!c.Ok) return false;
            s.Money -= c.Cost;
            if (id == UpgradeId.Battery)
            {
                f.BatteryCap = Config.BATTERY_UPGRADED;
                if (f.CommPowered) f.Battery = Config.BATTERY_UPGRADED;
            }
            else if (id == UpgradeId.Generator) f.Generator = true;
            else if (id == UpgradeId.Ip) f.Ip = true;
            else if (id == UpgradeId.Wdm) f.Wdm = true;
            else f.Itv = true;
            s.AddLog($"🛠️ {Config.FACILITIES[f.Kind].Short}#{f.Id}に{Config.UPGRADES[id].Name}を設置しました。", LogLevel.Info, LogCat.Comm);
            s.Dirty = true;
            return true;
        }

        // ---- 撤去 ----

        public static double RemoveFacility(GameState s, int id)
        {
            var f = s.Facilities.Get(id);
            if (f == null) return 0;
            foreach (var l in s.Links.ValueList()) if (l.A == id || l.B == id) s.Links.Remove(l.Id);
            for (int dz = 0; dz < f.H; dz++)
                for (int dx = 0; dx < f.W; dx++)
                {
                    var t = s.TileAt(f.X + dx, f.Z + dz);
                    if (t != null) t.Fac = -1;
                }
            s.Facilities.Remove(id);
            double refund = Math.Floor(Config.FACILITIES[f.Kind].Cost * 0.3);
            s.Money += refund;
            s.Dirty = true;
            return refund;
        }

        public static void RemoveLink(GameState s, int id)
        {
            s.Links.Remove(id);
            s.Dirty = true;
        }

        /// <summary>
        /// 新しく置いた鉄塔/電柱のすぐ隣（2マス以内）に変電所・発電所があれば、そこにもつなぐ。
        /// 「変電所の目の前まで鉄塔を置いたのにつながらない」という初心者のつまずきを防ぐ。
        /// </summary>
        public static Link? AutoConnectAdjacent(GameState s, Facility f)
        {
            var fcat = Config.FACILITIES[f.Kind].Category;
            if (fcat == Category.Sub || fcat == Category.Gen) return AutoConnectPlant(s, f);
            if (f.Kind != FacilityKind.Tower && f.Kind != FacilityKind.Pole) return null;
            Facility? best = null;
            double bestD = double.PositiveInfinity;
            foreach (var o in s.Facilities.Values)
            {
                var cat = Config.FACILITIES[o.Kind].Category;
                if (cat != Category.Sub && !(f.Kind == FacilityKind.Tower && cat == Category.Gen)) continue;
                var type = PowerLinkType(f, o);
                if (type == null || LinkBetween(s, f.Id, o.Id, type) != null) continue;
                double d = StateFn.FacDist(f, o);
                if (d > 2 + (Math.Max(o.W, o.H) - 1) / 2.0) continue;
                if (d < bestD)
                {
                    bestD = d;
                    best = o;
                }
            }
            return best != null ? Connect(s, f, best) : null;
        }

        /// <summary>
        /// 新しく置いた変電所・発電所を、すぐ隣（2マス以内）の鉄塔と、変電所なら径間内の最寄りの電柱につなぐ。
        /// 2つ目の変電所を建てても配電線とつながっておらず負荷を分担しない、というつまずきを防ぐ。
        /// </summary>
        static Link? AutoConnectPlant(GameState s, Facility f)
        {
            bool isSub = Config.FACILITIES[f.Kind].Category == Category.Sub;
            Facility? tower = null, pole = null;
            double td = double.PositiveInfinity, pd = double.PositiveInfinity;
            foreach (var o in s.Facilities.Values)
            {
                if (o.Id == f.Id) continue;
                double d = StateFn.FacDist(f, o);
                if (o.Kind == FacilityKind.Tower && d <= 2 + (Math.Max(f.W, f.H) - 1) / 2.0 && d < td && LinkBetween(s, f.Id, o.Id, LinkType.Hv) == null)
                {
                    td = d;
                    tower = o;
                }
                else if (isSub && o.Kind == FacilityKind.Pole && d <= SpanLimit(LinkType.Mv, f, o) && d < pd && LinkBetween(s, f.Id, o.Id, LinkType.Mv) == null)
                {
                    pd = d;
                    pole = o;
                }
            }
            var a = tower != null ? Connect(s, f, tower) : null;
            var b = pole != null ? Connect(s, f, pole) : null;
            return a ?? b;
        }
    }
}
