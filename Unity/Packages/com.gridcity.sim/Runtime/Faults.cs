// 設備事故・保護動作・復旧（TS 版 src/sim/faults.ts）
using System;
using System.Collections.Generic;
using System.Linq;

namespace GridCity.Sim
{
    public struct RepairPlan
    {
        public int Hours;
        public string Note;
    }

    public static class Faults
    {
        static string NAME(Facility f) => StateFn.FacName(f);

        /// <summary>ストーリー STAGE 2（事故が始まる最初のステージ）は事故の頻度を半分に抑える</summary>
        public static double FaultGrace(GameState s) => s.Mode == GameMode.Career && s.Stage == 1 ? 0.5 : 1;

        /// <summary>ストーリーで初めて起きた種類の事故に、対策のヒントを1度だけ出す</summary>
        static void FirstTip(GameState s, string key, string msg)
        {
            if (s.Mode != GameMode.Career) return;
            var t = s.Tips ??= new Dictionary<string, bool>();
            if (t.TryGetValue(key, out bool v) && v) return;
            t[key] = true;
            s.AddLog($"💡 ヒント: {msg}", LogLevel.Info, LogCat.Power);
        }

        public static bool FaultsEnabled(GameState s)
        {
            if (s.Mode == GameMode.Scenario) return s.Rules.Faults;
            if (s.Stage < 1) return false;
            // STAGE 2 に入ってから1日は事故を起こさない（解禁内容を読み、駐在所を建てる猶予）
            if (s.Mode == GameMode.Career && s.Stage == 1 && s.Hour - (s.StageSince ?? 0) < 24) return false;
            return true;
        }

        /// <summary>電力線(HV/MV)でつながった設備の集合</summary>
        public static JsSet<int> PowerComponent(GameState s, int start, bool hv, bool mv)
        {
            var adj = new JsMap<int, List<int>>();
            foreach (var l in s.Links.Values)
            {
                bool ok = (l.Type == LinkType.Hv && hv) || (l.Type == LinkType.Mv && mv);
                if (!ok || l.Fault > 0) continue;
                adj.GetOrAddList(l.A).Add(l.B);
                adj.GetOrAddList(l.B).Add(l.A);
            }
            var seen = new JsSet<int>();
            seen.Add(start);
            var q = new List<int> { start };
            while (q.Count > 0)
            {
                int v = q.Pop();
                if (!adj.TryGetValue(v, out var ns)) continue;
                foreach (int n in ns)
                {
                    if (!seen.Has(n))
                    {
                        seen.Add(n);
                        q.Add(n);
                    }
                }
            }
            return seen;
        }

        static List<Facility> SubsIn(GameState s, JsSet<int> ids)
        {
            var o = new List<Facility>();
            foreach (int id in ids)
            {
                var f = s.Facilities.Get(id);
                if (f != null && Config.FACILITIES[f.Kind].Category == Category.Sub) o.Add(f);
            }
            return o;
        }

        /// <summary>送電線の保護方式（computeComm で算出済み）</summary>
        public static Protection RelayChannel(GameState s, int linkId) =>
            s.LineProt.TryGetValue(linkId, out var p) ? p : Protection.None;

        /// <summary>互換用: 電流差動（OPGW）で保護されているか</summary>
        public static bool HasParallelFiber(GameState s, int linkId) => RelayChannel(s, linkId) == Protection.Diff;

        /// <summary>最寄りの技術員駐在所からの出動時間</summary>
        public static (int hours, Facility? office) CrewTravel(GameState s, double x, double z)
        {
            Facility? best = null;
            double bd = double.PositiveInfinity;
            foreach (var f in s.Facilities.Values)
            {
                if (f.Kind != FacilityKind.Office || f.Fault > 0) continue;
                var c = StateFn.FacCenter(f);
                double d = Js.Hypot(c.x - x, c.z - z);
                if (d < bd)
                {
                    bd = d;
                    best = f;
                }
            }
            // 駐在所がなければ（または本店の方が早ければ）本店から出動する。出動準備に時間がかかる
            Facility? hq = null;
            foreach (var f in s.Facilities.Values) if (f.Kind == FacilityKind.Hq && f.Fault <= 0) hq = f;
            int hqHours;
            if (hq != null)
            {
                var c = StateFn.FacCenter(hq);
                hqHours = Config.HQ_CREW_PREP + (int)Math.Ceiling(Js.Hypot(c.x - x, c.z - z) / Config.CREW_SPEED);
            }
            else hqHours = Config.CREW_FAR;
            if (best == null) return (hqHours, null);
            // 駐在所と連絡が取れないと出動指令が遅れる
            int delay = best.Phone ? 0 : 1;
            int officeHours = (int)Math.Max(1, Math.Ceiling(bd / Config.CREW_SPEED)) + delay;
            if (hq != null && hqHours < officeHours) return (hqHours, null);
            return (officeHours, best);
        }

