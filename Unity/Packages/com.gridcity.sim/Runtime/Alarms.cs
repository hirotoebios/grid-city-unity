// 監視装置（監視サーバ）: 保安通信網経由で各設備の警報を取り込み、発生・復旧を記録する（TS 版 src/sim/alarms.ts）
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace GridCity.Sim
{
    public enum AlarmKind { Fault, Line, Comm, CommDown, Lockout, Trip, Ring }
    public enum AlarmTarget { Facility, Link, Ring }
    public enum AlarmVia { None, Scada, Patrol }

    public sealed class Alarm
    {
        public int Id;
        /// <summary>対象: 設備 / 線路 / 通信リングの区間（0〜3） と id</summary>
        public AlarmTarget Target;
        public int Tid;
        public AlarmKind Kind;
        /// <summary>発生時刻（ゲーム内の時）</summary>
        public int At;
        /// <summary>監視装置に警報が届いた時刻（null = まだ届いていない）</summary>
        public int? Detected;
        /// <summary>届いた経路</summary>
        public AlarmVia Via;
        /// <summary>復旧時刻（null = 発生中）</summary>
        public int? Cleared;
        public bool Acked;
        public string Name = "";
        public string Cause = "";
    }

    public sealed class AlarmBook
    {
        public List<Alarm> List = new List<Alarm>();
        public int NextId = 1;
        /// <summary>新しい重故障が届いて、まだ監視装置を開いていない</summary>
        public bool? Unseen;
        /// <summary>前回の走査時に監視できていた設備（故障で通信が切れる直前の警報も受信できる）</summary>
        public List<int>? PrevMon;
    }

    public static class Alarms
    {
        /// <summary>SCADA で警報が届かない設備は、巡視で見つかるまでこの時間かかる</summary>
        public const int PATROL_HOURS = 3;
        const int MAX_ALARMS = 200;

        public static string Label(AlarmKind k) => k switch
        {
            AlarmKind.Fault => "設備故障",
            AlarmKind.Line => "線路事故",
            AlarmKind.Comm => "伝送装置故障",
            AlarmKind.CommDown => "通信断",
            AlarmKind.Lockout => "配電線停止",
            AlarmKind.Trip => "保護遮断",
            _ => "通信リング断",
        };

        /// <summary>重故障（赤・点滅）か軽故障か</summary>
        public static bool IsMajor(AlarmKind k) => k == AlarmKind.Fault || k == AlarmKind.Line || k == AlarmKind.Lockout;

        public static AlarmBook Book(GameState s) => s.Alarms ??= new AlarmBook();

        static readonly Regex TrailingParen = new Regex("（[^（）]*）$", RegexOptions.CultureInvariant);

        /// <summary>括弧書きの修理内訳を落として原因だけにする</summary>
        static string ShortCause(string c)
        {
            string r = TrailingParen.Replace(c, "", 1);
            return r.Length > 0 ? r : "不明";
        }

        /// <summary>
        /// その設備（線路）の異常が保安通信網経由で監視装置に届くか。
        /// - 変電所・発電所・無線中継所: SCADA 監視されていれば即時
        /// - 鉄塔・電柱・電力線: 同じ系統の監視中の変電所が保護リレーの動作として検出
        /// - 光ファイバ: 両端の伝送装置が「信号断」を出す
        /// - 指令所は常駐、駐在所は保安電話で通報
        /// </summary>
        public static bool ReportsViaComm(GameState s, IRepairable target, HashSet<int>? mon = null)
        {
            mon ??= MonitoredSet(s);
            if (target is Facility f)
            {
                if (Hq.IsControlCenter(f)) return true;
                if (f.Kind == FacilityKind.Office) return f.Phone;
                if (f.Kind == FacilityKind.Tower || f.Kind == FacilityKind.Pole)
                    return ComponentMonitored(s, f.Id, true, f.Kind != FacilityKind.Tower, mon);
                return mon.Contains(f.Id);
            }
            var l = (Link)target;
            if (l.Type == LinkType.Fiber)
            {
                foreach (var e in new[] { s.Facilities.Get(l.A), s.Facilities.Get(l.B) })
                    if (e != null && (Hq.IsControlCenter(e) || mon.Contains(e.Id))) return true;
                return false;
            }
            bool mv = l.Type != LinkType.Hv;
            return ComponentMonitored(s, l.A, true, mv, mon) || ComponentMonitored(s, l.B, true, mv, mon);
        }

        /// <summary>監視できている（または直前まで監視できていた）設備</summary>
        static HashSet<int> MonitoredSet(GameState s)
        {
            var set = new HashSet<int>(Book(s).PrevMon ?? new List<int>());
            foreach (var f in s.Facilities.Values) if (f.Monitored) set.Add(f.Id);
            return set;
        }

        static bool ComponentMonitored(GameState s, int start, bool hv, bool mv, HashSet<int> mon)
        {
            foreach (int id in Faults.PowerComponent(s, start, hv, mv))
            {
                var f = s.Facilities.Get(id);
                if (f != null && Config.FACILITIES[f.Kind].Category == Category.Sub && mon.Contains(id)) return true;
            }
            return false;
        }

        struct Cond
        {
            public AlarmTarget Target;
            public int Tid;
            public AlarmKind Kind;
            public string Name;
            public string Cause;
            public IRepairable? Ref;
        }

        /// <summary>いま異常が起きている箇所を列挙する</summary>
        static List<Cond> CurrentConditions(GameState s)
        {
            var o = new List<Cond>();
            foreach (var f in s.Facilities.Values)
            {
                string n = StateFn.FacName(f);
                if (f.Fault > 0) o.Add(new Cond { Target = AlarmTarget.Facility, Tid = f.Id, Kind = AlarmKind.Fault, Name = n, Cause = ShortCause(f.FaultCause), Ref = f });
                if (f.CommFault > 0) o.Add(new Cond { Target = AlarmTarget.Facility, Tid = f.Id, Kind = AlarmKind.Comm, Name = n, Cause = "伝送装置故障", Ref = f });
                else if (Comm.IsCommStation(f) && !f.CommUp && f.Fault <= 0)
                    o.Add(new Cond { Target = AlarmTarget.Facility, Tid = f.Id, Kind = AlarmKind.CommDown, Name = n, Cause = f.CommPowered ? "通信装置停止" : "停電・蓄電池枯渇", Ref = f });
                if (f.Lockout > 0) o.Add(new Cond { Target = AlarmTarget.Facility, Tid = f.Id, Kind = AlarmKind.Lockout, Name = n, Cause = "配電線事故で遮断器が動作", Ref = f });
                if (f.Trip > 0 && f.Fault <= 0 && Config.FACILITIES[f.Kind].IsGen) o.Add(new Cond { Target = AlarmTarget.Facility, Tid = f.Id, Kind = AlarmKind.Trip, Name = n, Cause = "保護リレーで遮断", Ref = f });
            }
            foreach (var l in s.Links.Values)
                if (l.Fault > 0) o.Add(new Cond { Target = AlarmTarget.Link, Tid = l.Id, Kind = AlarmKind.Line, Name = Faults.LinkName(s, l), Cause = l.Type == LinkType.Fiber ? "断線" : "地絡・短絡", Ref = l });
            // 通信リング: 整備済みの区間が切れたら、両端の町の伝送装置が受信断を出す
            var ring = s.Ring ?? new List<RingSeg>();
            for (int i = 0; i < ring.Count; i++)
                if (ring[i].State == RingSegState.Down)
                    o.Add(new Cond { Target = AlarmTarget.Ring, Tid = i, Kind = AlarmKind.Ring, Name = Ring.RingSegName(s, ring[i]), Cause = "区間断（反対回りで迂回中）", Ref = null });
            return o;
        }

        static (AlarmTarget, int, AlarmKind) KeyOf(AlarmTarget t, int tid, AlarmKind k) => (t, tid, k);

        /// <summary>
        /// 1時間ごとに呼ぶ。新しい異常は警報として登録し、SCADA で監視されていれば即座に監視装置に届く。
        /// 監視されていない箇所は巡視で見つかるまで届かない。解消した異常は「復旧」にする。
        /// </summary>
        public static void ScanAlarms(GameState s)
        {
            var book = Book(s);
            var active = new JsMap<(AlarmTarget, int, AlarmKind), Alarm>();
            foreach (var a in book.List) if (a.Cleared == null) active.Set(KeyOf(a.Target, a.Tid, a.Kind), a);
            var seen = new HashSet<(AlarmTarget, int, AlarmKind)>();
            var mon = MonitoredSet(s);
            int newMajor = 0;
            foreach (var c in CurrentConditions(s))
            {
                var k = KeyOf(c.Target, c.Tid, c.Kind);
                seen.Add(k);
                if (!active.TryGetValue(k, out var a))
                {
                    a = new Alarm { Id = book.NextId++, Target = c.Target, Tid = c.Tid, Kind = c.Kind, At = s.Hour, Detected = null, Via = AlarmVia.None, Cleared = null, Acked = false, Name = c.Name, Cause = c.Cause };
                    book.List.Add(a);
                }
                if (a.Detected == null)
                {
                    // 通信断は隣の局の受信断として必ず届く。それ以外は SCADA 経由か、巡視で発見
                    if (c.Kind == AlarmKind.CommDown || c.Ref == null || ReportsViaComm(s, c.Ref, mon))
                    {
                        a.Detected = s.Hour;
                        a.Via = AlarmVia.Scada;
                    }
                    else if (s.Hour - a.At >= PATROL_HOURS)
                    {
                        a.Detected = s.Hour;
                        a.Via = AlarmVia.Patrol;
                    }
                    if (a.Detected != null && IsMajor(a.Kind)) newMajor++;
                }
            }
            foreach (var kv in active)
            {
                if (seen.Contains(kv.Key)) continue;
                var a = kv.Value;
                a.Cleared = s.Hour;
                // 届く前に直ってしまった異常は「巡視で発見」扱いで記録だけ残す
                if (a.Detected == null)
                {
                    a.Detected = s.Hour;
                    a.Via = AlarmVia.Patrol;
                }
            }
            if (newMajor > 0) book.Unseen = true;
            var prev = new List<int>();
            foreach (var f in s.Facilities.Values) if (f.Monitored) prev.Add(f.Id);
            book.PrevMon = prev;
            // 古い復旧済みから捨てる
            if (book.List.Count > MAX_ALARMS)
            {
                int drop = book.List.Count - MAX_ALARMS;
                int removed = 0;
                var kept = new List<Alarm>();
                foreach (var a in book.List)
                {
                    if (removed < drop && a.Cleared != null) { removed++; continue; }
                    kept.Add(a);
                }
                book.List = kept;
            }
        }

        /// <summary>監視装置に届いている警報（新しい順）</summary>
        public static List<Alarm> VisibleAlarms(GameState s)
        {
            var l = Book(s).List.FindAll(a => a.Detected != null);
            Js.StableSort(l, (a, b) =>
                (a.Cleared == null) != (b.Cleared == null)
                    ? (a.Cleared == null ? -1 : 1)
                    : (b.Detected!.Value - a.Detected!.Value) != 0 ? b.Detected!.Value - a.Detected!.Value : b.Id - a.Id);
            return l;
        }

        /// <summary>まだ監視装置に届いていない（巡視待ちの）異常の数</summary>
        public static int HiddenAlarmCount(GameState s) => Book(s).List.FindAll(a => a.Detected == null && a.Cleared == null).Count;

        /// <summary>id = null ですべて確認済みにする</summary>
        public static void AckAlarm(GameState s, int? id)
        {
            foreach (var a in Book(s).List) if (a.Detected != null && (id == null || a.Id == id)) a.Acked = true;
        }

        /// <summary>確認済みの復旧警報を一覧から消す</summary>
        public static int PurgeCleared(GameState s)
        {
            var book = Book(s);
            int before = book.List.Count;
            book.List = book.List.FindAll(a => !(a.Cleared != null && a.Acked));
            return before - book.List.Count;
        }

        public static double RushCommRepairCost(Facility f) => Math.Ceiling(f.CommFault) * 100;

        /// <summary>伝送装置の緊急修理: 残り1時間で復旧させる</summary>
        public static bool RushCommRepair(GameState s, Facility f)
        {
            if (f.CommFault <= 1) return false;
            double cost = RushCommRepairCost(f);
            if (s.Money < cost) return false;
            s.Money -= cost;
            f.CommFault = 1;
            s.AddLog($"🚚 {StateFn.FacName(f)}の伝送装置に保守員を緊急派遣（{Js.Locale(cost)}万円）。1時間で復旧します。", LogLevel.Info, LogCat.Comm);
            return true;
        }

        /// <summary>発電所の再並列（保護遮断の解除）: 給電指令で即時に再送電する</summary>
        public static bool Reclose(GameState s, Facility f)
        {
            if (f.Trip <= 0 || f.Fault > 0 || !f.Monitored) return false;
            f.Trip = 0;
            s.AddLog($"🔁 監視装置から{StateFn.FacName(f)}へ再並列を指令しました。", LogLevel.Good, LogCat.Prot);
            return true;
        }
    }
}
