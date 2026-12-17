// 記録（ストーリークリア・ステージのベスト・ランキング・やり直し用スナップショット）の保存先。
// TS 版では localStorage に書いていた。Unity 側では PlayerPrefs やファイル（Steam クラウド）に差し替える。
using System;
using System.Collections.Generic;
using System.Globalization;

namespace GridCity.Sim
{
    public interface ISimStorage
    {
        string? Get(string key);
        void Set(string key, string value);
        void Remove(string key);
    }

    /// <summary>メモリ上だけに持つ保存先（テスト・既定）</summary>
    public sealed class MemoryStorage : ISimStorage
    {
        readonly Dictionary<string, string> _d = new Dictionary<string, string>();
        public string? Get(string key) => _d.TryGetValue(key, out var v) ? v : null;
        public void Set(string key, string value) => _d[key] = value;
        public void Remove(string key) => _d.Remove(key);
    }

    public sealed class StageBest
    {
        public int Score;
        public int Stars;
        public string Date = "";
    }

    public sealed class ScoreEntry
    {
        public double Score;
        public int Days;
        public double Peak;
        public double Scale;
        public string Date = "";
    }

    public sealed class EndlessEntry
    {
        /// <summary>生き残った時間</summary>
        public int Hours;
        public int Disasters;
        public double Peak;
        public double Scale;
        public string Date = "";
    }

    public static class Records
    {
        /// <summary>保存先。null なら何も保存しない（TS 版のヘッドレス実行と同じ）</summary>
        public static ISimStorage? Storage;

        /// <summary>今日の日付（テストで固定できるように差し替え可能）</summary>
        public static Func<string> Today = () => DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        const string CLEAR_KEY = "power-grid-story-clear-v1";
        const string BEST_KEY = "power-grid-stage-best-v1-";
        const string FREE_BOARD_KEY = "power-grid-free-scores-v1";
        const string ENDLESS_BOARD_KEY = "power-grid-endless-scores-v1";
        static string SnapKey(int stage) => $"power-grid-stage-snap-v1-{stage}";

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static bool StoryCleared() => Storage?.Get(CLEAR_KEY) == "1";

        public static void SetStoryCleared(bool v = true)
        {
            if (Storage == null) return;
            if (v) Storage.Set(CLEAR_KEY, "1");
            else Storage.Remove(CLEAR_KEY);
        }

        // ---- ステージのベスト記録 ----

        public static StageBest? LoadStageBest(int stage)
        {
            var v = Storage?.Get(BEST_KEY + stage);
            if (v == null) return null;
            var p = v.Split(',');
            if (p.Length < 3) return null;
            return new StageBest { Score = int.Parse(p[0], Inv), Stars = int.Parse(p[1], Inv), Date = p[2] };
        }

        /// <summary>記録して自己ベスト更新なら true</summary>
        public static bool SaveStageBest(StageRating r)
        {
            var prev = LoadStageBest(r.Stage);
            if (prev != null && prev.Score >= r.Score) return false;
            Storage?.Set(BEST_KEY + r.Stage, $"{r.Score.ToString(Inv)},{r.Stars.ToString(Inv)},{Today()}");
            return true;
        }

        // ---- ステージ開始時のスナップショット（やり直し用） ----

        /// <summary>スナップショットを作る関数（セーブ形式が決まったら Unity 側で設定する）。null なら保存しない</summary>
        public static Func<GameState, string>? Serializer;

        public static void SaveStageSnapshot(int stage, GameState s)
        {
            if (Storage == null || Serializer == null) return;
            Storage.Set(SnapKey(stage), Serializer(s));
        }

        public static string? LoadStageSnapshot(int stage) => Storage?.Get(SnapKey(stage));

        // ---- ランキング（上位5件） ----

        public static List<ScoreEntry> LoadScores()
        {
            var o = new List<ScoreEntry>();
            var v = Storage?.Get(FREE_BOARD_KEY);
            if (string.IsNullOrEmpty(v)) return o;
            foreach (var line in v!.Split('\n'))
            {
                var p = line.Split(',');
                if (p.Length < 5) continue;
                o.Add(new ScoreEntry { Score = double.Parse(p[0], Inv), Days = int.Parse(p[1], Inv), Peak = double.Parse(p[2], Inv), Scale = double.Parse(p[3], Inv), Date = p[4] });
            }
            return o;
        }

        /// <summary>スコアを記録して順位（1始まり、圏外は 0）を返す</summary>
        public static int RecordScore(ScoreEntry e)
        {
            var list = LoadScores();
            list.Add(e);
            Js.StableSort(list, (a, b) => b.Score - a.Score);
            var top = list.GetRange(0, Math.Min(5, list.Count));
            var lines = top.ConvertAll(x => string.Join(",", x.Score.ToString("R", Inv), x.Days.ToString(Inv), x.Peak.ToString("R", Inv), x.Scale.ToString("R", Inv), x.Date));
            Storage?.Set(FREE_BOARD_KEY, string.Join("\n", lines));
            return top.IndexOf(e) + 1;
        }

        public static List<EndlessEntry> LoadEndlessScores()
        {
            var o = new List<EndlessEntry>();
            var v = Storage?.Get(ENDLESS_BOARD_KEY);
            if (string.IsNullOrEmpty(v)) return o;
            foreach (var line in v!.Split('\n'))
            {
                var p = line.Split(',');
                if (p.Length < 5) continue;
                o.Add(new EndlessEntry { Hours = int.Parse(p[0], Inv), Disasters = int.Parse(p[1], Inv), Peak = double.Parse(p[2], Inv), Scale = double.Parse(p[3], Inv), Date = p[4] });
            }
            return o;
        }

        /// <summary>記録して順位（1始まり、圏外は 0）を返す</summary>
        public static int RecordEndless(EndlessEntry e)
        {
            var list = LoadEndlessScores();
            list.Add(e);
            Js.StableSort(list, (a, b) => b.Hours - a.Hours != 0 ? b.Hours - a.Hours : b.Peak - a.Peak);
            var top = list.GetRange(0, Math.Min(5, list.Count));
            var lines = top.ConvertAll(x => string.Join(",", x.Hours.ToString(Inv), x.Disasters.ToString(Inv), x.Peak.ToString("R", Inv), x.Scale.ToString("R", Inv), x.Date));
            Storage?.Set(ENDLESS_BOARD_KEY, string.Join("\n", lines));
            return top.IndexOf(e) + 1;
        }
    }
}
