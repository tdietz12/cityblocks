using System;
using System.Collections.Generic;
using System.Reflection;
using Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace CityBlocks.EditorTests
{
    public static class ParkingLotCarTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        private static int _assertions;

        public static string RunAll()
        {
            _assertions = 0;
            var scene = EditorSceneManager.NewPreviewScene();
            var state = UnityEngine.Random.state;
            try
            {
                foreach (int capacity in new[] { 0, 1, 2, 4, 8, 12 })
                {
                    Check(BoardObstacle.ParkingCarCount(0, capacity) == 0, "Zero durability occupancy");
                    Check(BoardObstacle.ParkingCarCount(3, capacity) == capacity, "Three hits fills capacity");
                    Check(BoardObstacle.ParkingCarCount(4, capacity) == capacity, "Legacy four-hit capacity");
                    int one = capacity == 0 ? 0 : Mathf.Clamp(Mathf.RoundToInt(capacity * 0.25f), 1, capacity);
                    int two = capacity == 0 ? 0 : Mathf.Clamp(Mathf.RoundToInt(capacity * 0.6f), 1, capacity);
                    Check(BoardObstacle.ParkingCarCount(1, capacity) == one, "Quarter occupancy rounding");
                    Check(BoardObstacle.ParkingCarCount(2, capacity) == two, "Intermediate occupancy rounding");
                }

                GameObject lot = MakeObject("Test Lot", scene);
                var layout = lot.AddComponent<ParkingLotLayout>();
                var spots = new List<Transform>();
                for (int i = 0; i < 12; i++)
                {
                    var spot = MakeObject("Spot " + i, scene).transform;
                    spot.SetParent(lot.transform, false);
                    spot.localPosition = new Vector3(i * 2, 0.1f, 0);
                    spot.localRotation = Quaternion.Euler(0, i % 4 * 90, 0);
                    spots.Add(spot);
                }
                SetArray(layout, "_parkingSpots", spots.ToArray());
                Check(layout.IsValid(out _), "Valid marker layout");
                var external = MakeObject("External Spot", scene).transform;
                SetArray(layout, "_parkingSpots", new[] { spots[0], spots[0], null, lot.transform, external });
                Check(!layout.IsValid(out _), "Invalid markers diagnosed");
                Check(layout.GetValidSpots().Length == 1, "Null/duplicate/external/root markers filtered");
                SetArray(layout, "_parkingSpots", spots.ToArray());

                GameObject carA = MakeObject("Listed Car A", scene);
                GameObject carB = MakeObject("Listed Car B", scene);
                carA.AddComponent<BoxCollider>();
                carA.AddComponent<Rigidbody>();
                carA.AddComponent<ParkingLotLayout>(); // Decorative MonoBehaviour must be disabled before activation.
                carA.transform.localRotation = Quaternion.Euler(0, 20, 0);
                carA.transform.localScale = new Vector3(2, 1, 3);
                int seenA = 0, seenB = 0;
                var occupiedSubsets = new HashSet<string>();
                for (int iteration = 0; iteration < 32; iteration++)
                {
                    GameObject root = MakeObject("Test Obstacle", scene);
                    var obstacle = root.AddComponent<BoardObstacle>();
                    SetArray(obstacle, "_parkingLotTiles", new[] { lot });
                    SetArray(obstacle, "_carPrefabs", new[] { null, carA, carB, null });
                    SetVector(obstacle, "_parkingLotTileScale", Vector3.one * 0.5f);
                    SetVector(obstacle, "_parkingLotTilePosition", new Vector3(0.2f, 0.18f, -0.3f));
                    SetVector(obstacle, "_carScale", Vector3.one * 0.5f);
                    var definition = root.AddComponent<BoardPieceDefinition>();
                    var definitionData = new SerializedObject(definition);
                    definitionData.FindProperty("_kind").enumValueIndex = (int)BoardPieceKind.Breakable;
                    definitionData.FindProperty("_durability").intValue = 3;
                    definitionData.ApplyModifiedPropertiesWithoutUndo();
                    typeof(BoardObstacle).GetMethod("Awake", Flags).Invoke(obstacle, null);
                    Check(Count(obstacle) == 12, "Three-hit queue preview full");
                    obstacle.Initialize(BoardObstacleType.Breakable, 2, 3, 3, new Vector3(2, 0, 3));
                    var initial = Cars(obstacle);
                    var initialSet = new HashSet<GameObject>(initial);
                    var parents = new HashSet<Transform>();
                    foreach (GameObject car in initial)
                    {
                        Check(car != null && parents.Add(car.transform.parent), "One car per unique spot");
                        Check(car.transform.localPosition == Vector3.zero, "Car at marker origin");
                        Check(car.transform.parent.IsChildOf(root.transform), "Car belongs to lot");
                        if (car.name.StartsWith(carA.name))
                        {
                            seenA++;
                            Check(car.transform.localScale == new Vector3(1, 0.5f, 1.5f), "Car scale multiplier");
                            Check(Quaternion.Angle(car.transform.localRotation, carA.transform.localRotation) < 0.01f, "Prefab orientation preserved relative to marker");
                            Check(!car.GetComponent<Collider>().enabled, "Decorative collider disabled");
                            Check(car.GetComponent<Rigidbody>().isKinematic && !car.GetComponent<Rigidbody>().detectCollisions, "Decorative rigidbody disabled");
                            Check(!car.GetComponent<ParkingLotLayout>().enabled, "Decorative script disabled");
                        }
                        else { seenB++; Check(car.name.StartsWith(carB.name), "Only listed cars selected"); }
                    }
                    var lotInstance = root.transform.GetChild(0);
                    Check(lotInstance.localPosition == new Vector3(0.2f, 0.18f, -0.3f), "Tile offset preserved");
                    Check(lotInstance.localScale == Vector3.one * 0.5f, "Tile size preserved");
                    var rotation = lotInstance.localRotation;
                    string rngBefore = JsonUtility.ToJson(UnityEngine.Random.state);
                    Check(!obstacle.Damage() && Count(obstacle) == 7, "Two hits leaves approximately 60 percent");
                    foreach (var car in Cars(obstacle)) if (car != null) Check(initialSet.Contains(car), "Two-hit survivors are original cars");
                    Check(!obstacle.Damage() && Count(obstacle) == 3, "One hit leaves 25 percent");
                    var subset = new List<string>();
                    foreach (var car in Cars(obstacle)) if (car != null) { Check(initialSet.Contains(car), "One-hit survivors keep identity"); subset.Add(car.transform.parent.name); }
                    subset.Sort(); occupiedSubsets.Add(string.Join(",", subset));
                    obstacle.Initialize(BoardObstacleType.Breakable, 2, 3, 1, new Vector3(2, 0, 3));
                    Check(Count(obstacle) == 3 && Quaternion.Angle(lotInstance.localRotation, rotation) < 0.01f, "Reinitialize does not reroll or duplicate");
                    obstacle.MoveTo(2, new Vector3(2, 0, 2));
                    Check(Count(obstacle) == 3, "Movement does not reroll cars");
                    Check(obstacle.Damage() && Count(obstacle) == 0, "Final hit clears every car");
                    Check(JsonUtility.ToJson(UnityEngine.Random.state) == rngBefore, "Car updates do not consume gameplay RNG");
                    Check(root.transform.childCount == 1 && root.transform.localScale == Vector3.one, "Obstacle transform unchanged");
                    Object.DestroyImmediate(root);
                }
                Check(seenA > 0 && seenB > 0, "Both listed car models sampled");
                Check(occupiedSubsets.Count > 1, "Different random occupied spots sampled");

                GameObject restoredRoot = MakeObject("Restored obstacle", scene);
                var restored = restoredRoot.AddComponent<BoardObstacle>();
                SetArray(restored, "_parkingLotTiles", new[] { lot });
                SetArray(restored, "_carPrefabs", new[] { carA });
                restored.Initialize(BoardObstacleType.Breakable, 0, 0, 1, Vector3.zero);
                Check(Count(restored) == 3, "Saved one-hit durability populates quarter lot");
                var restoredCars = new HashSet<GameObject>(Cars(restored));
                restored.Initialize(BoardObstacleType.Breakable, 0, 0, 1, Vector3.zero);
                foreach (var car in Cars(restored)) if (car != null) Check(restoredCars.Contains(car), "Resume initialization keeps survivors");

                foreach (BoardObstacleType type in new[] { BoardObstacleType.FixedUnbreakable, BoardObstacleType.FallingUnbreakable })
                {
                    var root = MakeObject("Nonbreakable", scene); var item = root.AddComponent<BoardObstacle>();
                    SetArray(item, "_parkingLotTiles", new[] { lot }); SetArray(item, "_carPrefabs", new[] { carA });
                    item.Initialize(type, 0, 0, 0, Vector3.zero); Check(root.transform.childCount == 0, "No cars or lots on other obstacle kinds");
                }
                var emptyRoot = MakeObject("Empty cars", scene); var empty = emptyRoot.AddComponent<BoardObstacle>();
                SetArray(empty, "_parkingLotTiles", new[] { lot }); SetArray(empty, "_carPrefabs", new GameObject[] { null });
                empty.Initialize(BoardObstacleType.Breakable, 0, 0, 3, Vector3.zero);
                Check(Count(empty) == 0, "All-null car list safe");
                var missingRoot = MakeObject("Missing lot", scene); var missing = missingRoot.AddComponent<BoardObstacle>();
                SetArray(missing, "_carPrefabs", new[] { carA }); missing.Initialize(BoardObstacleType.Breakable, 0, 0, 3, Vector3.zero);
                Check(Count(missing) == 0, "Missing tile safe");

                foreach (string suffix in new[] { "001", "002", "004" })
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Obstacles/ParkingLots/ParkingLot" + suffix + ".prefab");
                    Check(PrefabUtility.GetPrefabAssetType(prefab) == PrefabAssetType.Variant, "Lot preserves source prefab link");
                    var authored = prefab.GetComponent<ParkingLotLayout>();
                    Check(authored.IsValid(out _), "Authored variant marker references valid");
                    Check(authored.GetValidSpots().Length == (suffix == "001" ? 17 : 16), "Authored marker capacity");
                }
                foreach (string name in new[] { "BreakableCell", "BreakableCell2", "BreakableCell3" })
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Obstacles/" + name + ".prefab");
                    var data = new SerializedObject(prefab.GetComponent<BoardObstacle>());
                    Vector3 scale = data.FindProperty("_parkingLotTileScale").vector3Value;
                    Check(scale.x > 0f && scale.y > 0f && scale.z > 0f, "Authored parking lot scale is positive");
                    var carPool = data.FindProperty("_carPrefabs");
                    for (int i = 0; i < carPool.arraySize; i++)
                    {
                        var car = carPool.GetArrayElementAtIndex(i);
                        Check(car.objectReferenceValue == null || PrefabUtility.IsPartOfPrefabAsset(car.objectReferenceValue),
                            "Assigned parking cars reference prefab assets");
                    }
                    var tiles = data.FindProperty("_parkingLotTiles");
                    Check(tiles.arraySize == 3, "User lot list length retained");
                    for (int i = 0; i < tiles.arraySize; i++)
                        Check(((GameObject)tiles.GetArrayElementAtIndex(i).objectReferenceValue).GetComponent<ParkingLotLayout>() != null, "Variant layout inherited");
                }
                CheckProjectedHits(scene, lot, carA);
                return "PASS: " + _assertions + " assertions; parking occupancy, stable survivors, merge-time projections, deferred board clears, preview/resume, transforms, decorative physics, RNG isolation and serialized variants.";
            }
            finally
            {
                UnityEngine.Random.state = state;
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void CheckProjectedHits(Scene scene, GameObject lot, GameObject carPrefab)
        {
            var root = MakeObject("Projected lot", scene);
            var obstacle = root.AddComponent<BoardObstacle>();
            SetArray(obstacle, "_parkingLotTiles", new[] { lot });
            SetArray(obstacle, "_carPrefabs", new[] { carPrefab });
            obstacle.Initialize(BoardObstacleType.Breakable, 1, 1, 2, Vector3.zero);

            var gridRoot = MakeObject("Projected board", scene);
            gridRoot.SetActive(false);
            var grid = gridRoot.AddComponent<GridController>();
            var obstacles = new BoardObstacle[4, 6];
            obstacles[1, 1] = obstacle;
            typeof(GridController).GetField("obstacles", Flags).SetValue(grid, obstacles);
            var run = new LevelRunData();
            grid.BindObstacleProgress(run);
            var before = (GameObject[])Cars(obstacle).Clone();
            var footprint = new[] { new Vector2Int(0, 1), new Vector2Int(1, 0), new Vector2Int(0, 0) };
            var preview = typeof(GridController).GetMethod("PreviewAdjacentParkingHits", Flags);
            var cancel = typeof(GridController).GetMethod("CancelAdjacentParkingHitPreviews", Flags);

            preview.Invoke(grid, new object[] { new[] { new Vector2Int(0, 0) }, 0.12f });
            Check(Count(obstacle) == 7, "Diagonal contact alone does not start a departure");
            preview.Invoke(grid, new object[] { footprint, 0.12f });
            Check(Count(obstacle) == 3 && obstacle.Durability == 2 && run.breakablesRemoved == 0,
                "Multiple adjacent cells project one hit without changing durability or objectives");
            for (int i = 0; i < 3; i++) Check(Cars(obstacle)[i] == before[i], "Projected hit preserves parked survivors");
            cancel.Invoke(grid, new object[] { footprint });
            Check(Count(obstacle) == 7 && obstacle.Durability == 2, "Interrupted merge restores parked count");
            preview.Invoke(grid, new object[] { footprint, 0.12f });
            preview.Invoke(grid, new object[] { footprint, 0.12f });
            Check(Count(obstacle) == 0 && obstacle.Durability == 2 && obstacles[1, 1] == obstacle && run.breakablesRemoved == 0,
                "Final visual departure leaves the cell and objective intact until damage commit");
            Check(grid.DamageAdjacentBreakables(footprint, false, false).Count == 0 && obstacle.Durability == 1 && Count(obstacle) == 0,
                "First committed chain hit does not restore or rerun a later projected departure");
            var cleared = grid.DamageAdjacentBreakables(footprint, false, false);
            Check(cleared.Count == 1 && cleared[0] == 1 && obstacles[1, 1] == null && run.breakablesRemoved == 1,
                "Final committed hit clears its original column and records one removal");
        }
 
        private static GameObject MakeObject(string name, Scene scene)
        {
            var item = new GameObject(name);
            SceneManager.MoveGameObjectToScene(item, scene);
            return item;
        }
        private static void SetArray(UnityEngine.Object target, string field, UnityEngine.Object[] values)
        {
            var so = new SerializedObject(target); var array = so.FindProperty(field); array.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void SetVector(UnityEngine.Object target, string field, Vector3 value)
        {
            var so = new SerializedObject(target); so.FindProperty(field).vector3Value = value; so.ApplyModifiedPropertiesWithoutUndo();
        }
        private static GameObject[] Cars(BoardObstacle obstacle)
        {
            return (GameObject[])typeof(BoardObstacle).GetField("_parkedCars", Flags).GetValue(obstacle) ?? new GameObject[0];
        }
        private static int Count(BoardObstacle obstacle)
        {
            int count = 0; foreach (var car in Cars(obstacle)) if (car != null && car.activeSelf) count++; return count;
        }
        private static void Check(bool condition, string message)
        {
            _assertions++; if (!condition) throw new InvalidOperationException("Parking cars: " + message);
        }
    }
}
