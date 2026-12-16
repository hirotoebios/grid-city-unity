// 障害対応イベント（TS 版 src/sim/repair.ts）
// 故障した設備・線路の復旧作業で、現場の配線（結線）切替をプレイヤーが指揮する。
// - 配線パズルを解けば手際よく復旧（残り1時間）
// - 送電を誤る・時間切れになるとヒューマンエラー。復旧が遅れ、隣の設備・線路にも事故が波及する
// - 熟練班に任せる（有料・通常どおりの復旧）／放っておくと現場任せ（一定の確率でヒューマンエラー）
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    public enum RepairResult { Ok, Ground, Unfed, Timeout, Crew }

    public sealed class RepairEvent
    {
        public int Id;
        /// <summary>true = 設備 / false = 線路</summary>
        public bool TargetIsFacility;
        public int Tid;
        public string Name = "";
        public int At;
        /// <summary>熟練班に任せた</summary>
        public bool Contracted;
    }

    public static class Repair
    {
        /// <summary>熟練班に任せる費用</summary>
        public const int REPAIR_CONTRACT_COST = 250;
        /// <summary>ヒューマンエラーで延びる復旧時間</summary>
        public const int HUMAN_ERROR_HOURS = 3;
        /// <summary>放っておいたときに現場が誤る確率</summary>
        public const double CREW_ERROR_RATE = 0.3;
        /// <summary>1時間あたりの発生率（対象の故障があるとき）と、解決後に次が起きるまでの間隔</summary>
        const double REPAIR_RATE = 0.22;
        const double FIRST_RATE = 0.6;
        const int REPAIR_COOLDOWN = 18;

        /// <summary>配線作業が必要になる設備（本店・駐在所などの建物は対象外）</summary>
        public static bool EligibleFacility(Facility f) => f.Kind switch
        {
            FacilityKind.Tower or FacilityKind.Pole or FacilityKind.Substation or FacilityKind.SubstationL
                or FacilityKind.Microwave or FacilityKind.Satellite or FacilityKind.Reflector => true,
            _ => Config.FACILITIES[f.Kind].IsGen,
        };

        static bool Enabled(GameState s)
        {
            if (s.Mode == GameMode.Scenario) return false;
            if (s.IsOpenWorld) return s.Hour >= 24;
            // ストーリーは STAGE 3 から（STAGE 2 は事故そのものに慣れる段階）
            return s.Stage >= 2;
        }

        public static IRepairable? RepairTarget(GameState s, RepairEvent ev) =>
            ev.TargetIsFacility ? (IRepairable?)s.Facilities.Get(ev.Tid) : s.Links.Get(ev.Tid);

        public static RepairEvent? ActiveRepair(GameState s) => s.Events?.Repair;

        /// <summary>警報・設備から、その故障に障害対応イベントが出ているか</summary>
        public static RepairEvent? RepairEventFor(GameState s, bool isFacility, int tid)
        {
            var r = ActiveRepair(s);
            return r != null && !r.Contracted && r.TargetIsFacility == isFacility && r.Tid == tid ? r : null;
        }

        /// <summary>盤面の大きさと制限時間（後半ほど難しい）</summary>
        public static (int size, int time) PuzzleSize(GameState s)
        {
            bool hard = s.IsOpenWorld ? s.Hour >= 24 * 4 : s.Stage >= 4;
            return hard ? (5, 90) : (4, 60);
        }

        /// <summary>障害対応イベントを発生させる（デバッグ・テストからも使う）</summary>
        public static RepairEvent StartRepair(GameState s, IRepairable target)
        {
            var book = Events.Book(s);
            bool isF = target is Facility;
            var ev = new RepairEvent
            {
                Id = book.NextId++,
                TargetIsFacility = isF,
                Tid = target.Id,
                Name = isF ? StateFn.FacName((Facility)target) : Faults.LinkName(s, (Link)target),
                At = s.Hour,
                Contracted = false,
            };
            book.Repair = ev;
            book.RepairCount = (book.RepairCount ?? 0) + 1;
            book.Fresh.Add($"repair:{ev.Id}");
            s.Dirty = true;
            s.AddLog($"🔌 {ev.Name}の復旧現場から連絡：「配線の切替作業に入ります。結線の指揮をお願いします！」", LogLevel.Warn, LogCat.Power);
            return ev;
        }

        static void EndRepair(GameState s)
        {
            var book = Events.Book(s);
            book.Repair = null;
            book.RepairCooldown = s.Hour + REPAIR_COOLDOWN;
            s.Dirty = true;
        }

        /// <summary>1時間ごと: 発生と、復旧時刻を迎えたときの現場判断</summary>
        public static void RepairTick(GameState s, Rng rng)
        {
            var book = Events.Book(s);
            var ev = book.Repair;
            if (ev != null)
            {
                var t = RepairTarget(s, ev);
                if (t == null)
                {
                    EndRepair(s);
                    return;
                }
                // 現場の作業が終わる時刻（残り1時間以下）を迎えた
                if (t.Fault <= 1)
                {
                    if (!ev.Contracted && rng.Chance(CREW_ERROR_RATE)) HumanError(s, ev, RepairResult.Crew, rng);
                    else if (!ev.Contracted) s.AddLog($"🔧 {ev.Name}：現場の判断で配線を切り替え、無事に送電できました。", LogLevel.Info, LogCat.Power);
                    EndRepair(s);
                }
                return;
            }
            if (!Enabled(s) || s.Hour < (book.RepairCooldown ?? 0)) return;
            var cands = new List<(IRepairable t, double w)>();
            foreach (var f in s.Facilities.Values)
                if (f.Fault >= 3 && EligibleFacility(f)) cands.Add((f, f.Kind == FacilityKind.Pole ? 1 : 3));
            foreach (var l in s.Links.Values) if (l.Fault >= 3) cands.Add((l, l.Type == LinkType.Mv ? 1 : 2));
            if (cands.Count == 0 || !rng.Chance(book.RepairCount.GetValueOrDefault() != 0 ? REPAIR_RATE : FIRST_RATE)) return;
            double total = 0;
            foreach (var c in cands) total += c.w;
            double r = rng.Next() * total;
            var pick = cands[0];
            foreach (var c in cands)
            {
                r -= c.w;
                if (r < 0) { pick = c; break; }
            }
            StartRepair(s, pick.t);
        }

        static string CauseText(RepairResult why) => why switch
        {
            RepairResult.Ground => "ヒューマンエラー（むき出しの活線で地絡）",
            RepairResult.Unfed => "ヒューマンエラー（誤結線による短絡）",
            RepairResult.Timeout => "ヒューマンエラー（確認不足のまま送電）",
            _ => "ヒューマンエラー（現場の作業手順ミス）",
        };

        /// <summary>
        /// ヒューマンエラー: 対象の復旧が延び、隣の設備・線路にも事故が波及する。
        /// - Ground  むき出しの活線のまま送電 → 地絡
        /// - Unfed   誤結線のまま送電 → 短絡・誤送電
        /// - Timeout 時間切れで確認不足のまま送電
        /// - Crew    指揮がなく、現場が手順を誤った
        /// </summary>
        public static string? HumanError(GameState s, RepairEvent ev, RepairResult why, Rng rng)
        {
            var t = RepairTarget(s, ev);
            if (t == null) return null;
            string cause = CauseText(why);
            t.Fault = Math.Max(1, t.Fault) + HUMAN_ERROR_HOURS;
            if (t is Facility tf) tf.FaultCause = $"{cause}で再故障";
            s.Stats.HumanErrors = s.Stats.HumanErrors + 1;
            s.Stats.Satisfaction = Math.Max(0, s.Stats.Satisfaction - 2);
            // 波及先: 対象につながる健全な線路・設備
            string? spread = SpreadTarget(s, t, rng);
            s.AddLog($"🚨 {ev.Name}で{cause}！復旧が{HUMAN_ERROR_HOURS}時間延びました。{(spread != null ? $"{spread}にも事故が波及しています。" : "")}", LogLevel.Bad, LogCat.Power);
            s.Dirty = true;
            return spread;
        }

        static string? SpreadTarget(GameState s, IRepairable t, Rng rng)
        {
            const string cause = "ヒューマンエラーの波及";
            if (t is Facility f0)
            {
                var links = s.Links.ValueList().FindAll(l => l.Fault <= 0 && (l.A == f0.Id || l.B == f0.Id));
                // 電力線を優先（保護動作・停電の波及が見えやすい）
                var power = links.FindAll(l => l.Type != LinkType.Fiber);
                var pool = power.Count > 0 ? power : links;
                if (pool.Count > 0)
                {
                    var l = rng.Pick(pool);
                    Faults.FaultLink(s, l, cause);
                    return Faults.LinkName(s, l);
                }
                return null;
            }
            var lk = (Link)t;
            var ends = new List<Facility>();
            foreach (var f in new[] { s.Facilities.Get(lk.A), s.Facilities.Get(lk.B) })
                if (f != null && f.Fault <= 0 && EligibleFacility(f)) ends.Add(f);
            if (ends.Count == 0) return null;
            var pf = rng.Pick(ends);
            Faults.FaultFacility(s, rng, pf, cause);
            return StateFn.FacName(pf);
        }

        /// <summary>配線パズルの結果</summary>
        public static void FinishRepairPuzzle(GameState s, int id, RepairResult result)
        {
            var ev = ActiveRepair(s);
            if (ev == null || ev.Id != id || ev.Contracted) return;
            var t = RepairTarget(s, ev);
            if (t == null)
            {
                EndRepair(s);
                return;
            }
            if (result == RepairResult.Ok)
            {
                t.Fault = Math.Min(t.Fault, 1);
                s.AddLog($"⚡ {ev.Name}の配線切替に成功！確実な結線で、1時間で復旧します。", LogLevel.Good, LogCat.Power);
            }
            else HumanError(s, ev, result, new Rng(unchecked(s.Hour * 7919 + ev.Id * 104729)));
            EndRepair(s);
        }

        /// <summary>熟練班に任せる（有料・復旧時間はそのまま、ヒューマンエラーなし）</summary>
        public static bool ContractRepair(GameState s, int id)
        {
            var ev = ActiveRepair(s);
            if (ev == null || ev.Id != id || ev.Contracted) return false;
            s.Money -= REPAIR_CONTRACT_COST;
            ev.Contracted = true;
            s.AddLog($"👷 {ev.Name}の配線作業を熟練班に任せました（{REPAIR_CONTRACT_COST}万円）。", LogLevel.Info, LogCat.Power);
            s.Dirty = true;
            return true;
        }

        /// <summary>緊急修理班を出したら、その班が配線作業まで行う（エラーなし）</summary>
        public static void RepairRushed(GameState s, IRepairable target)
        {
            var ev = ActiveRepair(s);
            if (ev == null) return;
            bool isF = target is Facility;
            if (ev.TargetIsFacility == isF && ev.Tid == target.Id)
            {
                ev.Contracted = true;
                s.Dirty = true;
            }
        }
    }
}
