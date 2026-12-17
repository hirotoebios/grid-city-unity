// チャレンジシナリオ（TS 版 src/sim/scenarios.ts）
// M1 ではストーリー・フリー・エンドレスの移植を優先し、シナリオ本体は M3 で移植する。
namespace GridCity.Sim
{
    public sealed class ScenarioOutcome
    {
        public bool Success;
        public string Reason = "";
        public double Score;
    }

    public struct ScenarioCtx
    {
        public bool Shortage;
    }

    public static class Scenarios
    {
        public static ScenarioOutcome? ScenarioTick(GameState s, Rng rng, ScenarioCtx ctx)
        {
            var sc = s.Scenario;
            if (s.Mode != GameMode.Scenario || sc == null || sc.Done) return null;
            throw new System.NotImplementedException("チャレンジシナリオは未移植です（M3 で移植予定）");
        }
    }
}
