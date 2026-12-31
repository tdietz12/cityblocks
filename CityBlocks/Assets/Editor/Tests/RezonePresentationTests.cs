using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace CityBlocks.EditorTests
{
    public static class RezonePresentationTests
    {
        private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        public static string RunTint()
        {
            int checks = 0;
            void Check(bool pass, string reason) { if (!pass) throw new InvalidOperationException("Rezone presentation: " + reason); checks++; }
            var scene = EditorSceneManager.NewPreviewScene();
            var savedRandom = UnityEngine.Random.state;
            IDisposable tint = null;
            try
            {
                var mesh = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Resources/RezoneMeshTint.shader");
                var graphic = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Resources/RezoneGraphicTint.shader");
                Check(mesh != null && mesh.isSupported && !ShaderUtil.ShaderHasError(mesh), "mesh shader supported");
                Check(graphic != null && graphic.isSupported && !ShaderUtil.ShaderHasError(graphic), "graphic shader supported");
                Type tintType = typeof(GridController).Assembly.GetType("UI.RezonePieceTint", true);
                tint = (IDisposable)Activator.CreateInstance(tintType, Instance, null, new object[] { new Color(0.15f, 0.6f, 0.9f), mesh, graphic }, null);
                MethodInfo apply = tintType.GetMethod("Apply", Instance);
                var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
                GameObject Spawn(GameObject prefab) => (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                var locked = Spawn(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tower.prefab"));
                var towerArt = Spawn(catalog.FindTower(2));
                towerArt.transform.SetParent(locked.transform, false);
                var untinted = Spawn(catalog.FindTower(2));
                var lot = Spawn(catalog.FindObstacle(BoardPieceKind.Breakable, 1));
                var garage = Spawn(catalog.FindObstacle(BoardPieceKind.ParkingStructure, 3));
                var stadium = Spawn(catalog.Resolve("stadium-adj"));
                var lotArt = Spawn(catalog.FindTower(3));
                lotArt.transform.SetParent(garage.transform, false); // Synthetic late-attached nested mesh.
                var roots = new[] { locked, lot, garage, stadium };
                var originalMeshes = roots.SelectMany(o => o.GetComponentsInChildren<MeshRenderer>(true)).ToDictionary(o => o, o => o.sharedMaterials);
                var originalImages = roots.SelectMany(o => o.GetComponentsInChildren<UnityEngine.UI.Image>(true)).ToDictionary(o => o, o => o.material);
                var originalText = locked.GetComponentInChildren<TMPro.TMP_Text>(true);
                Material originalFontMaterial = originalText.fontSharedMaterial;
                Color originalColor = originalText.color;
                var controlRenderer = untinted.GetComponentInChildren<MeshRenderer>(true);
                Material controlMaterial = controlRenderer.sharedMaterial;
                Check(originalMeshes.Count > 0 && originalImages.Count > 0 && originalFontMaterial != null, "real piece meshes, Images and TMP badge available");
                foreach (GameObject root in roots) apply.Invoke(tint, new object[] { root });
                int tintSlots = 0;
                foreach (var pair in originalMeshes)
                {
                    Material[] slots = pair.Key.sharedMaterials;
                    Check(slots.Length == pair.Value.Length, "submesh/material slot count preserved");
                    for (int i = 0; i < slots.Length; i++)
                    {
                        Material original = pair.Value[i];
                        if (original == null || !original.HasProperty("_BaseColor")) continue;
                        Check(slots[i] != original && slots[i].shader == mesh && slots[i].renderQueue == original.renderQueue, "slot uses isolated tint and preserves render queue");
                        Check(slots[i].GetTexture("_BaseMap") == original.GetTexture("_BaseMap"), "texture and authored UV source retained");
                        tintSlots++;
                    }
                }
                Check(tintSlots > 0 && controlRenderer.sharedMaterial == controlMaterial, "adjacent unzoned art remains untouched");
                foreach (var pair in originalImages)
                    Check(pair.Key.material != pair.Value && pair.Key.material.shader == graphic && pair.Key.material.renderQueue == pair.Value.renderQueue, "badge sprite material is instance-local with original order");
                Check(originalText.fontSharedMaterial != originalFontMaterial && originalText.fontSharedMaterial.shader == originalFontMaterial.shader, "TMP keeps its original SDF shader");
                var late = Spawn(catalog.FindTower(4));
                late.transform.SetParent(locked.transform, false);
                var lateRenderer = late.GetComponentInChildren<MeshRenderer>(true);
                Material lateOriginal = lateRenderer.sharedMaterial;
                apply.Invoke(tint, new object[] { locked });
                Check(lateRenderer.sharedMaterial.shader == mesh && Mathf.Approximately(lateRenderer.sharedMaterial.GetFloat("_TintStrength"), 0.75f), "rescan applies the 75% monochromatic building blend to new nested art");
                tint.Dispose();
                tint = null;
                foreach (var pair in originalMeshes) Check(pair.Key.sharedMaterials.SequenceEqual(pair.Value), "all original mesh slots restored");
                foreach (var pair in originalImages) Check(pair.Key.material == pair.Value, "exact badge material restored");
                Check(originalText.fontSharedMaterial == originalFontMaterial && originalText.color == originalColor, "font material and original vertex color restored");
                Check(lateRenderer.sharedMaterial == lateOriginal && controlRenderer.sharedMaterial == controlMaterial, "late and control materials intact");
                return checks + " Rezone tint assertions passed";
            }
            finally
            {
                tint?.Dispose();
                EditorSceneManager.ClosePreviewScene(scene);
                UnityEngine.Random.state = savedRandom;
            }
        }

        public static string RunScoreHud()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/EndlessMode.unity");
            try
            {
                var ui = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<global::UI.LevelRulesUI>(true)).Single();
                var bindings = new SerializedObject(ui);
                var score = (TMPro.TMP_Text)bindings.FindProperty("scoreText").objectReferenceValue;
                ((GameObject)bindings.FindProperty("scorePanel").objectReferenceValue).SetActive(true);
                Sprite points = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/ScoreObjectiveIcon.png");
                var install = typeof(global::UI.LevelRulesUI).GetMethod("EnsureScorePointsIcon", Instance);
                float before = score.margin.x;
                install.Invoke(ui, null);
                install.Invoke(ui, null);
                var icons = score.GetComponentsInChildren<UnityEngine.UI.Image>(true);
                if (icons.Length != 1 || icons[0].sprite != points || icons[0].raycastTarget || !Mathf.Approximately(score.margin.x - before, 28f))
                    throw new InvalidOperationException("Score HUD must reserve space for exactly one non-interactive points mark.");
                var rect = icons[0].rectTransform;
                Vector2 beforeRender = rect.anchoredPosition;
                score.text = "123456";
                score.ForceMeshUpdate(true, true);
                if (rect.anchoredPosition != beforeRender)
                    throw new InvalidOperationException("TMP mesh generation must not reposition the points Image.");
                var digits = score.textInfo.characterInfo.Take(score.textInfo.characterCount).Where(c => c.isVisible).ToArray();
                if (digits.Length != 6) throw new InvalidOperationException("Fixture did not generate the expected score glyphs.");
                typeof(global::UI.LevelRulesUI).GetMethod("LateUpdate", Instance).Invoke(ui, null);
                float expectedX = digits[0].bottomLeft.x - rect.sizeDelta.x * 0.5f - 5f;
                if (!Mathf.Approximately(rect.anchoredPosition.x, expectedX))
                    throw new InvalidOperationException("Points icon did not follow the first score glyph after the deferred update.");
                return "Score HUD verified: one icon, no transform change during TMP generation, and deferred alignment to the first digit.";
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        public static string RunOverlay()
        {
            int checks = 0;
            void Check(bool pass, string reason) { if (!pass) throw new InvalidOperationException("Rezone overlay: " + reason); checks++; }
            var scene = EditorSceneManager.NewPreviewScene();
            var level = ScriptableObject.CreateInstance<LevelDefinition>();
            try
            {
                GameObject Spawn(string name, params Type[] components)
                {
                    var o = new GameObject(name, components);
                    SceneManager.MoveGameObjectToScene(o, scene);
                    return o;
                }
                Type overlayType = typeof(GridController).Assembly.GetType("UI.RezoneOverlayUI", true);
                var shape = new List<Vector2Int> { new Vector2Int(0,0), new Vector2Int(1,0), new Vector2Int(0,1), new Vector2Int(3,0), new Vector2Int(3,1) };
                var largest = (List<Vector2Int>)overlayType.GetMethod("LargestComponent", Static).Invoke(null, new object[] { shape });
                Check(largest.Count == 3 && !largest.Contains(new Vector2Int(3,0)), "card anchors over largest orthogonal component");
                Rect allowed = new Rect(-160, -270, 320, 540);
                Vector2 size = new Vector2(130, 42);
                var previous = new List<Rect> { new Rect(-65, -21, 130, 42) };
                var place = overlayType.GetMethod("PlaceCard", Static);
                Vector2 position = (Vector2)place.Invoke(null, new object[] { Vector2.zero, size, allowed, previous });
                Check(!new Rect(position - size * 0.5f, size).Overlaps(previous[0]), "overlapping cards separate deterministically");
                Vector2 corner = (Vector2)place.Invoke(null, new object[] { allowed.max, size, allowed, previous });
                Check(corner.x + size.x * 0.5f <= allowed.xMax && corner.y + size.y * 0.5f <= allowed.yMax, "clamp keeps cards inside safe bounds");

                var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
                var board = new List<PrefabGridRow>();
                for (int y = 0; y < 4; y++) board.Add(new PrefabGridRow(4));
                level.columns = level.rows = 4;
                level.ConfigurePrefabData(catalog, board, new List<PrefabQueueEntry>(), new List<WeightedPrefabEntry>(), new List<LevelObjective>());
                foreach (Vector2Int pixel in shape) level.PaintRezoneCell(pixel.x, pixel.y, 0x59a9e5);
                level.PaintRezoneCell(2, 3, 0xe3a647);
                level.Rezones[0].Objective.target = 200;
                level.Rezones[1].Objective.target = 400;
                var gameRoot = Spawn("Synthetic Rezone game");
                gameRoot.SetActive(false);
                var game = gameRoot.AddComponent<GameController>();
                var session = gameRoot.AddComponent<LevelSession>();
                var grid = gameRoot.AddComponent<GridController>();
                game.grid = grid;
                grid.Configure(level);
                typeof(GridController).GetField("grid", Instance).SetValue(grid, new GameObject[4, 5]);
                typeof(GridController).GetField("obstacles", Instance).SetValue(grid, new BoardObstacle[4, 5]);
                typeof(LevelSession).GetProperty("Definition").SetValue(session, level);
                typeof(LevelSession).GetField("game", Instance).SetValue(session, game);
                game.score = 100;
                game.state = GameController.GameState.play;
                var camera = Spawn("Synthetic board camera", typeof(Camera)).GetComponent<Camera>();
                camera.cameraType = CameraType.Preview;
                camera.transform.position = new Vector3(1.5f, 8f, -3.5f);
                camera.transform.rotation = Quaternion.Euler(60f, 0f, 0f);
                var canvas = Spawn("Synthetic board canvas", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.worldCamera = camera;
                var canvasRect = (RectTransform)canvas.transform;
                canvasRect.sizeDelta = new Vector2(393f, 852f);
                canvasRect.position = camera.transform.position + camera.transform.forward * 8f;
                canvasRect.rotation = camera.transform.rotation;
                canvasRect.localScale = Vector3.one * 0.01f;
                var root = Spawn("Rezone test overlay", typeof(RectTransform));
                root.transform.SetParent(canvas.transform, false);
                var overlay = root.AddComponent(overlayType);
                var points = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/ScoreObjectiveIcon.png");
                var tiles = (List<GameObject>)typeof(GridController).GetField("instantiatedCells", Instance).GetValue(grid);
                var cellPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Cell/Cell.prefab");
                var tile = (GameObject)PrefabUtility.InstantiatePrefab(cellPrefab, scene);
                tiles.Add(tile);
                var tileRenderer = tile.GetComponentInChildren<MeshRenderer>();
                Material originalTileMaterial = tileRenderer.sharedMaterial;
                overlayType.GetMethod("Bind", Instance).Invoke(overlay, new object[] { session, game, canvas, camera, null, null, points, null, null });
                Check(root.transform.childCount == 2, "only objective cards are children of the overlay");
                Check(tileRenderer.sharedMaterial != originalTileMaterial &&
                    Mathf.Approximately(tileRenderer.sharedMaterial.GetFloat("_FlatZoneColor"), 1f) &&
                    tileRenderer.sharedMaterial.GetColor("_ZoneColor") == (Color)level.Rezones[0].Color,
                    "empty locked square uses the exact authored color in the flat shader path");
                var ui = root.GetComponentsInChildren<UnityEngine.UI.Graphic>(true);
                Check(ui.Length == 6 && ui.All(g => !g.raycastTarget), "each card has one background, one icon, and one goal label; no tap interception");
                Check(ui.OfType<UnityEngine.UI.Image>().Count(image => image.sprite == points) == 2, "score gates reuse the points sprite");
                var texts = root.GetComponentsInChildren<TMPro.TMP_Text>(true);
                Check(texts.Length == 2 && texts.Any(t => t.text == "100 / 200") && texts.Any(t => t.text == "100 / 400"), "actual session progress is the only copy on each card");
                Check(texts.All(t => ((RectTransform)t.transform.parent).sizeDelta == new Vector2(84f, 30f)), "district cards match main HUD width at one-row height");
                var perimeter = grid.GetComponentInChildren<MeshRenderer>(true);
                Check(perimeter != null && perimeter.sharedMaterial.shader.name == "CityBlocks/Rezone Perimeter" &&
                    !ShaderUtil.ShaderHasError(perimeter.sharedMaterial.shader) && perimeter.GetComponent<Collider>() == null,
                    "perimeter uses the world shader and has no tap collider");
                var mesh = perimeter.GetComponent<MeshFilter>().sharedMesh;
                Check(mesh.vertexCount == 72 && Mathf.Approximately(mesh.bounds.min.y, 0.015f) && Mathf.Approximately(mesh.bounds.max.y, 0.015f),
                    "eighteen perimeter edges on the board plane, without fill");
                game.state = GameController.GameState.start;
                overlayType.GetMethod("Refresh", Instance).Invoke(overlay, null);
                Check(texts.All(t => !t.gameObject.activeInHierarchy), "entry modal takes priority over district cards");
                game.state = GameController.GameState.play;
                overlayType.GetMethod("LateUpdate", Instance).Invoke(overlay, null);
                var rootRect = (RectTransform)root.transform;
                Check(texts.All(t => t.isActiveAndEnabled && t.transform.parent.localScale == Vector3.one &&
                    rootRect.rect.Contains(((RectTransform)t.transform.parent).anchoredPosition)), "locked objective cards reappear within HUD bounds after Play");
                game.score = 205;
                typeof(GridController).GetMethod("OpenCompletedRezones", Instance).Invoke(grid, new object[] { (Func<LevelObjective, bool>)session.IsObjectiveMet });
                Check(root.transform.childCount == 1 && !grid.IsRezoneLocked(0, 0) && grid.IsRezoneLocked(2, 3), "first wave removes only its own card and footprint");
                Check(tileRenderer.sharedMaterial == originalTileMaterial, "unlocked cell restores its exact original material");
                Check(mesh.vertexCount == 16, "remaining entry cell draws only its four perimeter edges");
                game.score = 450;
                typeof(GridController).GetMethod("OpenCompletedRezones", Instance).Invoke(grid, new object[] { (Func<LevelObjective, bool>)session.IsObjectiveMet });
                Check(root.transform.childCount == 0 && perimeter == null && mesh == null && !((Behaviour)overlay).enabled, "all-open state clears the world mesh and cards");
                return checks + " Rezone overlay assertions passed";
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                Object.DestroyImmediate(level);
            }
        }
    }
}
