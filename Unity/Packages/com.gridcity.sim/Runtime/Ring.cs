// 4町の通信リング（TS 版 src/sim/ring.ts）
// 中央の街（本店）を囲む4町を、隣どうし（北→東→南→西→北）の通信回線で輪に結ぶ。
// 中央の街を通らずに隣の町へ届く経路があれば、その区間は「つながっている」。
using System.Collections.Generic;

namespace GridCity.Sim
{
    public enum RingSegState { Ok, Down, None, Locked }

    public sealed class RingSeg
    {
        /// <summary>両端の町（cities の添字）</summary>
        public int A, B;
        public RingSegState State;
    }

    public static class Ring
    {
        public static string StateLabel(RingSegState st) => st switch
        {
            RingSegState.Ok => "接続",
            RingSegState.Down => "断（迂回中）",
            RingSegState.None => "未整備",
            _ => "町の開発前",
        };

        /// <summary>4町リングのあるマップか（シナリオや古い3都市マップでは無効）</summary>
        public static bool HasRing(GameState s) => s.Cities.Count >= 5;

        /// <summary>
        /// 区間ごとの状態を求める。
        /// - ok: 稼働中の回線だけで、中央の街・他の2町を通らずに隣の町へ届く
        /// - down: 設備はあるが、故障・停電などで今は届かない
        /// - none: 回線が整備されていない
        /// 衛星回線は距離に関係なくつながるため、リングには数えない。
        /// </summary>
        public static List<RingSeg> RingSegments(GameState s, List<CommEdgeView>? edges = null)
        {
            edges ??= s.CommEdges;
            var outList = new List<RingSeg>();
            if (!HasRing(s)) return outList;
            var town = new JsMap<int, int>();
            foreach (var f in s.Facilities.Values)
            {
                if (!Config.FACILITIES[f.Kind].Comm) continue;
                var p = StateFn.FacCenter(f);
                town.Set(f.Id, MapGen.TownAt(s, p.x, p.z));
            }
            var usable = edges.FindAll(e => e.Kind != CommKind.Sat);
            bool Reach(int a, int b, bool onlyUp)
            {
                bool Ok(int id)
                {
                    int t = town.TryGetValue(id, out var tv) ? tv : -1;
                    return t == -1 || t == a || t == b;
                }
                var adj = new JsMap<int, List<int>>();
                foreach (var e in usable)
                {
                    if (onlyUp && !e.Up) continue;
                    if (!Ok(e.A) || !Ok(e.B)) continue;
                    adj.GetOrAddList(e.A).Add(e.B);
                    adj.GetOrAddList(e.B).Add(e.A);
                }
                var start = new List<int>();
                foreach (var kv in town) if (kv.Value == a && adj.ContainsKey(kv.Key)) start.Add(kv.Key);
                var seen = new HashSet<int>(start);
                var q = new List<int>(start);
                while (q.Count > 0)
                {
                    int v = q.Pop();
                    if (town.TryGetValue(v, out var tv) && tv == b) return true;
                    if (!adj.TryGetValue(v, out var ns)) continue;
                    foreach (int w in ns)
                    {
                        if (seen.Contains(w)) continue;
                        seen.Add(w);
                        q.Add(w);
                    }
                }
                return false;
            }
            var rt = MapGen.RING_TOWNS;
            for (int i = 0; i < rt.Length; i++)
            {
                int a = rt[i];
                int b = rt[(i + 1) % rt.Length];
                RingSegState state;
                bool aAct = a < s.Cities.Count && s.Cities[a].Active;
                bool bAct = b < s.Cities.Count && s.Cities[b].Active;
                if (!aAct || !bAct) state = RingSegState.Locked;
                else if (Reach(a, b, true)) state = RingSegState.Ok;
                else if (Reach(a, b, false)) state = RingSegState.Down;
                else state = RingSegState.None;
                outList.Add(new RingSeg { A = a, B = b, State = state });
            }
            return outList;
        }

        /// <summary>区間の名前（例: 山辺町〜風見町）</summary>
        public static string RingSegName(GameState s, RingSeg seg)
        {
            string n(int i) => i >= 0 && i < s.Cities.Count ? s.Cities[i].Name : "?";
            return $"{n(seg.A)}〜{n(seg.B)}";
        }

        /// <summary>区間の中点（地図で表示する位置）</summary>
        public static (double x, double z)? RingSegMid(GameState s, int i)
        {
            var rt = MapGen.RING_TOWNS;
            int ia = rt[i], ib = rt[(i + 1) % rt.Length];
            if (ia >= s.Cities.Count || ib >= s.Cities.Count) return null;
            var a = s.Cities[ia];
            var b = s.Cities[ib];
            return ((a.X + b.X) / 2, (a.Z + b.Z) / 2);
        }

        /// <summary>毎時の通信計算のあとに呼ぶ: 統計を更新する</summary>
        public static void UpdateRing(GameState s)
        {
            var segs = RingSegments(s);
            s.Ring = segs;
            int ok = 0;
            foreach (var g in segs) if (g.State == RingSegState.Ok) ok++;
            s.Stats.RingOk = ok;
        }
    }
}
