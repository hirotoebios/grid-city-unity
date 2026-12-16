// ゲームの状態（TS 版 src/state.ts の移植）
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    public sealed class Tile
    {
        public Terrain T = Terrain.Grass;
        public Zone? Zone;
        /// <summary>建物 id (-1 = なし)</summary>
        public int Bld = -1;
        /// <summary>設備 id (-1 = なし)</summary>
        public int Fac = -1;
    }

    public sealed class Building
    {
        public int Id;
        public int X, Z;
        public Zone Zone;
        public int Level;
        public int Born;
        /// <summary>現在の需要 (MW)</summary>
        public double Demand;
        public bool Powered;
        /// <summary>配電線の供給範囲内か</summary>
        public bool Covered;
        public bool EverPowered;
        /// <summary>連続停電時間</summary>
        public int OutStreak;
        /// <summary>直近の停電時間 (日ごとにリセット)</summary>
        public int OutToday;
        public int Variant;
        /// <summary>所属する都市 (cities のインデックス)</summary>
        public int City;
    }

    public interface IRepairable
    {
        int Id { get; }
        double Fault { get; set; }
    }

    public sealed class Facility : IRepairable
    {
        public int Id { get; set; }
        public FacilityKind Kind;
        public int X, Z, W, H;
        public int Built;
        /// <summary>故障中の残り修理時間 (0 = 正常)</summary>
        public double Fault { get; set; }
        public string FaultCause = "";
        /// <summary>保護リレーによる遮断中の残り時間 (発電所)</summary>
        public double Trip;
        /// <summary>配電線ロックアウト中の残り時間 (変電所)</summary>
        public double Lockout;
        /// <summary>発電所: 現在出力 / 変電所: 現在負荷 (MW)</summary>
        public double Output;
        /// <summary>発電所: 現在の発電可能量</summary>
        public double Avail;
        public bool Overload;
        public int OverloadHours;
        /// <summary>保安通信で給電指令所から監視されているか</summary>
        public bool Monitored;
        /// <summary>通信ルートが二重化されているか</summary>
        public bool Redundant;
        /// <summary>電力系統（電源あり）につながっているか</summary>
        public bool Energized;
        /// <summary>通信装置の蓄電池残量（時間）と容量</summary>
        public int Battery = Config.BATTERY_BASE;
        public int BatteryCap = Config.BATTERY_BASE;
        public bool Generator;
        public bool Itv;
        /// <summary>通信装置が商用電源で動いているか</summary>
        public bool CommPowered = true;
        /// <summary>通信装置が動作しているか（電源・故障）</summary>
        public bool CommUp = true;
        /// <summary>伝送装置故障の残り時間</summary>
        public double CommFault;
        /// <summary>給電指令所との保安電話が通じるか</summary>
        public bool Phone;
        /// <summary>監視カメラ映像が届くか</summary>
        public bool ItvOk;
        /// <summary>IPルータ（IP化）</summary>
        public bool Ip;
        /// <summary>WDM装置（波長多重）</summary>
        public bool Wdm;
        /// <summary>転送遮断の伝送路があるか（分散型電源）</summary>
        public bool Tt;
        /// <summary>転送遮断の相手変電所（-1: なし、null: 未計算）</summary>
        public int? TtSub;

        public FacilityDef Def => Config.FACILITIES[Kind];
    }

    public enum LinkType { Hv, Mv, Fiber }

    public sealed class Link : IRepairable
    {
        public int Id { get; set; }
        public int A, B;
        public LinkType Type;
        public double Fault { get; set; }
    }

    public enum LogCat { Power, Comm, Prot, City, Info }
    public enum LogLevel { Info, Good, Warn, Bad }

    public sealed class LogEntry
    {
        public int Hour;
        public string Msg = "";
        public LogLevel Level;
        public LogCat Cat;
    }

    public sealed class Rules
    {
        public bool Faults = true;
        public bool Quakes = true;
        public bool Growth = true;
        public Weather? ForceWeather;
        public Rules Clone() => (Rules)MemberwiseClone();
    }

    public sealed class ScenarioState
    {
        public string Id = "";
        public int Start;
        public bool Done;
        public bool Success;
        /// <summary>シナリオ固有の集計</summary>
        public Dictionary<string, double> Counters = new Dictionary<string, double>();
    }

    public sealed class Stats
    {
        public double Demand, Served;
        /// <summary>電源の発電可能量合計</summary>
        public double SupplyAvail;
        public double Generation;
        public int Buildings, CoveredBuildings, PoweredBuildings;
        /// <summary>本日の収入/支出</summary>
        public double IncomeToday, CostToday, IncomeYesterday, CostYesterday;
        public double PeakServed;
        /// <summary>直近7日の停電時間 (需要家・時間) [日ごと]</summary>
        public List<double> OutageHistory = new List<double>();
        /// <summary>直近7日の平均需要家数</summary>
        public List<double> CustomerHistory = new List<double>();
        public double Satisfaction = 70;
        public double MonitoredRatio, RedundantRatio;
        /// <summary>発電量履歴(48h) for グラフ</summary>
        public List<double> DemandHistory = new List<double>();
        public List<double> ServedHistory = new List<double>();
        public List<double> SupplyHistory = new List<double>();
        /// <summary>保安電話が通じる割合（要設置箇所）</summary>
        public double PhoneRatio;
        /// <summary>送電線区間のうち電流差動/キャリアリレーで保護されている割合</summary>
        public double RelayRatio;
        /// <summary>分散型電源のうち転送遮断の伝送路がある割合</summary>
        public double TtRatio = 1;
        /// <summary>単独運転の発生回数</summary>
        public int Islandings;
        /// <summary>障害対応でのヒューマンエラー回数</summary>
        public int HumanErrors;
        /// <summary>映像（ITV）を伝送できている箇所数</summary>
        public int ItvCount;
        /// <summary>容量不足で通らなかったサービス数</summary>
        public int Congested;
        /// <summary>系統全体遮断（保護リレー不動作）の回数</summary>
        public int HvTrips;
        /// <summary>4町の通信リングでつながっている区間数（0〜4）</summary>
        public int RingOk;
        /// <summary>日ごとの履歴（14日）</summary>
        public List<double> DailyIncome = new List<double>();
        public List<double> DailyCost = new List<double>();
        public List<double> DailyMonitored = new List<double>();
        public List<double> DailyPhone = new List<double>();
        /// <summary>当日の時間積算</summary>
        public double MonitoredAcc, PhoneAcc;
        public int AccHours;
    }

    public enum GameMode { Career, Scenario, Free, Endless }
    public enum Protection { None, Diff, Carrier }

    public sealed class CommEdgeView
    {
        public int A, B;
        public CommKind Kind;
        public bool Up;
        /// <summary>使用帯域 / 容量（Mbps 相当）</summary>
        public double Load, Cap;
    }

    public sealed class City
    {
        public string Name = "";
        public double X, Z;
        /// <summary>現在の開発半径</summary>
        public double R;
        /// <summary>最大半径</summary>
        public double MaxR;
        public bool Active;
        /// <summary>ストーリーでこのステージ以上になると開発開始（フリー・エンドレスでは日数）</summary>
        public int UnlockStage;
    }

    public sealed class FreeState
    {
        public double Score;
        public int Start;
        /// <summary>直近1時間の獲得スコア</summary>
        public double LastGain;
        /// <summary>現在の倍率</summary>
        public double Mult = 1;
        public bool Ended;
    }

    public sealed class QuakeInfo { public int Hour, X, Z; }

    public sealed class GameState
    {
        public int Version = 1;
        public int Size;
        public Tile[] Tiles = Array.Empty<Tile>();
        public JsMap<int, Building> Buildings = new JsMap<int, Building>();
        public JsMap<int, Facility> Facilities = new JsMap<int, Facility>();
        public JsMap<int, Link> Links = new JsMap<int, Link>();
        public int NextId = 1;
        public double Money = Config.START_MONEY;
        /// <summary>経過時間 (時間)。0 = 1日目 0時</summary>
        public int Hour = 6;
        public int Stage;
        public Weather Weather = Weather.Clear;
        public int WeatherHours = 24;
        public double Wind = 0.5;
        /// <summary>第1都市の開発半径（互換用）</summary>
        public double DevRadius = 7;
        public List<City> Cities = new List<City>();
        public int Seed;
        public Stats Stats = new Stats();
        public List<LogEntry> Log = new List<LogEntry>();
        /// <summary>マイクロ波回線 (描画用)</summary>
        public List<(int a, int b)> RadioLinks = new List<(int, int)>();
        /// <summary>台風で途絶中の無線回線</summary>
        public List<(int a, int b)> RadioDown = new List<(int, int)>();
        public bool GameOver;
        /// <summary>トポロジ変更フラグ (描画用)</summary>
        public bool Dirty = true;
        public GameMode Mode = GameMode.Career;
        public Rules Rules = new Rules();
        public ScenarioState? Scenario;
        public FreeState? Free;
        /// <summary>需要の倍率（フリー・エンドレスで上昇）</summary>
        public double DemandScale = 1;
        /// <summary>送電線ごとの保護方式（描画・情報用）</summary>
        public Dictionary<int, Protection> LineProt = new Dictionary<int, Protection>();
        /// <summary>通信エッジ（描画用）</summary>
        public List<CommEdgeView> CommEdges = new List<CommEdgeView>();
        /// <summary>4町の通信リングの区間ごとの状態（描画・情報用）</summary>
        public List<RingSeg>? Ring;
        /// <summary>最後の地震</summary>
        public QuakeInfo? LastQuake;
        /// <summary>表示済みのヒント（ストーリー）</summary>
        public Dictionary<string, bool>? Tips;
        /// <summary>現在のステージに入ったゲーム内時刻（時）</summary>
        public int? StageSince;
        /// <summary>ステージ評価用の集計（ストーリー）</summary>
        public StageRec? StageRec;
        /// <summary>好景気の通知を出したステージ</summary>
        public int? BoomNoted;
        /// <summary>エンドレスモードの状態</summary>
        public EndlessState? Endless;
        /// <summary>監視装置の警報記録</summary>
        public AlarmBook? Alarms;
        /// <summary>突発イベント（支障木・サイバー攻撃・障害対応）</summary>
        public EventBook? Events;

        /// <summary>フリー・エンドレスなど、ステージ制限のない広域マップのモード</summary>
        public bool IsOpenWorld => Mode == GameMode.Free || Mode == GameMode.Endless;

        public Tile? TileAt(int x, int z)
        {
            if (x < 0 || z < 0 || x >= Size || z >= Size) return null;
            return Tiles[z * Size + x];
        }

        public void AddLog(string msg, LogLevel level = LogLevel.Info, LogCat cat = LogCat.Info)
        {
            Log.Add(new LogEntry { Hour = Hour, Msg = msg, Level = level, Cat = cat });
            if (Log.Count > 150) Log.RemoveAt(0);
        }
    }

    public static class StateFn
    {
        public static GameState CreateEmptyState(int seed = 12345, int size = Config.MAP_SIZE)
        {
            var s = new GameState { Seed = seed, Size = size, Tiles = new Tile[size * size] };
            for (int i = 0; i < size * size; i++) s.Tiles[i] = new Tile();
            return s;
        }

        public static Facility NewFacility(GameState s, FacilityKind kind, int x, int z)
        {
            var def = Config.FACILITIES[kind];
            return new Facility { Id = s.NextId++, Kind = kind, X = x, Z = z, W = def.W, H = def.H, Built = s.Hour };
        }

        public static (double x, double z) FacCenter(Facility f) => (f.X + f.W / 2.0, f.Z + f.H / 2.0);

        public static double FacDist(Facility a, Facility b)
        {
            var ca = FacCenter(a);
            var cb = FacCenter(b);
            return Js.Hypot(ca.x - cb.x, ca.z - cb.z);
        }

        public static string FmtTime(int hour)
        {
            int day = hour / 24 + 1;
            int h = hour % 24;
            return $"{day}日目 {Js.Pad2(h)}:00";
        }

        public static string FacName(Facility f) => $"{Config.FACILITIES[f.Kind].Short}#{f.Id}";
    }
}