        /// <summary>
        /// 修理時間 = 作業時間 + 出動時間 + 事故点探索(巡視)時間
        /// - SCADA で監視していれば事故点がすぐわかる（巡視不要）
        /// - ITV があれば現場確認が早い
        /// - 保安電話が通じないと指令・報告に時間がかかる
        /// </summary>
        public static RepairPlan PlanRepair(GameState s, int work, double x, double z, Facility? site)
        {
            var travel = CrewTravel(s, x, z);
            bool monitored = site != null && site.Monitored;
            int patrol = monitored ? 0 : 3;
            int itv = site != null && site.ItvOk ? -1 : 0;
            // ストーリーで保安電話がまだ整備できない段階（STAGE 1〜2）では不通の遅れを課さない
            bool phoneReady = !(s.Mode == GameMode.Career && s.Stage < 2);
            int phoneDelay = phoneReady && site != null && !site.Phone ? 2 : 0;
            int hours = Math.Max(1, work + travel.hours + patrol + itv + phoneDelay);
            var parts = new List<string> { $"作業{work}h", $"出動{travel.hours}h{(travel.office != null ? "" : "（本店から）")}" };
            if (patrol != 0) parts.Add($"巡視{patrol}h");
            if (itv != 0) parts.Add("ITVで短縮");
            if (phoneDelay != 0) parts.Add("保安電話不通+2h");
            return new RepairPlan { Hours = hours, Note = string.Join("・", parts) };
        }

        /// <summary>事故点に最も近い変電所（監視状態の判定用）</summary>
        static Facility? NearestSub(GameState s, JsSet<int> ids, double x, double z)
        {
            Facility? best = null;
            double bd = double.PositiveInfinity;
            foreach (var f in SubsIn(s, ids))
            {
                var c = StateFn.FacCenter(f);
                double d = Js.Hypot(c.x - x, c.z - z);
                if (d < bd)
                {
                    bd = d;
                    best = f;
                }
            }
            return best;
        }

        /// <summary>
        /// 分散型電源（太陽光・風力）の解列。
        /// 転送遮断があれば変電所側の遮断と同時に解列できるが、なければ単独運転となり
        /// 作業者の感電・機器損傷・再閉路失敗の危険がある。
        /// </summary>
        static void TransferTrip(GameState s, int origin, Rng? rng)
        {
            int tt = 0;
            var bad = new List<Facility>();
            foreach (int id in PowerComponent(s, origin, true, true))
            {
                var f = s.Facilities.Get(id);
                if (f == null || !Comm.IsDistributedGen(f) || f.Fault > 0) continue;
                if (f.Tt)
                {
                    f.Trip = Math.Max(f.Trip, 1);
                    tt++;
                }
                else bad.Add(f);
            }
            if (tt != 0) s.AddLog($"📨 転送遮断: 変電所から{tt}か所の分散型電源へ遮断指令を送り、同時に解列しました。", LogLevel.Info, LogCat.Prot);
            if (bad.Count == 0) return;
            s.Stats.Islandings++;
            s.Stats.Satisfaction = Math.Max(0, s.Stats.Satisfaction - 3);
            int damaged = 0;
            foreach (var f in bad)
            {
                f.Trip = Math.Max(f.Trip, 3);
                bool roll = rng != null ? rng.Chance(0.3) : (f.Id + s.Hour) % 3 == 0;
                if (roll)
                {
                    var c = StateFn.FacCenter(f);
                    var r = PlanRepair(s, 2, c.x, c.z, f);
                    f.Fault = r.Hours;
                    f.FaultCause = $"単独運転による機器損傷（{r.Note}）";
                    damaged++;
                }
            }
            s.AddLog(
                $"⚠️ 単独運転発生: {string.Join("・", bad.Select(NAME))}が転送遮断なしで系統から切り離されず、電圧・周波数が乱れました。" +
                $"再閉路に失敗し復旧が遅れています{(damaged != 0 ? $"（機器損傷{damaged}か所）" : "")}。転送遮断装置で変電所と結びましょう。",
                LogLevel.Bad, LogCat.Prot);
        }

