using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    public partial class GridController
    {
        private List<TowerPieceSaveData> _lastPrefabTowerState = new List<TowerPieceSaveData>();

        public List<TowerPieceSaveData> CapturePrefabTowerState()
        {
            if (isTearingDown || grid == null) return new List<TowerPieceSaveData>(_lastPrefabTowerState);
            var state = new List<TowerPieceSaveData>();
            for (int column = 0; column < totalColumns; column++)
                for (int row = 0; row < totalRows; row++)
                {
                    GameObject block = grid[column, row];
                    if (!ReferenceEquals(block, null) && block == null) return new List<TowerPieceSaveData>(_lastPrefabTowerState);
                    if (block == null) continue;
                    TowerController tower = block.GetComponent<TowerController>();
                    state.Add(new TowerPieceSaveData { prefabId = tower.CurrentPrefabId, towerLevel = tower.level, column = column, row = row });
                }
            _lastPrefabTowerState = new List<TowerPieceSaveData>(state);
            return state;
        }

        private static int SavedObstacleDurability(ObstacleSaveData record) =>
            record.type == BoardObstacleType.ParkingStructure && record.prefabId == "parking-structure" && record.durability == 0
                ? 1 : record.durability;

        public void LoadPrefabBoard(LevelRunData run)
        {
            if (PieceCatalog == null)throw new InvalidOperationException("The board has no configured prefab catalog.");
            // Resolve every reference and coordinate before replacing the current board.
            var occupied = new HashSet<Vector2Int>();
            foreach (TowerPieceSaveData record in run.towerPieces)
            {
                if (record == null || record.towerLevel < 1 || record.column < 0 || record.column >= totalColumns || record.row < 0 || record.row >= totalRows || !occupied.Add(new Vector2Int(record.column, record.row)))
                    throw new InvalidOperationException("Invalid saved prefab tower coordinate/level. Saved progress has not been reset.");
                if (!string.IsNullOrEmpty(record.prefabId))
                {
                    GameObject prefab = PieceCatalog.Resolve(record.prefabId);
                    if (!BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out _) || piece.Kind != BoardPieceKind.Tower || piece.TowerLevel != record.towerLevel)
                        throw new InvalidOperationException("Unknown/mismatched saved tower ID '" + record.prefabId + "'. Saved progress has not been reset.");
                }
                else if (PieceCatalog.FindTower(record.towerLevel) != null)
                    throw new InvalidOperationException("Missing saved tower ID. Saved progress has not been reset.");
            }
            foreach (ObstacleSaveData record in run.obstacles)
            {
                if (record == null || !IsAvailable(record.column, record.row) || !occupied.Add(new Vector2Int(record.column, record.row)))
                    throw new InvalidOperationException("Invalid/overlapping saved obstacle coordinate. Saved progress has not been reset.");
                GameObject prefab = PieceCatalog.Resolve(record.prefabId);
                int durability = SavedObstacleDurability(record);
                if (!BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out _) || piece.Kind == BoardPieceKind.Tower || PrefabRunPersistence.ObstacleType(piece.Kind) != record.type ||
                    (BoardPieceDefinition.IsBreakableForObjectives(piece.Kind) && (durability < 1 || durability > piece.Durability)))
                    throw new InvalidOperationException("Unknown/mismatched saved obstacle ID '" + record.prefabId + "'. Saved progress has not been reset.");
            }
            ClearPrefabObstacles();
            BindObstacleProgress(run);
            GenerateNewGrid();
            foreach (TowerPieceSaveData record in run.towerPieces)
            {
                GameObject block = Instantiate(game.tower, WorldPosition(record.column, record.row), Quaternion.identity);
                block.transform.localScale = Vector3.Scale(block.transform.localScale, PieceScale);
                TowerController tower = block.GetComponent<TowerController>();
                tower.state = TowerController.TowerState.grid;
                tower.queue = game.queue;
                tower.grid = this;
                tower.col = record.column;
                tower.row = record.row;
                tower.onTowerLevelUpEvent += IncrementLevel;
                if (!string.IsNullOrEmpty(record.prefabId)) tower.InitializePrefabArt(PieceCatalog.Resolve(record.prefabId));
                else { tower.level = record.towerLevel; tower.DisplayTowerForCurrentLevel(tower.level); }
                tower.drop = record.row == totalRows - 1;
                grid[record.column, record.row] = block;
            }
            foreach (ObstacleSaveData record in run.obstacles)
            {
                BoardObstacle obstacle = Instantiate(PieceCatalog.Resolve(record.prefabId)).GetComponent<BoardObstacle>();
                obstacle.transform.localScale = Vector3.Scale(obstacle.transform.localScale, PieceScale);
                obstacle.SetSaveIdentity(record.prefabId, record.requiredPieceId);
                obstacle.Initialize(record.type, record.column, record.row, SavedObstacleDurability(record), WorldPosition(record.column, record.row));
                obstacles[record.column, record.row] = obstacle;
            }
            for (int column = 0; column < totalColumns; column++) ResolveGravity(column);
            CaptureBoardState();
            CapturePrefabTowerState();
            CaptureObstacles();
        }

        public void PlaceQueuedObstacle(BoardObstacle obstacle, int column, QueuePieceSaveData record)
        {
            if (obstacle == null || !BoardPieceDefinition.TryGet(obstacle.gameObject, out BoardPieceDefinition piece, out string error))
                throw new InvalidOperationException("Invalid queued obstacle.");
            if (!piece.CanEnterQueue || piece.Kind == BoardPieceKind.Tower)
                throw new InvalidOperationException("Prefab '" + obstacle.name + "' is not an eligible queued obstacle.");
            int entryRow = totalRows - 1;
            int landing = FindLandingRow(column, entryRow);
            if (landing == entryRow) throw new InvalidOperationException("Cannot place an obstacle in a full column.");
            obstacle.transform.localScale = PieceScale;
            obstacle.SetSaveIdentity(record.prefabId, record.orderedEntryIndex >= 0 ? "queue:" + record.orderedEntryIndex : null);
            obstacle.Initialize(PrefabRunPersistence.ObstacleType(piece.Kind), column, landing, piece.Durability, VisualEntryPosition(column));
            if (piece.Kind == BoardPieceKind.Stadium) MoveStadium(obstacle, column, landing);
            else obstacle.MoveTo(landing, WorldPosition(column, landing));
            obstacles[column, landing] = obstacle;
            obstacle.enabled = true;
        }

        private void ClearPrefabObstacles()
        {
            ClearDepartingObstacles();
            if (obstacles == null) return;
            foreach (BoardObstacle obstacle in obstacles)
                if (obstacle != null)
                {
                    obstacle.enabled = false;
                    Destroy(obstacle.gameObject);
                }
        }
    }
}
