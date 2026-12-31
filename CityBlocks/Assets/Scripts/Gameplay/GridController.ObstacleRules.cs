using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    public partial class GridController
    {
        private LevelRunData _obstacleRun;
        private bool _fallingReplacementPending;
        private readonly List<BoardObstacle> _departingObstacles = new List<BoardObstacle>();
        [SerializeField, Min(0.1f)] private float _obstacleExitDistance = 1f;
        public event Action onObstacleProgressChanged;
        public LevelRunData ObstacleRun => _obstacleRun;
        public bool HasDepartingObstacles => _departingObstacles.Count > 0;

        public void BindObstacleProgress(LevelRunData run)
        {
            _obstacleRun = run;
            if (run != null && run.removedRequiredPieceIds == null) run.removedRequiredPieceIds = new List<string>();
        }

        public int RemainingObstacles(BoardObstacleType type) => CountRemainingObstacles(type, false);

        internal int RemainingBreakables() => CountRemainingObstacles(BoardObstacleType.Breakable, true);

        private int CountRemainingObstacles(BoardObstacleType type, bool groupBreakables)
        {
            int count = 0;
            if (obstacles != null) foreach (BoardObstacle obstacle in obstacles)
                if (Matches(obstacle)) count++;
            foreach (BoardObstacle obstacle in _departingObstacles)
                if (Matches(obstacle)) count++;
            return count;

            bool Matches(BoardObstacle obstacle) => obstacle != null && (groupBreakables ? obstacle.CountsAsBreakable : obstacle.Type == type);
        }

        private void RecordObstacleRemoval(BoardObstacle obstacle, bool awardScore = true, bool notify = true)
        {
            if (_obstacleRun != null)
            {
                if (obstacle.CountsAsBreakable) _obstacleRun.breakablesRemoved++;
                else if (obstacle.Type == BoardObstacleType.FallingUnbreakable) _obstacleRun.fallingUnbreakablesRemoved++;
                if (!string.IsNullOrEmpty(obstacle.RequiredPieceId) && !_obstacleRun.removedRequiredPieceIds.Contains(obstacle.RequiredPieceId))
                    _obstacleRun.removedRequiredPieceIds.Add(obstacle.RequiredPieceId);
            }
            if (awardScore && game != null && (obstacle.Type == BoardObstacleType.Breakable || obstacle.Type == BoardObstacleType.FallingUnbreakable))
                game.AwardObstacleRemovalScore();
            if (notify) onObstacleProgressChanged?.Invoke();
        }

        private void StartObstacleExit(BoardObstacle obstacle)
        {
            if (_departingObstacles.Contains(obstacle)) return;
            obstacles[obstacle.Column, obstacle.Row] = null;
            _departingObstacles.Add(obstacle);
            obstacle.ExitCompleted += CompleteObstacleExit;
            // A fixed support absorbs the falling piece without driving it through the fixed piece.
            Vector3 destination = obstacle.Row == 0
                ? WorldPosition(obstacle.Column, 0) + Vector3.forward * _obstacleExitDistance + Vector3.down * _obstacleExitDistance
                : obstacle.transform.position;
            obstacle.BeginExit(destination);
        }

        private bool ShouldFallingObstacleExit(BoardObstacle obstacle, int column, int row)
        {
            if (PieceCatalog == null || obstacle.Type != BoardObstacleType.FallingUnbreakable || IsRezoneLocked(column, row)) return false;
            if (row == 0) return true;
            for (int below = row - 1; below >= 0; below--)
            {
                if (IsRezoneLocked(column, below)) return false;
                if (!IsAvailable(column, below)) continue;
                BoardObstacle support = obstacles[column, below];
                return support != null && support.Type == BoardObstacleType.FixedUnbreakable;
            }
            return false;
        }

        private void CompleteObstacleExit(BoardObstacle obstacle)
        {
            obstacle.ExitCompleted -= CompleteObstacleExit;
            if (!_departingObstacles.Remove(obstacle)) return;
            if (isTearingDown) return;
            _fallingReplacementPending = true;
            RecordObstacleRemoval(obstacle);
            int column = obstacle.Column;
            obstacle.enabled = false;
            Destroy(obstacle.gameObject);
            ResolveGravity(column);
        }

        private void ClearDepartingObstacles()
        {
            foreach (BoardObstacle obstacle in _departingObstacles)
            {
                if (obstacle == null) continue;
                obstacle.ExitCompleted -= CompleteObstacleExit;
                obstacle.enabled = false;
                Destroy(obstacle.gameObject);
            }
            _departingObstacles.Clear();
            _fallingReplacementPending = false;
        }

        private void Update()
        {
            // Continuous settling is needed when an obstacle was supported by a tower that just moved.
            // Keep old level initialization unchanged until the prefab migration is applied.
            if (PieceCatalog == null || grid == null || _mergeOwner != null) return;
            for (int column = 0; column < totalColumns; column++) ResolveGravity(column);
            if (!_fallingReplacementPending) return;

            if (game != null) game.EnqueueFallingUnbreakableReplacement();
            _fallingReplacementPending = false;
        }
    }
}
