// M1 の動作確認用プレビュー（仮の見た目）。
// GridCity.Sim を Unity 上で動かし、地図・建物・設備・電線を簡易な箱で表示する。
// 本番の見た目・UI（UI Toolkit, Cinemachine, 本格モデル）は M2 で作り直す。
#nullable enable
using System.Collections.Generic;
using GridCity.Sim;
using UnityEngine;
using UnityEngine.Rendering;
using Terrain = GridCity.Sim.Terrain;

namespace GridCity.Preview
{
    public sealed class SimPreview : MonoBehaviour
    {
        public int seed = 20261212;
        /// <summary>1秒あたりに進めるゲーム内の時間</summary>
        public float hoursPerSecond = 1f;

        GameState _s = null!;
        Texture2D _tex = null!;
        Material _terrainMat = null!, _boxMat = null!, _lineMat = null!;
        readonly Dictionary<int, GameObject> _bld = new Dictionary<int, GameObject>();
        readonly Dictionary<int, GameObject> _fac = new Dictionary<int, GameObject>();
        readonly Dictionary<int, LineRenderer> _links = new Dictionary<int, LineRenderer>();
        MaterialPropertyBlock _mpb = null!;
        float _acc;
        bool _paused;
        FacilityKind? _tool;
        int? _lastPlaced;
        string _msg = "";
        float _tickMs;
        Light? _sun;

        // カメラ
        Vector3 _focus;
        float _yaw = 30, _pitch = 50, _dist = 60;

        readonly FacilityKind[] _tools =
        {
            FacilityKind.Gt, FacilityKind.Hydro, FacilityKind.Tower, FacilityKind.Substation, FacilityKind.Pole,
            FacilityKind.Solar, FacilityKind.Wind, FacilityKind.Lng, FacilityKind.Control, FacilityKind.Office,
        };

        void Start()
        {
            _s = MapGen.GenerateRegion(seed);
            _s.Mode = GameMode.Career;
            TickFn.Refresh(_s);
            _mpb = new MaterialPropertyBlock();
            _terrainMat = NewMat();
            _boxMat = NewMat();
            _boxMat.enableInstancing = true;
            _lineMat = NewMat();
            BuildTerrain();
            var hq = FindHq();
            _focus = hq != null ? new Vector3(hq.X, 0, hq.Z) : new Vector3(_s.Size / 2f, 0, _s.Size / 2f);
            SyncAll();
            _sun = RenderSettings.sun;
            if (_sun == null)
                foreach (var l in Light.GetLights(LightType.Directional, 0)) { _sun = l; break; }
        }

        static Material NewMat()
        {
            // 今のレンダーパイプラインの標準シェーダを使う（URP なら URP/Lit、未設定なら Standard）。
            // URP が未設定のまま URP/Lit を使うとマゼンタ（ピンク）一色になる。
            var rp = GraphicsSettings.currentRenderPipeline;
            var sh = rp != null && rp.defaultShader != null ? rp.defaultShader : Shader.Find("Standard");
            return new Material(sh);
        }

        static void SetColor(Material m, Color c)
        {
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            m.color = c;
        }

        Facility? FindHq()
        {
            foreach (var f in _s.Facilities.Values) if (f.Kind == FacilityKind.Hq) return f;
            return null;
        }

        // ---- 地形 ----

        static Color TerrainColor(Tile t)
        {
            switch (t.T)
            {
                case Terrain.Water: return new Color(0.25f, 0.55f, 0.85f);
                case Terrain.Road: return new Color(0.55f, 0.55f, 0.58f);
                case Terrain.Forest: return new Color(0.18f, 0.45f, 0.22f);
                case Terrain.Mountain: return new Color(0.5f, 0.42f, 0.33f);
            }
            if (t.Zone == Zone.R) return new Color(0.55f, 0.78f, 0.45f);
            if (t.Zone == Zone.C) return new Color(0.5f, 0.7f, 0.75f);
            if (t.Zone == Zone.I) return new Color(0.75f, 0.7f, 0.5f);
            return new Color(0.45f, 0.72f, 0.38f);
        }

