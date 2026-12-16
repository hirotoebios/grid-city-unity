// フリーモード（エンドコンテンツ）: 需要が伸び続ける広域系統でスコアを稼ぐ（TS 版 src/sim/free.ts）
using System;

namespace GridCity.Sim
{
    public static class FreeMode
    {
        public const int FREE_STAGE = 7;
        public const double FREE_MONEY = 60000;

        /// <summary>スコア倍率: 通信網・保護の品質が高いほど上がる</summary>
        public static double ScoreMultiplier(GameState s)
        {
            var st = s.Stats;
            double itv = Math.Min(1, st.ItvCount / 6.0);
            return 1 + 0.5 * st.RedundantRatio + 0.5 * st.RelayRatio + 0.25 * st.TtRatio + 0.25 * itv;
        }

        /// <summary>1時間ごとのスコア計算と難易度上昇</summary>
        public static void FreeTick(GameState s, Rng rng, double served, double demand, int outNow, bool newDay)
        {
            var fr = s.Free;
            if (fr == null || fr.Ended) return;
            double rel = demand > 0 ? Math.Min(1, served / demand) : 1;
            fr.Mult = ScoreMultiplier(s);
            double gain = Math.Max(0, served * rel * rel * fr.Mult - outNow * 0.15);
            fr.LastGain = gain;
            fr.Score += gain;
            if (newDay)
            {
                int day = (int)Math.Floor((s.Hour - fr.Start) / 24.0);
                s.DemandScale = Js.Round((1 + day * 0.07 + Math.Max(0, day - 10) * 0.03) * 100) / 100;
                if (day % 5 == 0 && day > 0)
                    s.AddLog($"📈 {day}日経過。需要倍率 ×{Js.ToFixed(s.DemandScale, 2)}。事故の発生も増えています。", LogLevel.Warn, LogCat.Info);
            }
            if (s.GameOver) EndFree(s, "資金が底をつきました");
        }

        public static int EndFree(GameState s, string reason)
        {
            var fr = s.Free;
            if (fr == null || fr.Ended) return 0;
            fr.Ended = true;
            s.GameOver = true;
            int rank = Records.RecordScore(new ScoreEntry
            {
                Score = Js.Round(fr.Score),
                Days = (int)Math.Floor((s.Hour - fr.Start) / 24.0),
                Peak = Js.Round(s.Stats.PeakServed),
                Scale = s.DemandScale,
                Date = Records.Today(),
            });
            s.AddLog($"🏁 フリーモード終了（{reason}）。最終スコア {Js.Locale(Js.Round(fr.Score))}{(rank != 0 ? $"・ランキング{rank}位" : "")}", LogLevel.Good, LogCat.Info);
            return rank;
        }

        /// <summary>フリーモードの初期状態: 全設備解禁・広域マップ</summary>
        public static GameState CreateFreeGame(int seed)
        {
            var s = MapGen.GenerateRegion(seed, true);
            s.Mode = GameMode.Free;
            s.Stage = FREE_STAGE;
            s.Money = FREE_MONEY;
            s.Free = new FreeState { Score = 0, Start = s.Hour, LastGain = 0, Mult = 1, Ended = false };
            s.AddLog("♾️ フリーモード開始！ 需要は日ごとに伸び、山辺町は3日目・港湾市は6日目・川西町は10日目・風見町は14日目から開発が始まります。", LogLevel.Good, LogCat.Info);
            return s;
        }
    }
}
