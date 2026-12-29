using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    public partial class GameController
    {
        public const int StadiumRemovalPoints = 50;
        public event Action<BoardPieceKind, int, Vector3> onStadiumScoreAwarded;

        private bool HasBoardMovesRemaining => levelDefinition == null || LevelFlow.ActiveSession == null ||
            levelDefinition.moveLimit <= 0 || LevelFlow.ActiveSession.MovesRemaining > 0;

        private void TryActivateStadium(int column, int row)
        {
            if (CommitStadiumMove(column, row)) StartCoroutine(SaveLevelAfterMove());
        }

        private bool CommitStadiumMove(int column, int row)
        {
            if (state != GameState.play || powerUpRequestPending || !grid.IsStadium(column, row) ||
                !HasBoardMovesRemaining || moveResolving || HasPendingComboCelebration || !grid.IsSettled()) return false;
            if (TutorialPlacementAllowed != null && !TutorialPlacementAllowed()) return false;
            int pointer = Input.touchCount > 0 ? Input.GetTouch(0).fingerId : -1;
            if (UnityEngine.EventSystems.EventSystem.current != null &&
                UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject(pointer)) return false;

            moveResolving = true;
            TotalMoves++;
            hasActiveRun = true;
            BeginComboTurn(false);
            RecordBoardMove();
            AwardStadiumBreakableScore(grid.ClearStadium(column, row));
            return true;
        }

        private void AwardStadiumBreakableScore(List<(BoardPieceKind Kind, Vector3 Position)> breakableAwards)
        {
            if (breakableAwards.Count == 0) return;
            if (_scoreFeedback != null) _scoreFeedback.CaptureRecordBaseline();
            foreach (var award in breakableAwards)
            {
                int points = (int)Math.Min(StadiumRemovalPoints, Math.Max(0L, (long)int.MaxValue - score));
                score += points;
                if (score > recordScore) recordScore = score;
                if (points > 0) onStadiumScoreAwarded?.Invoke(BoardPieceKind.Breakable, points, award.Position);
            }
            UpdateScoreUI();
        }
    }
}
