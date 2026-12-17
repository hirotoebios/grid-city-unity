// three.js 版（TypeScript）と同じ結果を出すための、JavaScript の数値処理の再現。
// シミュレーションは TS 版とビット単位で一致させる（ゴールデンデータで検証）ので、
// Math.round・Math.hypot・toFixed・toLocaleString などは JS と同じ規則で計算する。
using System;
using System.Collections.Generic;
using System.Globalization;

namespace GridCity.Sim
{
    public static class Js
    {
        /// <summary>JS の Math.round（.5 は +∞ 方向へ）。</summary>
        public static double Round(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return x;
            double r = Math.Floor(x);
            if (x - r >= 0.5) r += 1;
            return r;
        }

        public static int RoundInt(double x) => (int)Round(x);
        public static int FloorInt(double x) => (int)Math.Floor(x);
        public static int CeilInt(double x) => (int)Math.Ceiling(x);

        /// <summary>V8 の Math.hypot（最大値で正規化し、Kahan 加算）。</summary>
        public static double Hypot(double a, double b)
        {
            if (double.IsInfinity(a) || double.IsInfinity(b)) return double.PositiveInfinity;
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            double aa = Math.Abs(a), ab = Math.Abs(b);
            double max = aa > ab ? aa : ab;
            if (max == 0) return 0;
            double sum = 0, comp = 0;
            {
                double n = aa / max;
                double summand = n * n - comp;
                double pre = sum + summand;
                comp = (pre - sum) - summand;
                sum = pre;
            }
            {
                double n = ab / max;
                double summand = n * n - comp;
                double pre = sum + summand;
                comp = (pre - sum) - summand;
                sum = pre;
            }
            return Math.Sqrt(sum) * max;
        }

        /// <summary>JS の Math.imul。</summary>
        public static int Imul(int a, int b) => unchecked(a * b);

        /// <summary>JS の Number.prototype.toFixed。</summary>
        public static string ToFixed(double x, int digits)
        {
            if (double.IsNaN(x)) return "NaN";
            if (Math.Abs(x) >= 1e21) return ToJsString(x);
            string s = x.ToString("F" + digits, CultureInfo.InvariantCulture);
            // JS は -0.0 を "0.0" と書く。丸めて 0 になった負の数は "-0.0"
            if (x == 0) s = s.TrimStart('-');
            return s;
        }

        /// <summary>JS の toLocaleString()（3桁区切り、小数は最大3桁）。</summary>
        public static string Locale(double x)
        {
            if (double.IsNaN(x)) return "NaN";
            double r = Math.Round(x, 3, MidpointRounding.AwayFromZero);
            string s = r.ToString("#,0.###", CultureInfo.InvariantCulture);
            if (s == "-0") s = "0";
            return s;
        }

        /// <summary>JS の Number → 文字列（テンプレート文字列に埋め込んだときの表記）。</summary>
        public static string ToJsString(double x)
        {
            if (double.IsNaN(x)) return "NaN";
            if (double.IsPositiveInfinity(x)) return "Infinity";
            if (double.IsNegativeInfinity(x)) return "-Infinity";
            if (x == 0) return "0";
            if (x == Math.Floor(x) && Math.Abs(x) < 1e21) return ((decimal)x).ToString(CultureInfo.InvariantCulture);
            string r = x.ToString("R", CultureInfo.InvariantCulture);
            if (r.Contains("E"))
            {
                // 1E-07 → 1e-7
                int e = r.IndexOf('E');
                string mant = r.Substring(0, e);
                int exp = int.Parse(r.Substring(e + 1), CultureInfo.InvariantCulture);
                if (exp >= -6 && exp < 21)
                {
                    decimal d = decimal.Parse(r, NumberStyles.Float, CultureInfo.InvariantCulture);
                    return d.ToString(CultureInfo.InvariantCulture);
                }
                return mant + "e" + (exp > 0 ? "+" : "-") + Math.Abs(exp).ToString(CultureInfo.InvariantCulture);
            }
            return r;
        }

        /// <summary>String.prototype.padStart(2, '0') 相当。</summary>
        public static string Pad2(int v) => v.ToString(CultureInfo.InvariantCulture).PadLeft(2, '0');

        /// <summary>JS の Array.prototype.sort と同じ安定ソート（比較関数は数値を返す）。</summary>
        public static void StableSort<T>(List<T> list, Func<T, T, double> cmp)
        {
            if (list.Count < 2) return;
            var arr = list.ToArray();
            var tmp = new T[arr.Length];
            MergeSort(arr, tmp, 0, arr.Length, cmp);
            for (int i = 0; i < arr.Length; i++) list[i] = arr[i];
        }

        public static List<T> Sorted<T>(IEnumerable<T> src, Func<T, T, double> cmp)
        {
            var l = new List<T>(src);
            StableSort(l, cmp);
            return l;
        }

        static void MergeSort<T>(T[] a, T[] tmp, int lo, int hi, Func<T, T, double> cmp)
        {
            if (hi - lo < 2) return;
            int mid = (lo + hi) / 2;
            MergeSort(a, tmp, lo, mid, cmp);
            MergeSort(a, tmp, mid, hi, cmp);
            int i = lo, j = mid, k = lo;
            while (i < mid && j < hi)
            {
                // JS: 比較結果が > 0 のときだけ順序を入れ替える（NaN は 0 扱い）
                double c = cmp(a[j], a[i]);
                if (c < 0) tmp[k++] = a[j++];
                else tmp[k++] = a[i++];
            }
            while (i < mid) tmp[k++] = a[i++];
            while (j < hi) tmp[k++] = a[j++];
            for (int x = lo; x < hi; x++) a[x] = tmp[x];
        }
    }
}
