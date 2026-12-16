// ゲーム全体の定数・設備定義（TS 版 src/config.ts の移植）
// 金額の単位はすべて「万円」、電力は MW。
using System.Collections.Generic;

namespace GridCity.Sim
{
    public enum Terrain { Grass, Water, Road, Forest, Mountain }
    public enum Zone { R, C, I }

    public enum FacilityKind
    {
        Gt, Hydro, Solar, Wind, Lng, Nuclear, Tower, Substation, SubstationL, Pole,
        Control, Hq, Microwave, Office, Satellite, Reflector,
    }

    public enum Category { Gen, Trans, Sub, Dist, Comm }
    public enum GenType { None, Thermal, Hydro, Solar, Wind, Nuclear }
    public enum Weather { Clear, Cloudy, Rain, Storm, Typhoon }
    public enum UpgradeId { Battery, Generator, Itv, Ip, Wdm }

    public sealed class FacilityDef
    {
        public FacilityKind Kind;
        public string Name = "";
        public string Short = "";
        public Category Category;
        public int W, H;
        public double Cost;
        /// <summary>1日あたりの維持費（変電所は有人時の値）</summary>
        public double Upkeep;
        /// <summary>遠隔監視（無人化）された場合の維持費（null = なし）</summary>
        public double? UpkeepUnmanned;
        public bool Hv, Mv, Comm;
        /// <summary>発電所: 定格出力 / 変電所: 変圧器容量 (MW)。null = なし</summary>
        public double? Capacity;
        public GenType Gen;
        /// <summary>燃料費 (万円/MWh)。null = なし</summary>
        public double? Fuel;
        public bool NeedsWater;
        public int UnlockStage;
        public string Desc = "";
        public string Icon = "";
        public bool IsGen => Gen != GenType.None;
    }

    public sealed class UpgradeDef
    {
        public UpgradeId Id;
        public string Name = "";
        public double Cost;
        public double Upkeep;
        public string Icon = "";
        public string Desc = "";
    }

    public static class Config
    {
        public const int MAP_SIZE = 64;
        public const int CITY_CENTER_X = 39, CITY_CENTER_Z = 32;