        void BuildTerrain()
        {
            int n = _s.Size;
            _tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            PaintTerrain();
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "Terrain";
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.Euler(90, 0, 0);
            go.transform.position = new Vector3(n / 2f, 0, n / 2f);
            go.transform.localScale = new Vector3(n, n, 1);
            _terrainMat.mainTexture = _tex;
            if (_terrainMat.HasProperty("_BaseMap")) _terrainMat.SetTexture("_BaseMap", _tex);
            if (_terrainMat.HasProperty("_Smoothness")) _terrainMat.SetFloat("_Smoothness", 0.1f);
            go.GetComponent<MeshRenderer>().sharedMaterial = _terrainMat;
        }

        void PaintTerrain()
        {
            int n = _s.Size;
            var px = new Color32[n * n];
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                    px[z * n + x] = TerrainColor(_s.Tiles[z * n + x]);
            _tex.SetPixels32(px);
            _tex.Apply();
        }

        // ---- 建物・設備・電線 ----

        GameObject Box(string name, Vector3 pos, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.position = pos + Vector3.up * size.y / 2;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = _boxMat;
            return go;
        }

        void Tint(GameObject go, Color c)
        {
            _mpb.SetColor("_BaseColor", c);
            _mpb.SetColor("_Color", c);
            go.GetComponent<MeshRenderer>().SetPropertyBlock(_mpb);
        }

        static Color ZoneColor(Zone z) => z == Zone.R ? new Color(0.95f, 0.85f, 0.7f) : z == Zone.C ? new Color(0.6f, 0.75f, 0.95f) : new Color(0.85f, 0.75f, 0.5f);

        static Color FacColor(Facility f)
        {
            if (f.Fault > 0) return new Color(0.9f, 0.2f, 0.2f);
            switch (Config.FACILITIES[f.Kind].Category)
            {
                case Category.Gen: return new Color(0.95f, 0.55f, 0.15f);
                case Category.Trans: return new Color(0.75f, 0.75f, 0.8f);
                case Category.Sub: return new Color(0.95f, 0.85f, 0.2f);
                case Category.Dist: return new Color(0.55f, 0.4f, 0.25f);
                default: return new Color(0.3f, 0.8f, 0.9f);
            }
        }

        static float FacHeight(Facility f) => f.Kind switch
        {
            FacilityKind.Tower => 4f, FacilityKind.Pole => 1.6f, FacilityKind.Hq => 3f, FacilityKind.Microwave => 3.5f,
            _ => Config.FACILITIES[f.Kind].Category == Category.Gen ? 2.2f : 1.2f,
        };

        static float FacThick(Facility f) => f.Kind == FacilityKind.Tower ? 0.5f : f.Kind == FacilityKind.Pole ? 0.25f : 1f;

        Vector3 Top(Facility f)
        {
            var c = StateFn.FacCenter(f);
            return new Vector3((float)c.x, FacHeight(f), (float)c.z);
        }

        void SyncAll()
        {
            // 建物
            var seen = new HashSet<int>();
            foreach (var b in _s.Buildings.Values)
            {
                seen.Add(b.Id);
                if (!_bld.TryGetValue(b.Id, out var go))
                    _bld[b.Id] = go = Box("B" + b.Id, new Vector3(b.X + 0.5f, 0, b.Z + 0.5f), new Vector3(0.8f, 0.5f + b.Level * 0.6f, 0.8f));
                go.transform.localScale = new Vector3(0.8f, 0.5f + b.Level * 0.6f, 0.8f);
                go.transform.position = new Vector3(b.X + 0.5f, go.transform.localScale.y / 2, b.Z + 0.5f);
                var c = ZoneColor(b.Zone);
                Tint(go, b.Powered ? c : c * 0.35f);
            }
            Prune(_bld, seen);

            // 設備
            seen.Clear();
            foreach (var f in _s.Facilities.Values)
            {
                seen.Add(f.Id);
                if (!_fac.TryGetValue(f.Id, out var go))
                {
                    float t = FacThick(f);
                    var c = StateFn.FacCenter(f);
                    _fac[f.Id] = go = Box($"{Config.KindId(f.Kind)}#{f.Id}", new Vector3((float)c.x, 0, (float)c.z),
                        new Vector3(f.W * t * 0.9f, FacHeight(f), f.H * t * 0.9f));
                }
                Tint(go, FacColor(f));
            }
            Prune(_fac, seen);

            // 電線
            seen.Clear();
            foreach (var l in _s.Links.Values)
            {
                seen.Add(l.Id);
                if (!_links.TryGetValue(l.Id, out var lr))
                {
                    var go = new GameObject("L" + l.Id);
                    go.transform.SetParent(transform, false);
                    _links[l.Id] = lr = go.AddComponent<LineRenderer>();
                    lr.sharedMaterial = _lineMat;
                    lr.positionCount = 2;
                    lr.widthMultiplier = l.Type == LinkType.Hv ? 0.15f : l.Type == LinkType.Mv ? 0.08f : 0.05f;
                }
                var a = _s.Facilities.Get(l.A);
                var b = _s.Facilities.Get(l.B);
                if (a == null || b == null) continue;
                var off = l.Type == LinkType.Fiber ? Vector3.down * 0.3f : Vector3.zero;
                lr.SetPosition(0, Top(a) + off);
                lr.SetPosition(1, Top(b) + off);
                var col = l.Fault > 0 ? Color.red : l.Type == LinkType.Hv ? new Color(0.9f, 0.9f, 0.95f) : l.Type == LinkType.Mv ? new Color(0.3f, 0.3f, 0.3f) : new Color(0.2f, 0.9f, 1f);
                lr.startColor = lr.endColor = col;
            }
            var dead = new List<int>();
            foreach (var kv in _links) if (!seen.Contains(kv.Key)) dead.Add(kv.Key);
            foreach (int id in dead)
            {
                Destroy(_links[id].gameObject);
                _links.Remove(id);
            }
        }

