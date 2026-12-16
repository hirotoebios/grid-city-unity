// 再現可能な乱数 (mulberry32)。TS 版 src/rng.ts と同じ数列を返す。
using System;
using System.Collections.Generic;

namespace GridCity.Sim
{
    public sealed class Rng
    {
        public int Seed;
        public Rng(int seed) { Seed = seed; }

        public double Next()
        {
            unchecked
            {
                int t = Seed = Seed + 0x6d2b79f5;
                t = (t ^ (int)((uint)t >> 15)) * (t | 1);
                t ^= t + (t ^ (int)((uint)t >> 7)) * (t | 61);
                return (uint)(t ^ (int)((uint)t >> 14)) / 4294967296.0;
            }
        }

        public int Int(int n) => (int)Math.Floor(Next() * n);
        public bool Chance(double p) => Next() < p;
        public T Pick<T>(IList<T> arr) => arr[Int(arr.Count)];

        /// <summary>JS の ToInt32（2^32 を法として丸める）。</summary>
        public static int ToInt32(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return 0;
            double t = Math.Truncate(v);
            double m = t % 4294967296.0;
            if (m < 0) m += 4294967296.0;
            return unchecked((int)(uint)m);
        }

        public static double Hash2(double a, double b)
        {
            unchecked
            {
                int ia = ToInt32(a) ^ (int)0x9e3779b9;
                int h = ia * (int)0x85ebca6b ^ ToInt32(b + 0x632be5ab) * (int)0xc2b2ae35;
                h ^= (int)((uint)h >> 13);
                h = h * 0x27d4eb2f;
                h ^= (int)((uint)h >> 16);
                return (uint)h / 4294967296.0;
            }
        }
    }
}