        public static readonly Dictionary<FacilityKind, FacilityDef> FACILITIES = new Dictionary<FacilityKind, FacilityDef>
        {
            [FacilityKind.Gt] = new FacilityDef { Kind = FacilityKind.Gt, Name = "ガスタービン発電所", Short = "GT火力", Category = Category.Gen, W = 2, H = 2,
                Cost = 4000, Upkeep = 20, Hv = true, Comm = true, Capacity = 30, Gen = GenType.Thermal, Fuel = 2.5, UnlockStage = 0, Icon = "🏭",
                Desc = "小規模な火力発電所。燃料費は高いが、どこにでも建てられ出力が安定。" },
            [FacilityKind.Hydro] = new FacilityDef { Kind = FacilityKind.Hydro, Name = "水力発電所", Short = "水力", Category = Category.Gen, W = 2, H = 2,
                Cost = 5000, Upkeep = 10, Hv = true, Comm = true, Capacity = 15, Gen = GenType.Hydro, Fuel = 0, NeedsWater = true, UnlockStage = 0, Icon = "💧",
                Desc = "川に隣接して建設。燃料費ゼロのクリーン電源。" },
            [FacilityKind.Solar] = new FacilityDef { Kind = FacilityKind.Solar, Name = "メガソーラー", Short = "太陽光", Category = Category.Gen, W = 3, H = 3,
                Cost = 3000, Upkeep = 4, Hv = true, Comm = true, Capacity = 12, Gen = GenType.Solar, Fuel = 0, UnlockStage = 1, Icon = "☀️",
                Desc = "日中のみ発電。天候で出力が変動する。" },
            [FacilityKind.Wind] = new FacilityDef { Kind = FacilityKind.Wind, Name = "風力発電機", Short = "風力", Category = Category.Gen, W = 1, H = 1,
                Cost = 900, Upkeep = 3, Hv = true, Comm = true, Capacity = 3, Gen = GenType.Wind, Fuel = 0, UnlockStage = 1, Icon = "🌀",
                Desc = "風の強さで出力が変わる。複数並べてウィンドファームに。" },
            [FacilityKind.Lng] = new FacilityDef { Kind = FacilityKind.Lng, Name = "LNG火力発電所", Short = "LNG火力", Category = Category.Gen, W = 4, H = 4,
                Cost = 20000, Upkeep = 80, Hv = true, Comm = true, Capacity = 150, Gen = GenType.Thermal, Fuel = 1.8, UnlockStage = 1, Icon = "🔥",
                Desc = "大容量の主力電源。燃料費もGTより安い。" },
            [FacilityKind.Nuclear] = new FacilityDef { Kind = FacilityKind.Nuclear, Name = "原子力発電所", Short = "原子力", Category = Category.Gen, W = 4, H = 4,
                Cost = 80000, Upkeep = 400, Hv = true, Comm = true, Capacity = 500, Gen = GenType.Nuclear, Fuel = 0.5, UnlockStage = 6, Icon = "⚛️",
                Desc = "巨大なベースロード電源。保安通信の二重化が建設条件。" },
            [FacilityKind.Tower] = new FacilityDef { Kind = FacilityKind.Tower, Name = "送電鉄塔", Short = "鉄塔", Category = Category.Trans, W = 1, H = 1,
                Cost = 300, Upkeep = 1, Hv = true, Comm = true, UnlockStage = 0, Icon = "🗼",
                Desc = "66kV送電線を支える鉄塔。連続でクリックすると送電線が延びる（径間10マス）。" },
            [FacilityKind.Substation] = new FacilityDef { Kind = FacilityKind.Substation, Name = "配電用変電所", Short = "配変", Category = Category.Sub, W = 2, H = 2,
                Cost = 3000, Upkeep = 25, UpkeepUnmanned = 6, Hv = true, Mv = true, Comm = true, Capacity = 20, UnlockStage = 0, Icon = "⚡",
                Desc = "66kV→6.6kVへ降圧し配電線へ送り出す。容量20MW。保安通信で遠隔監視すると無人化され維持費が下がる。" },
            [FacilityKind.SubstationL] = new FacilityDef { Kind = FacilityKind.SubstationL, Name = "大容量変電所", Short = "大変電所", Category = Category.Sub, W = 3, H = 3,
                Cost = 9000, Upkeep = 60, UpkeepUnmanned = 15, Hv = true, Mv = true, Comm = true, Capacity = 80, UnlockStage = 1, Icon = "🔌",
                Desc = "大容量変圧器を備えた変電所。容量80MW。" },
            [FacilityKind.Pole] = new FacilityDef { Kind = FacilityKind.Pole, Name = "電柱", Short = "電柱", Category = Category.Dist, W = 1, H = 1,
                Cost = 40, Upkeep = 0.3, Mv = true, Comm = true, UnlockStage = 0, Icon = "🪵",
                Desc = "6.6kV配電線と柱上変圧器。周囲2マスの建物に電気を届ける。連続クリックで配電線が延びる（径間5マス）。" },
            [FacilityKind.Control] = new FacilityDef { Kind = FacilityKind.Control, Name = "給電指令所（バックアップ）", Short = "指令所", Category = Category.Comm, W = 2, H = 2,
                Cost = 8000, Upkeep = 40, Comm = true, UnlockStage = 2, Icon = "🖥️",
                Desc = "本店とは別の場所に置くバックアップの指令所。本店と同じく通信で結ばれた設備を遠隔監視（SCADA）でき、本店がサイバー攻撃や災害で使えないときも監視を引き継ぐ。監視の起点が増えるのでルートも短くなる。" },
            [FacilityKind.Microwave] = new FacilityDef { Kind = FacilityKind.Microwave, Name = "マイクロ波無線中継所", Short = "無線中継", Category = Category.Comm, W = 1, H = 1,
                Cost = 1500, Upkeep = 4, Comm = true, UnlockStage = 2, Icon = "📡",
                Desc = "見通しのきく半径22マス以内の無線中継所・指令所と自動で無線回線を結ぶ（山は電波を遮る）。山の上にも建設可。周囲2マスの設備とも構内接続。通信装置の電源は2マス以内の電柱・変電所・発電所から受電し、電源のない山の上などでは非常用発電機が必要（蓄電池は2時間）。台風時は降雨減衰で途絶することも。" },
            [FacilityKind.Hq] = new FacilityDef { Kind = FacilityKind.Hq, Name = "本店", Short = "本店", Category = Category.Comm, W = 2, H = 2,
                Cost = 0, Upkeep = 0, Comm = true, UnlockStage = 99, Icon = "🏢",
                Desc = "電力会社の本店ビル。中央給電指令所と監視装置（SCADA）があり、保安通信でつながった設備をここから遠隔監視する。マイクロ波の無線局も兼ね、非常用発電機を備える。保守要員も派遣できるが、駐在所より出動に時間がかかる。撤去はできない。" },
            [FacilityKind.Office] = new FacilityDef { Kind = FacilityKind.Office, Name = "技術員駐在所", Short = "駐在所", Category = Category.Comm, W = 2, H = 2,
                Cost = 2500, Upkeep = 20, Comm = true, UnlockStage = 1, Icon = "👷",
                Desc = "保守要員と作業車の拠点。事故現場が近いほど出動時間が短く、早く復旧できる。保安電話の設置対象。" },
            [FacilityKind.Satellite] = new FacilityDef { Kind = FacilityKind.Satellite, Name = "衛星通信地球局", Short = "衛星局", Category = Category.Comm, W = 2, H = 2,
                Cost = 6000, Upkeep = 15, Comm = true, UnlockStage = 3, Icon = "🛰️",
                Desc = "通信衛星経由で他の地球局と距離に関係なく接続。地上回線が全滅しても保安電話・SCADAを確保できる災害時のバックアップ。帯域が狭く（2Mbps）映像は通せず、伝送遅延が大きいため保護リレーには使えない。豪雨で減衰。周囲2マスの設備と構内接続（電源も2マス以内の電柱・変電所・発電所から受電）。" },
            [FacilityKind.Reflector] = new FacilityDef { Kind = FacilityKind.Reflector, Name = "無給電中継所（反射板）", Short = "反射板", Category = Category.Comm, W = 1, H = 1,
                Cost = 600, Upkeep = 0.5, Comm = true, UnlockStage = 2, Icon = "🪞",
                Desc = "大きな金属板で電波を反射し、山などの障害物を回り込む。電源不要なので停電に強い。見通しのきく14マス以内の無線中継所・指令所・反射板を中継する。山の上に建てると効果的。台風でまれに偏向する。" },
        };