        /// <summary>送電系統事故: 保護リレーが働かなければ系統内の発電所が一斉に遮断</summary>
        static void HvFault(GameState s, int origin, Protection prot, string what, Rng? rng = null)
        {
            TransferTrip(s, origin, rng);
            if (prot == Protection.Diff)
            {
                s.AddLog($"⚡ {what}。OPGW の電流差動リレーが事故区間のみを高速遮断しました。", LogLevel.Warn, LogCat.Prot);
                return;
            }
            if (prot == Protection.Carrier)
            {
                s.AddLog($"⚡ {what}。キャリアリレー（通信回線経由の両端比較）が事故区間を切り離しました。", LogLevel.Warn, LogCat.Prot);
                return;
            }
            var comp = PowerComponent(s, origin, true, false);
            var subs = SubsIn(s, comp);
            bool phoneOk = subs.Count > 0 && subs.TrueForAll(f => f.Phone);
            int trip = phoneOk ? 1 : 4;
            int n = 0;
            foreach (int id in PowerComponent(s, origin, true, true))
            {
                var f = s.Facilities.Get(id);
                if (f != null && Config.FACILITIES[f.Kind].IsGen)
                {
                    f.Trip = Math.Max(f.Trip, trip);
                    n++;
                }
            }
            if (n > 0) s.Stats.HvTrips++;
            if (n > 0)
                FirstTip(s, "hv", "送電線の事故で発電所が止まりました。STAGE 3〜4 で保安通信と保護リレーを整備すると、こうした全停を防げます。それまでは「👷 駐在所」で復旧を早めましょう。");
            s.AddLog(
                $"💥 {what}。両端を結ぶ保護リレー用の回線がなく事故区間を特定できず、後備保護で系統の発電所{n}か所が遮断。" +
                (phoneOk
                    ? "保安電話で給電指令→各所操作し1時間で再送電。"
                    : s.Mode == GameMode.Career && s.Stage < 2
                        ? $"各所へ人が出向いて連絡するため再送電まで{trip}時間（STAGE 3 で保安電話を整備すると1時間に短縮）。"
                        : $"保安電話が通じない箇所があり、現地連絡に手間取って復旧まで{trip}時間。"),
                LogLevel.Bad, LogCat.Prot);
        }

        static (RepairPlan repair, Facility? site) MvFault(GameState s, int origin, double x, double z, string what)
        {
            var comp = PowerComponent(s, origin, false, true);
            var subs = SubsIn(s, comp);
            var site = NearestSub(s, comp, x, z);
            var repair = PlanRepair(s, 1, x, z, site);
            bool automated = subs.Exists(f => f.Monitored);
            if (automated)
            {
                s.AddLog($"⚠️ {what}。配電自動化システム（SCADA）が事故区間を自動で切り離し、健全区間は送電継続。修理{repair.Hours}h（{repair.Note}）", LogLevel.Warn, LogCat.Power);
            }
            else
            {
                foreach (var sub in subs) sub.Lockout = Math.Max(sub.Lockout, repair.Hours);
                s.AddLog($"💥 {what}。変電所の遮断器が動作し配電線全体が停電。事故点を巡視で探しています（{repair.Hours}h: {repair.Note}）", LogLevel.Bad, LogCat.Power);
                FirstTip(s, "mv",
                    "配電線の事故では、その変電所につながる電柱すべてが止まります。変電所を2か所以上に分けて配電線を別々にすると停電範囲が狭まり、「👷 駐在所」を近くに建てると復旧が早まります。");
            }
            return (repair, site);
        }

        static readonly string[] POLE_CAUSES = { "倒木接触", "鳥獣接触", "柱上変圧器故障" };

