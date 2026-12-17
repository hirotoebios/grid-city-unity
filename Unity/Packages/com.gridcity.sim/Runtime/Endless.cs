// エンドレス（サバイバル）モード: 需要が伸び続け、災害が強まる中で何日停電させずに耐えられるか
// （TS 版 src/sim/endless.ts）
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    public enum DisasterKind { Typhoon, Quake, Storm, Heat }

    public sealed class EndlessState
    {
        public int Start;
        /// <summary>信頼度ゲージ 0〜100。0 でゲームオーバー</summary>
        public double Hp = 100;
        public bool Ended;
        /// <summary>発生した災害の数（= 災害の強さ）</summary>
        public int Level;
        /// <summary>次の災害の発生時刻と種類</summary>
        public int NextAt;
        public DisasterKind NextKind;
        public bool Warned;
        /// <summary>強制天候の終了時刻</summary>
        public int WeatherUntil;
        /// <summary>猛暑の終了時刻と需要倍率</summary>
        public int HeatUntil;
        public double HeatMul = 1;
        /// <summary>日ごとの需要倍率（猛暑を除く）</summary>
        public double BaseScale = 1;
        /// <summary>直近1時間のゲージ変化</summary>
        public double LastDelta;
        /// <summary>直近1時間の停電率</summary>
        public double OutRatio;
    }

    public static class Endless
    {
        public static string DisasterLabel(DisasterKind k) => k switch
        {
            DisasterKind.Typhoon => "🌀 台風",
            DisasterKind.Quake => "🌏 地震",
            DisasterKind.Storm => "⛈️ 雷雨",
            _ => "🥵 猛暑",
        };

        /// <summary>ゲージの増減: 停電率がこれを超えると減り始める</summary>
        public const double HP_SAFE_RATIO = 0.05;
        /// <summary>全戸停電1時間あたりの減少量</summary>
        public const double HP_DRAIN = 10;
        /// <summary>停電がほぼ無い時間の回復量</summary>
        public const double HP_REGEN = 1;
        /// <summary>最初の災害までの時間</summary>
        public const int FIRST_DISASTER = 72;
        const int WARN_HOURS = 12;

        public static string FmtSurvived(int hours) => $"{hours / 24}日{(hours % 24 != 0 ? $"{hours % 24}時間" : "")}";

        /// <summary>災害の間隔（時間）。回を追うごとに短くなる</summary>
        public static int DisasterInterval(int level) => Math.Max(36, 84 - level * 6);

        /// <summary>日ごとの需要倍率</summary>
        public static double EndlessDemandScale(int day) => Js.Round((1 + day * 0.08 + Math.Max(0, day - 8) * 0.04) * 100) / 100;

        static readonly DisasterKind[] KINDS = { DisasterKind.Typhoon, DisasterKind.Quake, DisasterKind.Storm, DisasterKind.Heat };

        static DisasterKind PickKind(Rng rng, DisasterKind? prev)
        {
            for (;;)
            {
                var k = rng.Pick(KINDS);
                if (k != prev) return k;
            }
        }

        public static GameState CreateEndlessGame(int seed)
        {
            var s = MapGen.GenerateRegion(seed, true);
            s.Mode = GameMode.Endless;
            s.Stage = FreeMode.FREE_STAGE;
            s.Money = FreeMode.FREE_MONEY;
            var rng = new Rng(seed ^ 0x5eed);
            s.Endless = new EndlessState
            {
                Start = s.Hour,
                Hp = 100,
                NextAt = s.Hour + FIRST_DISASTER,
                NextKind = PickKind(rng, null),
            };
            s.AddLog("🛡️ エンドレスモード開始！ 需要は日ごとに伸び、災害はだんだん強く・頻繁になります。停電を抑えて信頼度を守り抜きましょう。", LogLevel.Good, LogCat.Info);
            return s;
        }

        /// <summary>災害を起こす</summary>
        static void Strike(GameState s, Rng rng, DisasterKind kind)
        {
            var e = s.Endless!;
            int lv = e.Level;
            if (kind == DisasterKind.Typhoon)
            {
                int h = 10 + lv * 2;
                s.Rules.ForceWeather = Weather.Typhoon;
                e.WeatherUntil = s.Hour + h;
                s.AddLog($"🌀 台風が上陸！ 約{h}時間、暴風雨が続きます。", LogLevel.Bad, LogCat.Power);
            }
            else if (kind == DisasterKind.Storm)
            {
                int h = 8 + lv;
                s.Rules.ForceWeather = Weather.Storm;
                e.WeatherUntil = s.Hour + h;
                var hv = s.Links.ValueList().FindAll(l => l.Type == LinkType.Hv && l.Fault <= 0);
                int n = Math.Min(hv.Count, 1 + lv / 2);
                for (int i = 0; i < n; i++)
                {
                    int j = rng.Int(hv.Count);
                    Faults.FaultLink(s, hv[j], "落雷による地絡事故");
                    hv.RemoveAt(j);
                }
                s.AddLog($"⛈️ 激しい雷雨！ 送電線{n}か所に落雷しました。", LogLevel.Bad, LogCat.Power);
            }
            else if (kind == DisasterKind.Quake)
            {
                var cities = s.Cities.FindAll(c => c.Active);
                var c = cities.Count > 0 ? rng.Pick(cities) : null;
                int? x = c != null ? (int)Js.Round(c.X + (rng.Next() - 0.5) * 16) : (int?)null;
                int? z = c != null ? (int)Js.Round(c.Z + (rng.Next() - 0.5) * 16) : (int?)null;
                Faults.Earthquake(s, rng, x, z, Math.Min(16, 8 + lv));
            }
            else
            {
                e.HeatMul = Js.Round((1.12 + lv * 0.015) * 100) / 100;
                e.HeatUntil = s.Hour + 30;
                s.AddLog($"🥵 猛暑！ 冷房需要で需要が×{Js.ToFixed(e.HeatMul, 2)}に跳ね上がります（約30時間）。", LogLevel.Bad, LogCat.Power);
            }
            s.Dirty = true;
        }

        /// <summary>毎時の処理。終了したら true</summary>
        public static bool EndlessTick(GameState s, Rng rng, int outNow, bool newDay)
        {
            var e = s.Endless;
            if (s.Mode != GameMode.Endless || e == null || e.Ended) return false;
            int day = (int)Math.Floor((s.Hour - e.Start) / 24.0);

            // 需要の伸び（猛暑は上乗せ）
            if (newDay)
            {
                e.BaseScale = EndlessDemandScale(day);
                if (day % 5 == 0 && day > 0) s.AddLog($"📈 {day}日経過。需要倍率 ×{Js.ToFixed(e.BaseScale, 2)}。事故も増えています。", LogLevel.Warn, LogCat.Info);
            }
            double heat = s.Hour < e.HeatUntil ? e.HeatMul : 1;
            s.DemandScale = Js.Round(e.BaseScale * heat * 100) / 100;

            // 天候を元に戻す
            if (e.WeatherUntil != 0 && s.Hour >= e.WeatherUntil)
            {
                s.Rules.ForceWeather = null;
                e.WeatherUntil = 0;
                s.AddLog("🌤️ 荒天が収まりました。被害の復旧を急ぎましょう。", LogLevel.Good, LogCat.Power);
            }

            // 災害の予報と発生
            if (!e.Warned && s.Hour >= e.NextAt - WARN_HOURS)
            {
                e.Warned = true;
                s.AddLog($"📢 {WARN_HOURS}時間後に{DisasterLabel(e.NextKind)}の予報（災害レベル{e.Level + 1}）。備えましょう！", LogLevel.Warn, LogCat.Power);
            }
            if (s.Hour >= e.NextAt)
            {
                Strike(s, rng, e.NextKind);
                e.Level++;
                e.NextAt = s.Hour + DisasterInterval(e.Level);
                e.NextKind = PickKind(rng, e.NextKind);
                e.Warned = false;
            }

            // 信頼度ゲージ
            int cust = 0;
            foreach (var b in s.Buildings.Values) if (b.EverPowered) cust++;
            double ratio = cust != 0 ? (double)outNow / cust : 0;
            e.OutRatio = ratio;
            // 最初の災害までは体制づくりの期間として減り方を半分にする
            double grace = e.Level == 0 ? 0.5 : 1;
            double delta = ratio > HP_SAFE_RATIO ? -HP_DRAIN * ratio * grace : HP_REGEN;
            double before = e.Hp;
            e.Hp = Math.Max(0, Math.Min(100, e.Hp + delta));
            e.LastDelta = e.Hp - before;
            if (before >= 30 && e.Hp < 30) s.AddLog("⚠️ 信頼度が30を下回りました！ 停電をすぐに解消してください。", LogLevel.Bad, LogCat.Info);

            if (e.Hp <= 0)
            {
                EndEndless(s, "停電が続き、お客さまの信頼を失いました");
                return true;
            }
            if (s.GameOver)
            {
                EndEndless(s, "資金が底をつきました");
                return true;
            }
            return false;
        }

        /// <summary>終了して記録。順位を返す</summary>
        public static int EndEndless(GameState s, string reason)
        {
            var e = s.Endless;
            if (e == null || e.Ended) return 0;
            e.Ended = true;
            s.GameOver = true;
            s.Rules.ForceWeather = null;
            int hours = s.Hour - e.Start;
            int rank = Records.RecordEndless(new EndlessEntry
            {
                Hours = hours,
                Disasters = e.Level,
                Peak = Js.Round(s.Stats.PeakServed),
                Scale = s.DemandScale,
                Date = Records.Today(),
            });
            s.AddLog($"🏁 エンドレスモード終了（{reason}）。記録 {FmtSurvived(hours)}・災害{e.Level}回{(rank != 0 ? $"・ランキング{rank}位" : "")}", LogLevel.Good, LogCat.Info);
            return rank;
        }
    }
}