        static void Prune(Dictionary<int, GameObject> map, HashSet<int> seen)
        {
            var dead = new List<int>();
            foreach (var kv in map) if (!seen.Contains(kv.Key)) dead.Add(kv.Key);
            foreach (int id in dead)
            {
                Destroy(map[id]);
                map.Remove(id);
            }
        }

        // ---- 進行 ----

        void Update()
        {
            if (!_paused && !_s.GameOver)
            {
                _acc += Time.deltaTime * hoursPerSecond;
                bool changed = false;
                int guard = 0;
                while (_acc >= 1 && guard++ < 24)
                {
                    _acc -= 1;
                    var t0 = Time.realtimeSinceStartup;
                    var r = TickFn.Tick(_s);
                    _tickMs = (Time.realtimeSinceStartup - t0) * 1000f;
                    if (r.Completed != null) _msg = $"🎉 クリア: {r.Completed.Title}";
                    changed = true;
                }
                if (changed)
                {
                    if (_s.Hour % 24 == 0) PaintTerrain();
                    SyncAll();
                }
            }
            UpdateCamera();
        }

        void UpdateCamera()
        {
            var cam = Camera.main;
            if (cam == null) return;
            var rot = Quaternion.Euler(_pitch, _yaw, 0);
            cam.transform.position = _focus + rot * new Vector3(0, 0, -_dist);
            cam.transform.LookAt(_focus);
            // 夜は暗く（簡易）
            var sun = _sun;
            if (sun != null)
            {
                int h = _s.Hour % 24;
                float day = Mathf.Clamp01(Mathf.Sin((h - 6) / 12f * Mathf.PI));
                sun.intensity = 0.15f + 1.1f * day;
            }
        }

        // ---- 入力と表示（仮の IMGUI。M2 で UI Toolkit に置き換える） ----

        bool TryPickTile(Vector2 guiPos, out int x, out int z)
        {
            x = z = -1;
            var cam = Camera.main;
            if (cam == null) return false;
            var ray = cam.ScreenPointToRay(new Vector3(guiPos.x, Screen.height - guiPos.y, 0));
            if (Mathf.Abs(ray.direction.y) < 1e-4f) return false;
            float t = -ray.origin.y / ray.direction.y;
            if (t < 0) return false;
            var p = ray.origin + ray.direction * t;
            x = Mathf.FloorToInt(p.x);
            z = Mathf.FloorToInt(p.z);
            return x >= 0 && z >= 0 && x < _s.Size && z < _s.Size;
        }