        public static void FaultFacility(GameState s, Rng rng, Facility f, string? cause = null)
        {
            var def = Config.FACILITIES[f.Kind];
            var c = StateFn.FacCenter(f);
            if (f.Kind == FacilityKind.Tower)
            {
                var hvLinks = s.Links.ValueList().FindAll(l => l.Type == LinkType.Hv && (l.A == f.Id || l.B == f.Id));
                var chans = hvLinks.ConvertAll(l => RelayChannel(s, l.Id));
                Protection ch = hvLinks.Count > 0 && chans.TrueForAll(x => x != Protection.None)
                    ? (chans.TrueForAll(x => x == Protection.Diff) ? Protection.Diff : Protection.Carrier)
                    : Protection.None;
                var comp = PowerComponent(s, f.Id, true, false);
                var site = NearestSub(s, comp, c.x, c.z);
                HvFault(s, f.Id, ch, $"{NAME(f)}で{cause ?? "落雷"}", rng);
                var r = PlanRepair(s, 3, c.x, c.z, site);
                f.Fault = r.Hours;
                f.FaultCause = $"{cause ?? "落雷によるがいし損傷"}（{r.Note}）";
            }
            else if (f.Kind == FacilityKind.Pole)
            {
                var (repair, _) = MvFault(s, f.Id, c.x, c.z, $"{NAME(f)}で{cause ?? rng.Pick(POLE_CAUSES)}");
                f.Fault = repair.Hours;
                f.FaultCause = $"配電設備事故（{repair.Note}）";
            }
            else if (def.Category == Category.Sub)
            {
                var r = PlanRepair(s, 3, c.x, c.z, f);
                f.Fault = r.Hours;
                f.FaultCause = $"{cause ?? (f.OverloadHours > 4 ? "過負荷による変圧器焼損" : "変圧器故障")}（{r.Note}）";
                s.AddLog($"💥 {NAME(f)}で{f.FaultCause}。", LogLevel.Bad, LogCat.Power);
            }
            else if (def.IsGen)
            {
                var r = PlanRepair(s, 3, c.x, c.z, f);
                f.Fault = r.Hours;
                f.FaultCause = $"{cause ?? "発電機トラブル"}（{r.Note}）";
                s.AddLog($"⚠️ {NAME(f)}で{f.FaultCause}。発電停止。", LogLevel.Warn, LogCat.Power);
                FirstTip(s, "gen", "発電所が1か所だけだと、止まったときに街全体が停電します。発電所を2か所以上にして送電線でつなげば、互いにカバーできます。");
            }
            else if (f.Kind == FacilityKind.Reflector)
            {
                var r = PlanRepair(s, 2, c.x, c.z, null);
                f.Fault = r.Hours;
                f.FaultCause = $"{cause ?? "強風で反射板の角度がずれた"}（{r.Note}）";
                s.AddLog($"🪞 {NAME(f)}で{f.FaultCause}。マイクロ波回線が途絶しています。", LogLevel.Warn, LogCat.Comm);
            }
            else if (f.Kind == FacilityKind.Microwave || f.Kind == FacilityKind.Satellite)
            {
                var r = PlanRepair(s, 2, c.x, c.z, null);
                f.Fault = r.Hours;
                f.FaultCause = $"{cause ?? "無線装置故障"}（{r.Note}）";
                s.AddLog($"📡 {NAME(f)}で{f.FaultCause}。", LogLevel.Warn, LogCat.Comm);
            }
            else if (f.Kind == FacilityKind.Office || f.Kind == FacilityKind.Control || f.Kind == FacilityKind.Hq)
            {
                f.Fault = 6;
                f.FaultCause = cause ?? "建屋被災";
                s.AddLog($"🏚️ {NAME(f)}が{f.FaultCause}。", LogLevel.Bad, LogCat.Comm);
            }
            s.Dirty = true;
        }

        static readonly string[] FIBER_CAUSES = { "工事による損傷で断線", "獣害で断線", "経年劣化で断線" };