        public static FacilityDef Def(FacilityKind k) => FACILITIES[k];

        public static readonly Dictionary<UpgradeId, UpgradeDef> UPGRADES = new Dictionary<UpgradeId, UpgradeDef>
        {
            [UpgradeId.Battery] = new UpgradeDef { Id = UpgradeId.Battery, Name = "通信用蓄電池の増設", Cost = 300, Upkeep = 0.5, Icon = "🔋",
                Desc = "停電時に通信装置を動かす蓄電池を12時間分に増設（標準は2時間）。保安電話は停電時にも使えることが求められる。" },
            [UpgradeId.Generator] = new UpgradeDef { Id = UpgradeId.Generator, Name = "非常用発電機", Cost = 1500, Upkeep = 3, Icon = "⛽",
                Desc = "長時間の停電でも通信設備へ給電し続ける。給電指令所には必須。" },
            [UpgradeId.Itv] = new UpgradeDef { Id = UpgradeId.Itv, Name = "監視カメラ（ITV）", Cost = 800, Upkeep = 1, Icon = "📹",
                Desc = "変電所構内を映像で遠隔巡視。事故時の状況確認が早まり復旧時間を短縮。IPカメラのためIPルータが必要で、1台あたり4Mbpsの帯域を使う。" },
            [UpgradeId.Ip] = new UpgradeDef { Id = UpgradeId.Ip, Name = "IPルータ", Cost = 500, Upkeep = 1, Icon = "🌐",
                Desc = "SCADA・電話・映像をIPパケットで統合伝送。回線が混雑・断線すると空いている経路へ自動で迂回する（IPなしは固定ルートのみ）。ITVの設置に必要。" },
            [UpgradeId.Wdm] = new UpgradeDef { Id = UpgradeId.Wdm, Name = "WDM装置（波長多重）", Cost = 1200, Upkeep = 2, Icon = "🌈",
                Desc = "1本の光ファイバに複数の波長を重ねて容量を8倍（10→80Mbps）にする。光ファイバ区間の両端（電柱・鉄塔で分岐していれば、つながる局すべて）にWDM装置が必要。" },
        };

