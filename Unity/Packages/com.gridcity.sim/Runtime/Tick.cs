// 1時間ごとの進行（TS 版 src/sim/tick.ts）
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    public struct StoryAdvance
    {
        public Mission? Completed;
        public StageRating? Rating;
        public bool BestRating;
    }

    public sealed class TickResult
    {
        public Mission? Completed;
        /// <summary>達成したステージの評価</summary>
        public StageRating? Rating;
        /// <summary>自己ベスト更新か</summary>
        public bool BestRating;
        public bool NewDay;
        /// <summary>エンドレスモードが終了した</summary>
        public bool EndlessOver;
        public ScenarioOutcome? Scenario;
    }

    public static class TickFn
    {
        /// <summary>日の変わり目の自動セーブ（Unity 側で設定する）。null なら保存しない</summary>
        public static Action<GameState>? AutoSave;

        static double Tariff(Building b) => Config.Tariff(b.Zone);

        /// <summary>状態を最新化（建設直後などに呼ぶ。時間は進めない）</summary>
        public static void Refresh(GameState s)
        {
            Comm.ComputeComm(s);
            var r = Power.ComputePower(s, Tariff);
            Comm.UpdateCommPower(s, false);
            Comm.ComputeComm(s);
            ApplyStats(s, r);
        }

        static void ApplyStats(GameState s, PowerResult r)
        {
            var st = s.Stats;
            st.Demand = r.Demand;
            st.Served = r.Served;
            st.SupplyAvail = r.SupplyAvail;
            st.Generation = r.Generation;
            st.Buildings = s.Buildings.Count;
            st.CoveredBuildings = r.Covered;
            st.PoweredBuildings = r.Powered;
        }

        static void RollWeather(GameState s, Rng rng)
        {
            s.Wind = Math.Min(1, Math.Max(0.05, s.Wind + (rng.Next() - 0.5) * 0.25));
            var forced = s.Rules.ForceWeather;
            if (forced != null)
            {
                var fw = forced.Value;
                if (s.Weather != fw)
                {
                    s.Weather = fw;
                    s.WeatherHours = 6;
                    if (fw == Weather.Storm || fw == Weather.Typhoon)
                        s.AddLog($"{Config.WeatherLabel(fw)}になりました！設備事故に警戒してください。", LogLevel.Warn, LogCat.Power);
                }
                if (fw == Weather.Typhoon) s.Wind = 1;
                return;
            }
            if (--s.WeatherHours > 0) return;
            double r = rng.Next();
            Weather w;
            if (r < 0.45) w = Weather.Clear;
            else if (r < 0.7) w = Weather.Cloudy;
            else if (r < 0.87) w = Weather.Rain;
            else if (r < 0.96) w = Weather.Storm;
            else w = s.Stage >= 2 ? Weather.Typhoon : Weather.Storm;
            var prev = s.Weather;
            s.Weather = w;
            s.WeatherHours = w == Weather.Typhoon ? 18 + rng.Int(12) : w == Weather.Storm ? 3 + rng.Int(5) : 6 + rng.Int(18);
            if (w == Weather.Typhoon) s.Wind = 1;
            if (w != prev && (w == Weather.Storm || w == Weather.Typhoon))
                s.AddLog($"{Config.WeatherLabel(w)}が接近中！設備事故に警戒してください。", LogLevel.Warn, LogCat.Power);
        }

        public static double DailyUpkeep(GameState s)
        {
            double c = 0;
            foreach (var f in s.Facilities.Values)
            {
                var def = Config.FACILITIES[f.Kind];
                c += f.Monitored && def.UpkeepUnmanned != null ? def.UpkeepUnmanned.Value : def.Upkeep;
            }
            foreach (var f in s.Facilities.Values)
            {
                if (f.BatteryCap >= Config.BATTERY_UPGRADED) c += Config.UPGRADES[UpgradeId.Battery].Upkeep;
                if (f.Generator) c += Config.UPGRADES[UpgradeId.Generator].Upkeep;
                if (f.Itv) c += Config.UPGRADES[UpgradeId.Itv].Upkeep;
                if (f.Ip) c += Config.UPGRADES[UpgradeId.Ip].Upkeep;
                if (f.Wdm) c += Config.UPGRADES[UpgradeId.Wdm].Upkeep;
            }
            foreach (var l in s.Links.Values) c += Config.LineUpkeep(l.Type);
            return c;
        }

        /// <summary>ステージ達成判定。達成したら評価・記録し、次のステージの開始時点を保存する</summary>
        public static StoryAdvance AdvanceStory(GameState s)
        {
            var pre = s.Mode == GameMode.Career && s.Stage < Missions.MISSIONS.Count && Missions.MissionDone(s, Missions.MISSIONS[s.Stage])
                ? Rating.RateStage(s) : null;
            var completed = Missions.CheckMissions(s);
            if (completed == null) return new StoryAdvance();
            bool best = pre != null && Records.SaveStageBest(pre);
            s.StageRec = Rating.NewStageRec(s);
            // 次のステージをやり直せるように開始時点を保存
            if (s.Stage < Missions.MISSIONS.Count) Records.SaveStageSnapshot(s.Stage, s);
            return new StoryAdvance { Completed = completed, Rating = pre, BestRating = best };
        }

        static void PushCap(List<double> arr, double v, int cap)
        {
            arr.Add(v);
            if (arr.Count > cap) arr.RemoveAt(0);
        }

        /// <summary>1時間進める</summary>
        public static TickResult Tick(GameState s)
        {
            var rng = new Rng(s.Seed);
            s.Hour++;
            RollWeather(s, rng);
            Faults.ProgressRepairs(s);
            Faults.RollFaults(s, rng);
            Events.EventsTick(s, rng);
            Repair.RepairTick(s, rng);
            // 地震（キャリア後半・ルール有効時）
            if (Faults.FaultsEnabled(s) && (s.Mode == GameMode.Scenario ? s.Rules.Quakes : s.IsOpenWorld || s.Stage >= 4) && rng.Chance(1.0 / (24 * 12)))
                Faults.Earthquake(s, rng);
            Comm.ComputeComm(s);
            var r = Power.ComputePower(s, Tariff);
            Comm.UpdateCommPower(s, true);
            Comm.ComputeComm(s);
            ApplyStats(s, r);
            Alarms.ScanAlarms(s);
            var st = s.Stats;

            // 変電所過負荷
            foreach (var f in s.Facilities.Values)
            {
                if (f.Overload)
                {
                    f.OverloadHours++;
                    if (f.OverloadHours == 3) s.AddLog($"🔥 {Config.FACILITIES[f.Kind].Short}#{f.Id}が過負荷です！変電所の増設を。", LogLevel.Warn, LogCat.Power);
                }
                else f.OverloadHours = Math.Max(0, f.OverloadHours - 1);
            }
            if (r.ShortageIslands > 0 && s.Hour % 6 == 0) s.AddLog("📉 供給力不足のため輪番停電を実施中。発電所を増設してください。", LogLevel.Warn, LogCat.Power);

            // 停電統計
            int outNow = 0;
            foreach (var b in s.Buildings.Values)
            {
                if (b.Powered) b.OutStreak = 0;
                else if (b.EverPowered)
                {
                    b.OutStreak++;
                    b.OutToday++;
                    outNow++;
                }
            }

            s.Money += r.Revenue - r.FuelCost;
            st.IncomeToday += r.Revenue;
            st.CostToday += r.FuelCost;
            st.PeakServed = Math.Max(st.PeakServed, r.Served);

            st.DemandHistory.Add(r.Demand);
            st.ServedHistory.Add(r.Served);
            st.SupplyHistory.Add(r.SupplyAvail);
            foreach (var h in new[] { st.DemandHistory, st.ServedHistory, st.SupplyHistory }) if (h.Count > 48) h.RemoveAt(0);

            // 顧客満足度
            double elect = st.Buildings != 0 ? (double)r.Powered / st.Buildings : 0;
            double outRatio = st.Buildings != 0 ? (double)outNow / st.Buildings : 0;
            double targetSat = 100 * (0.25 + 0.75 * elect) * (1 - outRatio * 0.8);
            st.Satisfaction += (targetSat - st.Satisfaction) * 0.08;

            // 通信の時間稼働率
            st.MonitoredAcc += st.MonitoredRatio;
            st.PhoneAcc += st.PhoneRatio;
            st.AccHours++;

            // 日次処理
            int today = s.Hour / 24;
            bool newDay = s.Hour % 24 == 0;
            if (newDay)
            {
                double upkeep = DailyUpkeep(s);
                s.Money -= upkeep;
                st.CostToday += upkeep;
                PushCap(st.DailyIncome, st.IncomeToday, 14);
                PushCap(st.DailyCost, st.CostToday, 14);
                PushCap(st.DailyMonitored, st.AccHours != 0 ? st.MonitoredAcc / st.AccHours : 0, 14);
                PushCap(st.DailyPhone, st.AccHours != 0 ? st.PhoneAcc / st.AccHours : 0, 14);
                st.MonitoredAcc = 0;
                st.PhoneAcc = 0;
                st.AccHours = 0;
                st.IncomeYesterday = st.IncomeToday;
                st.CostYesterday = st.CostToday;
                st.IncomeToday = 0;
                st.CostToday = 0;
                double outH = 0;
                double cust = 0;
                foreach (var b in s.Buildings.Values)
                {
                    if (b.EverPowered)
                    {
                        outH += b.OutToday;
                        cust++;
                    }
                }
                PushCap(st.OutageHistory, outH, 7);
                PushCap(st.CustomerHistory, cust, 7);
                if (s.Mode != GameMode.Scenario || s.Rules.Growth) CityGrowth.GrowCity(s, rng);
                s.AddLog($"📅 {today + 1}日目。昨日の収支 {Js.Locale(Js.Round(st.IncomeYesterday - st.CostYesterday))}万円", LogLevel.Info, LogCat.City);
                if (s.Money < Config.BANKRUPT_LIMIT && s.Mode != GameMode.Scenario && !s.GameOver)
                {
                    s.GameOver = true;
                    s.AddLog("💸 資金が底をつきました。経営破綻です…", LogLevel.Bad);
                }
            }
            if (s.Mode == GameMode.Free) FreeMode.FreeTick(s, rng, r.Served, r.Demand, outNow, newDay);
            bool endlessOver = Endless.EndlessTick(s, rng, outNow, newDay);
            Rating.RateTick(s, r.Served, r.Generation, s.Mode == GameMode.Career ? r.FuelCost + DailyUpkeep(s) / 24 : 0, outNow);
            var adv = AdvanceStory(s);
            var scenario = Scenarios.ScenarioTick(s, rng, new ScenarioCtx { Shortage = r.ShortageIslands > 0 });
            s.Seed = (int)Math.Floor(rng.Next() * 2147483648.0);
            if (newDay) AutoSave?.Invoke(s);
            return new TickResult
            {
                Completed = adv.Completed, Rating = adv.Rating, BestRating = adv.BestRating,
                NewDay = newDay, EndlessOver = endlessOver, Scenario = scenario,
            };
        }
    }
}
