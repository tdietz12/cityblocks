using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    public static class PrefabRunPersistence
    {
        public const int CurrentVersion = 1;

        public static BoardObstacleType ObstacleType(BoardPieceKind kind)
        {
            switch (kind)
            {
                case BoardPieceKind.Breakable: return BoardObstacleType.Breakable;
                case BoardPieceKind.FixedUnbreakable: return BoardObstacleType.FixedUnbreakable;
                case BoardPieceKind.FallingUnbreakable: return BoardObstacleType.FallingUnbreakable;
                case BoardPieceKind.Stadium: return BoardObstacleType.Stadium;
                case BoardPieceKind.ParkingStructure: return BoardObstacleType.ParkingStructure;
                default: throw new ArgumentException("The piece kind is not a supported obstacle.");
            }
        }

        public static void InitializeStartingBoard(LevelDefinition definition, LevelRunData run)
        {
            if (!definition.UsesPrefabDefinition) throw new InvalidOperationException("A prefab level definition is required.");
            run.board = new List<Vector3>();
            run.towerPieces = new List<TowerPieceSaveData>();
            run.obstacles = new List<ObstacleSaveData>();
            run.queuePieces = new List<QueuePieceSaveData>();
            for (int row = 0; row < definition.rows; row++)
                for (int column = 0; column < definition.columns; column++)
                {
                    GameObject prefab = definition.StartingPrefabAt(column, row);
                    if (prefab == null) continue;
                    if (!BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out string error)) throw new InvalidOperationException(error);
                    if (piece.Kind == BoardPieceKind.Tower)
                    {
                        run.board.Add(new Vector3(column, row, piece.TowerLevel));
                        run.towerPieces.Add(new TowerPieceSaveData { prefabId = piece.SaveId, towerLevel = piece.TowerLevel, column = column, row = row });
                        run.highestTowerLevel = Mathf.Max(run.highestTowerLevel, piece.TowerLevel);
                    }
                    else run.obstacles.Add(new ObstacleSaveData { prefabId = piece.SaveId, type = ObstacleType(piece.Kind), durability = piece.Durability, column = column, row = row, requiredPieceId = "board:" + column + ":" + row });
                }
            run.requiredBreakables = definition.RequiredRemovalCount(BoardPieceKind.Breakable);
            run.requiredFallingUnbreakables = definition.RequiredRemovalCount(BoardPieceKind.FallingUnbreakable);
            run.removedRequiredPieceIds = new List<string>();
            run.breakablesRemoved = 0;
            run.fallingUnbreakablesRemoved = 0;
            run.tutorialEntryIndex = -1;
            run.tutorialStepIndex = 0;
            run.tutorialEntryDismissed = false;
            run.tutorialGuidanceCompleted = false;
            run.obstacleStateInitialized = true;
            run.pieceSaveVersion = CurrentVersion;
        }

        public static void RestoreMissingFixedStartingPieces(LevelDefinition definition, LevelRunData run)
        {
            // Fixed unbreakables cannot move or be removed, so their definition is authoritative.
            // Do not restore towers or removable obstacles: their absence can be legitimate progress.
            for (int row = 0; row < definition.rows; row++)
                for (int column = 0; column < definition.columns; column++)
                {
                    GameObject prefab = definition.StartingPrefabAt(column, row);
                    if (prefab == null || !BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out _) ||
                        piece.Kind != BoardPieceKind.FixedUnbreakable) continue;
                    bool occupied = false;
                    foreach (ObstacleSaveData obstacle in run.obstacles)
                        if (obstacle != null && obstacle.column == column && obstacle.row == row) { occupied = true; break; }
                    if (!occupied) foreach (TowerPieceSaveData tower in run.towerPieces)
                        if (tower != null && tower.column == column && tower.row == row) { occupied = true; break; }
                    if (occupied) continue;
                    run.obstacles.Add(new ObstacleSaveData
                    {
                        prefabId = piece.SaveId,
                        type = BoardObstacleType.FixedUnbreakable,
                        column = column,
                        row = row,
                        durability = piece.Durability,
                        requiredPieceId = "board:" + column + ":" + row
                    });
                }
        }

        public static void UpgradeLegacyRun(LevelDefinition definition, LevelRunData run)
        {
            if (!definition.UsesPrefabDefinition || run.pieceSaveVersion == CurrentVersion) return;
            if (run.pieceSaveVersion != 0) throw new InvalidOperationException("Unsupported piece save version " + run.pieceSaveVersion + ". Saved progress has not been reset.");
            BoardPieceCatalog catalog = definition.PieceCatalog;
            var queue = new List<QueuePieceSaveData>();
            int[] levels = { run.firstInQueue, run.nextInQueue, run.thirdInQueue };
            int savedCount = 0;
            foreach (int towerLevel in levels) if (towerLevel > 0) savedCount++;
            int firstIndex = Math.Max(0, run.queueIndex - savedCount);
            for (int index = 0; index < levels.Length; index++)
            {
                if (levels[index] <= 0) continue;
                GameObject prefab = catalog.FindTower(levels[index]);
                if (prefab == null) throw new InvalidOperationException("Cannot resolve saved queue tower " + levels[index] + ". Saved progress has not been reset.");
                int orderedIndex = firstIndex + index;
                queue.Add(new QueuePieceSaveData { prefabId = prefab.GetComponent<BoardPieceDefinition>().SaveId,
                    orderedEntryIndex = orderedIndex < definition.OrderedQueue.Count ? orderedIndex : -1 });
            }
            var towers = new List<TowerPieceSaveData>();
            if (run.board != null) foreach (Vector3 tower in run.board)
            {
                GameObject prefab = catalog.FindTower((int)tower.z);
                towers.Add(new TowerPieceSaveData { prefabId = prefab == null ? null : prefab.GetComponent<BoardPieceDefinition>().SaveId, towerLevel = (int)tower.z, column = (int)tower.x, row = (int)tower.y });
            }
            var obstacles = new List<ObstacleSaveData>();
            if (!run.obstacleStateInitialized)
            {
                for (int row = 0; row < definition.rows; row++)
                    for (int column = 0; column < definition.columns; column++)
                    {
                        GameObject prefab = definition.StartingPrefabAt(column, row);
                        if (prefab == null) continue;
                        BoardPieceDefinition piece = prefab.GetComponent<BoardPieceDefinition>();
                        if (piece.Kind == BoardPieceKind.Tower) continue;
                        obstacles.Add(new ObstacleSaveData { prefabId = piece.SaveId, type = ObstacleType(piece.Kind), column = column, row = row,
                            durability = piece.Durability, requiredPieceId = "board:" + column + ":" + row });
                    }
            }
            else if (run.obstacles != null) foreach (ObstacleSaveData obstacle in run.obstacles)
            {
                BoardPieceKind kind = obstacle.type switch
                {
                    BoardObstacleType.Breakable => BoardPieceKind.Breakable,
                    BoardObstacleType.FixedUnbreakable => BoardPieceKind.FixedUnbreakable,
                    BoardObstacleType.FallingUnbreakable => BoardPieceKind.FallingUnbreakable,
                    _ => throw new InvalidOperationException("Unsupported legacy obstacle " + obstacle.type + ". Saved progress has not been reset.")
                };
                GameObject prefab = catalog.FindObstacle(kind, obstacle.durability);
                if (prefab == null) throw new InvalidOperationException("Cannot resolve saved obstacle " + obstacle.type + ". Saved progress has not been reset.");
                obstacles.Add(new ObstacleSaveData { prefabId = prefab.GetComponent<BoardPieceDefinition>().SaveId, type = obstacle.type, column = obstacle.column, row = obstacle.row, durability = obstacle.durability, requiredPieceId = obstacle.requiredPieceId });
            }
            // Apply only after every identifier resolves. Do not alter account/economy/attempt fields.
            run.queuePieces = queue;
            run.towerPieces = towers;
            run.obstacles = obstacles;
            run.obstacleStateInitialized = true;
            run.requiredBreakables = definition.RequiredRemovalCount(BoardPieceKind.Breakable);
            run.requiredFallingUnbreakables = definition.RequiredRemovalCount(BoardPieceKind.FallingUnbreakable);
            if (run.removedRequiredPieceIds == null) run.removedRequiredPieceIds = new List<string>();
            run.pieceSaveVersion = CurrentVersion;
        }

        public static GameObject ResolveQueuePiece(LevelDefinition definition, QueuePieceSaveData record)
        {
            if (record == null) throw new InvalidOperationException("Missing saved queue record.");
            GameObject prefab = definition.PieceCatalog.Resolve(record.prefabId);
            if (!BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out string error))
                throw new InvalidOperationException("Level asset '" + definition.name + "': unknown/invalid saved queue ID '" + record.prefabId + "'. " + error + " Saved progress has not been reset.");
            if (!piece.CanEnterQueue) throw new InvalidOperationException("Level asset '" + definition.name + "': " + piece.Kind + " prefab '" + prefab.name + "' cannot enter the queue.");
            if (record.orderedEntryIndex < -1 || record.orderedEntryIndex >= definition.OrderedQueue.Count ||
                (record.orderedEntryIndex >= 0 && definition.OrderedQueue[record.orderedEntryIndex].prefab != prefab))
                throw new InvalidOperationException("Saved ordered-entry identity does not match level asset '" + definition.name + "'. Saved progress has not been reset.");
            return prefab;
        }
    }
}
