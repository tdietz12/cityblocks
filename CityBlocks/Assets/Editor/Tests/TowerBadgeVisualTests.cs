using System;
using System.Collections.Generic;
using System.IO;
using Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    [InitializeOnLoad]
    public static class TowerBadgeVisualTests
    {
        private const string Key = "TowerBadgeVisualTest";
        private const string ImagePath = "Assets/TowerBadgeRuntimeVerification.png";
        private static readonly List<TowerController> Towers = new List<TowerController>();
        private static float _ready;
        private static double _started;
        private static bool _captured;
        private static int _checks;
        [Serializable] private class Saved { public SceneSetup[] scenes; }
        [Serializable] private class Report { public bool success; public int assertions; public string error; public string screenshotPath; }

        static TowerBadgeVisualTests() { EditorApplication.playModeStateChanged += OnState; }

        [MenuItem("Tools/City Blocks/Tests/Step 4 - Badge Visual Check")]
        public static void Launch()
        {
            if (EditorApplication.isPlaying || EditorApplication.isCompiling) throw new InvalidOperationException("Exit Play Mode and wait for compilation.");
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Save edited scenes first.");
            SessionState.SetString(Key + ".Scenes", JsonUtility.ToJson(new Saved { scenes = EditorSceneManager.GetSceneManagerSetup() }));
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SessionState.SetString(Key + ".State", "Armed");
            EditorApplication.isPlaying = true;
        }

        private static void OnState(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetString(Key + ".State", "") == "Armed")
            {
                try { Setup(); } catch (Exception error) { Finish(error.ToString()); }
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.update -= Tick;
                string saved = SessionState.GetString(Key + ".Scenes", "");
                if (!string.IsNullOrEmpty(saved))
                {
                    SessionState.EraseString(Key + ".Scenes");
                    EditorApplication.delayCall += () => EditorSceneManager.RestoreSceneManagerSetup(JsonUtility.FromJson<Saved>(saved).scenes);
                }
                SessionState.SetString(Key + ".State", "Idle");
            }
        }

        private static void Setup()
        {
            Towers.Clear(); _checks = 0; _captured = false;
            SessionState.SetString(Key + ".State", "Running");
            var camera = new GameObject("Badge test camera").AddComponent<Camera>();
            camera.transform.position = new Vector3(1.2f, 10, -5); camera.transform.rotation = Quaternion.Euler(60, 0, 0); camera.fieldOfView = 45;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(0.12f, 0.15f, 0.18f);
            var light = new GameObject("Test light").AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 2; light.transform.rotation = Quaternion.Euler(40, -25, 0);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tower.prefab");
            var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
            int[] labels = { 1, 10, 100 };
            for (int row = 0; row < 3; row++) for (int column = 0; column < 3; column++)
            {
                var instance = UnityEngine.Object.Instantiate(prefab, new Vector3(column * 1.2f, 0, 1.5f - row * 1.5f), Quaternion.identity);
                var tower = instance.GetComponent<TowerController>(); tower.enabled = false;
                tower.InitializePrefabArt(catalog.FindTower(labels[column] == 100 ? 10 : labels[column])); tower.levelText.text = labels[column].ToString();
                tower.FitLevelNumberToBox();
                var panel = instance.GetComponentInChildren<Canvas>(true).transform.GetChild(0).GetComponent<RectTransform>();
                if (row == 0)
                {
                    panel.localScale = Vector3.one; panel.anchoredPosition = Vector2.zero;
                    tower.levelText.fontSize = prefab.GetComponent<TowerController>().levelText.fontSize;
                    foreach (var image in instance.GetComponentsInChildren<UnityEngine.UI.Image>(true)) image.material = null;
                    tower.levelText.fontSharedMaterial = tower.levelText.font.material;
                }
                else
                {
                    Check(panel.localScale == Vector3.one * 0.75f && panel.anchoredPosition.y == -0.05f, "Badge scale/offset");
                    Check(camera.WorldToScreenPoint(panel.position).y < camera.WorldToScreenPoint(panel.parent.TransformPoint(Vector3.zero)).y, "Offset is screen-down");
                    Check(tower.levelText.fontSharedMaterial.shader.name == "TextMeshPro/Mobile/Distance Field Overlay", "Badge digits use the existing TMP overlay shader");
                    foreach (var image in instance.GetComponentsInChildren<UnityEngine.UI.Image>(true))
                        Check(image.material.shader.name == "CityBlocks/Tower Badge Overlay", "Only badge backing uses the scoped overlay material");
                }
                if (row == 2) instance.transform.localScale = Vector3.one * 0.5f;
                Towers.Add(tower);
            }
            if (File.Exists(ImagePath)) File.Delete(ImagePath);
            _ready = Time.time + 0.4f; _started = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            EditorApplication.QueuePlayerLoopUpdate();
            try
            {
                if (EditorApplication.timeSinceStartup - _started > 10) throw new InvalidOperationException("Badge capture did not finish.");
                if (Time.time < _ready) return;
                if (!_captured)
                {
                    for (int index = 0; index < Towers.Count; index++)
                    {
                        var tower = Towers[index];
                        tower.levelText.ForceMeshUpdate();
                        Check(tower.levelText.textInfo.characterCount == tower.levelText.text.Length, "All digits generated");
                        if (index >= 3)
                        {
                            Vector2 required = tower.levelText.GetPreferredValues(tower.levelText.text, float.PositiveInfinity, float.PositiveInfinity);
                            Rect box = tower.levelText.rectTransform.rect;
                            Vector4 margins = tower.levelText.margin;
                            Check(required.x <= box.width - margins.x - margins.z, "Number fits badge width");
                            Check(required.y <= box.height - margins.y - margins.w, "Number fits badge height");
                        }
                    }
                    ScreenCapture.CaptureScreenshot(ImagePath); _captured = true; return;
                }
                if (File.Exists(ImagePath)) Finish(null);
            }
            catch (Exception error) { Finish(error.ToString()); }
        }

        private static void Check(bool condition, string label) { _checks++; if (!condition) throw new InvalidOperationException(label); }
        private static void Finish(string error)
        {
            EditorApplication.update -= Tick;
            Directory.CreateDirectory("Library/LevelDefinitionPrefabMigration");
            File.WriteAllText("Library/LevelDefinitionPrefabMigration/step4-badge-tests.json", JsonUtility.ToJson(new Report { success = error == null, assertions = _checks, error = error, screenshotPath = ImagePath }));
            Debug.Log("[Step4 Badge Verification] " + (error == null ? "PASS" : "FAIL") + ": " + _checks + " assertions. Top=old, middle=new, bottom=half-size previews; 100 uses existing art only.");
            SessionState.SetString(Key + ".State", "Done"); EditorApplication.isPlaying = false;
        }
    }
}
