// ストーリーのステージ（TS 版 src/sim/missions.ts）
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    public sealed class Goal
    {
        public string Label = "";
        public Func<GameState, double> Value = _ => 0;
        public double Target;
        /// <summary>true: value &lt;= target で達成</summary>
        public bool Lower;
        /// <summary>街の成長を待つ目標（需要が伸びないと達成できない）。ほかの目標がそろうと好景気で街の成長が早まる</summary>
        public bool Growth;
        public Func<double, string> Fmt = v => Js.ToJsString(v);
    }

    public sealed class Mission
    {
        public string Title = "";
        public string Story = "";
        public List<Goal> Goals = new List<Goal>();
        public double Reward;
        public string UnlockText = "";
    }

    public static class Missions
    {
        static string Pct(double v) => $"{Js.ToJsString(Js.Round(v * 100))}%";
        static string Mw(double v) => $"{Js.ToFixed(v, 1)}MW";
        static string Num(double v) => Js.ToJsString(v);

        public static double Electrification(GameState s) => s.Stats.Buildings != 0 ? (double)s.Stats.PoweredBuildings / s.Stats.Buildings : 0;

        static int CountKind(GameState s, Func<FacilityKind, bool> pred)
        {
            int n = 0;
            foreach (var f in s.Facilities.Values) if (pred(f.Kind)) n++;
            return n;
        }

        public static double SaidiMinutes(GameState s)
        {
            double o = 0;
            foreach (var v in s.Stats.OutageHistory) o += v;
            double cs = 0;
            foreach (var v in s.Stats.CustomerHistory) cs += v;
            double cust = Math.Max(1, cs / Math.Max(1, s.Stats.CustomerHistory.Count));
            return (o / cust) * 60;
        }

        static Func<GameState, double> CityElect(int ci) => s => CityGrowth.CityElectrification(s, ci);

        static double AllCitiesElect(GameState s)
        {
            double m = double.PositiveInfinity;
            for (int i = 0; i < s.Cities.Count; i++) m = Math.Min(m, CityGrowth.CityElectrification(s, i));
            return m;
        }

        static double Renewables(GameState s) => CountKind(s, k => k == FacilityKind.Solar || k == FacilityKind.Wind);

        public static readonly List<Mission> MISSIONS = new List<Mission>
        {
            new Mission
            {
                Title = "STAGE 1  配電網をつくろう",
                Story = "グリッド市にはまだ電気が通っていません。発電所→送電鉄塔→配電用変電所→電柱の順につなぎ、家々に明かりを灯しましょう。",
                Goals = new List<Goal>
                {
                    new Goal { Label = "発電所を建設", Value = s => CountKind(s, k => Config.FACILITIES[k].IsGen), Target = 1, Fmt = Num },
                    new Goal { Label = "変電所を建設", Value = s => CountKind(s, k => Config.FACILITIES[k].Category == Category.Sub), Target = 1, Fmt = Num },
                    new Goal { Label = "電化率", Value = Electrification, Target = 0.7, Fmt = Pct },
                },
                Reward = 6000,
                UnlockText = "太陽光・風力・LNG火力・大容量変電所・技術員駐在所が解禁。設備事故が発生するようになります。",
            },
            new Mission
            {
                Title = "STAGE 2  増え続ける需要",
                Story = "電気が来たことで街が急成長を始めました。需要は時間帯で変わり、住宅は夕方、商業・工業は昼前後がピークです。1基30MWの発電所・20MWの変電所だけでは足りなくなるので、供給力と変電所容量を増強しましょう。この段階から雷や倒木による事故も起こります（技術員駐在所で復旧が早まります）。",
                Goals = new List<Goal>
                {
                    new Goal { Label = "お客さまに届けた電力（瞬時）", Value = s => s.Stats.Served, Target = 30, Growth = true, Fmt = Mw },
                    new Goal { Label = "電化率", Value = Electrification, Target = 0.8, Fmt = Pct },
                },
                Reward = 15000,
                UnlockText = "バックアップ用の給電指令所・マイクロ波無線中継所・反射板・光ファイバ・IPルータ・WDM が解禁。",
            },
            new Mission
            {
                Title = "STAGE 3  電力保安通信網",
                Story = "設備が増え、現地巡回だけでは事故対応が追いつきません。本店の監視装置から、光ファイバ（OPGW）とマイクロ波で全変電所・発電所を遠隔監視（SCADA）し、保安電話でつなぎましょう。",
                Goals = new List<Goal>
                {
                    new Goal { Label = "技術員駐在所", Value = s => CountKind(s, k => k == FacilityKind.Office), Target = 1, Fmt = Num },
                    new Goal { Label = "SCADA監視率（変電所・発電所）", Value = s => s.Stats.MonitoredRatio, Target = 1, Fmt = Pct },
                    new Goal { Label = "保安電話 開通率", Value = s => s.Stats.PhoneRatio, Target = 1, Fmt = Pct },
                },
                Reward = 20000,
                UnlockText = "衛星通信地球局が解禁。次は保護リレーと転送遮断です。",
            },
            new Mission
            {
                Title = "STAGE 4  キャリアリレーと転送遮断",
                Story = "送電線の事故で系統全体が止まらないよう、送電区間の両端を通信回線で結んで「キャリアリレー（OPGW なら電流差動）」で保護しましょう。太陽光・風力などの分散型電源は、変電所側が遮断したとき一緒に切り離さないと「単独運転」になります。変電所と通信回線で結んで「転送遮断」を整備してください。",
                Goals = new List<Goal>
                {
                    new Goal { Label = "保護された送電区間", Value = s => s.Stats.RelayRatio, Target = 0.8, Fmt = Pct },
                    new Goal { Label = "分散型電源（太陽光・風力）", Value = Renewables, Target = 1, Fmt = Num },
                    new Goal { Label = "転送遮断の整備率", Value = s => Renewables(s) != 0 ? s.Stats.TtRatio : 0, Target = 1, Fmt = Pct },
                },
                Reward = 25000,
                UnlockText = "北の山脈の向こうの「山辺町」が開発を始めました！",
            },
            new Mission
            {
                Title = "STAGE 5  山を越えて ― 山辺町",
                Story = "北の山脈の向こうに山辺町が生まれました。山地には鉄塔・無線中継所・反射板しか建てられません。山越えの送電線を引き、山が電波をさえぎるところは山上の無線中継所や反射板で見通しを確保して、町を監視下に置きましょう。",
                Goals = new List<Goal>
                {
                    new Goal { Label = "山辺町の電化率", Value = CityElect(1), Target = 0.7, Fmt = Pct },
                    new Goal { Label = "反射板", Value = s => CountKind(s, k => k == FacilityKind.Reflector), Target = 1, Fmt = Num },
                    new Goal { Label = "SCADA監視率", Value = s => s.Stats.MonitoredRatio, Target = 1, Fmt = Pct },
                },
                Reward = 35000,
                UnlockText = "南の海辺に「港湾市」、西の川向こうに「川西町」の開発が始まりました！",
            },
            new Mission
            {
                Title = "STAGE 6  港湾市・川西町と大容量通信",
                Story = "南の海辺に工場が集まる港湾市、西の川向こうに川西町が誕生。映像監視（ITV）まで流すと 10Mbps の光回線ではすぐ足りなくなります。主要局に IP ルータを入れて迂回ルートを使い、幹線の両端に WDM を置いて光ファイバを大容量化しましょう。",
                Goals = new List<Goal>
                {
                    new Goal { Label = "港湾市の電化率", Value = CityElect(2), Target = 0.7, Fmt = Pct },
                    new Goal { Label = "ルート二重化率", Value = s => s.Stats.RedundantRatio, Target = 0.8, Fmt = Pct },
                    new Goal { Label = "ITV 映像を伝送中の設備", Value = s => s.Stats.ItvCount, Target = 3, Fmt = Num },
                },
                Reward = 50000,
                UnlockText = "東の「風見町」の開発が始まり、原子力発電所が解禁。最終ステージです。",
            },
            new Mission
            {
                Title = "STAGE 7  広域連系",
                Story = "東に風見町が生まれ、本店のあるグリッド市を4つの町が囲みました。4町を隣どうし光ファイバや無線で結んで「通信リング」にしておく方法もあります。そうすれば、どこか1か所が切れても反対回りで本店まで届きます。5つの街を1つの強靭な広域系統で結び、停電の少ない地域をつくれば物語は完結です。",
                Goals = new List<Goal>
                {
                    new Goal { Label = "全都市の電化率（最も低い都市）", Value = AllCitiesElect, Target = 0.9, Fmt = Pct },
                    new Goal { Label = "お客さまに届けた電力（瞬時）", Value = s => s.Stats.Served, Target = 200, Growth = true, Fmt = Mw },
                    new Goal { Label = "停電時間/戸（直近7日）", Value = SaidiMinutes, Target = 60, Lower = true, Fmt = v => $"{Js.ToJsString(Js.Round(v))}分" },
                    new Goal { Label = "保護された送電区間", Value = s => s.Stats.RelayRatio, Target = 1, Fmt = Pct },
                },
                Reward = 100000,
                UnlockText = "ストーリークリア！タイトル画面から「フリーモード」と「エンドレス」が遊べるようになりました。",
            },
        };

        public static bool MissionDone(GameState s, Mission m) => m.Goals.TrueForAll(g => GoalDone(s, g));

        public static bool GoalDone(GameState s, Goal g)
        {
            double v = g.Value(s);
            return g.Lower ? v <= g.Target + 1e-9 : v >= g.Target - 1e-9;
        }

        /// <summary>
        /// 好景気で街の成長が早まる倍率。
        /// 街の成長を待つ目標だけが残っているとき（ほかの目標はすべて達成）に、プレイヤーが待ちぼうけにならないよう成長を早める
        /// </summary>
        public const double BOOM_MUL = 2.6;

        public static bool StoryBoom(GameState s)
        {
            if (s.Mode != GameMode.Career) return false;
            if (s.Stage < 0 || s.Stage >= MISSIONS.Count) return false;
            var m = MISSIONS[s.Stage];
            if (!m.Goals.Exists(g => g.Growth)) return false;
            return m.Goals.TrueForAll(g => g.Growth || GoalDone(s, g)) && m.Goals.Exists(g => g.Growth && !GoalDone(s, g));
        }

        public static Mission? CheckMissions(GameState s)
        {
            if (s.Mode != GameMode.Career) return null;
            if (s.Stage >= MISSIONS.Count) return null;
            var m = MISSIONS[s.Stage];
            if (!MissionDone(s, m)) return null;
            s.Stage++;
            s.StageSince = s.Hour;
            s.Money += m.Reward;
            if (s.Stage >= MISSIONS.Count) Records.SetStoryCleared();
            s.AddLog($"🎉 {m.Title} 達成！ 報奨金 +{Js.Locale(m.Reward)}万円。{m.UnlockText}", LogLevel.Good);
            return m;
        }
    }
}
