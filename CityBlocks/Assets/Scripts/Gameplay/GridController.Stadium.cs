using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    public partial class GridController
    {
        internal bool IsStadium(int column, int row) => IsAvailable(column, row) && !IsRezoneLocked(column, row) && obstacles != null &&
            obstacles[column, row] != null && obstacles[column, row].Type == BoardObstacleType.Stadium;

        internal bool HasStadium()
        {
            for (int column = 0; column < totalColumns; column++)
                for (int row = 0; row < totalRows - 1; row++)
                    if (IsStadium(column, row)) return true;
            return false;
        }

        private bool StadiumCanFall(int column, int row) =>
            IsStadium(column, row) && FindLandingRow(column, row) != row;

        private void MoveStadium(BoardObstacle stadium, int column, int row) =>
            stadium.MoveStadiumTo(row, WorldPosition(column, row),
                game != null && game.tower != null ? game.tower.GetComponent<TowerController>() : null);

        internal List<(BoardPieceKind Kind, Vector3 Position)> ClearStadium(int sourceColumn, int sourceRow)
        {
            var awards = new List<(BoardPieceKind Kind, Vector3 Position)>();
            if (!IsStadium(sourceColumn, sourceRow) || !IsSettled()) return awards;

            var source = obstacles[sourceColumn, sourceRow];
            var towersToUpgrade = new List<TowerController>();
            var breakablesToDamage = new List<BoardObstacle>();
            var affected = new bool[totalColumns];
            for (int column = 0; column < totalColumns; column++)
                for (int row = 0; row < totalRows - 1; row++)
                {
                    if (!IsAvailable(column, row) || IsRezoneLocked(column, row) ||
                        !BoardObstacle.StadiumTargetsOffset(source.TargetPattern, column - sourceColumn, row - sourceRow)) continue;
                    BoardObstacle obstacle = obstacles[column, row];
                    if (obstacle != null)
                    {
                        if (obstacle.CountsAsBreakable) breakablesToDamage.Add(obstacle);
                    }
                    else if (grid[column, row] != null&& grid[column, row].TryGetComponent(out TowerController tower) && tower.level < int.MaxValue)
                    {
                        towersToUpgrade.Add(tower);
                    }
                }

            obstacles[sourceColumn, sourceRow] = null;
            affected[sourceColumn] = true;
            foreach (TowerController tower in towersToUpgrade)
            {
                source.PlayStadiumStrike(tower.transform);
                tower.level++;
                game?.IncrementLevel(tower.level);
                tower.PlayLevelUpEffect();
            }
            foreach (BoardObstacle breakable in breakablesToDamage)
            {
                source.PlayStadiumStrike(breakable.transform);
                if (!breakable.ApplyDirectStadiumHit()) continue;

                obstacles[breakable.Column, breakable.Row] = null;
                affected[breakable.Column] = true;
                awards.Add((BoardPieceKind.Breakable, breakable.transform.position));
                RecordObstacleRemoval(breakable, awardScore: false, notify: false);
                RemoveStadiumPiece(breakable.gameObject);
            }

            // Expose merge requests only after all direct level and occupancy changes are committed.
            foreach (TowerController tower in towersToUpgrade) tower.merge = true;
            RemoveStadiumPiece(source.gameObject);
            for (int column = 0; column < affected.Length; column++)
                if (affected[column]) ResolveGravity(column);
            if (awards.Count > 0) onObstacleProgressChanged?.Invoke();
            return awards;
        }

        private void RemoveStadiumPiece(GameObject piece)
        {
            piece.SetActive(false);
            if (Application.isPlaying) Destroy(piece);
            else DestroyImmediate(piece);
        }
    }
}
