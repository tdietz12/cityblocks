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
        [MenuItem("Tools/City Blocks/Levels/Dry Run Prefab Migration")]
        public static void DryRunPrefabMigration()
        {
            BoardPieceCatalog catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>(CityBlocks.EditorTools.BoardPiecePrefabSetup.CatalogPath);
            int converted = 0;
            var report = new System.Text.StringBuilder();
            foreach (string path in AssetDatabase.FindAssets("t:LevelDefinition", new[] { "Assets/Resources/Levels" }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p))
            {
                LevelDefinition source = AssetDatabase.LoadAssetAtPath<LevelDefinition>(path);
                if (!TryCreatePrefabPreview(source, catalog, out LevelDefinition preview, out string error))
                    report.AppendLine("ERROR " + path + ": " + error);
                else
                {
                    converted++;
                    report.AppendLine("OK " + path + ": version=" + preview.FormatVersion + ", ordered=" + preview.OrderedQueue.Count + ", weighted=" + preview.WeightedQueue.Count);
                    UnityEngine.Object.DestroyImmediate(preview);
                }
            }
            Directory.CreateDirectory("Library/LevelDefinitionPrefabMigration");
            File.WriteAllText("Library/LevelDefinitionPrefabMigration/dry-run.txt", report.ToString());
            Debug.Log("[LevelPrefabMigration] Dry run: " + converted + " levels passed. No level assets were written. Report: Library/LevelDefinitionPrefabMigration/dry-run.txt");
        }

        public static bool TryCreatePrefabPreview(LevelDefinition source, BoardPieceCatalog catalog, out LevelDefinition preview, out string error)
        {
            preview = null;
            if (source == null || catalog == null)
            {
                error = "Source level or piece catalog is missing.";
                return false;
            }
            if (!catalog.IsValid(out error)) return false;
            if (source.FormatVersion != 0 && !source.UsesPrefabDefinition)
            {
                error = "Unsupported level format " + source.FormatVersion;
                return false;
            }
            var board = new List<PrefabGridRow>();
            var ordered = new List<PrefabQueueEntry>();
            var weighted = new List<WeightedPrefabEntry>();
            var objectives = new List<LevelObjective>();
            if (source.UsesPrefabDefinition)
            {
                if (!source.IsValid(out error)) return false;
                foreach (PrefabGridRow row in source.PrefabGrid)
                {
                    var copy = new PrefabGridRow(row.cells.Length);
                    Array.Copy(row.cells, copy.cells, row.cells.Length);
                    board.Add(copy);
                }
                foreach (PrefabQueueEntry entry in source.OrderedQueue)
                    ordered.Add(new PrefabQueueEntry { prefab = entry.prefab, tutorialSteps = new List<GameObject>(entry.tutorialSteps) });
                foreach (WeightedPrefabEntry entry in source.WeightedQueue)
                    weighted.Add(new WeightedPrefabEntry { prefab = entry.prefab, weight = entry.weight });
            }
            else
            {
                if (!source.IsValid(out error)) return false;
                if (source.unavailableCells != null && source.unavailableCells.Count > 0)
                {
                    error = "Level " + source.levelNumber + " has legacy unavailable cells. Stop for an explicit conversion decision; the new format has no Hole state.";
                    return false;
                }
                if (!TryBuildLegacyBoard(source, catalog, out board, out error)) return false;
                for (int index = 0; index < source.queue.Count; index++)
                {
                    QueueEntry entry = source.queue[index];
                    if (entry == null || entry.type != QueueEntryType.Exact)
                    {
                        error = "Level " + source.levelNumber + ": legacy queue entry " + index + " is not exact. Stop for review.";
                        return false;
                    }
                    GameObject prefab = catalog.FindTower(entry.exactLevel);
                    if (prefab == null)
                    {
                        error = "Level " + source.levelNumber + ": missing exact queue tower " + entry.exactLevel;
                        return false;
                    }
                    ordered.Add(new PrefabQueueEntry { prefab = prefab });
                }
                if (source.tutorialSteps != null && source.tutorialSteps.Count > 0)
                {
                    if (ordered.Count == 0)
                    {
                        error = "Level " + source.levelNumber + ": tutorial has no ordered entry to attach to. Stop for review.";
                        return false;
                    }
                    ordered[0].tutorialSteps.AddRange(source.tutorialSteps);
                }
                for (int towerLevel = 1; towerLevel <= source.randomMaximumLevel; towerLevel++)
                {
                    GameObject prefab = catalog.FindTower(towerLevel);
                    if (prefab == null)
                    {
                        error = "Level " + source.levelNumber + ": missing random-range tower " + towerLevel;
                        return false;
                    }
                    weighted.Add(new WeightedPrefabEntry { prefab = prefab, weight = 1f });
                }
            }
            foreach (LevelObjective objective in source.objectives)
            {
                var copy = new LevelObjective { type = objective.type, target = objective.target, towerPrefab = objective.towerPrefab, useRemovalTarget = objective.useRemovalTarget };
                if (!source.UsesPrefabDefinition && objective.type == LevelObjectiveType.ReachTowerLevel)
                    copy.towerPrefab = catalog.FindTower(objective.target);
                objectives.Add(copy);
            }
            LevelDefinition candidate = ScriptableObject.CreateInstance<LevelDefinition>();
            candidate.hideFlags = HideFlags.HideAndDontSave;
            candidate.name = source.name + " (Prefab Preview)";
            candidate.levelNumber = source.levelNumber;
            candidate.difficulty = source.difficulty;
            candidate.columns = source.columns;
            candidate.rows = source.rows;
            candidate.randomMaximumLevel = source.randomMaximumLevel;
            candidate.moveLimit = source.moveLimit;
            candidate.showAdAfterWin = source.showAdAfterWin;
            RewardAmounts rewards = source.firstWinRewards;
            candidate.firstWinRewards = rewards == null ? null : new RewardAmounts { coins = rewards.coins, deleteUses = rewards.deleteUses, levelUpUses = rewards.levelUpUses, lookAheadUses = rewards.lookAheadUses, extraTurnsUses = rewards.extraTurnsUses };
            candidate.ConfigurePrefabData(catalog, board, ordered, weighted, objectives);
            if (!candidate.IsValid(out error))
            {
                UnityEngine.Object.DestroyImmediate(candidate);
                return false;
            }
            preview = candidate;
            error = null;
            return true;
        }

        private static bool TryBuildLegacyBoard(LevelDefinition source, BoardPieceCatalog catalog, out List<PrefabGridRow> board, out string error)
        {
            board = new List<PrefabGridRow>();
            for (int row = 0; row < source.rows; row++) board.Add(new PrefabGridRow(source.columns));
            bool hasText = source.grid != null && source.grid.Any(row => row != null && row.cells != null && row.cells.Any(cell => !string.IsNullOrWhiteSpace(cell)));
            if (hasText)
            {
                if (source.grid.Count != source.rows || source.grid.Any(row => row == null || row.cells == null || row.cells.Length != source.columns))
                {
                    error = "Level " + source.levelNumber + ": legacy grid dimensions are invalid.";
                    return false;
                }
                for (int row = 0; row < source.rows; row++)
                    for (int column = 0; column < source.columns; column++)
                    {
                        if (!TryResolveCell(source.grid[row].cells[column], catalog, out GameObject prefab, out error))
                        {
                            error = "Level " + source.levelNumber + ", cell (" + column + ", " + row + "): " + error;
                            return false;
                        }
                        board[row].cells[column] = prefab;
                    }
            }
            else
            {
                var occupied = new HashSet<Vector2Int>();
                foreach (StartingBlock block in source.startingBlocks)
                {
                    GameObject prefab = catalog.FindTower(block.towerLevel);
                    if (!PutLegacyPiece(source, board, occupied, block.column, block.row, prefab, out error)) return false;
                }
                foreach (LevelObstacle obstacle in source.obstacles)
                {
                    BoardPieceKind kind = obstacle.type == BoardObstacleType.Breakable ? BoardPieceKind.Breakable : obstacle.type == BoardObstacleType.FixedUnbreakable ? BoardPieceKind.FixedUnbreakable : BoardPieceKind.FallingUnbreakable;
                    if (!PutLegacyPiece(source, board, occupied, obstacle.column, obstacle.row, catalog.FindObstacle(kind, obstacle.durability), out error)) return false;
                }
            }
            error = null;
            return true;
        }

        private static bool PutLegacyPiece(LevelDefinition source, List<PrefabGridRow> board, HashSet<Vector2Int> occupied, int column, int row, GameObject prefab, out string error)
        {
            if (prefab == null || column < 0 || column >= source.columns || row < 0 || row >= source.rows || !occupied.Add(new Vector2Int(column, row)))
            {
                error = "Level " + source.levelNumber + ": invalid, overlapping, or unmapped legacy piece at (" + column + ", " + row + ").";
                return false;
            }
            board[row].cells[column] = prefab;
            error = null;
            return true;
        }

        private static bool TryResolveCell(string raw, BoardPieceCatalog catalog, out GameObject prefab, out string error)
        {
            prefab = null;
            error = null;
            string text = raw == null ? string.Empty : raw.Trim();
            if (text.Length == 0 || text == "." || text == "-") return true;
            if (int.TryParse(text, out int towerLevel)) prefab = towerLevel >= 1 ? catalog.FindTower(towerLevel) : null;
            else if (text.Equals("Fixed Unbreakable", StringComparison.OrdinalIgnoreCase) || text.Equals("Fixed", StringComparison.OrdinalIgnoreCase))
                prefab = catalog.FindObstacle(BoardPieceKind.FixedUnbreakable);
            else if (text.Equals("Falling Unbreakable", StringComparison.OrdinalIgnoreCase) || text.Equals("Falling", StringComparison.OrdinalIgnoreCase))
                prefab = catalog.FindObstacle(BoardPieceKind.FallingUnbreakable);
            else if (text.StartsWith("Fixed Breakable", StringComparison.OrdinalIgnoreCase) || text.StartsWith("Breakable", StringComparison.OrdinalIgnoreCase))
            {
                string suffix = text.StartsWith("Fixed Breakable", StringComparison.OrdinalIgnoreCase) ? text.Substring("Fixed Breakable".Length).Trim() : text.Substring("Breakable".Length).Trim();
                suffix = suffix.Trim('(', ')', ':', '-', ' ');
                int durability = 1;
                if (suffix.Length > 0 && !int.TryParse(suffix, out durability))
                {
                    error = "Invalid breakable durability in '" + text + "'.";
                    return false;
                }
                prefab = catalog.FindObstacle(BoardPieceKind.Breakable, durability);
            }
            else if (new[] { "Hole", "X", "Unavailable", "Blocked" }.Any(token => text.Equals(token, StringComparison.OrdinalIgnoreCase)))
            {
                error = "Legacy Hole token requires an explicit conversion decision.";
                return false;
            }
            if (prefab != null) return true;
            error = "Unrecognized or unmapped cell value '" + text + "'.";
            return false;
        }
    }
}