        /// <summary>回線容量（Mbps 相当）</summary>
        public const double LINK_CAP_FIBER = 10, LINK_CAP_FIBER_WDM = 80, LINK_CAP_RADIO = 6, LINK_CAP_SAT = 2, LINK_CAP_LOCAL = 1000;
        /// <summary>サービスごとの必要帯域</summary>
        public const double BW_PHONE = 0.5, BW_SCADA = 1, BW_ITV = 4;
        public const int BATTERY_BASE = 2;
        public const int BATTERY_UPGRADED = 12;
        /// <summary>保守要員の移動速度（マス/時）</summary>
        public const double CREW_SPEED = 10;
        /// <summary>駐在所がない場合の出動時間（本店の位置が分からないときの既定値）</summary>
        public const int CREW_FAR = 6;
        /// <summary>本店から出動するときの準備時間（移動時間に加算）</summary>
        public const int HQ_CREW_PREP = 3;

        public static readonly FacilityKind[] KIND_ORDER =
        {
            FacilityKind.Gt, FacilityKind.Hydro, FacilityKind.Solar, FacilityKind.Wind, FacilityKind.Lng, FacilityKind.Nuclear,
            FacilityKind.Tower, FacilityKind.Substation, FacilityKind.SubstationL, FacilityKind.Pole,
            FacilityKind.Control, FacilityKind.Microwave, FacilityKind.Reflector, FacilityKind.Satellite, FacilityKind.Office,
        };

        public const double SPAN_HV = 10, SPAN_MV = 5, SPAN_FIBER = 6, SPAN_MICROWAVE = 22, SPAN_REFLECTOR = 14, SPAN_MICROWAVE_LOCAL = 2;
        /// <summary>線路の建設費 (万円/マス)</summary>
        public const double LINE_COST_HV = 15, LINE_COST_MV = 3, LINE_COST_FIBER = 4, LINE_COST_OPGW = 1.5;

        public static double LineUpkeep(LinkType t) => t == LinkType.Hv ? 0.5 : t == LinkType.Mv ? 0.1 : 0.2;

        /// <summary>建物の最大需要 (MW) [level1, level2, level3]</summary>
        public static double[] BuildingDemand(Zone z) => z == Zone.R ? DEMAND_R : z == Zone.C ? DEMAND_C : DEMAND_I;
        static readonly double[] DEMAND_R = { 0.04, 0.15, 0.5 };
        static readonly double[] DEMAND_C = { 0.12, 0.45, 1.4 };
        static readonly double[] DEMAND_I = { 0.5, 1.6, 3.2 };
        public static int MaxLevel(Zone z) => z == Zone.I ? 2 : 3;

        /// <summary>電気料金 (万円/MWh)</summary>
        public static double Tariff(Zone z) => z == Zone.R ? 12 : z == Zone.C ? 10 : 8;

        /// <summary>需要の時間帯カーブ (0〜23時)</summary>
        public static double[] LoadCurve(Zone z) => z == Zone.R ? CURVE_R : z == Zone.C ? CURVE_C : CURVE_I;
        static readonly double[] CURVE_R = { 0.45, 0.4, 0.38, 0.37, 0.38, 0.45, 0.6, 0.75, 0.7, 0.6, 0.55, 0.55, 0.6, 0.55, 0.55, 0.6, 0.7, 0.85, 1.0, 1.0, 0.95, 0.85, 0.7, 0.55 };
        static readonly double[] CURVE_C = { 0.3, 0.25, 0.25, 0.25, 0.25, 0.3, 0.4, 0.6, 0.8, 0.95, 1, 1, 1, 1, 1, 0.95, 0.9, 0.85, 0.8, 0.7, 0.6, 0.5, 0.4, 0.35 };
        static readonly double[] CURVE_I = { 0.7, 0.7, 0.7, 0.7, 0.7, 0.72, 0.8, 0.9, 1, 1, 1, 1, 0.95, 1, 1, 1, 0.95, 0.9, 0.85, 0.8, 0.78, 0.75, 0.72, 0.7 };

