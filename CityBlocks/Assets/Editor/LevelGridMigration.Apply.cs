using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace Editor
{
    public static partial class LevelGridMigration
    {
        [MenuItem("Assets/Create/City Blocks/Level Definition", false, 200)]
        public static void CreatePrefabLevel()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>(CityBlocks.EditorTools.BoardPiecePrefabSetup.CatalogPath);
            if (catalog == null || !catalog.IsValid(out _)) throw new InvalidOperationException("Prepare the board piece catalog before creating a level.");
            var level = ScriptableObject.CreateInstance<LevelDefinition>();
            var board = new List<PrefabGridRow>();
            for (int row = 0; row < level.rows; row++) board.Add(new PrefabGridRow(level.columns));
            var weights = new List<WeightedPrefabEntry>();
            for (int tower = 1; tower <= level.randomMaximumLevel; tower++)
                weights.Add(new WeightedPrefabEntry { prefab = catalog.FindTower(tower), weight = 1f });
            level.ConfigurePrefabData(catalog, board, new List<PrefabQueueEntry>(), weights, new List<LevelObjective>());
            level.showAdAfterWin = true;
            level.SynchronizeFirstWinCoins();
            ProjectWindowUtil.CreateAsset(level, "Level.asset");
        }

        [MenuItem("Tools/City Blocks/Levels/Migrate All Levels to Prefabs")]
        public static void ApplyPrefabMigration()
        {
            if (EditorApplication.isPlaying || EditorApplication.isCompiling) throw new InvalidOperationException("Migrate levels in Edit Mode after compilation.");
            var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>(CityBlocks.EditorTools.BoardPiecePrefabSetup.CatalogPath);
            var paths = AssetDatabase.FindAssets("t:LevelDefinition", new[] { "Assets/Resources/Levels" }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path).ToArray();
            var originals = new List<LevelDefinition>();
            var previews = new List<LevelDefinition>();
            string backup = "Library/LevelDefinitionPrefabMigration/BeforeStep4";
            try
            {
                // Complete every mapping before persisting even one asset.
                foreach (string path in paths)
                {
                    LevelDefinition level = AssetDatabase.LoadAssetAtPath<LevelDefinition>(path);
                    if (!TryCreatePrefabPreview(level, catalog, out LevelDefinition preview, out string error))
                        throw new InvalidOperationException("Migration aborted before writes: " + path + ": " + error);
                    originals.Add(level);
                    previews.Add(preview);
                }
                Directory.CreateDirectory(backup);
                foreach (string path in paths)
                {
                    string name = Path.GetFileName(path);
                    if (!File.Exists(backup + "/" + name)) { File.Copy(path, backup + "/" + name); File.Copy(path + ".meta", backup + "/" + name + ".meta"); }
                }
                int migrated = 0;
                for (int index = 0; index < originals.Count; index++)
                {
                    LevelDefinition level = originals[index];
                    if (level.UsesPrefabDefinition) continue; // Never repopulate cleared cells or overwrite later ad choices.
                    LevelDefinition preview = previews[index];
                    Undo.RecordObject(level, "Migrate level to prefab references");
                    var board = preview.PrefabGrid.Select(row => new PrefabGridRow { cells = (GameObject[])row.cells.Clone() }).ToList();
                    var ordered = preview.OrderedQueue.Select(entry => new PrefabQueueEntry { prefab = entry.prefab, tutorialSteps = new List<GameObject>(entry.tutorialSteps) }).ToList();
                    var weighted = preview.WeightedQueue.Select(entry => new WeightedPrefabEntry { prefab = entry.prefab, weight = entry.weight }).ToList();
                    var objectives = preview.objectives.Select(objective => new LevelObjective { type = objective.type, target = objective.target, towerPrefab = objective.towerPrefab, useRemovalTarget = objective.useRemovalTarget }).ToList();
                    level.ConfigurePrefabData(catalog, board, ordered, weighted, objectives);
                    // Preserve the asset's ad policy; catalog position is not a migration/reward identity.
                    level.SynchronizeFirstWinCoins();
                    // Retain the legacy readers in code, not stale parallel board/queue authoring data.
                    level.grid.Clear(); level.startingBlocks.Clear(); level.obstacles.Clear(); level.unavailableCells.Clear(); level.queue.Clear(); level.tutorialSteps.Clear();
                    EditorUtility.SetDirty(level);
                    AssetDatabase.SaveAssetIfDirty(level);
                    migrated++;
                }
                Debug.Log("[LevelPrefabMigration] Migrated " + migrated + " levels; " + paths.Length + " total validated. Backups: " + backup);
            }
            finally { foreach (LevelDefinition preview in previews) if (preview != null) UnityEngine.Object.DestroyImmediate(preview); }
        }
    }
}
