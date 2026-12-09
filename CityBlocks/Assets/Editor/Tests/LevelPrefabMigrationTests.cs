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
    public static class LevelPrefabMigrationTests
    {
        private static int _checks;
        [Serializable] private class ExportLevel { public int levelNumber; public RewardAmounts rewards; }
        [Serializable] private class ExportData { public int schemaVersion; public bool firstWinOnly; public ExportLevel[] levels; public RewardAmounts[] daily; }

        [MenuItem("Tools/City Blocks/Tests/Step 4 - Level Prefab Migration")]
        public static void VerifyAll()
        {
            _checks = 0;
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Run migration verification in Edit Mode.");
            var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
            var paths = AssetDatabase.FindAssets("t:LevelDefinition", new[] { "Assets/Resources/Levels" }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path).ToArray();
            var rawBeforeRepeat = paths.Select(File.ReadAllText).ToArray();
            var exported = JsonUtility.FromJson<ExportData>(File.ReadAllText(CityBlocks.EditorTools.RewardConfigurationExport.OutputPath));
            var beforeExport = JsonUtility.FromJson<ExportData>(File.ReadAllText("Library/LevelDefinitionPrefabMigration/BeforeStep4/RewardConfiguration.json"));
            Check(paths.Length == 100 && exported.levels.Length == 100, "All 100 levels and exported rewards present");
            Check(exported.firstWinOnly && exported.schemaVersion == beforeExport.schemaVersion, "First-win-only export contract preserved");
            Check(JsonUtility.ToJson(new DailyWrapper { days = exported.daily }) == JsonUtility.ToJson(new DailyWrapper { days = beforeExport.daily }), "Daily reward configuration unchanged");
            foreach (string path in paths)
            {
                LevelDefinition level = AssetDatabase.LoadAssetAtPath<LevelDefinition>(path);
                LevelDefinition legacy = ReadBaseline(path);
                LevelDefinition expected = null;
                try
                {
                    Check(level.UsesPrefabDefinition && level.IsValid(out _), "Migrated level valid " + level.levelNumber);
                    Check(File.ReadAllText(path + ".meta") == File.ReadAllText("Library/LevelDefinitionPrefabMigration/Baseline/" + Path.GetFileName(path) + ".meta"), "Level GUID preserved " + level.levelNumber);
                    Check(global::Editor.LevelGridMigration.TryCreatePrefabPreview(legacy, catalog, out expected, out _), "Baseline maps deterministically " + level.levelNumber);
                    ApplyApprovedAuthoredChanges(expected);
                    Check(level.levelNumber == legacy.levelNumber && level.columns == legacy.columns && level.rows == legacy.rows && level.moveLimit == legacy.moveLimit && level.difficulty == legacy.difficulty, "Level dimensions/rules preserved " + level.levelNumber);
                    for (int row = 0; row < level.rows; row++)
                        for (int column = 0; column < level.columns; column++)
                            Check(level.StartingPrefabAt(column, row) == expected.StartingPrefabAt(column, row), "Unmirrored cell " + level.levelNumber + "/" + column + "/" + row);
                    Check(level.OrderedQueue.Count == expected.OrderedQueue.Count && level.WeightedQueue.Count == expected.WeightedQueue.Count, "Queue sizes preserved " + level.levelNumber);
                    for (int index = 0; index < level.OrderedQueue.Count; index++)
                    {
                        Check(level.OrderedQueue[index].prefab == expected.OrderedQueue[index].prefab, "Exact queue order " + level.levelNumber + "/" + index);
                        Check(level.OrderedQueue[index].tutorialSteps.SequenceEqual(expected.OrderedQueue[index].tutorialSteps), "Entry tutorials preserved " + level.levelNumber + "/" + index);
                    }
                    for (int index = 0; index < level.WeightedQueue.Count; index++)
                        Check(level.WeightedQueue[index].prefab == expected.WeightedQueue[index].prefab && level.WeightedQueue[index].weight == 1f, "Equal legacy random distribution " + level.levelNumber + "/" + index);
                    Check(level.objectives.Count == legacy.objectives.Count, "No objectives added " + level.levelNumber);
                    for (int index = 0; index < level.objectives.Count; index++)
                    {
                        var objective = level.objectives[index];
                        Check(objective.type == legacy.objectives[index].type && objective.target == legacy.objectives[index].target, "Objective meaning preserved " + level.levelNumber + "/" + index);
                        if (objective.type == LevelObjectiveType.ReachTowerLevel) Check(objective.towerPrefab == catalog.FindTower(legacy.objectives[index].target), "Tower objective prefab " + level.levelNumber);
                    }
                    Check(level.showAdAfterWin == (level.levelNumber > 9), "After-win ad policy: levels 1–9 off, 10–100 on; level " + level.levelNumber);
                    Check(level.firstWinRewards.coins == level.FirstWinCoins, "Difficulty coin policy " + level.levelNumber);
                    Check(SameNonCoins(level.firstWinRewards, legacy.firstWinRewards), "Other level rewards unchanged " + level.levelNumber);
                    var exportedReward = exported.levels.Single(item => item.levelNumber == level.levelNumber).rewards;
                    Check(exportedReward.coins == level.FirstWinCoins && SameNonCoins(exportedReward, legacy.firstWinRewards), "Exported reward policy " + level.levelNumber);
                    Check(level.grid.Count == 0 && level.startingBlocks.Count == 0 && level.obstacles.Count == 0 && level.queue.Count == 0 && level.tutorialSteps.Count == 0 && level.unavailableCells.Count == 0, "Legacy parallel authoring retired " + level.levelNumber);
                    string json = JsonUtility.ToJson(level);
                    Check(level.IsValid(out _) && JsonUtility.ToJson(level) == json, "Validation is pure " + level.levelNumber);
                    UnityEditor.Editor inspector = UnityEditor.Editor.CreateEditor(level);
                    Check(inspector.GetType().FullName == "Editor.LevelDefinitionEditor", "Prefab custom Inspector registered " + level.levelNumber);
                    UnityEngine.Object.DestroyImmediate(inspector);
                }
                finally { UnityEngine.Object.DestroyImmediate(legacy); if (expected != null) UnityEngine.Object.DestroyImmediate(expected); }
            }
            global::Editor.LevelGridMigration.ApplyPrefabMigration();
            for (int index = 0; index < paths.Length; index++) Check(File.ReadAllText(paths[index]) == rawBeforeRepeat[index], "Migration rerun leaves bytes unchanged " + paths[index]);
            CityBlocks.EditorTools.LevelPrefabBuildValidation.ValidateAll();
            Check(true, "Build-time prefab/queue validation passed without a build");
            VerifyEditing(catalog);
            Directory.CreateDirectory("Library/LevelDefinitionPrefabMigration");
            File.WriteAllText("Library/LevelDefinitionPrefabMigration/step4-editmode-tests.txt", "PASS: " + _checks + " assertions. All 100 levels match the pre-migration semantic baseline; reward/ad changes are intentional.\n");
            Debug.Log("[Step4 Verification] PASS: " + _checks + " assertions. Badge visual/device verification remains separate.");
        }

        private static void VerifyEditing(BoardPieceCatalog catalog)
        {
            LevelDefinition level = ScriptableObject.CreateInstance<LevelDefinition>();
            try
            {
                Check(level.showAdAfterWin, "New assets default ad on");
                level.columns = level.rows = 3;
                level.ConfigurePrefabData(catalog, new List<PrefabGridRow> { new PrefabGridRow(3), new PrefabGridRow(3), new PrefabGridRow(3) }, new List<PrefabQueueEntry>(),
                    new List<WeightedPrefabEntry> { new WeightedPrefabEntry { prefab = catalog.FindTower(1) } }, new List<LevelObjective> { new LevelObjective { type = LevelObjectiveType.ReachScore, target = 10 } });
                level.PrefabGrid[0].cells[0] = catalog.FindTower(1); level.PrefabGrid[2].cells[2] = catalog.FindTower(2);
                level.ResizePrefabGrid(7, 7);
                Check(level.StartingPrefabAt(0, 0) == catalog.FindTower(1) && level.StartingPrefabAt(2, 2) == catalog.FindTower(2) && level.PrefabGrid[6].cells.Length == 7, "Resize retains asymmetric coordinates");
                level.ResizePrefabGrid(3, 3);
                Undo.IncrementCurrentGroup(); Undo.RecordObject(level, "Verify prefab cell edit");
                var data = new SerializedObject(level); data.FindProperty("_prefabGrid").GetArrayElementAtIndex(0).FindPropertyRelative("cells").GetArrayElementAtIndex(0).objectReferenceValue = null;
                data.ApplyModifiedProperties(); Undo.FlushUndoRecordObjects();
                Check(level.StartingPrefabAt(0, 0) == null, "Object field clears canonical cell");
                Undo.PerformUndo(); Check(level.StartingPrefabAt(0, 0) == catalog.FindTower(1), "Undo restores prefab cell");
                Undo.PerformRedo(); Check(level.StartingPrefabAt(0, 0) == null, "Redo clears prefab cell");
                level.SyncToGrid(); level.OnBeforeSerialize(); Check(level.StartingPrefabAt(0, 0) == null, "No legacy resurrection after clear/save");
                foreach (LevelDifficulty difficulty in Enum.GetValues(typeof(LevelDifficulty)))
                {
                    level.difficulty = difficulty; level.OnBeforeSerialize();
                    Check(level.firstWinRewards.coins == (difficulty == LevelDifficulty.Normal ? 20 : difficulty == LevelDifficulty.Hard ? 50 : 100), "Read-only coins follow difficulty " + difficulty);
                }
                ((List<PrefabQueueEntry>)level.OrderedQueue).Add(new PrefabQueueEntry { prefab = catalog.FindObstacle(BoardPieceKind.FixedUnbreakable) });
                Check(!level.IsValid(out string error) && error.Contains("fixed unbreakable"), "Forbidden ordered queue prefab reports an error");
                ((List<PrefabQueueEntry>)level.OrderedQueue).Clear();
                ((List<WeightedPrefabEntry>)level.WeightedQueue).Add(new WeightedPrefabEntry { prefab = catalog.FindObstacle(BoardPieceKind.FixedUnbreakable), weight = 0f });
                Check(!level.IsValid(out error) && error.Contains("fixed unbreakable"), "Forbidden zero-weight key reports an error");
            }
            finally { Undo.ClearUndo(level); UnityEngine.Object.DestroyImmediate(level); }
        }

        private static void ApplyApprovedAuthoredChanges(LevelDefinition expected)
        {
            if (expected.levelNumber != 4) return;
            GameObject breakable = expected.StartingPrefabAt(1, 1);
            if (breakable == null || expected.StartingPrefabAt(2, 1) != null ||
                breakable.GetComponent<BoardPieceDefinition>().Kind != BoardPieceKind.Breakable || breakable.GetComponent<BoardPieceDefinition>().Durability != 1)
                throw new InvalidOperationException("The original Level004 baseline no longer matches the specifically approved breakable move.");
            expected.PrefabGrid[1].cells[1] = null;
            expected.PrefabGrid[1].cells[2] = breakable;
        }

        public static string DescribeAuthoredChanges()
        {
            var changed = new List<string>();
            var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
            foreach (string guid in AssetDatabase.FindAssets("t:LevelDefinition", new[] { "Assets/Resources/Levels" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                LevelDefinition source = AssetDatabase.LoadAssetAtPath<LevelDefinition>(path);
                LevelDefinition legacy = ReadBaseline(path);
                LevelDefinition expected = null;
                try
                {
                    if (!global::Editor.LevelGridMigration.TryCreatePrefabPreview(legacy, catalog, out expected, out string error)) { changed.Add(source.levelNumber + ": baseline mapping error: " + error); continue; }
                    expected.name = source.name;
                    ApplyApprovedAuthoredChanges(expected);
                    expected.showAdAfterWin = source.showAdAfterWin;
                    expected.randomMaximumLevel = source.randomMaximumLevel;
                    expected.SynchronizeFirstWinCoins();
                    if (JsonUtility.ToJson(source) != JsonUtility.ToJson(expected)) changed.Add(source.levelNumber.ToString());
                }
                finally { UnityEngine.Object.DestroyImmediate(legacy); if (expected != null) UnityEngine.Object.DestroyImmediate(expected); }
            }
            return changed.Count == 0 ? "None" : string.Join(", ", changed);
        }

        private static LevelDefinition ReadBaseline(string path)
        {
            string basePath = "Library/LevelDefinitionPrefabMigration/Baseline/" + Path.GetFileName(path);
            var level = ScriptableObject.CreateInstance<LevelDefinition>();
            JsonUtility.FromJsonOverwrite(File.ReadAllText(basePath + ".json"), level);
            level.tutorialSteps = new List<GameObject>();
            string raw = File.ReadAllText(basePath);
            Match tutorial = Regex.Match(raw, @"(?ms)^  tutorialSteps:(.*?)(?=^  \w|\z)");
            foreach (Match guid in Regex.Matches(tutorial.Value, @"guid: ([a-f0-9]{32})"))
                level.tutorialSteps.Add(AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid.Groups[1].Value)));
            return level;
        }
        private static bool SameNonCoins(RewardAmounts a, RewardAmounts b) => a.deleteUses == b.deleteUses && a.levelUpUses == b.levelUpUses && a.lookAheadUses == b.lookAheadUses && a.extraTurnsUses == b.extraTurnsUses;
        private static void Check(bool condition, string message) { _checks++; if (!condition) throw new InvalidOperationException(message); }
        [Serializable] private class DailyWrapper { public RewardAmounts[] days; }
    }
}
