// 本店: ゲーム開始時から置かれている監視・指令の拠点（TS 版 src/sim/hq.ts）
using System;

namespace GridCity.Sim
{
    public static class Hq
    {
        /// <summary>監視の起点になる設備（本店・給電指令所）</summary>
        public static bool IsControlCenter(Facility f) => f.Kind == FacilityKind.Control || f.Kind == FacilityKind.Hq;

        public static Facility? HqOf(GameState s)
        {
            foreach (var f in s.Facilities.Values) if (f.Kind == FacilityKind.Hq) return f;
            return null;
        }

        static bool FreeSpot(GameState s, int x, int z, int w, int h)
        {
            for (int dz = -1; dz <= h; dz++)
                for (int dx = -1; dx <= w; dx++)
                {
                    var t = s.TileAt(x + dx, z + dz);
                    if (t == null) return false;
                    bool inside = dx >= 0 && dz >= 0 && dx < w && dz < h;
                    // 本体は草地・森のみ。周囲1マスにも建物・設備がない（電柱を立てる余地を残す）
                    if (inside && t.T != Terrain.Grass && t.T != Terrain.Forest) return false;
                    if (t.Bld >= 0 || t.Fac >= 0) return false;
                }
            return true;
        }

        /// <summary>
        /// 本店がなければ、最初の都市の西側の空き地に置く（新規ゲーム・古いセーブの両方）。
        /// シナリオには置かない（シナリオ固有の指令所で完結しているため）。
        /// </summary>
        public static Facility? EnsureHq(GameState s)
        {
            if (s.Mode == GameMode.Scenario) return null;
            var have = HqOf(s);
            if (have != null) return have;
            if (s.Cities.Count == 0) return null;
            var city = s.Cities[0];
            var def = Config.FACILITIES[FacilityKind.Hq];
            // 市街地の少し外側（開発半径の外寄り）を優先して探す
            double tx = city.X - Math.Max(7, Math.Min(10, Js.Round(city.R) + 2));
            double tz = city.Z;
            bool found = false;
            int bx = 0, bz = 0;
            double bd = 0;
            for (int z = 1; z < s.Size - def.H - 1; z++)
                for (int x = 1; x < s.Size - def.W - 1; x++)
                {
                    double d = Js.Hypot(x - tx, z - tz);
                    if (found && d >= bd) continue;
                    if (FreeSpot(s, x, z, def.W, def.H)) { found = true; bx = x; bz = z; bd = d; }
                }
            if (!found) return null;
            var f = StateFn.NewFacility(s, FacilityKind.Hq, bx, bz);
            f.Generator = true;
            s.Facilities.Set(f.Id, f);
            for (int dz = 0; dz < def.H; dz++)
                for (int dx = 0; dx < def.W; dx++)
                {
                    var t = s.TileAt(bx + dx, bz + dz)!;
                    t.Fac = f.Id;
                    if (t.T == Terrain.Forest) t.T = Terrain.Grass;
                }
            s.Dirty = true;
            return f;
        }
    }
}
