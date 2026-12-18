using UnityEngine;

namespace Gameplay
{
    public partial class LevelSession
    {
        public LevelRunData ActiveRun => Progress == null ? null : Progress.activeRun;

        public int ObjectiveTarget(LevelObjective objective)
        {
            if (objective.type == LevelObjectiveType.ReachTowerLevel && Definition.UsesPrefabDefinition)
                return objective.towerPrefab.GetComponent<BoardPieceDefinition>().TowerLevel;
            if (objective.type == LevelObjectiveType.ReachTowerLevel || objective.type == LevelObjectiveType.ReachScore || objective.useRemovalTarget)
                return objective.target;
            LevelRunData run = ActiveRun ?? (game == null || game.grid == null ? null : game.grid.ObstacleRun);
            if (run != null) return objective.type == LevelObjectiveType.RemoveAllBreakables ? run.requiredBreakables : run.requiredFallingUnbreakables;
            return Definition.RequiredRemovalCount(objective.type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable);
        }

        public int ObjectiveCurrent(LevelObjective objective)
        {
            LevelRunData run = ActiveRun ?? (game == null || game.grid == null ? null : game.grid.ObstacleRun);
            switch (objective.type)
            {
                case LevelObjectiveType.ReachTowerLevel: return game.level;
                case LevelObjectiveType.ReachScore: return game.score;
                case LevelObjectiveType.RemoveAllBreakables: return run == null ? 0 : run.breakablesRemoved;
                case LevelObjectiveType.RemoveAllFallingUnbreakables: return run == null ? 0 : run.fallingUnbreakablesRemoved;
                default: return 0;
            }
        }

        public bool IsObjectiveMet(LevelObjective objective)
        {
            if (objective == null || game == null) return false;
            if (objective.type == LevelObjectiveType.ReachTowerLevel || objective.type == LevelObjectiveType.ReachScore)
                return ObjectiveCurrent(objective) >= ObjectiveTarget(objective);
            if (objective.type != LevelObjectiveType.RemoveAllBreakables && objective.type != LevelObjectiveType.RemoveAllFallingUnbreakables) return false;
            if (game.grid == null || !game.grid.IsSettled()) return false;
            if (objective.useRemovalTarget) return ObjectiveCurrent(objective) >= objective.target;
            LevelRunData run = ActiveRun ?? game.grid.ObstacleRun;
            if (run == null || ObjectiveCurrent(objective) < ObjectiveTarget(objective)) return false;
            BoardPieceKind kind = objective.type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable;
            if (game.grid.RemainingObstacles(PrefabRunPersistence.ObstacleType(kind)) != 0) return false;
            for (int row = 0; row < Definition.rows; row++)
                for (int column = 0; column < Definition.columns; column++)
                {
                    GameObject prefab = Definition.StartingPrefabAt(column, row);
                    if (prefab != null && prefab.GetComponent<BoardPieceDefinition>().Kind == kind &&
                        !run.removedRequiredPieceIds.Contains("board:" + column + ":" + row)) return false;
                }
            for (int entry = 0; entry < Definition.OrderedQueue.Count; entry++)
                if (Definition.OrderedQueue[entry].prefab.GetComponent<BoardPieceDefinition>().Kind == kind &&
                    !run.removedRequiredPieceIds.Contains("queue:" + entry)) return false;
            return true;
        }

        private System.Collections.IEnumerator SaveAfterInitialSettlement()
        {
            yield return new WaitUntil(game.grid.IsSettled);
            SaveRun();
            if (rulesUI != null) rulesUI.Refresh();
        }

        public void SetTutorialProgress(int entry, int step, bool dismissed)
        {
            LevelRunData run = ActiveRun;
            if (run == null) return;
            run.tutorialEntryIndex = entry;
            run.tutorialStepIndex = step;
            run.tutorialEntryDismissed = dismissed;
            SaveRun();
        }
    }
}
