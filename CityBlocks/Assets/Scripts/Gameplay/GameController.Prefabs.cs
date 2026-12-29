using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    public partial class GameController
    {
        private List<QueuePieceSaveData> _savedQueuePieces;
        public bool UsesPrefabQueue => levelDefinition != null && levelDefinition.UsesPrefabDefinition;
        public int ActiveOrderedEntryIndex => UsesPrefabQueue && queue != null && queue.towerQueue.Count > 0 ? queue.towerQueue[0].GetComponent<QueuePiecePresentation>().Record.orderedEntryIndex : -1;

        public void ConfigurePrefabRun(LevelDefinition definition, LevelRunData run)
        {
            if (definition == null || !definition.UsesPrefabDefinition)
                throw new InvalidOperationException("A prefab level definition is required.");
            if (!definition.IsValid(out string error)) throw new InvalidOperationException(error);
            if (run == null) throw new InvalidOperationException("Missing saved run. Saved progress has not been reset.");
            PrefabRunPersistence.UpgradeLegacyRun(definition, run);
            if (run.pieceSaveVersion != PrefabRunPersistence.CurrentVersion || run.queuePieces == null || run.towerPieces == null || run.obstacles == null)
                throw new InvalidOperationException("Saved prefab run is incomplete or unsupported. Saved progress has not been reset.");
            if ((run.queuePieces.Count > 0 && run.queuePieces.Count < 2) || (run.queuePieces.Count == 0 && run.queueIndex > 0))
                throw new InvalidOperationException("Saved prefab queue is incomplete. Saved progress has not been reset.");
            PrefabRunPersistence.RestoreMissingFixedStartingPieces(definition, run);
            var records = new List<QueuePieceSaveData>();
            foreach (QueuePieceSaveData record in run.queuePieces)
            {
                PrefabRunPersistence.ResolveQueuePiece(definition, record);
                records.Add(new QueuePieceSaveData { prefabId = record.prefabId, orderedEntryIndex = record.orderedEntryIndex });
            }
            ConfigureLevel(definition, run.queueIndex, run.thirdInQueue, run.lookAheadTurnsRemaining, run.lookAheadUsed);
            _savedQueuePieces = records;
            hasActiveRun = true;
        }

        // A null result means the prefab queue is no longer intact enough to save.
        public List<QueuePieceSaveData> CaptureQueuePieces()
        {
            if (!UsesPrefabQueue) return new List<QueuePieceSaveData>();
            if (queue == null || queue.towerQueue.Count < 2) return null;

            var records = new List<QueuePieceSaveData>(queue.towerQueue.Count);
            foreach (GameObject piece in queue.towerQueue)
            {
                if (piece == null || !piece.TryGetComponent(out QueuePiecePresentation presentation) ||
                    presentation.Record == null) return null;

                QueuePieceSaveData record = presentation.Record;
                records.Add(new QueuePieceSaveData { prefabId = record.prefabId, orderedEntryIndex = record.orderedEntryIndex });
            }
            _savedQueuePieces = new List<QueuePieceSaveData>(records);
            return records;
        }

        private int QueueTowerLevelAt(int index)
        {
            return queue == null ? 0 : queue.TowerLevelAt(index);
        }

        private void AddNextQueuePiece()
        {
            if (!UsesPrefabQueue) { AddTowerToQueue(GetNextQueueLevel()); return; }
            if (!levelDefinition.ValidatePrefabQueue(out string error)) throw new InvalidOperationException(error);
            bool goalAllowsFalling = FallingUnbreakableGoalAllowsQueueing();
            bool excludeFalling = !goalAllowsFalling || HasActiveFallingUnbreakable();
            int index = queueIndex;
            while (!goalAllowsFalling && IsOrderedFallingUnbreakable(index)) index++;

            // A temporary cap must not consume an authored piece or its tutorial/removal ID.
            bool deferred = excludeFalling && IsOrderedFallingUnbreakable(index);
            bool ordered = !deferred && index < levelDefinition.OrderedQueue.Count;
            GameObject prefab = ordered ? levelDefinition.OrderedQueue[index].prefab :
                levelDefinition.SelectWeightedPrefab(Math.Min(UnityEngine.Random.value, 0.999999999d), excludeFalling: true);
            var record = new QueuePieceSaveData { prefabId = prefab.GetComponent<BoardPieceDefinition>().SaveId, orderedEntryIndex = ordered ? index : -1 };
            AddPrefabToQueue(record);
            if (!deferred) queueIndex = index + 1;
        }

        private bool IsOrderedFallingUnbreakable(int index) => index < levelDefinition.OrderedQueue.Count &&
            levelDefinition.OrderedQueue[index].prefab.GetComponent<BoardPieceDefinition>().Kind == BoardPieceKind.FallingUnbreakable;

        private bool HasActiveFallingUnbreakable()
        {
            if (grid != null && grid.RemainingObstacles(BoardObstacleType.FallingUnbreakable) > 0) return true;
            foreach (GameObject preview in queue.towerQueue)
                if (preview != null && preview.TryGetComponent(out BoardObstacle obstacle) &&
                    obstacle.Type == BoardObstacleType.FallingUnbreakable) return true;
            return false;
        }

        private bool FallingUnbreakableGoalAllowsQueueing()
        {
            LevelRunData run = grid == null ? null : grid.ObstacleRun;
            if (run == null) return true;

            bool hasFallingObjective = false;
            foreach (LevelObjective objective in levelDefinition.objectives)
            {
                if (objective.type != LevelObjectiveType.RemoveAllFallingUnbreakables) continue;
                hasFallingObjective = true;
                if (objective.useRemovalTarget)
                {
                    if (run.fallingUnbreakablesRemoved < objective.target) return true;
                }
                // For a finite goal, extra pieces cannot help once all required occurrences are gone.
                // Any optional pieces still on the board or already queued resolve normally.
                else if (run.fallingUnbreakablesRemoved < run.requiredFallingUnbreakables ||
                    !levelDefinition.HasRemovedRequiredPieces(BoardPieceKind.FallingUnbreakable, run)) return true;
            }
            return !hasFallingObjective;
        }

        private void AddPrefabToQueue(QueuePieceSaveData record)
        {
            GameObject prefab = PrefabRunPersistence.ResolveQueuePiece(levelDefinition, record);
            BoardPieceDefinition piece = prefab.GetComponent<BoardPieceDefinition>();
            Vector3 position = queue.transform.position + Vector3.left * 5f;
            GameObject instance;
            float duration = tower.GetComponent<TowerController>().QueueAdvanceDuration;
            if (piece.Kind == BoardPieceKind.Tower)
            {
                instance = Instantiate(tower, position, Quaternion.identity);
                TowerController controller = instance.GetComponent<TowerController>();
                controller.state = TowerController.TowerState.queue;
                controller.queue = queue;
                controller.grid = grid;
                controller.sharedQueuePresentation = true;
                controller.onTowerLevelUpEvent += IncrementLevel;
                controller.InitializePrefabArt(prefab);
                duration = controller.QueueAdvanceDuration;
            }
            else
            {
                instance = Instantiate(prefab, position, Quaternion.identity);
                BoardObstacle obstacle = instance.GetComponent<BoardObstacle>();
                obstacle.Initialize(PrefabRunPersistence.ObstacleType(piece.Kind), 0, 0, piece.Durability, position);
                obstacle.SetSaveIdentity(record.prefabId, record.orderedEntryIndex >= 0 ? "queue:" + record.orderedEntryIndex : null);
                obstacle.enabled = false;
            }
            QueuePiecePresentation presentation = instance.AddComponent<QueuePiecePresentation>();
            presentation.Initialize(queue, record, duration);
            queue.RegisterPiece(instance, instance.GetComponent<TowerController>());
            queue.towerQueue.Add(instance);
        }

        private void RebuildPrefabQueue()
        {
            // Resolve all saved entries before deleting any current preview.
            if (_savedQueuePieces != null) foreach (QueuePieceSaveData record in _savedQueuePieces)
                PrefabRunPersistence.ResolveQueuePiece(levelDefinition, record);
            foreach (GameObject piece in queue.towerQueue) if (piece != null) Destroy(piece);
            queue.towerQueue.Clear();
            queue.ClearPieceCache();
            if (_savedQueuePieces != null) foreach (QueuePieceSaveData record in _savedQueuePieces) AddPrefabToQueue(record);
            while (queue.towerQueue.Count < 3) AddNextQueuePiece();
            EnqueueFallingUnbreakableReplacement();
            _savedQueuePieces = CaptureQueuePieces();
            queue.visibleCount = lookAheadTurnsRemaining > 0 ? 3 : 2;
        }

        private void PlayObstacle(int column, GameObject incoming)
        {
            QueuePiecePresentation presentation = incoming.GetComponent<QueuePiecePresentation>();
            BoardObstacle obstacle = incoming.GetComponent<BoardObstacle>();
            if (presentation == null || obstacle == null) throw new InvalidOperationException("Invalid obstacle queue presentation.");
            grid.PlaceQueuedObstacle(obstacle, column, presentation.Record);
            BeginComboTurn(true);
            TotalMoves++;
            moveResolving = true;
            hasActiveRun = true;
            queue.towerQueue.Remove(incoming);
            queue.ForgetPiece(incoming);
            presentation.LeaveQueue();
            FinishPiecePlacement(column);
        }

        internal void EnqueueFallingUnbreakableReplacement()
        {
            if (!UsesPrefabQueue || queue == null || !FallingUnbreakableGoalAllowsQueueing() || HasActiveFallingUnbreakable()) return;

            if (IsOrderedFallingUnbreakable(queueIndex))
            {
                AddNextQueuePiece();
                return;
            }

            foreach (PrefabQueueEntry entry in levelDefinition.OrderedQueue)
                if (TryEnqueueFallingUnbreakable(entry.prefab)) return;
            foreach (WeightedPrefabEntry entry in levelDefinition.WeightedQueue)
                if (TryEnqueueFallingUnbreakable(entry.prefab)) return;
        }

        private bool TryEnqueueFallingUnbreakable(GameObject prefab)
        {
            if (!BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out _) ||
                piece.Kind != BoardPieceKind.FallingUnbreakable) return false;

            // Replacements are not authored entries and must not repeat tutorial or removal IDs.
            AddPrefabToQueue(new QueuePieceSaveData { prefabId = piece.SaveId, orderedEntryIndex = -1 });
            return true;
        }

        private void RecordBoardMove()
        {
            if (LevelFlow.ActiveSession != null) LevelFlow.ActiveSession.RecordMove();
            if (lookAheadTurnsRemaining > 0 && --lookAheadTurnsRemaining == 0) queue.visibleCount = 2;
        }

        private void FinishPiecePlacement(int column)
        {
            if (!UsesPrefabQueue || queue.towerQueue.Count < 3) AddNextQueuePiece();
            RecordBoardMove();
            int lastVisibleIndex = Mathf.Min(queue.visibleCount, queue.towerQueue.Count) - 1;
            if (lastVisibleIndex >= 0 && queue.towerQueue[lastVisibleIndex] != null)
            {
                GameObject last = queue.towerQueue[lastVisibleIndex];
                QueuePiecePresentation presentation = last.GetComponent<QueuePiecePresentation>();
                if (presentation != null) presentation.GrowOnEntry();
                else last.GetComponent<TowerController>().growOnQueueEntry = true;
            }
            onTowerPlaced?.Invoke(column);
            StartCoroutine(SaveLevelAfterMove());
        }
    }
}
