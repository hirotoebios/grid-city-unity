// 初回セットアップ: メニュー「Grid City > 初回セットアップ」で URP の設定とプレビュー用シーンを作る。
// 設定ファイル（.asset）を手書きせず、エディタ上でコードから作るためのスクリプト。
using System.IO;
using GridCity.Preview;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GridCity.EditorTools
{
    public static class ProjectSetup
    {
        const string SettingsDir = "Assets/GridCity/Settings";
        const string ScenePath = "Assets/GridCity/Scenes/SimPreview.unity";

        [MenuItem("Grid City/初回セットアップ（URP＋プレビューシーン）")]
        public static void Setup()
        {
            var urp = EnsureUrp();
            CreatePreviewScene();
            Debug.Log($"[GridCity] セットアップ完了: URP={AssetDatabase.GetAssetPath(urp)} シーン={ScenePath}。▶ で再生してください。");
        }

        static UniversalRenderPipelineAsset EnsureUrp()
        {
            Directory.CreateDirectory(SettingsDir);
            string assetPath = SettingsDir + "/GridCity-URP.asset";
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
            if (urp == null)
            {
                var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, SettingsDir + "/GridCity-URP-Renderer.asset");
                urp = UniversalRenderPipelineAsset.Create(renderer);
                urp.supportsHDR = true;
                urp.msaaSampleCount = 4;
                urp.shadowDistance = 150;
                AssetDatabase.CreateAsset(urp, assetPath);
            }
            GraphicsSettings.defaultRenderPipeline = urp;
            int cur = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = urp;
            }
            QualitySettings.SetQualityLevel(cur, false);
            PlayerSettings.colorSpace = ColorSpace.Linear;
            AssetDatabase.SaveAssets();
            return urp;
        }

        static void CreatePreviewScene()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath)!);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var cam = new GameObject("Main Camera", typeof(Camera));
            cam.tag = "MainCamera";
            cam.GetComponent<Camera>().farClipPlane = 1000;

            var sun = new GameObject("Sun", typeof(Light));
            var light = sun.GetComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(50, -30, 0);

            new GameObject("SimPreview", typeof(SimPreview));

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }
    }
}
