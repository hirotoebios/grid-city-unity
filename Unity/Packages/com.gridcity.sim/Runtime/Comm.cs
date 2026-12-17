// 電力保安通信網のシミュレーション（TS 版 src/sim/comm.ts）
//
// 通信ノード: 給電指令所・変電所・発電所・技術員駐在所・無線中継所・衛星地球局
//             （鉄塔・電柱は光ファイバの中継点、反射板は電波の中継点＝電源不要の受動ノード）
// 伝送路    : 光ファイバ（OPGW・添架・単独）／マイクロ波無線（反射板経由を含む）／衛星／構内接続
// サービス  : 保安電話・SCADA 遠方監視制御・ITV 映像（それぞれ帯域を消費）
// 保護      : 電流差動リレー（OPGW）・キャリアリレー（通信回線で両端を結ぶ）・転送遮断（分散型電源）
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    public enum CommKind { Fiber, Radio, Local, Sat }

    public struct CommEdge
    {
        public int Id, A, B;
        public CommKind Kind;
        public bool Up;
    }

    public struct AdjEntry
    {
        public int To, Eid;
        public AdjEntry(int to, int eid) { To = to; Eid = eid; }
    }

    public sealed class LineSection
    {
        /// <summary>区間の端子（鉄塔以外の設備）。分岐した送電線では3つ以上になる</summary>
        public List<int> Ends = new List<int>();
        public List<int> Links = new List<int>();
    }

    public static class Comm
    {
        public static string KindLabel(CommKind k) => k switch
        {
            CommKind.Fiber => "光ファイバ",
            CommKind.Radio => "マイクロ波",
            CommKind.Local => "構内接続",
            _ => "衛星回線",
        };

        /// <summary>遠隔監視が必要な設備（変電所・発電所）</summary>
        public static bool NeedsMonitoring(Facility f)
        {
            var c = Config.FACILITIES[f.Kind].Category;
            return c == Category.Sub || c == Category.Gen;
        }

        /// <summary>保安電話を引く箇所</summary>
        public static bool NeedsPhone(Facility f) => NeedsMonitoring(f) || f.Kind == FacilityKind.Office;

        /// <summary>電源を必要としない受動的な中継点</summary>
        public static bool IsPassive(Facility f) => f.Kind == FacilityKind.Tower || f.Kind == FacilityKind.Pole || f.Kind == FacilityKind.Reflector;

        /// <summary>通信端局（電源と蓄電池を持つノード）</summary>
        public static bool IsCommStation(Facility f) => Config.FACILITIES[f.Kind].Comm && !IsPassive(f);

        /// <summary>分散型電源（転送遮断が必要）</summary>
        public static bool IsDistributedGen(Facility f) => f.Kind == FacilityKind.Solar || f.Kind == FacilityKind.Wind;

        static bool IsRadio(Facility f) => f.Kind == FacilityKind.Microwave || Hq.IsControlCenter(f);

        const double MOUNTAIN_H = 1;

        /// <summary>アンテナの標高（山の上の局は高い）</summary>
        static double AntennaElev(GameState s, Facility f)
        {
            var c = StateFn.FacCenter(f);
            var t = s.TileAt((int)Math.Floor(c.x), (int)Math.Floor(c.z));
            return t?.T == Terrain.Mountain ? MOUNTAIN_H + 0.6 : 0.35;
        }

        /// <summary>
        /// 見通し判定: 2局を結ぶ直線の高さが途中の山より低ければ電波は届かない。
        /// 平地どうしは山を越えられず、山頂の局からは山の斜面越しに見下ろせる。
        /// </summary>
        public static bool LineOfSight(GameState s, Facility a, Facility b)
        {
            var ca = StateFn.FacCenter(a);
            var cb = StateFn.FacCenter(b);
            double ha = AntennaElev(s, a);
            double hb = AntennaElev(s, b);
            double len = Js.Hypot(cb.x - ca.x, cb.z - ca.z);
            double n = Math.Ceiling(len / 0.4);
            for (int i = 1; i < n; i++)
            {
                double t = i / n;
                var tl = s.TileAt((int)Math.Floor(ca.x + (cb.x - ca.x) * t), (int)Math.Floor(ca.z + (cb.z - ca.z) * t));
                if (tl == null || tl.T != Terrain.Mountain || tl.Fac == a.Id || tl.Fac == b.Id) continue;
                if (ha + (hb - ha) * t < MOUNTAIN_H) return false;
            }
            return true;
        }

        /// <summary>局舎の商用電源: 近くの通電中の電柱、または構内接続できる距離にある通電中の変電所・発電所から受電</summary>
        public static bool GridFed(GameState s, Facility f)
        {
            if (PolesFeed(s, f)) return true;
            foreach (var o in s.Facilities.Values)
            {
                var cat = Config.FACILITIES[o.Kind].Category;
                if ((cat == Category.Sub || cat == Category.Gen) && o.Energized && o.Fault <= 0 && GapDist(f, o) <= Config.SPAN_MICROWAVE_LOCAL) return true;
            }
            return false;
        }

        static bool PolesFeed(GameState s, Facility f)
        {
            for (int dz = -Config.SERVICE_RADIUS; dz < f.H + Config.SERVICE_RADIUS; dz++)
                for (int dx = -Config.SERVICE_RADIUS; dx < f.W + Config.SERVICE_RADIUS; dx++)
                {
                    var t = s.TileAt(f.X + dx, f.Z + dz);
                    if (t == null || t.Fac < 0) continue;
                    var p = s.Facilities.Get(t.Fac);
                    if (p != null && p.Kind == FacilityKind.Pole && p.Energized && p.Fault <= 0) return true;
                }
            return false;
        }

        /// <summary>
        /// 通信装置の電源状態を更新（1時間ごと）。
        /// 変電所・発電所は所内電源、指令所・駐在所・中継所・地球局は近くの配電線から受電。
        /// 停電中は蓄電池で動作し、尽きると通信が途絶する。非常用発電機があれば継続。
        /// </summary>
        public static void UpdateCommPower(GameState s, bool advance)
        {
            foreach (var f in s.Facilities.Values)
            {
                if (!IsCommStation(f)) continue;
                var def = Config.FACILITIES[f.Kind];
                bool mains = def.Category == Category.Sub || def.Category == Category.Gen ? f.Energized : GridFed(s, f);
                f.CommPowered = mains;
                if (advance)
                {
                    if (f.CommFault > 0)
                    {
                        f.CommFault--;
                        if (f.CommFault == 0) s.AddLog($"🔧 {def.Short}#{f.Id}の伝送装置を復旧しました。", LogLevel.Good, LogCat.Comm);
                    }
                    if (mains) f.Battery = Math.Min(f.BatteryCap, f.Battery + 2);
                    else if (!f.Generator)
                    {
                        int before = f.Battery;
                        f.Battery = Math.Max(0, f.Battery - 1);
                        if (before > 0 && f.Battery == 0)
                            s.AddLog($"🪫 {def.Short}#{f.Id}の通信用蓄電池が枯渇。通信装置が停止しました！", LogLevel.Bad, LogCat.Comm);
                        else if (before == f.BatteryCap && f.BatteryCap > 0)
                            s.AddLog($"🔋 {def.Short}#{f.Id}が停電。通信装置は蓄電池で運転中（残り{f.Battery}時間）。", LogLevel.Warn, LogCat.Comm);
                    }
                }
                // 変圧器や発電機の故障では伝送装置は止まらない（通信局舎の被災のみ通信断）
                bool hardDown = def.Category == Category.Comm && f.Fault > 0;
                f.CommUp = !hardDown && f.CommFault <= 0 && (mains || f.Generator || f.Battery > 0);
            }
        }

        static bool NodeUp(Facility? f)
        {
            if (f == null) return false;
            if (IsPassive(f)) return f.Fault <= 0;
            return f.CommUp;
        }

        /// <summary>2つの設備の外形同士の距離（チェビシェフ）</summary>
        public static int GapDist(Facility a, Facility b)
        {
            int dx = Math.Max(0, Math.Max(a.X - (b.X + b.W - 1), b.X - (a.X + a.W - 1)));
            int dz = Math.Max(0, Math.Max(a.Z - (b.Z + b.H - 1), b.Z - (a.Z + a.H - 1)));
            return Math.Max(dx, dz);
        }

        /// <summary>通信ネットワークのエッジ一覧（all は描画用に不通のものも含む）</summary>
        public static (List<CommEdge> edges, List<CommEdge> all) BuildCommEdges(GameState s)
        {
            var edges = new List<CommEdge>();
            var all = new List<CommEdge>();
            int eid = -1;
            void Push(Facility a, Facility b, CommKind kind, int id, bool extraOk = true)
            {
                bool up = extraOk && NodeUp(a) && NodeUp(b);
                var e = new CommEdge { Id = id, A = a.Id, B = b.Id, Kind = kind, Up = up };
                all.Add(e);
                if (up) edges.Add(e);
            }
            foreach (var l in s.Links.Values)
            {
                if (l.Type != LinkType.Fiber) continue;
                var a = s.Facilities.Get(l.A);
                var b = s.Facilities.Get(l.B);
                if (a == null || b == null) continue;
                Push(a, b, CommKind.Fiber, l.Id, l.Fault <= 0);
            }
            var facs = s.Facilities.ValueList();
            var radios = facs.FindAll(IsRadio);
            var refl = facs.FindAll(f => f.Kind == FacilityKind.Reflector);
            bool typhoon = s.Weather == Weather.Typhoon;
            // マイクロ波: 中継所 ⇔ 中継所/指令所（見通しが必要）
            for (int i = 0; i < radios.Count; i++)
                for (int j = i + 1; j < radios.Count; j++)
                {
                    var a = radios[i];
                    var b = radios[j];
                    if (Hq.IsControlCenter(a) && Hq.IsControlCenter(b)) continue;
                    double d = StateFn.FacDist(a, b);
                    if (d > Config.SPAN_MICROWAVE || !LineOfSight(s, a, b)) continue;
                    // 台風時の降雨減衰: 長い区間ほど途絶しやすい（時刻とIDから決定的に）
                    bool fade = typhoon && d > 8 && (a.Id * 31 + b.Id * 17 + s.Hour / 3) % 10 < 4;
                    Push(a, b, CommKind.Radio, eid--, !fade && !Events.TreeBlocked(s, a.Id, b.Id));
                }
            // 反射板: 無線局・反射板と見通し14マス以内
            var others = new List<Facility>(radios);
            others.AddRange(refl);
            foreach (var r in refl)
                foreach (var o in others)
                {
                    if (o == r || (o.Kind == FacilityKind.Reflector && o.Id < r.Id)) continue;
                    double d = StateFn.FacDist(r, o);
                    if (d > Config.SPAN_REFLECTOR || !LineOfSight(s, r, o)) continue;
                    bool fade = typhoon && (r.Id * 13 + o.Id * 7 + s.Hour / 4) % 10 < 2;
                    Push(r, o, CommKind.Radio, eid--, !fade && !Events.TreeBlocked(s, r.Id, o.Id));
                }
            // 衛星: 地球局どうし（距離無制限）
            var sats = facs.FindAll(f => f.Kind == FacilityKind.Satellite);
            for (int i = 0; i < sats.Count; i++)
                for (int j = i + 1; j < sats.Count; j++)
                {
                    bool fade = typhoon && (sats[i].Id + sats[j].Id + s.Hour / 4) % 10 < 3;
                    Push(sats[i], sats[j], CommKind.Sat, eid--, !fade);
                }
            // 構内接続: 中継所・地球局の近くにある設備
            foreach (var m in facs)
            {
                if (m.Kind != FacilityKind.Microwave && m.Kind != FacilityKind.Satellite) continue;
                foreach (var f in facs)
                {
                    if (f == m || IsPassive(f) || f.Kind == FacilityKind.Microwave || f.Kind == FacilityKind.Satellite) continue;
                    if (GapDist(m, f) <= Config.SPAN_MICROWAVE_LOCAL) Push(m, f, CommKind.Local, eid--);
                }
            }
            return (edges, all);
        }

        static JsMap<int, List<AdjEntry>> BuildAdj(List<CommEdge> edges, Func<CommKind, bool> filter)
        {
            var adj = new JsMap<int, List<AdjEntry>>();
            foreach (var e in edges)
            {
                if (!filter(e.Kind)) continue;
                adj.GetOrAddList(e.A);
                adj.GetOrAddList(e.B);
                adj[e.A].Add(new AdjEntry(e.B, e.Id));
                adj[e.B].Add(new AdjEntry(e.A, e.Id));
            }
            return adj;
        }

        /// <summary>
        /// 根（指令所群）から到達可能で、かつ「橋」を経由しないと届かないノードを求める。
        /// 戻り値: 到達ノード → 二重化されているか
        /// </summary>
        static Dictionary<int, bool> Redundancy(JsMap<int, List<AdjEntry>> adj, List<int> roots)
        {
            const int ROOT = 0;
            const int SUPER_BASE = -1_000_000;
            const int NO_EDGE = int.MinValue;
            int superId = SUPER_BASE;
            var g = new JsMap<int, List<AdjEntry>>();
            foreach (var kv in adj) g.Set(kv.Key, new List<AdjEntry>(kv.Value));
            g.Set(ROOT, new List<AdjEntry>());
            foreach (int r in roots)
            {
                int id = superId--;
                g[ROOT].Add(new AdjEntry(r, id));
                if (!g.ContainsKey(r)) g.Set(r, new List<AdjEntry>());
                g[r].Add(new AdjEntry(ROOT, id));
            }
            var disc = new Dictionary<int, int>();
            var low = new Dictionary<int, int>();
            var parentEdge = new Dictionary<int, int>();
            var parent = new Dictionary<int, int>();
            var bridges = new HashSet<int>();
            int time = 0;
            var stack = new List<(int v, int i)> { (ROOT, 0) };
            disc[ROOT] = time;
            low[ROOT] = time++;
            parentEdge[ROOT] = NO_EDGE;
            var order = new List<int> { ROOT };
            while (stack.Count > 0)
            {
                var top = stack[stack.Count - 1];
                var nbrs = g[top.v];
                if (top.i < nbrs.Count)
                {
                    var nb = nbrs[top.i];
                    stack[stack.Count - 1] = (top.v, top.i + 1);
                    if (nb.Eid == parentEdge[top.v]) continue;
                    if (!disc.ContainsKey(nb.To))
                    {
                        disc[nb.To] = time;
                        low[nb.To] = time++;
                        parentEdge[nb.To] = nb.Eid;
                        parent[nb.To] = top.v;
                        order.Add(nb.To);
                        stack.Add((nb.To, 0));
                    }
                    else low[top.v] = Math.Min(low[top.v], disc[nb.To]);
                }
                else
                {
                    stack.RemoveAt(stack.Count - 1);
                    if (parent.TryGetValue(top.v, out int p))
                    {
                        low[p] = Math.Min(low[p], low[top.v]);
                        int pe = parentEdge[top.v];
                        if (low[top.v] > disc[p] && pe > SUPER_BASE) bridges.Add(pe);
                    }
                }
            }
            var viaBridge = new Dictionary<int, bool> { [ROOT] = false };
            var outMap = new Dictionary<int, bool>();
            foreach (int v in order)
            {
                if (v == ROOT) continue;
                bool vb = viaBridge[parent[v]] || bridges.Contains(parentEdge[v]);
                viaBridge[v] = vb;
                outMap[v] = !vb;
            }
            return outMap;
        }

        /// <summary>
        /// 光ファイバ区間の容量: 受動ノード（鉄塔・電柱など）だけを経由して一続きになった区間の
        /// 端局（受動ノード以外）すべてに WDM があれば 80。電柱などで分岐していても1区間として扱う。
        /// </summary>
        static Dictionary<int, double> FiberCaps(GameState s)
        {
            var adj = new JsMap<int, List<int>>();
            var fibers = new List<Link>();
            foreach (var l in s.Links.Values) if (l.Type == LinkType.Fiber) fibers.Add(l);
            foreach (var l in fibers)
            {
                adj.GetOrAddList(l.A).Add(l.Id);
                adj.GetOrAddList(l.B).Add(l.Id);
            }
            var caps = new Dictionary<int, double>();
            bool Passive(int n)
            {
                var f = s.Facilities.Get(n);
                return f != null && IsPassive(f);
            }
            foreach (var l in fibers)
            {
                if (caps.ContainsKey(l.Id)) continue;
                var chain = new List<int>();
                var ends = new JsSet<int>();
                var seen = new HashSet<int> { l.Id };
                var stack = new List<int> { l.Id };
                while (stack.Count > 0)
                {
                    int id = stack.Pop();
                    chain.Add(id);
                    var k = s.Links[id];
                    foreach (int n in new[] { k.A, k.B })
                    {
                        if (!Passive(n))
                        {
                            ends.Add(n);
                            continue;
                        }
                        if (!adj.TryGetValue(n, out var nxs)) continue;
                        foreach (int nx in nxs)
                        {
                            if (seen.Contains(nx)) continue;
                            seen.Add(nx);
                            stack.Add(nx);
                        }
                    }
                }
                bool wdm = ends.Count >= 2;
                if (wdm)
                    foreach (int n in ends)
                    {
                        var f = s.Facilities.Get(n);
                        if (f == null || !f.Wdm) { wdm = false; break; }
                    }
                foreach (int id in chain) caps[id] = wdm ? Config.LINK_CAP_FIBER_WDM : Config.LINK_CAP_FIBER;
            }
            return caps;
        }

        /// <summary>0-1 BFS: 途中の通信局（受動ノード以外）の数が maxMid 以下で a→b に到達できるか</summary>
        static bool ShortPath(GameState s, JsMap<int, List<AdjEntry>> adj, int a, int b, int maxMid)
        {
            var best = new Dictionary<int, int> { [a] = 0 };
            var dq = new LinkedList<int>();
            dq.AddLast(a);
            while (dq.Count > 0)
            {
                int v = dq.First!.Value;
                dq.RemoveFirst();
                int c = best[v];
                if (!adj.TryGetValue(v, out var ns)) continue;
                foreach (var e in ns)
                {
                    if (e.To == b) return true;
                    var f = s.Facilities.Get(e.To);
                    int w = f != null && !IsPassive(f) ? 1 : 0;
                    int nc = c + w;
                    if (nc > maxMid) continue;
                    if (best.TryGetValue(e.To, out int bv) && bv <= nc) continue;
                    best[e.To] = nc;
                    if (w == 0) dq.AddFirst(e.To);
                    else dq.AddLast(e.To);
                }
            }
            return false;
        }

        /// <summary>
        /// 送電線区間の列挙: 鉄塔だけを経由して一続きになった送電線を1区間とする。
        /// 鉄塔で分岐（T分岐）した送電線は、分岐先も含めて1つの多端子区間になる。
        /// </summary>
        public static List<LineSection> LineSections(GameState s)
        {
            var hv = new List<Link>();
            foreach (var l in s.Links.Values) if (l.Type == LinkType.Hv) hv.Add(l);
            var adj = new JsMap<int, List<int>>();
            foreach (var l in hv)
            {
                adj.GetOrAddList(l.A).Add(l.Id);
                adj.GetOrAddList(l.B).Add(l.Id);
            }
            bool IsTower(int n) => s.Facilities.Get(n)?.Kind == FacilityKind.Tower;
            var outList = new List<LineSection>();
            var seen = new HashSet<int>();
            foreach (var l in hv)
            {
                if (seen.Contains(l.Id)) continue;
                var sec = new LineSection();
                var ends = new JsSet<int>();
                var stack = new List<int> { l.Id };
                seen.Add(l.Id);
                while (stack.Count > 0)
                {
                    int id = stack.Pop();
                    sec.Links.Add(id);
                    var k = s.Links[id];
                    foreach (int n in new[] { k.A, k.B })
                    {
                        if (!IsTower(n))
                        {
                            ends.Add(n);
                            continue;
                        }
                        if (!adj.TryGetValue(n, out var nxs)) continue;
                        foreach (int nx in nxs)
                        {
                            if (seen.Contains(nx)) continue;
                            seen.Add(nx);
                            stack.Add(nx);
                        }
                    }
                }
                sec.Ends.AddRange(ends);
                outList.Add(sec);
            }
            return outList;
        }

        static long PairKey(int a, int b) => ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);

        /// <summary>送電線区間ごとの保護方式と、分散型電源の転送遮断</summary>
        public static void ComputeProtection(GameState s, JsMap<int, List<AdjEntry>> adjFast)
        {
            var adj = new JsMap<int, List<int>>();
            foreach (var l in s.Links.Values)
            {
                if (l.Type != LinkType.Hv) continue;
                adj.GetOrAddList(l.A).Add(l.Id);
                adj.GetOrAddList(l.B).Add(l.Id);
            }
            var fiberUp = new HashSet<long>();
            foreach (var l in s.Links.Values)
                if (l.Type == LinkType.Fiber && l.Fault <= 0) fiberUp.Add(PairKey(l.A, l.B));
            var prot = new Dictionary<int, Protection>();
            var sections = LineSections(s);
            int protectedN = 0;
            int counted = 0;
            foreach (var sec in sections)
            {
                var ends = sec.Ends.ConvertAll(n => s.Facilities.Get(n));
                // 片側が鉄塔で途切れた（どこにもつながっていない）送電線は保護の対象外
                if (ends.Count < 2)
                {
                    foreach (int id in sec.Links) prot[id] = Protection.None;
                    continue;
                }
                counted++;
                bool endsOk = ends.TrueForAll(f => f != null && NodeUp(f));
                var p = Protection.None;
                if (endsOk && sec.Links.TrueForAll(id =>
                    {
                        var k = s.Links[id];
                        return fiberUp.Contains(PairKey(k.A, k.B));
                    }))
                    p = Protection.Diff;
                else if (endsOk)
                {
                    bool all = true;
                    for (int i = 1; i < ends.Count; i++)
                        if (!ShortPath(s, adjFast, ends[0]!.Id, ends[i]!.Id, 2)) { all = false; break; }
                    if (all) p = Protection.Carrier;
                }
                if (p != Protection.None) protectedN++;
                foreach (int id in sec.Links) prot[id] = p;
            }
            s.LineProt = prot;
            s.Stats.RelayRatio = counted != 0 ? (double)protectedN / counted : 0;

            // 転送遮断: 分散型電源 ⇔ 連系先の変電所
            int dg = 0;
            int ok = 0;
            foreach (var f in s.Facilities.Values)
            {
                if (!IsDistributedGen(f)) continue;
                f.Tt = false;
                if (!adj.ContainsKey(f.Id)) continue;
                dg++;
                // 送電線でつながった最寄りの変電所
                var comp = new JsSet<int> { };
                comp.Add(f.Id);
                var q = new List<int> { f.Id };
                while (q.Count > 0)
                {
                    int v = q.Pop();
                    if (!adj.TryGetValue(v, out var ids)) continue;
                    foreach (int id in ids)
                    {
                        var k = s.Links[id];
                        int o = k.A == v ? k.B : k.A;
                        if (!comp.Has(o))
                        {
                            comp.Add(o);
                            q.Add(o);
                        }
                    }
                }
                Facility? sub = null;
                double bd = double.PositiveInfinity;
                foreach (int id in comp)
                {
                    var o = s.Facilities.Get(id);
                    if (o == null || Config.FACILITIES[o.Kind].Category != Category.Sub) continue;
                    double d = StateFn.FacDist(f, o);
                    if (d < bd)
                    {
                        bd = d;
                        sub = o;
                    }
                }
                f.TtSub = sub != null ? sub.Id : -1;
                if (sub != null && NodeUp(f) && NodeUp(sub) && ShortPath(s, adjFast, f.Id, sub.Id, 2))
                {
                    f.Tt = true;
                    ok++;
                }
            }
            s.Stats.TtRatio = dg != 0 ? (double)ok / dg : 1;
        }

        /// <summary>監視状態・保安電話・ITV・二重化・帯域・保護の判定</summary>
        public static void ComputeComm(GameState s)
        {
            var (edges, all) = BuildCommEdges(s);
            var fcap = FiberCaps(s);
            double CapOf(CommEdge e) =>
                e.Kind == CommKind.Fiber ? (fcap.TryGetValue(e.Id, out var fc) ? fc : Config.LINK_CAP_FIBER)
                : e.Kind == CommKind.Radio ? Config.LINK_CAP_RADIO
                : e.Kind == CommKind.Sat ? Config.LINK_CAP_SAT
                : Config.LINK_CAP_LOCAL;
            Dictionary<int, double> resid = new Dictionary<int, double>();
            foreach (var e in edges) resid[e.Id] = CapOf(e);
            double Resid(int id) => resid.TryGetValue(id, out var v) ? v : 0;

            // 本店はサイバー攻撃を受けている間、監視の起点にならない（バックアップの指令所は使える）
            bool hqDown = Events.CyberActive(s);
            var roots = new List<int>();
            foreach (var f in s.Facilities.Values)
                if ((f.Kind == FacilityKind.Control || (f.Kind == FacilityKind.Hq && !hqDown)) && NodeUp(f)) roots.Add(f.Id);
            foreach (var f in s.Facilities.Values)
            {
                f.Monitored = false;
                f.Redundant = false;
                f.Phone = false;
                f.ItvOk = false;
            }
            int congested = 0;
            int itv = 0;
            JsMap<int, List<AdjEntry>> allAdj = BuildAdj(edges, _ => true);
            if (roots.Count > 0)
            {
                HashSet<int> rootSet = new HashSet<int>(roots);
                // 固定ルート: 指令所からの最短経路木
                Dictionary<int, (int eid, int from)> parentEdge = new Dictionary<int, (int eid, int from)>();
                var seen = new HashSet<int>(roots);
                var frontier = new List<int>(roots);
                while (frontier.Count > 0)
                {
                    var next = new List<int>();
                    foreach (int v in frontier)
                    {
                        if (!allAdj.TryGetValue(v, out var ns)) continue;
                        foreach (var e in ns)
                        {
                            if (seen.Contains(e.To)) continue;
                            seen.Add(e.To);
                            parentEdge[e.To] = (e.Eid, v);
                            next.Add(e.To);
                        }
                    }
                    frontier = next;
                }
                List<int>? FixedPath(int v)
                {
                    if (!seen.Contains(v)) return null;
                    var p = new List<int>();
                    int c = v;
                    while (!rootSet.Contains(c))
                    {
                        var pe = parentEdge[c];
                        p.Add(pe.eid);
                        c = pe.from;
                    }
                    return p;
                }
                // IP: 残り帯域のある経路を探して迂回
                List<int>? IpPath(int v, double bw)
                {
                    var prev = new Dictionary<int, (int eid, int from)>();
                    var vis = new HashSet<int> { v };
                    var fr = new List<int> { v };
                    while (fr.Count > 0)
                    {
                        var nx = new List<int>();
                        foreach (int u in fr)
                        {
                            if (!allAdj.TryGetValue(u, out var ns)) continue;
                            foreach (var e in ns)
                            {
                                if (vis.Contains(e.To) || Resid(e.Eid) < bw - 1e-9) continue;
                                vis.Add(e.To);
                                prev[e.To] = (e.Eid, u);
                                if (rootSet.Contains(e.To))
                                {
                                    var p = new List<int>();
                                    int c = e.To;
                                    while (c != v)
                                    {
                                        var pe = prev[c];
                                        p.Add(pe.eid);
                                        c = pe.from;
                                    }
                                    return p;
                                }
                                nx.Add(e.To);
                            }
                        }
                        fr = nx;
                    }
                    return null;
                }
                bool Alloc(Facility f, double bw)
                {
                    if (rootSet.Contains(f.Id)) return true;
                    var p = FixedPath(f.Id);
                    if (p == null) return false;
                    if (p.Exists(id => Resid(id) < bw - 1e-9))
                    {
                        p = f.Ip ? IpPath(f.Id, bw) : null;
                        if (p == null)
                        {
                            congested++;
                            return false;
                        }
                    }
                    foreach (int id in p) resid[id] = resid[id] - bw;
                    return true;
                }
                var sites = Js.Sorted(s.Facilities.Values, (a, b) => a.Id - b.Id);
                foreach (var f in sites) if (NeedsPhone(f) || Hq.IsControlCenter(f)) f.Phone = Alloc(f, Config.BW_PHONE);
                foreach (var f in sites) if (NeedsMonitoring(f)) f.Monitored = Alloc(f, Config.BW_SCADA);
                foreach (var f in sites)
                    if (f.Itv && f.Ip && NeedsMonitoring(f))
                    {
                        f.ItvOk = Alloc(f, Config.BW_ITV);
                        if (f.ItvOk) itv++;
                    }
                // 中継局（無線・衛星）は到達していれば「監視中」扱い
                foreach (var f in sites) if ((f.Kind == FacilityKind.Microwave || f.Kind == FacilityKind.Satellite) && seen.Contains(f.Id)) f.Monitored = true;
                var red = Redundancy(allAdj, roots);
                foreach (var f in sites) f.Redundant = f.Monitored && red.TryGetValue(f.Id, out bool rv) && rv;
            }
            var views = new List<CommEdgeView>(all.Count);
            foreach (var e in all)
            {
                double cap = CapOf(e);
                views.Add(new CommEdgeView
                {
                    A = e.A, B = e.B, Kind = e.Kind, Up = e.Up, Cap = cap,
                    Load = e.Up ? cap - (resid.TryGetValue(e.Id, out var rv2) ? rv2 : cap) : 0,
                });
            }
            s.CommEdges = views;
            s.RadioLinks = new List<(int, int)>();
            s.RadioDown = new List<(int, int)>();
            foreach (var e in all)
            {
                if (e.Kind != CommKind.Radio) continue;
                if (e.Up) s.RadioLinks.Add((e.A, e.B));
                else s.RadioDown.Add((e.A, e.B));
            }
            s.Stats.Congested = congested;
            s.Stats.ItvCount = itv;
            UpdateRatios(s);
            Ring.UpdateRing(s);
            ComputeProtection(s, BuildAdj(edges, k => k != CommKind.Sat));
        }

        static void UpdateRatios(GameState s)
        {
            int n = 0, m = 0, r = 0, pn = 0, p = 0;
            foreach (var f in s.Facilities.Values)
            {
                if (NeedsPhone(f))
                {
                    pn++;
                    if (f.Phone) p++;
                }
                if (!NeedsMonitoring(f)) continue;
                n++;
                if (f.Monitored) m++;
                if (f.Redundant) r++;
            }
            s.Stats.MonitoredRatio = n != 0 ? (double)m / n : 0;
            s.Stats.RedundantRatio = n != 0 ? (double)r / n : 0;
            s.Stats.PhoneRatio = pn != 0 ? (double)p / pn : 0;
        }
    }
}