        public const int SERVICE_RADIUS = 2;
        public const double START_MONEY = 20000;
        public const double BANKRUPT_LIMIT = -10000;
        /// <summary>1ゲーム時間あたりの実時間 (ms) 等速時</summary>
        public const double MS_PER_HOUR = 1500;

        public static string WeatherLabel(Weather w) => w switch
        {
            Weather.Clear => "☀️ 晴れ",
            Weather.Cloudy => "☁️ くもり",
            Weather.Rain => "🌧️ 雨",
            Weather.Storm => "⛈️ 雷雨",
            _ => "🌀 台風",
        };

        /// <summary>天候ごとの事故発生倍率</summary>
        public static double WeatherFault(Weather w) => w switch
        {
            Weather.Rain => 1.6,
            Weather.Storm => 5,
            Weather.Typhoon => 9,
            _ => 1,
        };

        public static double WeatherSolar(Weather w) => w switch
        {
            Weather.Clear => 1,
            Weather.Cloudy => 0.45,
            Weather.Rain => 0.2,
            Weather.Storm => 0.1,
            _ => 0.05,
        };

        /// <summary>メリットオーダー（安い順）での順位</summary>
        public static int MeritRank(GenType g) => g switch
        {
            GenType.Solar => 0,
            GenType.Wind => 1,
            GenType.Hydro => 2,
            GenType.Nuclear => 3,
            GenType.Thermal => 4,
            _ => -1,
        };

        public static string FmtMoney(double man)
        {
            string sign = man < 0 ? "-" : "";
            double v = System.Math.Abs(man);
            if (v >= 10000) return sign + Js.ToFixed(v / 10000, 2) + "億円";
            return sign + Js.Locale(Js.Round(v)) + "万円";
        }

        // ---- TS 版の識別子（セーブ・ゴールデンデータの照合用） ----

        public static string KindId(FacilityKind k) => k switch
        {
            FacilityKind.Gt => "gt", FacilityKind.Hydro => "hydro", FacilityKind.Solar => "solar", FacilityKind.Wind => "wind",
            FacilityKind.Lng => "lng", FacilityKind.Nuclear => "nuclear", FacilityKind.Tower => "tower", FacilityKind.Substation => "substation",
            FacilityKind.SubstationL => "substation_l", FacilityKind.Pole => "pole", FacilityKind.Control => "control", FacilityKind.Hq => "hq",
            FacilityKind.Microwave => "microwave", FacilityKind.Office => "office", FacilityKind.Satellite => "satellite", _ => "reflector",
        };

        public static FacilityKind KindFromId(string id)
        {
            foreach (FacilityKind k in System.Enum.GetValues(typeof(FacilityKind))) if (KindId(k) == id) return k;
            throw new System.ArgumentException("unknown kind " + id);
        }

        public static string UpgradeKey(UpgradeId u) => u switch
        {
            UpgradeId.Battery => "battery", UpgradeId.Generator => "generator", UpgradeId.Itv => "itv", UpgradeId.Ip => "ip", _ => "wdm",
        };

        public static UpgradeId UpgradeFromKey(string key)
        {
            foreach (UpgradeId u in System.Enum.GetValues(typeof(UpgradeId))) if (UpgradeKey(u) == key) return u;
            throw new System.ArgumentException("unknown upgrade " + key);
        }

        public static string WeatherId(Weather w) => w switch
        {
            Weather.Clear => "clear", Weather.Cloudy => "cloudy", Weather.Rain => "rain", Weather.Storm => "storm", _ => "typhoon",
        };

        public static string TerrainCode(Terrain t) => t switch
        {
            Terrain.Grass => "g", Terrain.Water => "w", Terrain.Road => "r", Terrain.Forest => "f", _ => "m",
        };
    }
}
