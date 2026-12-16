// TS 版 tools/golden/recorder.ts の snapshot() と同じ形の状態ダンプを作る。
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace GridCity.Sim.Tests
{
    public static class GoldenSnapshot
    {
        static JsonArray Arr(params JsonNode?[] xs) => new JsonArray(xs);
        static JsonArray Nums(System.Collections.Generic.IEnumerable<double> xs) => new JsonArray(xs.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
        static JsonNode? N(int? v) => v == null ? null : JsonValue.Create(v.Value);
        static string Lower(object e) => e.ToString()!.ToLowerInvariant();

        static string ZoneId(Zone z) => z.ToString();
        static string LinkTypeId(LinkType t) => Lower(t);
        static string AlarmKindId(AlarmKind k) => Lower(k);
        static JsonNode? ViaId(AlarmVia v) => v == AlarmVia.None ? null : JsonValue.Create(Lower(v));
        static string TargetId(AlarmTarget t) => t == AlarmTarget.Facility ? "f" : t == AlarmTarget.Link ? "l" : "r";

        public static JsonObject Take(GameState s)
        {
            var st = s.Stats;
            var o = new JsonObject
            {
                ["hour"] = s.Hour, ["money"] = s.Money, ["stage"] = s.Stage, ["weather"] = Config.WeatherId(s.Weather),
                ["weatherHours"] = s.WeatherHours, ["wind"] = s.Wind, ["seed"] = s.Seed, ["nextId"] = s.NextId, ["gameOver"] = s.GameOver,
                ["devRadius"] = s.DevRadius, ["demandScale"] = s.DemandScale,
                ["stats"] = new JsonObject
                {
                    ["demand"] = st.Demand, ["served"] = st.Served, ["supplyAvail"] = st.SupplyAvail, ["generation"] = st.Generation,
                    ["buildings"] = st.Buildings, ["coveredBuildings"] = st.CoveredBuildings, ["poweredBuildings"] = st.PoweredBuildings,
                    ["incomeToday"] = st.IncomeToday, ["costToday"] = st.CostToday, ["incomeYesterday"] = st.IncomeYesterday,
                    ["costYesterday"] = st.CostYesterday, ["peakServed"] = st.PeakServed, ["satisfaction"] = st.Satisfaction,
                    ["monitoredRatio"] = st.MonitoredRatio, ["redundantRatio"] = st.RedundantRatio, ["phoneRatio"] = st.PhoneRatio,
                    ["relayRatio"] = st.RelayRatio, ["ttRatio"] = st.TtRatio, ["islandings"] = st.Islandings, ["humanErrors"] = st.HumanErrors,
                    ["itvCount"] = st.ItvCount, ["congested"] = st.Congested, ["hvTrips"] = st.HvTrips, ["ringOk"] = st.RingOk,
                    ["outageHistory"] = Nums(st.OutageHistory), ["customerHistory"] = Nums(st.CustomerHistory),
                    ["demandHistory"] = Nums(st.DemandHistory), ["servedHistory"] = Nums(st.ServedHistory), ["supplyHistory"] = Nums(st.SupplyHistory),
                    ["dailyIncome"] = Nums(st.DailyIncome), ["dailyCost"] = Nums(st.DailyCost), ["dailyMonitored"] = Nums(st.DailyMonitored),
                    ["dailyPhone"] = Nums(st.DailyPhone),
                },
            };
            o["facilities"] = new JsonArray(s.Facilities.Values.Select(f => (JsonNode?)Arr(
                f.Id, Config.KindId(f.Kind), f.X, f.Z, f.Fault, f.FaultCause, f.Trip, f.Lockout, f.Output, f.Avail, f.Overload, f.OverloadHours,
                f.Monitored, f.Redundant, f.Energized, f.Battery, f.BatteryCap, f.Generator, f.Itv, f.CommPowered, f.CommUp, f.CommFault,
                f.Phone, f.ItvOk, f.Ip, f.Wdm, f.Tt, N(f.TtSub))).ToArray());
            o["links"] = new JsonArray(s.Links.Values.Select(l => (JsonNode?)Arr(l.Id, l.A, l.B, LinkTypeId(l.Type), l.Fault)).ToArray());
            o["buildings"] = new JsonArray(s.Buildings.Values.Select(b => (JsonNode?)Arr(
                b.Id, b.X, b.Z, ZoneId(b.Zone), b.Level, b.Born, b.Demand, b.Powered, b.Covered, b.EverPowered, b.OutStreak, b.OutToday,
                b.Variant, b.City)).ToArray());
            o["cities"] = new JsonArray(s.Cities.Select(c => (JsonNode?)Arr(c.Name, c.X, c.Z, c.R, c.MaxR, c.Active)).ToArray());
            o["log"] = new JsonArray(s.Log.Select(e => (JsonNode?)Arr(e.Hour, e.Msg, Lower(e.Level), Lower(e.Cat))).ToArray());
            o["radioLinks"] = new JsonArray(s.RadioLinks.Select(r => (JsonNode?)Arr(r.a, r.b)).ToArray());
            o["lineProt"] = new JsonArray(s.LineProt.OrderBy(kv => kv.Key).Select(kv =>
                (JsonNode?)Arr(kv.Key, kv.Value == Protection.None ? null : JsonValue.Create(Lower(kv.Value)))).ToArray());
            o["alarms"] = new JsonArray((s.Alarms?.List ?? new System.Collections.Generic.List<Alarm>()).Select(a => (JsonNode?)Arr(
                a.Id, TargetId(a.Target), a.Tid, AlarmKindId(a.Kind), a.At, N(a.Detected), ViaId(a.Via), N(a.Cleared), a.Acked, a.Name, a.Cause)).ToArray());
            o["alarmNext"] = s.Alarms == null ? null : JsonValue.Create(s.Alarms.NextId);
            var ev = s.Events;
            o["events"] = ev == null ? null : Arr(
                ev.NextId,
                new JsonArray(ev.Trees.Select(t => (JsonNode?)Arr(t.Id, t.A, t.B, t.Name, t.At, t.Deadline, N(t.Until), t.Blocked, N(t.FailedAt))).ToArray()),
                ev.Cyber == null ? null : Arr(ev.Cyber.Id, ev.Cyber.At, ev.Cyber.Deadline, N(ev.Cyber.Until), N(ev.Cyber.FailedAt)),
                N(ev.CyberCooldown),
                ev.Repair == null ? null : Arr(ev.Repair.Id, ev.Repair.TargetIsFacility ? "f" : "l", ev.Repair.Tid, ev.Repair.Name, ev.Repair.At, ev.Repair.Contracted),
                N(ev.RepairCooldown), N(ev.RepairCount));
            var sb = new StringBuilder();
            for (int i = 0; i < s.Tiles.Length; i++)
            {
                var t = s.Tiles[i];
                if (i > 0) sb.Append(',');
                sb.Append(Config.TerrainCode(t.T)).Append(t.Zone == null ? "-" : t.Zone.Value.ToString()).Append(t.Bld).Append(':').Append(t.Fac);
            }
            o["tiles"] = sb.ToString();
            return o;
        }
    }
}
