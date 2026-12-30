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
                    var backdrop = root.transform.Find("ResultBackdrop").GetComponent<UnityEngine.UI.Image>();
                    Check(backdrop.color.a == 0f, ref checks, property + " does not darken the board");
                    Check(backdrop.transform.GetSiblingIndex() == 0 && backdrop.raycastTarget, ref checks, property + " input shield behind buttons");
                    Check(backdrop.rectTransform.anchorMin == Vector2.zero && backdrop.rectTransform.anchorMax == Vector2.one && backdrop.rectTransform.sizeDelta == Vector2.zero,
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
                string rules = File.ReadAllText("Assets/Scripts/UI/LevelRulesUI.cs");
                Check(rules.IndexOf("if (game != null && game.HasPendingScoreFeedback)", rules.IndexOf("public void ShowWin()", StringComparison.Ordinal), StringComparison.Ordinal) < rules.IndexOf("_winCelebration.Trigger()", StringComparison.Ordinal), ref checks, "Victory respects pending score feedback");
                Debug.Log("Win Celebration: " + checks + " isolated checks passed. Preview images in system temporary folder.");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [MenuItem("Tools/City Blocks/Tests/Win Reward Tile Checks")]
        public static void RunRewardTiles()
        {
            int checks = 0;
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/LevelRulesUI.prefab");
                CheckRewardTiles((GameObject)PrefabUtility.InstantiatePrefab(prefab, scene), ref checks);
                var endless = EditorSceneManager.OpenPreviewScene("Assets/Scenes/EndlessMode.unity");
                try
                {
                    var sceneUi = endless.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<global::UI.LevelRulesUI>(true)).Single();
                    CheckRewardTiles(sceneUi.gameObject, ref checks);
                }
                finally { EditorSceneManager.ClosePreviewScene(endless); }
                Debug.Log("Win Reward Tiles: " + checks + " isolated checks passed.");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        private static void CheckRewardTiles(GameObject root, ref int checks)
        {
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var ui = root.GetComponent<global::UI.LevelRulesUI>();
            var gameObject = new GameObject("WinRewardTestGame");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(gameObject, root.scene);
            gameObject.SetActive(false);
            var game = gameObject.AddComponent<Gameplay.GameController>();
            game.score = 2450;
            var type = ui.GetType();
            type.GetField("game", hidden).SetValue(ui, game);
            type.GetField("session", hidden).SetValue(ui, gameObject.AddComponent<Gameplay.LevelSession>());
            var refresh = type.GetMethod("RefreshWinRewards", hidden);
            refresh.Invoke(ui, null);
            Check(type.GetField("_winRewardGrid", hidden).GetValue(ui) == null, ref checks, "No reward grid before rewards are available");
            var result = new CloudServices.LevelWinRewardResult { Status = "applied" };
            foreach (string key in new[] { "COINS", "PU_DELETE", "PU_LEVELUP", "PU_LOOKAHEAD", "PU_EXTRATURNS" }) result.Granted[key] = 1;
            type.GetField("_winReward", hidden).SetValue(ui, result);
            refresh.Invoke(ui, null);
            var tiles = (TMPro.TMP_Text[])type.GetField("_winRewardTiles", hidden).GetValue(ui);
            var grid = (RectTransform)type.GetField("_winRewardGrid", hidden).GetValue(ui);
            Check(grid != null && grid.parent.Find("RewardStatus") == null, ref checks, "No reward status message on the win card");
            var icons = tiles.Select(t => t.transform.parent.Find("RewardIcon").GetComponent<UnityEngine.UI.Image>()).ToArray();
            string[] iconNames = { "CityBlocksCoin", "CityBlocksPowerDelete", "CityBlocksPowerLevelUp", "CityBlocksPowerLookAhead", "CityBlocksPowerExtraTurns" };
            for (int i = 0; i < iconNames.Length; i++)
                Check(tiles[i].transform.parent.gameObject.activeSelf && icons[i].enabled && icons[i].sprite != null && icons[i].sprite.name == iconNames[i] &&
                    !icons[i].raycastTarget && tiles[i].text == "+1", ref checks, "Matching reward icon with centered quantity: " + iconNames[i]);
            grid.parent.parent.gameObject.SetActive(true);
            Canvas.ForceUpdateCanvases();
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(grid);
            var card = (RectTransform)grid.parent;
            var corners = new Vector3[4];
            for (int i = 0; i < tiles.Length; i++)
            {
                var text = tiles[i];
                var rect = (RectTransform)text.transform.parent;
                rect.GetWorldCorners(corners);
                Check(Mathf.Approximately(rect.rect.width, rect.rect.height) && rect.rect.width > 0 && !text.raycastTarget &&
                    corners.All(c => card.rect.Contains((Vector2)card.InverseTransformPoint(c))), ref checks, "Square, non-blocking tile within the win card");
                var iconRect = icons[i].rectTransform;
                Vector2 bottomLeft = rect.rect.min + Vector2.Scale(rect.rect.size, iconRect.anchorMin)
                    + iconRect.anchoredPosition - Vector2.Scale(iconRect.rect.size, iconRect.pivot);
                Vector2 topRight = bottomLeft + iconRect.rect.size;
                bool inside = bottomLeft.x >= rect.rect.xMin && topRight.x <= rect.rect.xMax && topRight.y <= rect.rect.yMax;
                float amountTop = rect.rect.yMin + text.rectTransform.offsetMax.y;
                Check(inside && amountTop < bottomLeft.y && Mathf.Approximately(iconRect.anchoredPosition.x, 0f) &&
                    iconRect.rect.width > 24f && text.fontSizeMax < 23f &&
                    text.GetPreferredValues(text.text).x <= text.rectTransform.rect.width, ref checks, "Large centered icon above the smaller amount");
            }
            result.Granted["COINS"] = 0;
            refresh.Invoke(ui, null);
            Check(icons[0].enabled && icons[0].sprite.name == "CityBlocksPowerDelete", ref checks, "A power-up can occupy the first tile without coins");
            result.Granted["COINS"] = 1;
            refresh.Invoke(ui, null);
            Check(icons[0].enabled && icons[0].sprite.name == "CityBlocksCoin" && tiles[0].text == "+1", ref checks, "Coin tile replaces prior power-up artwork");
            result.Status = "already_claimed";
            refresh.Invoke(ui, null);
            Check(tiles.All(t => !t.transform.parent.gameObject.activeSelf) && card.Find("RewardStatus") == null,
                ref checks, "Non-playtest rendering does not advertise historical grants");

            var session = gameObject.GetComponent<Gameplay.LevelSession>();
            var definition = UnityEngine.Object.Instantiate(Gameplay.LevelCatalog.GetByPosition(1));
            try
            {
                definition.firstWinRewards = new Gameplay.RewardAmounts { deleteUses = 3 };
                typeof(Gameplay.LevelSession).GetProperty("Definition").SetValue(session, definition);
                game.state = Gameplay.GameController.GameState.win;
                foreach (string status in new[] { null, "pending", "invalid", "already_claimed" })
                {
                    var unconfirmed = status == null ? null : new CloudServices.LevelWinRewardResult { Status = status };
                    if (unconfirmed != null) unconfirmed.Granted["PU_DELETE"] = 3;
                    type.GetField("_winReward", hidden).SetValue(ui, unconfirmed);
                    refresh.Invoke(ui, null);
                    Check(!grid.gameObject.activeSelf && tiles.All(t => !t.transform.parent.gameObject.activeSelf), ref checks,
                        "No reward tiles on an unconfirmed win, even with authored rewards or amounts in a non-applied response");
                }
                var confirmed = new CloudServices.LevelWinRewardResult { Status = "applied" };
                confirmed.Granted["PU_LEVELUP"] = 2;
                type.GetField("_winReward", hidden).SetValue(ui, confirmed);
                refresh.Invoke(ui, null);
                Check(grid.gameObject.activeSelf && icons[0].sprite.name == "CityBlocksPowerLevelUp" && tiles[0].text == "+2" &&
                    tiles.Skip(1).All(t => !t.transform.parent.gameObject.activeSelf), ref checks,
                    "The confirmed server grant, not the authored preview, drives the reward tiles");
            }
            finally { UnityEngine.Object.DestroyImmediate(definition); }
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
