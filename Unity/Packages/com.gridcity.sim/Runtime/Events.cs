// 突発イベント: 無線区間の支障木（伐採ミニゲーム）と、本店監視装置へのサイバー攻撃（クイズ）
// （TS 版 src/sim/events.ts）
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    /// <summary>無線区間に木が伸びてきている</summary>
    public sealed class TreeEvent
    {
        public int Id;
        /// <summary>区間の両端の設備</summary>
        public int A, B;
        public string Name = "";
        public int At;
        /// <summary>この時刻までに伐採しないと回線が途絶する</summary>
        public int Deadline;
        /// <summary>途絶中（伐採班の作業完了時刻） / 業者に依頼済みの完了時刻</summary>
        public int? Until;
        public bool Blocked;
        /// <summary>ミニゲームに失敗した時刻（再挑戦までの待ち）</summary>
        public int? FailedAt;
    }

    /// <summary>本店の監視装置へのサイバー攻撃</summary>
    public sealed class CyberEvent
    {
        public int Id;
        public int At;
        /// <summary>この時刻にセキュリティ業者が復旧させる（費用がかかる）</summary>
        public int Deadline;
        /// <summary>業者に依頼済みなら完了時刻</summary>
        public int? Until;
        public int? FailedAt;
    }

    public sealed class EventBook
    {
        public int NextId = 1;
        public List<TreeEvent> Trees = new List<TreeEvent>();
        public CyberEvent? Cyber;
        /// <summary>次にサイバー攻撃が起こりうる時刻（連続発生を防ぐ）</summary>
        public int? CyberCooldown;
        /// <summary>障害対応（配線パズル）。同時に1件まで</summary>
        public RepairEvent? Repair;
        public int? RepairCooldown;
        /// <summary>このゲームで起きた障害対応イベントの数</summary>
        public int? RepairCount;
        /// <summary>UI に通知していない新しいイベント</summary>
        public List<string> Fresh = new List<string>();
    }

    public struct TreeTile
    {
        public int X, Z;
        public bool Forest, Mountain;
    }

    public static class Events
    {
        /// <summary>支障木: 発生から回線途絶までの猶予</summary>
        public const int TREE_GRACE = 48;
        /// <summary>支障木: 途絶後に伐採班が作業を終えるまで</summary>
        public const int TREE_CREW_HOURS = 12;
        /// <summary>業者に依頼したときの費用と作業時間</summary>
        public const int TREE_CONTRACT_COST = 400;
        public const int TREE_CONTRACT_HOURS = 6;
        /// <summary>途絶してからの伐採費</summary>
        public const int TREE_BLOCKED_COST = 600;
        /// <summary>ミニゲーム失敗後に再挑戦できるまで（ゲーム内の時間）</summary>
        public const int RETRY_HOURS = 1;
        /// <summary>発生率: 対象区間があるとき1時間あたり（平均して約7日に1回）</summary>
        const double TREE_RATE = 1.0 / (24 * 7);
        /// <summary>サイバー攻撃: 1時間あたりの発生率（平均して約6日に1回）と、復旧後に再発しない期間</summary>
        const double CYBER_RATE = 1.0 / (24 * 6);
        const int CYBER_COOLDOWN = 72;
        /// <summary>放置したときの業者復旧までの時間と費用</summary>
        public const int CYBER_GRACE = 24;
        public const int CYBER_CONTRACT_COST = 1500;
        public const int CYBER_CONTRACT_HOURS = 8;

        public static EventBook Book(GameState s) => s.Events ??= new EventBook();

        static string PairKey(int a, int b) => a < b ? $"{a}-{b}" : $"{b}-{a}";

        /// <summary>区間の途中にある森・山のマス数（木が生える場所）</summary>
        public static List<TreeTile> TreeTiles(GameState s, Facility a, Facility b)
        {
            var ca = StateFn.FacCenter(a);
            var cb = StateFn.FacCenter(b);
            double len = Js.Hypot(cb.x - ca.x, cb.z - ca.z);
            double n = Math.Max(2, Math.Ceiling(len / 0.5));
            var outList = new List<TreeTile>();
            var seen = new HashSet<int>();
            for (int i = 1; i < n; i++)
            {
                double t = i / n;
                int x = (int)Math.Floor(ca.x + (cb.x - ca.x) * t);
                int z = (int)Math.Floor(ca.z + (cb.z - ca.z) * t);
                int k = z * s.Size + x;
                if (seen.Contains(k)) continue;
                seen.Add(k);
                var tl = s.TileAt(x, z);
                if (tl == null || tl.Fac == a.Id || tl.Fac == b.Id) continue;
                outList.Add(new TreeTile { X = x, Z = z, Forest = tl.T == Terrain.Forest, Mountain = tl.T == Terrain.Mountain });
            }
            return outList;
        }

        /// <summary>支障木で途絶している無線区間か</summary>
        public static bool TreeBlocked(GameState s, int a, int b)
        {
            var ev = s.Events;
            if (ev == null || ev.Trees.Count == 0) return false;
            string k = PairKey(a, b);
            return ev.Trees.Exists(t => t.Blocked && PairKey(t.A, t.B) == k);
        }

        static bool EventsEnabled(GameState s)
        {
            if (s.Mode == GameMode.Scenario) return false;
            if (s.IsOpenWorld) return s.Hour >= 48;
            // ストーリーは STAGE 5（山辺町）から
            return s.Stage >= 4;
        }

        static bool CyberEnabled(GameState s)
        {
            if (s.Mode == GameMode.Scenario) return false;
            if (s.IsOpenWorld) return s.Hour >= 72;
            // ストーリーは STAGE 4 から（STAGE 3 で SCADA を整えたあと）
            return s.Stage >= 3;
        }

        /// <summary>本店の監視装置がサイバー攻撃で止まっているか</summary>
        public static bool CyberActive(GameState s) => s.Events?.Cyber != null;

        static void CyberTick(GameState s, Rng rng)
        {
            var book = Book(s);
            var c = book.Cyber;
            if (c != null)
            {
                if (c.Until != null)
                {
                    if (s.Hour >= c.Until)
                    {
                        EndCyber(s);
                        s.AddLog("🛡️ セキュリティ業者の対応が完了し、本店の監視装置が復旧しました。", LogLevel.Good, LogCat.Comm);
                    }
                }
                else if (s.Hour >= c.Deadline)
                {
                    s.Money -= CYBER_CONTRACT_COST;
                    EndCyber(s);
                    s.AddLog($"🛡️ 対応が遅れたため、セキュリティ業者が本店の監視装置を復旧しました（{Js.Locale(CYBER_CONTRACT_COST)}万円）。", LogLevel.Warn, LogCat.Comm);
                }
                return;
            }
            if (!CyberEnabled(s) || s.Hour < (book.CyberCooldown ?? 0)) return;
            bool hasHq = false, anyMon = false;
            foreach (var f in s.Facilities.Values) if (f.Kind == FacilityKind.Hq) { hasHq = true; break; }
            if (!hasHq) return;
            // 守るべき監視対象があるときだけ狙われる
            foreach (var f in s.Facilities.Values) if (f.Monitored) { anyMon = true; break; }
            if (!anyMon) return;
            if (!rng.Chance(CYBER_RATE)) return;
            StartCyber(s);
        }

        /// <summary>サイバー攻撃を発生させる（デバッグ・テストからも使う）</summary>
        public static CyberEvent StartCyber(GameState s)
        {
            var book = Book(s);
            book.Cyber = new CyberEvent { Id = book.NextId++, At = s.Hour, Deadline = s.Hour + CYBER_GRACE, Until = null };
            book.Fresh.Add($"cyber:{book.Cyber.Id}");
            s.Dirty = true;
            s.AddLog("💻 本店の監視装置がサイバー攻撃を受けました！SCADA の遠隔監視が止まり、警報は巡視で見つかるまで届きません。セキュリティ対策クイズに答えて復旧させましょう。", LogLevel.Bad, LogCat.Comm);
            return book.Cyber;
        }

        static void EndCyber(GameState s)
        {
            var book = Book(s);
            book.Cyber = null;
            book.CyberCooldown = s.Hour + CYBER_COOLDOWN;
            s.Dirty = true;
        }

        public static bool CanTryCyber(GameState s)
        {
            var c = s.Events?.Cyber;
            return c != null && c.Until == null && (c.FailedAt == null || s.Hour - c.FailedAt >= RETRY_HOURS);
        }

        /// <summary>クイズの結果</summary>
        public static void FinishCyberQuiz(GameState s, bool success, int correct, int total)
        {
            var c = s.Events?.Cyber;
            if (c == null || c.Until != null) return;
            if (success)
            {
                EndCyber(s);
                s.AddLog($"🛡️ セキュリティ対策クイズ {correct}/{total}問正解！感染した端末を隔離し、本店の監視装置が復旧しました。", LogLevel.Good, LogCat.Comm);
            }
            else
            {
                c.FailedAt = s.Hour;
                s.AddLog($"💻 クイズ {correct}/{total}問正解で復旧できませんでした。{RETRY_HOURS}時間後に再挑戦できます（業者への依頼も可）。", LogLevel.Warn, LogCat.Comm);
            }
        }

        /// <summary>セキュリティ業者に復旧を依頼する</summary>
        public static bool ContractCyber(GameState s)
        {
            var c = s.Events?.Cyber;
            if (c == null || c.Until != null) return false;
            s.Money -= CYBER_CONTRACT_COST;
            c.Until = s.Hour + CYBER_CONTRACT_HOURS;
            s.AddLog($"🛡️ セキュリティ業者に復旧を依頼しました（{Js.Locale(CYBER_CONTRACT_COST)}万円・{CYBER_CONTRACT_HOURS}時間後に完了）。", LogLevel.Info, LogCat.Comm);
            return true;
        }

        /// <summary>1時間ごと: 支障木の発生と進行</summary>
        public static void EventsTick(GameState s, Rng rng)
        {
            CyberTick(s, rng);
            var book = Book(s);
            // 進行
            foreach (var t in book.Trees)
            {
                if (t.Until != null) continue;
                if (s.Hour >= t.Deadline)
                {
                    t.Blocked = true;
                    t.Until = s.Hour + TREE_CREW_HOURS;
                    s.Money -= TREE_BLOCKED_COST;
                    s.Dirty = true;
                    s.AddLog($"🌲 {t.Name}の電波を支障木がさえぎり、無線回線が途絶しました。伐採班を出動させます（{TREE_CREW_HOURS}時間・{TREE_BLOCKED_COST}万円）。", LogLevel.Bad, LogCat.Comm);
                }
                else if (t.Deadline - s.Hour == 12)
                {
                    s.AddLog($"🌲 {t.Name}の支障木：あと12時間でフレネルゾーンに入ります！", LogLevel.Warn, LogCat.Comm);
                }
            }
            int before = book.Trees.Count;
            var kept = new List<TreeEvent>();
            foreach (var t in book.Trees)
            {
                if (t.Until == null || s.Hour < t.Until) { kept.Add(t); continue; }
                s.AddLog($"🪓 {t.Name}の支障木を伐採し、{(t.Blocked ? "無線回線が復旧しました" : "見通しを確保しました")}。", LogLevel.Good, LogCat.Comm);
            }
            book.Trees = kept;
            if (book.Trees.Count != before) s.Dirty = true;

            // 発生（同時に1件まで）
            if (!EventsEnabled(s) || book.Trees.Count > 0) return;
            var cands = new List<(Facility a, Facility b, double w)>();
            foreach (var (ia, ib) in s.RadioLinks)
            {
                var a = s.Facilities.Get(ia);
                var b = s.Facilities.Get(ib);
                if (a == null || b == null) continue;
                var tiles = TreeTiles(s, a, b);
                int green = 0;
                foreach (var tt in tiles) if (tt.Forest || tt.Mountain) green++;
                if (green == 0) continue;
                bool refl = a.Kind == FacilityKind.Reflector || b.Kind == FacilityKind.Reflector;
                cands.Add((a, b, Math.Min(6, green) * (refl ? 2 : 1)));
            }
            if (cands.Count == 0 || !rng.Chance(TREE_RATE)) return;
            double total = 0;
            foreach (var c in cands) total += c.w;
            double r = rng.Next() * total;
            var pick = cands[0];
            foreach (var c in cands)
            {
                r -= c.w;
                if (r < 0) { pick = c; break; }
            }
            StartTree(s, pick.a, pick.b);
        }

        /// <summary>支障木イベントを発生させる（デバッグ・テストからも使う）</summary>
        public static TreeEvent StartTree(GameState s, Facility a, Facility b)
        {
            var book = Book(s);
            var ev = new TreeEvent
            {
                Id = book.NextId++,
                A = a.Id,
                B = b.Id,
                Name = $"{StateFn.FacName(a)}〜{StateFn.FacName(b)}",
                At = s.Hour,
                Deadline = s.Hour + TREE_GRACE,
                Until = null,
                Blocked = false,
            };
            book.Trees.Add(ev);
            book.Fresh.Add($"tree:{ev.Id}");
            s.AddLog($"🌲 巡視で{ev.Name}の無線区間に伸びてきた木を発見。{TREE_GRACE}時間以内に伐採しないとフレネルゾーンに入り、回線が途絶します。", LogLevel.Warn, LogCat.Comm);
            return ev;
        }

        public static TreeEvent? FindTree(GameState s, int id) => Book(s).Trees.Find(t => t.Id == id);

        /// <summary>ミニゲームに挑戦できるか（失敗直後は1時間待ち）</summary>
        public static bool CanTryTree(GameState s, TreeEvent t) => t.Until == null && (t.FailedAt == null || s.Hour - t.FailedAt >= RETRY_HOURS);

        /// <summary>伐採ミニゲームの結果</summary>
        public static void FinishTreeGame(GameState s, int id, bool success, int cut)
        {
            var t = FindTree(s, id);
            if (t == null || t.Until != null) return;
            if (success)
            {
                Book(s).Trees.Remove(t);
                s.Dirty = true;
                s.AddLog($"🪓 {t.Name}の支障木を{cut}本伐採！フレネルゾーンの見通しを確保しました。", LogLevel.Good, LogCat.Comm);
            }
            else
            {
                t.FailedAt = s.Hour;
                s.AddLog($"🌲 {t.Name}の伐採が追いつきませんでした。{RETRY_HOURS}時間後に再挑戦できます（業者への依頼も可）。", LogLevel.Warn, LogCat.Comm);
            }
        }

        /// <summary>業者に伐採を依頼する（費用を払って数時間後に解決）</summary>
        public static bool ContractTree(GameState s, int id)
        {
            var t = FindTree(s, id);
            if (t == null || t.Until != null) return false;
            s.Money -= TREE_CONTRACT_COST;
            t.Until = s.Hour + TREE_CONTRACT_HOURS;
            s.AddLog($"🚜 {t.Name}の伐採を業者に依頼しました（{TREE_CONTRACT_COST}万円・{TREE_CONTRACT_HOURS}時間後に完了）。", LogLevel.Info, LogCat.Comm);
            return true;
        }
    }
}
