// ストーリーのステージ評価（★1〜3・スコア）（TS 版 src/sim/rating.ts）
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    /// <summary>ステージ中の集計</summary>
    public sealed class StageRec
    {
        public int Stage;
        public int Hours;
        /// <summary>停電時間（需要家・時間）</summary>
        public double OutH;
        /// <summary>需要家数の時間積算</summary>
        public double CustH;
        /// <summary>供給電力量 (MWh)</summary>
        public double Energy;
        /// <summary>発電電力量 (MWh)</summary>
        public double Gen;
        /// <summary>CO2 排出量 (t)</summary>
        public double Co2;
        /// <summary>運用コスト（燃料費＋維持費）の積算（万円）</summary>
        public double OpCost;
    }

    public enum MetricKey { Days, Saidi, Cost, Co2 }

    public sealed class StageMetric
    {
        public MetricKey Key;
        public string Label = "";
        public double Value;
        public string Text = "";
        /// <summary>0〜25</summary>
        public int Points;
        /// <summary>満点の目安</summary>
        public string GoodText = "";
    }

    public sealed class StageRating
    {
        public int Stage;
        public int Score;
        public int Stars;
        public List<StageMetric> Metrics = new List<StageMetric>();
    }

    /// <summary>評価の目安 [満点, 0点]</summary>
    public sealed class Par
    {
        public double[] Days = new double[2];
        /// <summary>停電 分/戸/日</summary>
        public double[] Saidi = new double[2];
        /// <summary>万円 / MWh（燃料費・維持費 ÷ 供給電力量）</summary>
        public double[] Cost = new double[2];
        /// <summary>g-CO2 / kWh</summary>
        public double[] Co2 = new double[2];
    }

    public static class Rating
    {
        /// <summary>CO2 排出係数（t-CO2 / MWh）</summary>
        public static double Co2Factor(FacilityKind k) => k == FacilityKind.Gt ? 0.6 : k == FacilityKind.Lng ? 0.4 : 0;

        static Par P(double d0, double d1, double s0, double s1, double c0, double c1, double e0, double e1) => new Par
        {
            Days = new[] { d0, d1 }, Saidi = new[] { s0, s1 }, Cost = new[] { c0, c1 }, Co2 = new[] { e0, e1 },
        };

        /// <summary>ストーリーボット（GT火力のみ・最短手順）が★2 前後になるよう設定</summary>
        public static readonly Par[] STAGE_PAR =
        {
            P(1, 4, 5, 60, 1.8, 3.4, 350, 650),
            P(6, 12, 10, 90, 1.8, 3.4, 300, 620),
            P(2, 8, 10, 90, 1.6, 3.2, 300, 620),
            P(2, 8, 10, 90, 1.6, 3.2, 250, 600),
            P(3, 10, 10, 90, 1.5, 3.0, 250, 600),
            P(3, 10, 10, 90, 1.5, 3.0, 250, 600),
            P(7, 16, 5, 60, 1.4, 2.8, 200, 550),
        };

        public const int STAR_TWO = 55, STAR_THREE = 80;

        public static StageRec NewStageRec(GameState s) => new StageRec { Stage = s.Stage };

        /// <summary>毎時の集計（ストーリーのみ）</summary>
        public static void RateTick(GameState s, double served, double generation, double opCost, int outNow)
        {
            if (s.Mode != GameMode.Career || s.Stage >= STAGE_PAR.Length) return;
            if (s.StageRec == null || s.StageRec.Stage != s.Stage) s.StageRec = NewStageRec(s);
            var r = s.StageRec;
            r.Hours++;
            r.OutH += outNow;
            int cust = 0;
            foreach (var b in s.Buildings.Values) if (b.EverPowered) cust++;
            r.CustH += cust;
            r.Energy += served;
            r.OpCost += opCost;
            r.Gen += generation;
            foreach (var f in s.Facilities.Values)
            {
                double k = Co2Factor(f.Kind);
                if (k != 0 && f.Output > 0) r.Co2 += f.Output * k;
            }
        }

        static double Lin(double v, double good, double bad) => Math.Max(0, Math.Min(1, (bad - v) / (bad - good)));

        /// <summary>ステージ達成時（報奨金を受け取る前）に評価する</summary>
        public static StageRating? RateStage(GameState s)
        {
            var r = s.StageRec;
            if (r == null || r.Stage != s.Stage) return null;
            if (s.Stage < 0 || s.Stage >= STAGE_PAR.Length) return null;
            var par = STAGE_PAR[s.Stage];
            double hours = Math.Max(1, r.Hours);
            double days = hours / 24;
            double avgCust = r.CustH / hours;
            double saidi = avgCust > 0 ? ((r.OutH / avgCust) * 60) / Math.Max(1, days) : 0;
            double cost = r.Energy > 0 ? r.OpCost / r.Energy : par.Cost[1];
            double co2 = r.Gen > 0 ? (r.Co2 / r.Gen) * 1000 : 0;
            StageMetric M(MetricKey key, string label, double value, string text, double[] p, string goodText) => new StageMetric
            {
                Key = key, Label = label, Value = value, Text = text,
                Points = (int)Js.Round(25 * Lin(value, p[0], p[1])),
                GoodText = goodText,
            };
            string J(double v) => Js.ToJsString(v);
            var metrics = new List<StageMetric>
            {
                M(MetricKey.Days, "⏱️ クリア日数", days, $"{Js.ToFixed(days, 1)}日", par.Days, $"{J(par.Days[0])}日以内"),
                M(MetricKey.Saidi, "💡 停電時間", saidi, $"{Js.ToFixed(saidi, 0)}分/戸・日", par.Saidi, $"{J(par.Saidi[0])}分以下"),
                M(MetricKey.Cost, "💴 運用コスト", cost, $"{Js.ToFixed(cost, 1)}万円/MWh", par.Cost, $"{J(par.Cost[0])}万円以下"),
                M(MetricKey.Co2, "🌱 CO2", co2, $"{Js.ToFixed(co2, 0)}g/kWh", par.Co2, $"{J(par.Co2[0])}g以下"),
            };
            // まだ電気を送っていない間は、コストと CO2 を判定しない
            if (r.Energy <= 0)
                foreach (var x in metrics)
                    if (x.Key == MetricKey.Cost || x.Key == MetricKey.Co2)
                    {
                        x.Text = "—";
                        x.Points = 0;
                    }
            int score = 0;
            foreach (var x in metrics) score += x.Points;
            int stars = score >= STAR_THREE ? 3 : score >= STAR_TWO ? 2 : 1;
            return new StageRating { Stage = s.Stage, Score = score, Stars = stars, Metrics = metrics };
        }

        public static string StarText(int n) => new string('★', n) + new string('☆', Math.Max(0, 3 - n));
    }
}
