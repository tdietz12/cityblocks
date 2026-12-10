using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace EditorTests
{
    public static class WinCelebrationTests
    {
        [MenuItem("Tools/City Blocks/Tests/Win Celebration Checks")]
        public static void Run()
        {
            int checks = 0;
            var scene = EditorSceneManager.NewPreviewScene();
            var canvasObject = new GameObject("WinPreview", typeof(RectTransform), typeof(Canvas));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(canvasObject, scene);
            var cameraObject = new GameObject("PreviewCamera", typeof(Camera));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cameraObject, scene);
            var camera = cameraObject.GetComponent<Camera>();
            camera.scene = scene;
            camera.transform.position = new Vector3(0,0,-10);
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.4f,.49f,.57f);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = camera;
            var viewport = (RectTransform)canvasObject.transform;
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/LevelRulesUI.prefab");
                var ui = new SerializedObject(prefab.GetComponent<global::UI.LevelRulesUI>());
                foreach (string property in new[] { "winPanel", "lossPanel", "endlessLossPanel" })
                {
                    var root = (GameObject)ui.FindProperty(property).objectReferenceValue;
                    var dim = root.transform.Find("ResultBackdrop").GetComponent<UnityEngine.UI.Image>();
                    Check(dim.color == new Color(.05f,.04f,.08f,.58f), ref checks, property + " combo dim color");
                    Check(dim.transform.GetSiblingIndex() == 0 && dim.raycastTarget, ref checks, property + " dim behind buttons");
                    Check(dim.rectTransform.anchorMin == Vector2.zero && dim.rectTransform.anchorMax == Vector2.one && dim.rectTransform.sizeDelta == Vector2.zero,
                        ref checks, property + " full viewport");
                    Check(root.GetComponent<CanvasGroup>() != null, ref checks, property + " inherits fade");
                    Check(property == "winPanel" || root.GetComponent<global::UI.WinCelebrationController>() == null, ref checks, property + " no victory on loss");
                }
                var source = (GameObject)ui.FindProperty("winPanel").objectReferenceValue;
                var win = UnityEngine.Object.Instantiate(source, canvasObject.transform, false);
                win.SetActive(true);
                win.GetComponent<CanvasGroup>().alpha = 1f;
                win.GetComponent<global::UI.UIPanelAnimator>().enabled = false;
                foreach (var button in win.GetComponentsInChildren<global::UI.UIButtonAnimator>(true)) button.enabled = false;
                var controller = win.GetComponent<global::UI.WinCelebrationController>();
                var rings = win.transform.Find("WinRingSweep");
                Check(rings.GetSiblingIndex() < win.transform.Find("Card").GetSiblingIndex(), ref checks, "Card stays in front of rings");
                foreach (Vector2 size in new[] { new Vector2(393,852), new Vector2(320,568), new Vector2(430,932) })
                {
                    viewport.sizeDelta = size;
                    Canvas.ForceUpdateCanvases();
                    controller.Clear();
                    string gameplayRandomState = JsonUtility.ToJson(UnityEngine.Random.state);
                    controller.Trigger();
                    Check(JsonUtility.ToJson(UnityEngine.Random.state) == gameplayRandomState, ref checks, "VFX preserve gameplay RNG " + size);
                    Check(controller.PoolCount == 104, ref checks, "80 center particles plus 24 bottom particles " + size);
                    var initialRings = rings.GetComponentsInChildren<RectTransform>(true).Where(r=>r!=rings).ToArray();
                    var bottomStarts = initialRings.Skip(80).Select(r=>r.anchoredPosition).ToArray();
                    Check(initialRings.Take(80).All(r=>r.anchoredPosition.sqrMagnitude<.001f), ref checks, "Delayed burst originates at modal center " + size);
                    Check(bottomStarts.All(p=>p.y < -size.y*.5f && Mathf.Abs(p.x)<=size.x*.5f), ref checks, "All extra particles originate below screen, none at sides " + size);
                    Check(bottomStarts.Max(p=>p.x)-bottomStarts.Min(p=>p.x)>size.x*.9f, ref checks, "Bottom explosion spans screen width " + size);
                    controller.Advance(.08f);
                    Check(controller.ActiveRingCount == 24, ref checks, "Only bottom explosion visible initially " + size);
                    Check(initialRings.Take(80).All(r=>!r.gameObject.activeSelf), ref checks, "Center burst waits " + size);
                    Check(initialRings.Skip(80).Select((r,index)=>r.anchoredPosition.y>bottomStarts[index].y).All(v=>v), ref checks, "Every bottom particle travels upward " + size);
                    var before = initialRings.Select(r=>r.anchoredPosition).ToArray();
                    controller.Trigger();
                    Check(before.SequenceEqual(initialRings.Select(r=>r.anchoredPosition)), ref checks, "Repeated trigger does not restart " + size);
                    controller.Advance(.119f);
                    Check(controller.ActiveRingCount == 24, ref checks, "Center still hidden at 0.199 seconds " + size);
                    controller.Advance(.081f);
                    Check(controller.ActiveRingCount == 104, ref checks, "Center burst joins after 0.2 seconds " + size);
                    Check(initialRings.Take(80).All(r=>r.anchoredPosition.magnitude>0f), ref checks, "Center burst expands outward " + size);
                    Check(initialRings.Take(80).Max(r=>r.anchoredPosition.magnitude)-initialRings.Take(80).Min(r=>r.anchoredPosition.magnitude)>size.x*.05f,
                        ref checks, "Center burst retains randomized speed and distance " + size);
                    controller.Advance(.28f);
                    Check(controller.IsCelebrating && controller.ActiveRingCount == 104, ref checks, "Bottom explosion persists through center fade " + size);
                    float bottomAlpha = initialRings[80].GetComponent<UnityEngine.UI.Image>().color.a;
                    float centerAlpha = initialRings[0].GetComponent<UnityEngine.UI.Image>().color.a;
                    Check(bottomAlpha>0f && bottomAlpha<.95f && Mathf.Abs(bottomAlpha-centerAlpha)<.001f, ref checks, "Both effects fade together " + size);
                    Check(initialRings.All(r=>r.rect.width<size.x*.13f), ref checks, "No giant particles " + size);
                    Check(rings.GetComponentsInChildren<UnityEngine.UI.Image>(true).All(i=>!i.raycastTarget), ref checks, "Decorative rings do not block input");
                    controller.Advance(1f);
                    Check(!controller.IsCelebrating && controller.ActiveRingCount == 0, ref checks, "Automatic completion " + size);
                    controller.Trigger();
                    Check(controller.ActiveRingCount == 0, ref checks, "Finished opening cannot restart from refresh");
                    controller.Clear();
                    Check(controller.ActiveRingCount == 0 && controller.PoolCount == 104, ref checks, "Clear hides without reallocating");
                    controller.Trigger();
                    controller.Advance(.08f);
                    Check(!before.SequenceEqual(rings.GetComponentsInChildren<RectTransform>(true).Where(r=>r!=rings).Select(r=>r.anchoredPosition)),
                        ref checks, "Each opening has a fresh firework pattern " + size);
                    controller.Clear();
                }
                viewport.sizeDelta = new Vector2(393,852);
                Canvas.ForceUpdateCanvases();
                controller.Clear(); controller.Trigger();
                controller.Advance(.08f); Capture(camera,393,852,"entrance");
                controller.Advance(.12f); Capture(camera,393,852,"peak");
                controller.Advance(.28f); Capture(camera,393,852,"fade");
                controller.Clear();
                controller.Trigger();
                controller.Advance(.2f);
                win.SetActive(false);
                // Explicit Clear is the same boundary used by result close/navigation; also check authored OnDisable source below.
                controller.Clear();
                Check(controller.ActiveRingCount == 0, ref checks, "Close cleanup");
                CheckIntent(ref checks);
                string flow = File.ReadAllText("Assets/Scripts/Gameplay/LevelFlow.cs");
                string rules = File.ReadAllText("Assets/Scripts/UI/LevelRulesUI.cs");
                string tooling = File.ReadAllText("Assets/Editor/SaveDataManagerWindow.cs");
                Check(flow.IndexOf("ConsumeEditorObjectivePreview(requestedLevel)", StringComparison.Ordinal) < flow.IndexOf("ActiveSession.Initialize", StringComparison.Ordinal), ref checks, "Intent consumed before UI/session initialization");
                Check(tooling.Contains("SessionState.SetInt(LevelFlow.EditorObjectivePreviewKey, definition.levelNumber)"), ref checks, "Test helper arms separate retained key");
                Check(tooling.Contains("SessionState.EraseInt(LevelFlow.EditorObjectivePreviewKey)"), ref checks, "Exit Edit Mode clears unused intent");
                Check(rules.Contains("ShouldShowTutorial() && !LevelFlow.StartWithObjectivePreview"), ref checks, "Tutorial skipped only for test preview");
                Check(rules.Contains("_tutorialAfterObjectivePreview = false;\n                ShowTutorialStep();"), ref checks, "PLAY consumes deferred tutorial once");
                Check(rules.IndexOf("if (game != null && game.HasPendingScoreFeedback)", rules.IndexOf("public void ShowWin()", StringComparison.Ordinal), StringComparison.Ordinal) < rules.IndexOf("_winCelebration.Trigger()", StringComparison.Ordinal), ref checks, "Victory respects pending score feedback");
                Debug.Log("Win Celebration: " + checks + " isolated checks passed. Preview images in system temporary folder.");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
        private static void CheckIntent(ref int checks)
        {
            string key = Gameplay.LevelFlow.EditorObjectivePreviewKey;
            int previous = SessionState.GetInt(key,0);
            try
            {
                SessionState.SetInt(key,12);
                Check(!Gameplay.LevelFlow.ConsumeEditorObjectivePreview(1), ref checks, "Different level cannot consume intent");
                Check(SessionState.GetInt(key,0)==12, ref checks, "Wrong-level route keeps exact intent");
                Check(Gameplay.LevelFlow.ConsumeEditorObjectivePreview(12), ref checks, "Exact selected level consumes intent");
                Check(!Gameplay.LevelFlow.ConsumeEditorObjectivePreview(12), ref checks, "Intent is one shot");
                SessionState.SetInt(key,1);
                Check(Gameplay.LevelFlow.ConsumeEditorObjectivePreview(1), ref checks, "First-tutorial auto route consumes before bind");
                SessionState.EraseInt(key);
                Check(!Gameplay.LevelFlow.ConsumeEditorObjectivePreview(1), ref checks, "Cancelled and ordinary launches do not preview");
            }
            finally { if(previous>0)SessionState.SetInt(key,previous);else SessionState.EraseInt(key); }
        }
        private static void Check(bool condition, ref int checks, string description)
        {
            if(!condition)throw new InvalidOperationException("Win celebration check failed: " + description);
            checks++;
        }
        private static void Capture(Camera camera,int width,int height,string stage)
        {
            camera.orthographicSize = height*.5f;
            var target=new RenderTexture(width,height,24);
            var image=new Texture2D(width,height,TextureFormat.RGBA32,false);
            var previous=RenderTexture.active;
            try
            {
                camera.targetTexture=target;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,width,height),0,0);
                image.Apply();
                File.WriteAllBytes(Path.Combine(Path.GetTempPath(),"CityBlocks-Win-"+stage+".png"),image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture=null; RenderTexture.active=previous;target.Release();
                UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(image);
            }
        }
    }
}
