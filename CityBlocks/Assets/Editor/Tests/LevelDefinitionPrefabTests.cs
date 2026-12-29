using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    public static class LevelDefinitionPrefabTests
    {
        private static int _assertions;
        private static readonly List<string> _logs = new List<string>();
        private const string Baseline = "Library/LevelDefinitionPrefabMigration/Baseline/";

        [MenuItem("Tools/City Blocks/Tests/Level Definition Prefab Schema")]
        public static void Run()
        {
            _assertions = 0;
            _logs.Clear();
            var temporary = new List<UnityEngine.Object>();
            try
            {
                Check(!EditorApplication.isPlaying && !EditorApplication.isCompiling, "Edit Mode and clean compilation");
                BoardPieceCatalog catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>(EditorTools.BoardPiecePrefabSetup.CatalogPath);
                Check(catalog != null && catalog.IsValid(out _), "Catalog validates");
                Check(catalog.Prefabs.Count == 36, "30 numbered towers and 6 obstacles registered");
                Check(catalog.Resolve("stadium") == catalog.FindObstacle(BoardPieceKind.Stadium) && catalog.Resolve("stadium") != null,
                    "Stadium is registered under its stable identity");
                for (int towerLevel = 1; towerLevel <= 30; towerLevel++)
                {
                    string path = "Assets/Resources/" + towerLevel + ".prefab";
                    GameObject prefab = catalog.FindTower(towerLevel);
                    Check(prefab != null && AssetDatabase.GetAssetPath(prefab) == path, "Original tower prefab " + towerLevel);
                    Check(BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out _) && piece.SaveId == "tower-" + towerLevel && piece.CanEnterQueue, "Tower identity " + towerLevel);
                    Check(catalog.Resolve(piece.SaveId) == prefab, "Save-ID resolution " + towerLevel);
                    Check(File.ReadAllText(path + ".meta") == File.ReadAllText(Baseline + "Towers/" + towerLevel + ".prefab.meta"), "Tower GUID preserved " + towerLevel);
                    string before = File.ReadAllText(Baseline + "Towers/" + towerLevel + ".prefab");
                    string after = File.ReadAllText(path);
                    foreach (int type in new[] { 4, 23, 33, 1001 })
                        Check(Documents(before, type) == Documents(after, type), "Tower art/transform documents preserved " + towerLevel + " / " + type);
                    Check(prefab.GetComponentsInChildren<Collider>(true).Length == 0, "No unrelated tower colliders added " + towerLevel);
                }
                for (int hits = 1; hits <= 3; hits++)
                {
                    GameObject prefab = catalog.FindObstacle(BoardPieceKind.Breakable, hits);
                    Check(prefab != null && prefab.GetComponent<BoardPieceDefinition>().Durability == hits, "Breakable default " + hits);
                    var data = new SerializedObject(prefab.GetComponent<BoardObstacle>());
                    SerializedProperty pips = data.FindProperty("durabilityPips");
                    int active = 0;
                    for (int index = 0; index < pips.arraySize; index++)
                        if (((GameObject)pips.GetArrayElementAtIndex(index).objectReferenceValue).activeSelf) active++;
                    Check(active == hits, "Breakable visible pips " + hits);
                    if (hits > 1) Check(PrefabUtility.GetPrefabAssetType(prefab) == PrefabAssetType.Variant, "Breakable is inherited variant " + hits);
                }
                foreach (string name in new[] { "BreakableCell", "FixedUnbreakableCell", "FallingUnbreakableCell" })
                    Check(File.ReadAllText("Assets/Prefabs/Obstacles/" + name + ".prefab.meta") == File.ReadAllText(Baseline + name + ".prefab.meta"), "Obstacle GUID preserved " + name);

                LevelDefinition level = MakeLevel(catalog);
                temporary.Add(level);
                Check(level.IsValid(out _), "Empty canonical board validates");
                Check(level.RequiredRemovalCount(BoardPieceKind.Breakable) == 0, "Empty board has no removal sources");
                GameObject one = catalog.FindTower(1);
                GameObject two = catalog.FindTower(2);
                var weighted = (List<WeightedPrefabEntry>)level.WeightedQueue;
                weighted.Clear();
                weighted.Add(new WeightedPrefabEntry { prefab = one, weight = 1f });
                weighted.Add(new WeightedPrefabEntry { prefab = two, weight = 2f });
                Check(level.SelectWeightedPrefab(0d) == one && level.SelectWeightedPrefab(0.333d) == one && level.SelectWeightedPrefab(1d / 3d) == two && level.SelectWeightedPrefab(0.999999d) == two, "1:2 selection boundaries");
                int count = 0;
                var random = new System.Random(12345);
                for (int index = 0; index < 6000; index++) if (level.SelectWeightedPrefab(random.NextDouble()) == one) count++;
                Check(Math.Abs(count / 6000d - 1d / 3d) < 0.03d, "Fixed-seed 1:2 distribution");
                weighted[1].weight = 1f;
                Check(level.SelectWeightedPrefab(0.499d) == one && level.SelectWeightedPrefab(0.5d) == two, "Equal-weight boundaries");
                weighted[0].weight = 0f;
                Check(level.SelectWeightedPrefab(0d) == two, "Zero-weight exclusion");
                foreach (float invalid in new[] { -1f, float.NaN, float.PositiveInfinity })
                {
                    weighted[0].weight = invalid;
                    Check(!level.IsValid(out _), "Reject invalid weight " + invalid);
                }
                weighted[0].weight = 0f;
                weighted[1].weight = 0f;
                Check(!level.IsValid(out _), "Reject all-zero distribution");
                weighted[0].weight = 1f;
                weighted[1].weight = 1f;
                weighted.Add(new WeightedPrefabEntry { prefab = one, weight = 1f });
                Check(!level.IsValid(out _), "Reject duplicate weighted key");
                weighted.RemoveAt(2);
                weighted.Clear();
                Check(!level.IsValid(out _), "Reject empty random table");
                weighted.Add(new WeightedPrefabEntry { prefab = one, weight = 1f });
                ExpectThrows(() => level.SelectWeightedPrefab(1d), "Reject sample outside [0,1)");

                GameObject fixedSteel = catalog.FindObstacle(BoardPieceKind.FixedUnbreakable);
                GameObject breakable = catalog.FindObstacle(BoardPieceKind.Breakable, 3);
                GameObject falling = catalog.FindObstacle(BoardPieceKind.FallingUnbreakable);
                var ordered = (List<PrefabQueueEntry>)level.OrderedQueue;
                level.PrefabGrid[0].cells[0] = fixedSteel;
                Check(level.IsValid(out _), "Fixed unbreakable allowed on board");
                ordered.Add(new PrefabQueueEntry { prefab = fixedSteel });
                Check(!level.IsValid(out string orderedError) && orderedError.Contains("fixed unbreakable") && orderedError.Contains("0") && orderedError.Contains(fixedSteel.name), "Fixed unbreakable ordered-queue error identifies offender");
                ExpectThrows(() => level.SelectWeightedPrefab(0d), "Runtime selection refuses forbidden ordered entry");
                ordered.Clear();
                weighted.Add(new WeightedPrefabEntry { prefab = fixedSteel, weight = 0f });
                Check(!level.IsValid(out string weightError) && weightError.Contains("fixed unbreakable"), "Zero-weight fixed unbreakable forbidden");
                weighted.RemoveAt(1);
                ordered.Add(new PrefabQueueEntry { prefab = breakable });
                ordered.Add(new PrefabQueueEntry { prefab = breakable });
                ordered.Add(new PrefabQueueEntry { prefab = falling });
                Check(level.IsValid(out _), "Allowed obstacles and repeated ordered prefab");
                ordered[0].tutorialSteps.Add(null);
                Check(!level.IsValid(out _), "Missing tutorial reference rejected");
                ordered[0].tutorialSteps.Clear();
                Check(level.RequiredRemovalCount(BoardPieceKind.Breakable) == 2 && level.RequiredRemovalCount(BoardPieceKind.FallingUnbreakable) == 1, "Future ordered entries counted separately");
                level.PrefabGrid[1].cells[1] = breakable;
                Check(level.RequiredRemovalCount(BoardPieceKind.Breakable) == 3, "Starting and ordered source total");
                level.ResizePrefabGrid(7, 7);
                Check(level.PrefabGrid.Count == 7 && level.PrefabGrid[6].cells.Length == 7 && level.StartingPrefabAt(1, 1) == breakable, "Resize preserves overlapping coordinates");
                level.ResizePrefabGrid(3, 3);
                level.PrefabGrid[0].cells[0] = null;
                level.PrefabGrid[1].cells[1] = null;
                level.startingBlocks.Add(new StartingBlock { column = 1, row = 1, towerLevel = 9 });
                level.SyncToGrid();
                level.SyncFromGrid();
                level.OnBeforeSerialize();
                Check(level.StartingPrefabAt(1, 1) == null, "Cleared canonical cell not resurrected by legacy data/callbacks");
                level.unavailableCells.Add(new Vector2Int(0, 0));
                Check(level.IsAvailable(0, 0), "New grid has no legacy hole behavior");

                foreach (LevelObjectiveType type in new[] { LevelObjectiveType.RemoveAllBreakables, LevelObjectiveType.RemoveAllFallingUnbreakables })
                {
                    BoardPieceKind kind = type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable;
                    GameObject prefab = type == LevelObjectiveType.RemoveAllBreakables ? breakable : falling;
                    var objective = new LevelObjective { type = type, useRemovalTarget = false, target = -4 };
                    level.objectives = new List<LevelObjective> { objective };
                    Check(level.IsValid(out _), "No-target finite objective ignores numeric field " + type);
                    weighted.Add(new WeightedPrefabEntry { prefab = prefab, weight = 1f });
                    Check(!level.IsValid(out string error) && error.Contains("requires a target"), "No-target random source forbidden " + type);
                    objective.useRemovalTarget = true;
                    objective.target = 4;
                    Check(level.IsValid(out _), "Target permitted with random source " + type);
                    objective.target = 0;
                    Check(!level.IsValid(out _), "Positive removal target required " + type);
                    objective.target = 4;
                    weighted[1].weight = 0f;
                    Check(!level.IsValid(out _), "Unreachable finite removal target rejected " + type);
                    objective.target = level.RequiredRemovalCount(kind);
                    Check(level.IsValid(out _), "Finite target supported " + type);
                    objective.useRemovalTarget = false;
                    Check(level.IsValid(out _), "Zero-weight obstacle source does not require target " + type);
                    weighted.RemoveAt(1);
                }
                level.objectives = new List<LevelObjective> { new LevelObjective { type = LevelObjectiveType.ReachTowerLevel, towerPrefab = fixedSteel } };
                Check(!level.IsValid(out _), "Reach Tower rejects obstacles");
                level.objectives[0].towerPrefab = one;
                Check(level.IsValid(out _), "Reach Tower uses numbered prefab");
                foreach (LevelDifficulty difficulty in Enum.GetValues(typeof(LevelDifficulty)))
                {
                    level.difficulty = difficulty;
                    Check(level.FirstWinCoins == (difficulty == LevelDifficulty.Normal ? 20 : difficulty == LevelDifficulty.Hard ? 50 : 100), "Difficulty-derived first-win coins " + difficulty);
                }
                string json = JsonUtility.ToJson(level);
                Check(level.IsValid(out _) && JsonUtility.ToJson(level) == json, "Validation does not mutate canonical definition");
                var duplicateCatalog = ScriptableObject.CreateInstance<BoardPieceCatalog>();
                temporary.Add(duplicateCatalog);
                var catalogData = new SerializedObject(duplicateCatalog);
                catalogData.FindProperty("_prefabs").arraySize = 2;
                for (int index = 0; index < 2; index++) catalogData.FindProperty("_prefabs").GetArrayElementAtIndex(index).objectReferenceValue = one;
                catalogData.ApplyModifiedPropertiesWithoutUndo();
                Check(!duplicateCatalog.IsValid(out _), "Duplicate catalog IDs rejected");
                Check(catalog.Resolve("unknown-id") == null, "Unknown IDs do not substitute a tower");

                int levelCount = 0;
                foreach (string path in AssetDatabase.FindAssets("t:LevelDefinition", new[] { "Assets/Resources/Levels" }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p))
                {
                    LevelDefinition source = AssetDatabase.LoadAssetAtPath<LevelDefinition>(path);
                    string raw = File.ReadAllText(path);
                    if (source.UsesPrefabDefinition)
                    {
                        Check(source.IsValid(out _), "Migrated schema validates " + source.levelNumber);
                        string currentJson = JsonUtility.ToJson(source);
                        Check(global::Editor.LevelGridMigration.TryCreatePrefabPreview(source, catalog, out LevelDefinition migratedPreview, out _), "Migrated preview validates " + source.levelNumber);
                        temporary.Add(migratedPreview);
                        migratedPreview.name = source.name;
                        Check(JsonUtility.ToJson(migratedPreview) == currentJson, "Migrated preview preserves canonical data " + source.levelNumber);
                        Check(File.ReadAllText(path) == raw, "Schema checks do not write migrated assets " + source.levelNumber);
                        levelCount++;
                        continue;
                    }
                    Check(raw == File.ReadAllText(Baseline + Path.GetFileName(path)), "Published level bytes unchanged " + source.levelNumber);
                    Check(source.FormatVersion == 0 && source.IsValid(out _), "Legacy level still validates " + source.levelNumber);
                    Check(global::Editor.LevelGridMigration.TryCreatePrefabPreview(source, catalog, out LevelDefinition preview, out string error), "Dry migration " + source.levelNumber + ": " + error);
                    temporary.Add(preview);
                    Check(preview.levelNumber == source.levelNumber && preview.columns == source.columns && preview.rows == source.rows && preview.moveLimit == source.moveLimit && preview.difficulty == source.difficulty, "Level dimensions/rules preserved " + source.levelNumber);
                    Check(preview.OrderedQueue.Count == source.queue.Count && preview.WeightedQueue.Count == source.randomMaximumLevel, "Queue dimensions preserved " + source.levelNumber);
                    for (int index = 0; index < source.queue.Count; index++) Check(preview.OrderedQueue[index].prefab == catalog.FindTower(source.queue[index].exactLevel), "Ordered sequence preserved " + source.levelNumber + "/" + index);
                    for (int index = 0; index < source.randomMaximumLevel; index++) Check(preview.WeightedQueue[index].prefab == catalog.FindTower(index + 1) && preview.WeightedQueue[index].weight == 1f, "Random range preserved " + source.levelNumber + "/" + index);
                    foreach (StartingBlock block in source.startingBlocks) Check(preview.StartingPrefabAt(block.column, block.row) == catalog.FindTower(block.towerLevel), "Starting tower coordinate preserved " + source.levelNumber);
                    foreach (LevelObstacle obstacle in source.obstacles)
                    {
                        BoardPieceKind kind = obstacle.type == BoardObstacleType.Breakable ? BoardPieceKind.Breakable : obstacle.type == BoardObstacleType.FixedUnbreakable ? BoardPieceKind.FixedUnbreakable : BoardPieceKind.FallingUnbreakable;
                        Check(preview.StartingPrefabAt(obstacle.column, obstacle.row) == catalog.FindObstacle(kind, obstacle.durability), "Obstacle coordinate/durability preserved " + source.levelNumber);
                    }
                    Check(preview.objectives.Count == source.objectives.Count, "No objectives added " + source.levelNumber);
                    for (int index = 0; index < source.objectives.Count; index++)
                    {
                        Check(preview.objectives[index].type == source.objectives[index].type && preview.objectives[index].target == source.objectives[index].target, "Objective preserved " + source.levelNumber + "/" + index);
                        if (source.objectives[index].type == LevelObjectiveType.ReachTowerLevel) Check(preview.objectives[index].towerPrefab == catalog.FindTower(source.objectives[index].target), "Objective prefab mapped " + source.levelNumber);
                    }
                    Check(preview.showAdAfterWin == source.showAdAfterWin && JsonUtility.ToJson(preview.firstWinRewards) == JsonUtility.ToJson(source.firstWinRewards), "Reward/ad edits deferred until migration " + source.levelNumber);
                    if (source.tutorialSteps.Count > 0) Check(preview.OrderedQueue[0].tutorialSteps.SequenceEqual(source.tutorialSteps), "Tutorial mapped to first exact entry");
                    string previewJson = JsonUtility.ToJson(preview);
                    Check(global::Editor.LevelGridMigration.TryCreatePrefabPreview(preview, catalog, out LevelDefinition repeat, out _), "Version-aware repeat migration " + source.levelNumber);
                    temporary.Add(repeat);
                    repeat.name = preview.name;
                    Check(JsonUtility.ToJson(repeat) == previewJson, "Migration idempotence " + source.levelNumber);
                    Check(File.ReadAllText(path) == raw && !EditorUtility.IsDirty(source), "Dry migration does not write/dirty source " + source.levelNumber);
                    levelCount++;
                }
                Check(levelCount == 100, "All 100 levels checked");
                LevelDefinition legacy = ScriptableObject.CreateInstance<LevelDefinition>();
                temporary.Add(legacy);
                legacy.objectives.Add(new LevelObjective { type = LevelObjectiveType.ReachScore, target = 1 });
                legacy.unavailableCells.Add(new Vector2Int(0, 0));
                Check(!global::Editor.LevelGridMigration.TryCreatePrefabPreview(legacy, catalog, out _, out string holeError) && holeError.Contains("unavailable"), "Legacy holes block conversion");
                legacy.unavailableCells.Clear();
                legacy.ResizeGrid(legacy.columns, legacy.rows);
                legacy.grid[0].cells[0] = "Hole";
                Check(!global::Editor.LevelGridMigration.TryCreatePrefabPreview(legacy, catalog, out _, out _), "Legacy hole tokens block conversion");
                legacy.grid[0].cells[0] = "unmapped building";
                Check(!global::Editor.LevelGridMigration.TryCreatePrefabPreview(legacy, catalog, out _, out _), "Unknown strings never silently disappear");
                legacy.grid[0].cells[0] = string.Empty;
                legacy.queue.Add(new QueueEntry { type = QueueEntryType.RandomRange });
                Check(!global::Editor.LevelGridMigration.TryCreatePrefabPreview(legacy, catalog, out _, out _), "Unexpected random scripted entry blocks conversion");
                Check(LevelCatalog.Levels.Count == 100, "Runtime catalog remains intact");
                if (LevelCatalog.Levels.All(definition => definition.UsesPrefabDefinition)) LevelPrefabMigrationTests.VerifyAll();
                _logs.Add("PASS: " + _assertions + " schema assertions. The migrated catalog additionally passed the complete semantic-baseline migration suite.");
                Debug.Log("[LevelDefinitionPrefabTests] " + _logs[_logs.Count - 1]);
            }
            catch (Exception exception)
            {
                _logs.Add("FAIL after " + _assertions + " assertions: " + exception);
                Debug.LogError("[LevelDefinitionPrefabTests] " + exception);
                throw;
            }
            finally
            {
                foreach (UnityEngine.Object item in temporary) if (item != null) UnityEngine.Object.DestroyImmediate(item);
                Directory.CreateDirectory("Library/LevelDefinitionPrefabMigration");
                File.WriteAllText("Library/LevelDefinitionPrefabMigration/step1-tests.txt", string.Join("\n", _logs));
            }
        }

        private static LevelDefinition MakeLevel(BoardPieceCatalog catalog)
        {
            var level = ScriptableObject.CreateInstance<LevelDefinition>();
            level.hideFlags = HideFlags.HideAndDontSave;
            level.columns = 3;
            level.rows = 3;
            var grid = new List<PrefabGridRow>();
            for (int row = 0; row < 3; row++) grid.Add(new PrefabGridRow(3));
            level.ConfigurePrefabData(catalog, grid, new List<PrefabQueueEntry>(), new List<WeightedPrefabEntry> { new WeightedPrefabEntry { prefab = catalog.FindTower(1), weight = 1f } },
                new List<LevelObjective> { new LevelObjective { type = LevelObjectiveType.ReachScore, target = 10 } });
            return level;
        }

        private static void Check(bool condition, string label)
        {
            _assertions++;
            if (!condition) throw new InvalidOperationException(label);
        }

        private static void ExpectThrows(Action action, string label)
        {
            bool threw = false;
            try { action(); }
            catch (ArgumentException) { threw = true; }
            catch (InvalidOperationException) { threw = true; }
            Check(threw, label);
        }

        private static string Documents(string text, int classId)
        {
            // Unity's prefab saver wraps inline reference maps and quotes array property paths.
            // Normalize only those representation differences; compare every property value and document ID.
            text = text.Replace("\r\n", "\n");
            text = Regex.Replace(text, @"(?s)\{[^{}]*\}", match => Regex.Replace(match.Value, @"\s+", " "));
            text = Regex.Replace(text, @"(?m)^(\s*propertyPath: )'([^'\n]*)'$", "$1$2");
            return string.Join("\n", Regex.Matches(text, @"(?ms)^--- !u!" + classId + @" .*?(?=^--- !u!|\z)").Cast<Match>().Select(match => match.Value.TrimEnd()).OrderBy(value => value, StringComparer.Ordinal));
        }
    }
}