        void Place(int hx, int hz)
        {
            if (_tool == null) return;
            var kind = _tool.Value;
            var (x, z) = Actions.AnchorFor(kind, hx, hz);
            var c = Actions.CanPlace(_s, kind, x, z);
            if (!c.Ok)
            {
                _msg = $"建設できません: {c.Reason}";
                return;
            }
            // three.js 版の UI と同じ手順（直前の設備へ自動接続 → 隣の変電所・発電所へ自動接続）
            var f = Actions.PlaceFacility(_s, kind, x, z)!;
            var t = Actions.AutoConnectTarget(_s, f, _lastPlaced);
            if (t != null) Actions.Connect(_s, f, t);
            Actions.AutoConnectAdjacent(_s, f);
            _lastPlaced = f.Id;
            TickFn.Refresh(_s);
            SyncAll();
            _msg = $"{Config.FACILITIES[kind].Name} を建設（{Config.FmtMoney(c.Cost)}）";
        }

        Rect _panel = new Rect(10, 10, 330, 470);

        void OnGUI()
        {
            var e = Event.current;
            bool overPanel = _panel.Contains(e.mousePosition);
            if (!overPanel)
            {
                if (e.type == EventType.MouseDrag && e.button == 1)
                {
                    _yaw += e.delta.x * 0.3f;
                    _pitch = Mathf.Clamp(_pitch + e.delta.y * 0.3f, 15, 85);
                    e.Use();
                }
                else if (e.type == EventType.MouseDrag && e.button == 2)
                {
                    var right = Quaternion.Euler(0, _yaw, 0) * Vector3.right;
                    var fwd = Quaternion.Euler(0, _yaw, 0) * Vector3.forward;
                    _focus -= (right * e.delta.x - fwd * e.delta.y) * _dist * 0.002f;
                    e.Use();
                }
                else if (e.type == EventType.ScrollWheel)
                {
                    _dist = Mathf.Clamp(_dist * (1 + e.delta.y * 0.05f), 8, 200);
                    e.Use();
                }
                else if (e.type == EventType.MouseDown && e.button == 0 && TryPickTile(e.mousePosition, out int x, out int z))
                {
                    Place(x, z);
                    e.Use();
                }
            }

            GUILayout.BeginArea(_panel, GUI.skin.box);
            var st = _s.Stats;
            GUILayout.Label($"<b>グリッド・シティ（Unity プレビュー）</b>", new GUIStyle(GUI.skin.label) { richText = true });
            GUILayout.Label($"{StateFn.FmtTime(_s.Hour)}  {Config.WeatherLabel(_s.Weather)}");
            GUILayout.Label($"資金 {Config.FmtMoney(_s.Money)}   STAGE {_s.Stage + 1}");
            GUILayout.Label($"需要 {st.Demand:0.0}MW / 供給 {st.Served:0.0}MW   電化率 {(st.Buildings > 0 ? 100.0 * st.PoweredBuildings / st.Buildings : 0):0}%");
            if (_s.Stage < Missions.MISSIONS.Count) GUILayout.Label($"目標: {Missions.MISSIONS[_s.Stage].Title}");
            GUILayout.Label($"1時間の計算 {_tickMs:0.0}ms");
            if (GraphicsSettings.currentRenderPipeline == null)
                GUILayout.Label("<color=#ff8080>URP が未設定です。メニュー「Grid City > 初回セットアップ」を実行してください。</color>", new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true });
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_paused ? "▶ 再開" : "⏸ 一時停止")) _paused = !_paused;
            if (GUILayout.Button("1x")) hoursPerSecond = 1;
            if (GUILayout.Button("4x")) hoursPerSecond = 4;
            if (GUILayout.Button("12x")) hoursPerSecond = 12;
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
            GUILayout.Label("建設（クリックで設置・右ドラッグで回転・ホイールで拡大・中ドラッグで移動）");
            int col = 0;
            GUILayout.BeginHorizontal();
            foreach (var k in _tools)
            {
                var def = Config.FACILITIES[k];
                GUI.enabled = Actions.IsUnlocked(_s, k);
                bool on = _tool == k;
                if (GUILayout.Toggle(on, $"{def.Short} {def.Cost}", GUI.skin.button, GUILayout.Width(100)) != on) _tool = on ? (FacilityKind?)null : k;
                GUI.enabled = true;
                if (++col % 3 == 0)
                {
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.Label(_msg);
            GUILayout.Label("— ログ —");
            for (int i = Mathf.Max(0, _s.Log.Count - 6); i < _s.Log.Count; i++) GUILayout.Label(_s.Log[i].Msg);
            GUILayout.EndArea();
        }
    }
}