        public static void FaultLink(GameState s, Link l, string? cause = null)
        {
            var a = s.Facilities.Get(l.A);
            var b = s.Facilities.Get(l.B);
            if (a == null || b == null) return;
            var ca = StateFn.FacCenter(a);
            var cb = StateFn.FacCenter(b);
            double x = (ca.x + cb.x) / 2;
            double z = (ca.z + cb.z) / 2;
            if (l.Type == LinkType.Hv)
            {
                var comp = PowerComponent(s, l.A, true, false);
                HvFault(s, l.A, RelayChannel(s, l.Id), $"送電線#{l.Id}で{cause ?? "地絡事故"}");
                l.Fault = PlanRepair(s, 3, x, z, NearestSub(s, comp, x, z)).Hours;
            }
            else if (l.Type == LinkType.Mv)
            {
                l.Fault = MvFault(s, l.A, x, z, $"配電線#{l.Id}で{cause ?? "短絡事故"}").repair.Hours;
            }
            else
            {
                var r = PlanRepair(s, 3, x, z, null);
                l.Fault = r.Hours;
                s.AddLog($"✂️ 光ファイバ#{l.Id}が{cause ?? FIBER_CAUSES[l.Id % FIBER_CAUSES.Length]}（復旧{r.Hours}h）。", LogLevel.Warn, LogCat.Comm);
            }
            s.Dirty = true;
        }

        public static void RollFaults(GameState s, Rng rng)
        {
            if (!FaultsEnabled(s)) return;
            double wf = Config.WeatherFault(s.Weather);
            // フリーモードでは需要の伸びとともに事故も増える
            double esc =
                (s.Mode == GameMode.Free
                    ? 1 + (s.DemandScale - 1) * 0.6
                    : s.Mode == GameMode.Endless && s.Endless != null
                        ? 1 + Math.Floor((s.Hour - s.Endless.Start) / 24.0) * 0.06
                        : 1) * FaultGrace(s);

            foreach (var f in s.Facilities.ValueList())
            {
                if (f.Fault > 0) continue;
                var def = Config.FACILITIES[f.Kind];
                double p;
                switch (f.Kind)
                {
                    case FacilityKind.Tower: p = 0.0004 * wf; break;
                    case FacilityKind.Pole: p = 0.00015 * wf; break;
                    case FacilityKind.Substation:
                    case FacilityKind.SubstationL:
                        p = 0.0001 * wf + (f.OverloadHours > 4 ? 0.04 : 0);
                        break;
                    case FacilityKind.Microwave:
                    case FacilityKind.Satellite:
                        p = 0.00015 * (s.Weather == Weather.Typhoon ? 3 : 1);
                        break;
                    case FacilityKind.Reflector:
                        p = 0.0001 * (s.Weather == Weather.Typhoon ? 8 : s.Weather == Weather.Storm ? 3 : 1);
                        break;
                    case FacilityKind.Control:
                    case FacilityKind.Hq:
                    case FacilityKind.Office:
                        p = 0;
                        break;
                    default:
                        p = def.Gen == GenType.Thermal || def.Gen == GenType.Nuclear ? 0.0003 : 0.00015 * wf;
                        break;
                }
                if (rng.Chance(p * esc)) FaultFacility(s, rng, f);
                // 伝送装置の故障（通信だけが止まる）
                else if (def.Comm && f.Kind != FacilityKind.Tower && f.Kind != FacilityKind.Pole && f.Kind != FacilityKind.Reflector && f.CommFault <= 0 && rng.Chance(0.00008))
                {
                    var c = StateFn.FacCenter(f);
                    f.CommFault = PlanRepair(s, 2, c.x, c.z, null).Hours;
                    s.AddLog($"📟 {NAME(f)}の伝送装置が故障。通信が途絶しています（復旧{Js.ToJsString(f.CommFault)}h）。", LogLevel.Warn, LogCat.Comm);
                    s.Dirty = true;
                }
            }

            foreach (var l in s.Links.ValueList())
            {
                if (l.Fault > 0) continue;
                double p;
                if (l.Type == LinkType.Hv) p = 0.00025 * wf;
                else if (l.Type == LinkType.Mv) p = 0.0001 * wf;
                else p = 0.00018 * (s.Weather == Weather.Typhoon ? 3 : 1);
                p *= esc;
                if (rng.Chance(p)) FaultLink(s, l);
            }
        }

