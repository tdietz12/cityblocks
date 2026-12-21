using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EditorTests
{
    public static class StartPanelObjectiveUITests
    {
        [MenuItem("Tools/City Blocks/Tests/Start Panel Objective UI Checks")]
        public static void Run()
        {
            int checks = 0;
            var previewScene = EditorSceneManager.NewPreviewScene();
            var canvasObject = new GameObject("StartObjectivePreview", typeof(RectTransform), typeof(Canvas));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(canvasObject, previewScene);
            var definition = ScriptableObject.CreateInstance<LevelDefinition>();
            try
            {
                var canvas = canvasObject.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                var viewport = canvasObject.GetComponent<RectTransform>();
                viewport.sizeDelta = new Vector2(393f, 852f);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/LevelRulesUI.prefab");
                var ui = prefab.GetComponent<global::UI.LevelRulesUI>();
                var uiProperties = new SerializedObject(ui);
                var source = (GameObject)uiProperties.FindProperty("startPanel").objectReferenceValue;
                var start = UnityEngine.Object.Instantiate(source, canvasObject.transform, false);
                start.name = "StartPanel";
                foreach (var animator in start.GetComponentsInChildren<global::UI.UIPanelAnimator>(true)) animator.enabled = false;
                foreach (var animator in start.GetComponentsInChildren<global::UI.UIButtonAnimator>(true)) animator.enabled = false;
                start.SetActive(true);
                start.GetComponent<CanvasGroup>().alpha = 1f;
                var objectiveCard = start.GetComponentInChildren<global::UI.ObjectiveCardUI>(true);
                var card = (RectTransform)start.transform.Find("Panel");
                var backdrop = start.transform.Find("StartBackdrop").GetComponent<UnityEngine.UI.Image>();
                Check(backdrop.transform.GetSiblingIndex() == 0 && backdrop.raycastTarget, ref checks, "Backdrop shields behind foreground");
                Check(backdrop.color.a == 0f, ref checks, "Match start does not darken the board");
                definition.objectives = new List<LevelObjective>
                {
                    new LevelObjective { type = LevelObjectiveType.ReachTowerLevel, target = 12 },
                    new LevelObjective { type = LevelObjectiveType.ReachScore, target = 2500 },
                    new LevelObjective { type = LevelObjectiveType.RemoveAllBreakables, target = 12, useRemovalTarget = true },
                    new LevelObjective { type = LevelObjectiveType.RemoveAllFallingUnbreakables, target = 4, useRemovalTarget = true }
                };
                Bind(objectiveCard, definition, uiProperties, false);
                CheckRows(objectiveCard, new[] { "Target Score|2500", "Target Building Level|12", "Redevelop Parking Lots|12", "Remove Traffic|4" }, ref checks);
                var row1 = objectiveCard.transform.Find("Row2");
                Check(ArtName(row1) == "tower12", ref checks, "Exact tower artwork");
                Check(ArtName(objectiveCard.transform.Find("Row1")) == "score", ref checks, "Score artwork");
                Check(!objectiveCard.transform.Find("Row1/Icon").gameObject.activeSelf, ref checks, "Score uses big number rather than icon");
                Check(row1.Find("Icon").gameObject.activeSelf && row1.Find("Icon/BadgeLabel").gameObject.activeSelf, ref checks, "Building target uses level badge");
                Check(objectiveCard.transform.Find("Row4/Target") != null, ref checks, "Cloned fourth row maps large target");
                Check(!objectiveCard.transform.Find("Row4/Icon/BadgeLabel").gameObject.activeSelf, ref checks, "Traffic clone hides building badge");
                foreach (Vector2 size in new[] { new Vector2(393,852), new Vector2(320,568), new Vector2(393,700), new Vector2(430,932) })
                {
                    viewport.sizeDelta = size;
                    objectiveCard.LayoutSentences();
                    Canvas.ForceUpdateCanvases();
                    Check(card.rect.width * 1.04f <= size.x - 15f, ref checks, "Card overshoot fits width " + size);
                    Check(card.rect.height * 1.04f <= size.y - 24f, ref checks, "Card overshoot fits height " + size);
                    var goals = objectiveCard.GetComponent<RectTransform>();
                    Check(goals.anchoredPosition.y - goals.rect.height * .5f > -card.rect.height * .5f + 68f, ref checks, "Goals stay above buttons " + size);
                    foreach (Transform row in objectiveCard.transform)
                    {
                        if (!row.gameObject.activeSelf) continue;
                        var label = row.Find("Text").GetComponent<TMPro.TMP_Text>();
                        label.ForceMeshUpdate();
                        Check(label.preferredHeight <= label.rectTransform.rect.height + 1f, ref checks, "Caption height fits " + size);
                        Check(label.fontSharedMaterial.IsKeywordEnabled("UNDERLAY_ON") && label.fontSharedMaterial.GetColor("_UnderlayColor").a > .5f,
                            ref checks, "Caption has visible drop shadow " + size);
                        var target = row.Find("Target").GetComponent<TMPro.TMP_Text>();
                        if (target.gameObject.activeSelf)
                        {
                            target.ForceMeshUpdate();
                            Check(target.fontSize > label.fontSize * 2f, ref checks, "Target substantially larger than caption " + size);
                            Check(target.preferredHeight <= target.rectTransform.rect.height + 1f, ref checks, "Target fits " + size);
                            Check(target.rectTransform.anchoredPosition.y <= label.rectTransform.anchoredPosition.y - label.rectTransform.rect.height - 3f,
                                ref checks, "Caption above target without overlap " + size);
                            Check(target.fontSharedMaterial.IsKeywordEnabled("UNDERLAY_ON"), ref checks, "Target shadow " + size);
                        }
                        Check(row.Find("BannerMask").GetComponent<UnityEngine.UI.Mask>() != null, ref checks, "Rounded mask " + size);
                        var image = row.Find("BannerMask/Artwork").GetComponent<UnityEngine.UI.Image>();
                        Check(!image.raycastTarget, ref checks, "Artwork does not block buttons " + size);
                        float aspect = image.sprite.rect.width / image.sprite.rect.height;
                        Check(Mathf.Abs(image.rectTransform.rect.width / image.rectTransform.rect.height - aspect) < .01f,
                            ref checks, "Cover preserves image aspect " + size);
                    }
                }
                for (int count = 1; count <= 4; count++)
                {
                    var original = definition.objectives;
                    definition.objectives = original.Take(count).ToList();
                    Bind(objectiveCard, definition, uiProperties, false);
                    Check(objectiveCard.transform.Cast<Transform>().Count(t => t.gameObject.activeSelf) == count, ref checks, "Exactly configured rows " + count);
                    definition.objectives = original;
                }
                for (int level = 1; level <= 30; level++)
                {
                    definition.objectives[0].target = level;
                    Bind(objectiveCard, definition, uiProperties, false);
                    Check(ArtName(row1) == "tower" + level, ref checks, "Exact tower artwork " + level);
                }
                definition.objectives[0].target = 100;
                Bind(objectiveCard, definition, uiProperties, false);
                Check(ArtName(row1) == "", ref checks, "Missing tower art is neutral, not another tower");
                var variants = new HashSet<int>();
                for (int i = 0; i < 32; i++)
                {
                    int choice = global::UI.ObjectiveCardUI.BannerVariantIndex("synthetic-attempt-" + i, LevelObjectiveType.RemoveAllBreakables, 2, 2);
                    variants.Add(choice);
                    Check(choice == global::UI.ObjectiveCardUI.BannerVariantIndex("synthetic-attempt-" + i, LevelObjectiveType.RemoveAllBreakables, 2, 2), ref checks, "Stable attempt art " + i);
                }
                Check(variants.Count == 2, ref checks, "Both obstacle variants reachable");
                definition.objectives[0].target = 12;
                viewport.sizeDelta = new Vector2(393,852);
                Bind(objectiveCard, definition, uiProperties, false);
                Capture(canvasObject, previewScene, 393, 852);
                // Legacy HUD clone stays on its original renderer, labels and pulse implementation.
                var hudSource = (global::UI.ObjectiveCardUI)uiProperties.FindProperty("scoreObjectivesCard").objectReferenceValue;
                var hud = UnityEngine.Object.Instantiate(hudSource, canvasObject.transform, false);
                Bind(hud, definition, uiProperties, true);
                hud.Refresh(3, 120);
                CheckRows(hud, new[] { "120 / 2500", "3 / 12", "12", "Falling: 0 / 4" }, ref checks);
                Check(!new SerializedObject(hud).FindProperty("_sentenceMode").boolValue, ref checks, "HUD keeps legacy mode");
                var authored = definition.objectives;
                var ordered = new[] { authored[1], authored[0], authored[2], authored[3] };
                for (int a = 0; a < 4; a++)
                for (int b = 0; b < 4; b++)
                for (int c = 0; c < 4; c++)
                for (int d = 0; d < 4; d++)
                {
                    if (new[] { a, b, c, d }.Distinct().Count() != 4) continue;
                    definition.objectives = new List<LevelObjective> { ordered[a], ordered[b], ordered[c], ordered[d] };
                    Bind(objectiveCard, definition, uiProperties, false);
                    CheckRows(objectiveCard, new[] { "Target Score|2500", "Target Building Level|12", "Redevelop Parking Lots|12", "Remove Traffic|4" }, ref checks);
                    Bind(hud, definition, uiProperties, true);
                    hud.Refresh(3, 120);
                    CheckRows(hud, new[] { "120 / 2500", "3 / 12", "12", "Falling: 0 / 4" }, ref checks);
                    // Nonserialized authored positions are inspected directly to ensure art identity is preserved.
                    var actualPositions = (List<int>)typeof(global::UI.ObjectiveCardUI).GetField("_authoredPositions",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(objectiveCard);
                    Check(actualPositions.SequenceEqual(ordered.Select(goal => definition.objectives.IndexOf(goal))), ref checks, "Artwork retains original authored position");
                    Check(definition.objectives[0] == ordered[a], ref checks, "Display sorting does not mutate level data");
                }
                for (int mask = 1; mask < 16; mask++)
                {
                    var selected = Enumerable.Range(0, 4).Where(index => (mask & (1 << index)) != 0).ToArray();
                    definition.objectives = selected.Reverse().Select(index => ordered[index]).ToList();
                    Bind(objectiveCard, definition, uiProperties, false);
                    CheckRows(objectiveCard, selected.Select(index => new[] { "Target Score|2500", "Target Building Level|12", "Redevelop Parking Lots|12", "Remove Traffic|4" }[index]).ToArray(), ref checks);
                    Bind(hud, definition, uiProperties, true);
                    hud.Refresh(3, 120);
                    CheckRows(hud, selected.Select(index => new[] { "120 / 2500", "3 / 12", "12", "Falling: 0 / 4" }[index]).ToArray(), ref checks);
                }
                definition.objectives = authored;
                row1 = objectiveCard.transform.Find("Row1");
                var targetTower = new GameObject("SyntheticTargetTower", typeof(BoardPieceDefinition));
                targetTower.transform.SetParent(canvasObject.transform, false);
                var pieceProperties = new SerializedObject(targetTower.GetComponent<BoardPieceDefinition>());
                pieceProperties.FindProperty("_saveId").stringValue = "start-ui-test-tower";
                pieceProperties.FindProperty("_towerLevel").intValue = 100;
                pieceProperties.ApplyModifiedPropertiesWithoutUndo();
                var breakable = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Obstacles/BreakableCell.prefab");
                var falling = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Obstacles/FallingUnbreakableCell.prefab");
                definition.ConfigurePrefabData(null,
                    new List<PrefabGridRow> { new PrefabGridRow { cells = new[] { breakable, falling } } },
                    new List<PrefabQueueEntry>
                    {
                        new PrefabQueueEntry { prefab = breakable }, new PrefabQueueEntry { prefab = breakable },
                        new PrefabQueueEntry { prefab = falling }
                    }, new List<WeightedPrefabEntry>(),
                    new List<LevelObjective>
                    {
                        null,
                        new LevelObjective { type = LevelObjectiveType.ReachTowerLevel, target = 7, towerPrefab = targetTower },
                        new LevelObjective { type = LevelObjectiveType.RemoveAllBreakables },
                        new LevelObjective { type = LevelObjectiveType.RemoveAllFallingUnbreakables }
                    });
                Bind(objectiveCard, definition, uiProperties, false);
                CheckRows(objectiveCard, new[] { "Target Building Level|100", "Redevelop Parking Lots|3", "Remove Traffic|2" }, ref checks);
                Check(ArtName(row1) == "", ref checks, "Canonical prefab target overrides legacy artwork");
                Check(objectiveCard.transform.Cast<Transform>().Count(t => t.gameObject.activeSelf) == 3, ref checks, "Null entry skipped without empty row");
                definition.objectives[2].useRemovalTarget = true;
                definition.objectives[2].target = 123;
                objectiveCard.Refresh(0,0);
                CheckRows(objectiveCard, new[] { "Target Building Level|100", "Redevelop Parking Lots|123", "Remove Traffic|2" }, ref checks);
                Check(objectiveCard.transform.Find("Row2/Text").GetComponent<TMPro.TMP_Text>().rectTransform.rect.width > 100f,
                    ref checks, "Changed authoritative target keeps readable banner width");
                definition.objectives.Clear();
                Bind(objectiveCard, definition, uiProperties, false);
                Check(!objectiveCard.gameObject.activeSelf && Mathf.Approximately(card.rect.height, 220f), ref checks, "Empty campaign remains compact and is not Endless");
                Bind(objectiveCard, null, uiProperties, false);
                Check(objectiveCard.gameObject.activeSelf && ArtName(row1) == "score", ref checks, "Endless shares score artwork");
                Check(row1.Find("Text").GetComponent<TMPro.TMP_Text>().text.StartsWith("Endless Mode"), ref checks, "Endless explanation");
                Bind(hud, null, uiProperties, true);
                Check(!hud.gameObject.activeSelf, ref checks, "Endless HUD has no synthetic objective");
                Check(!EditorApplication.isPlaying, ref checks, "Editor remains outside Play Mode");
                Debug.Log("Start Panel Objective UI: " + checks + " checks passed. Preview: " + Path.Combine(Path.GetTempPath(), "CityBlocks-StartPanel-393x852.png"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(definition);
                EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }

        private static void Bind(global::UI.ObjectiveCardUI card, LevelDefinition definition, SerializedObject ui, bool progress)
        {
            card.BindWithRemovalObjectives(definition, progress,
                (Sprite)ui.FindProperty("towerObjectiveIcon").objectReferenceValue,
                (Sprite)ui.FindProperty("scoreObjectiveIcon").objectReferenceValue,
                (Sprite)ui.FindProperty("breakableObjectiveIcon").objectReferenceValue,
                (Sprite)ui.FindProperty("fallingUnbreakableObjectiveIcon").objectReferenceValue, null);
            Canvas.ForceUpdateCanvases();
        }

        private static void CheckRows(global::UI.ObjectiveCardUI card, string[] expected, ref int checks)
        {
            var rows = new SerializedObject(card).FindProperty("rows");
            for (int i = 0; i < expected.Length; i++)
            {
                var row = rows.GetArrayElementAtIndex(i);
                var text = (TMPro.TMP_Text)row.FindPropertyRelative("label").objectReferenceValue;
                string actual = text.text;
                if (expected[i].Contains("|"))
                {
                    var target = (TMPro.TMP_Text)row.FindPropertyRelative("targetLabel").objectReferenceValue;
                    var badge = (TMPro.TMP_Text)row.FindPropertyRelative("badgeLabel").objectReferenceValue;
                    actual += "|" + (target != null && target.gameObject.activeSelf ? target.text : badge.text);
                }
                Check(actual == expected[i], ref checks, "Objective copy " + expected[i]);
            }
        }

        private static string ArtName(Transform row)
        {
            var image = row.Find("BannerMask/Artwork").GetComponent<UnityEngine.UI.Image>();
            return image.sprite == null ? "" : image.sprite.name;
        }

        private static void Check(bool condition, ref int checks, string message)
        {
            if (!condition) throw new InvalidOperationException("Start panel assertion failed: " + message);
            checks++;
        }

        public static void Capture(GameObject canvasObject, UnityEngine.SceneManagement.Scene scene, int width, int height)
        {
            var cameraObject = new GameObject("PreviewCamera", typeof(Camera));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cameraObject, scene);
            var camera = cameraObject.GetComponent<Camera>();
            camera.transform.position = new Vector3(0,0,-10);
            camera.orthographic = true;
            camera.orthographicSize = height * .5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.40f,.49f,.57f);
            camera.scene = scene;
            var target = new RenderTexture(width,height,24);
            var previous = RenderTexture.active;
            var image = new Texture2D(width,height,TextureFormat.RGBA32,false);
            try
            {
                camera.targetTexture = target;
                canvasObject.GetComponent<Canvas>().worldCamera = camera;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0,0,width,height),0,0);
                image.Apply();
                File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "CityBlocks-StartPanel-393x852.png"), image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = null;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(image);
            }
        }
    }
}