        /// <summary>地震: 震源周辺の設備が多数被災する</summary>
        public static void Earthquake(GameState s, Rng rng, int? x = null, int? z = null, double radius = 11)
        {
            int cx = x ?? (int)Math.Floor(s.Size * 0.3) + rng.Int((int)Math.Floor(s.Size * 0.55));
            int cz = z ?? (int)Math.Floor(s.Size * 0.2) + rng.Int((int)Math.Floor(s.Size * 0.55));
            s.LastQuake = new QuakeInfo { Hour = s.Hour, X = cx, Z = cz };
            s.AddLog($"🌏 地震発生！ 震源付近（{cx},{cz}）の設備が被災しています。通信網の健全性が試されます。", LogLevel.Bad, LogCat.Power);
            int n = 0;
            foreach (var f in s.Facilities.ValueList())
            {
                var c = StateFn.FacCenter(f);
                double d = Js.Hypot(c.x - cx, c.z - cz);
                if (d > radius || f.Fault > 0) continue;
                double p = 0.32 * (1 - d / radius) + 0.05;
                if (rng.Chance(p))
                {
                    FaultFacility(s, rng, f, "地震による損傷");
                    n++;
                }
            }
            foreach (var l in s.Links.ValueList())
            {
                var a = s.Facilities.Get(l.A);
                var b = s.Facilities.Get(l.B);
                if (a == null || b == null || l.Fault > 0) continue;
                var ca = StateFn.FacCenter(a);
                double d = Js.Hypot(ca.x - cx, ca.z - cz);
                if (d < radius && rng.Chance(0.25 * (1 - d / radius)))
                {
                    FaultLink(s, l, "地震による損傷");
                    n++;
                }
            }
            s.AddLog($"🌏 地震の被害: 設備・線路{n}件。", LogLevel.Bad, LogCat.Power);
            s.Dirty = true;
        }

        public static void ProgressRepairs(GameState s)
        {
            foreach (var f in s.Facilities.Values)
            {
                if (f.Trip > 0) f.Trip--;
                if (f.Lockout > 0)
                {
                    f.Lockout--;
                    if (f.Lockout == 0) s.AddLog($"🔁 {NAME(f)}の配電線を再送電しました。", LogLevel.Good, LogCat.Power);
                }
                if (f.Fault > 0)
                {
                    f.Fault--;
                    if (f.Fault <= 0)
                    {
                        f.Fault = 0;
                        f.OverloadHours = 0;
                        s.AddLog($"🔧 {NAME(f)}の修理が完了しました。", LogLevel.Good, Config.FACILITIES[f.Kind].Category == Category.Comm ? LogCat.Comm : LogCat.Power);
                        s.Dirty = true;
                    }
                }
            }
            foreach (var l in s.Links.Values)
            {
                if (l.Fault > 0)
                {
                    l.Fault--;
                    if (l.Fault <= 0)
                    {
                        l.Fault = 0;
                        s.Dirty = true;
                    }
                }
            }
        }

        public static double RushRepairCost(IRepairable target) => Math.Ceiling(target.Fault) * 150;

        public static string LinkLabel(LinkType t) => t == LinkType.Hv ? "送電線" : t == LinkType.Mv ? "配電線" : "光ファイバ";

        public static string LinkName(GameState s, Link l)
        {
            var a = s.Facilities.Get(l.A);
            var b = s.Facilities.Get(l.B);
            string n(Facility? f) => f != null ? NAME(f) : "?";
            return $"{LinkLabel(l.Type)}#{l.Id}（{n(a)}–{n(b)}）";
        }

        /// <summary>緊急修理班を派遣して、残り1時間で復旧させる（設備・線路とも）。成功したら true</summary>
        public static bool RushRepair(GameState s, IRepairable target)
        {
            if (target.Fault <= 1) return false;
            double cost = RushRepairCost(target);
            if (s.Money < cost) return false;
            s.Money -= cost;
            target.Fault = 1;
            string label = target is Facility f ? NAME(f) : LinkName(s, (Link)target);
            s.AddLog($"🚚 {label}に緊急修理班を派遣（{Js.Locale(cost)}万円）。1時間で復旧します。", LogLevel.Info, LogCat.Power);
            return true;
        }
    }
}
