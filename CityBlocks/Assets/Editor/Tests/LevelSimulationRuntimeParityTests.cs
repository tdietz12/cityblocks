using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Gameplay;
using UnityEditor;
using UnityEngine;
using CityBlocks.LevelSimulation;

namespace CityBlocks.EditorTests
{
    public static class LevelSimulationRuntimeParityTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static GameObject _root;
        private static GameController _game;
        private static GridController _grid;
        private static LevelDefinition _level;
        private static BoardPieceCatalog _catalog;
        private static LevelRunData _run;
        private static LevelSimulationState _numeric;
        public static int Assertions { get; private set; }
        public static string CurrentCase { get; private set; }
        private static void Check(bool value, string label)
        { Assertions++; if (!value) throw new InvalidOperationException(CurrentCase + ": " + label); }
        private static void Field(object target, string name, object value) => target.GetType().GetField(name, Flags).SetValue(target, value);
        private static void Setup(SimulationPiece[,] board, SimulationPiece[] queue = null)
        {
            _catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
            _level = ScriptableObject.CreateInstance<LevelDefinition>(); _level.hideFlags = HideFlags.HideAndDontSave;
            _level.columns = 3; _level.rows = 3; _level.moveLimit = 20;
            var rows = new List<PrefabGridRow>(); for (int r = 0; r < 3; r++) rows.Add(new PrefabGridRow(3));
            for (int c = 0; c < 3; c++) for (int r = 0; r < 3; r++) if (board[c, r] != null) rows[r].cells[c] = Resolve(board[c, r]);
            var ordered = new List<PrefabQueueEntry>();
            foreach (var p in queue ?? new[] { LevelSimulationEngineTests.Tower(1), LevelSimulationEngineTests.Tower(9), LevelSimulationEngineTests.Tower(9) })
                ordered.Add(new PrefabQueueEntry { prefab = Resolve(p) });
            _level.ConfigurePrefabData(_catalog, rows, ordered,
                new List<WeightedPrefabEntry> { new WeightedPrefabEntry { prefab = _catalog.FindTower(9), weight = 1 } },
                new List<LevelObjective> { new LevelObjective { type = LevelObjectiveType.ReachScore, target = 100000 } });
            _numeric = LevelSimulationEngine.Create(LevelSimulationDefinition.CaptureSynthetic(_level), 17, new[] { 1, 1, 1, 1 });
            _root = new GameObject("Synthetic parity fixture"); _root.SetActive(false);
            var q = _root.AddComponent<QueueController>(); _grid = _root.AddComponent<GridController>(); _game = _root.AddComponent<GameController>();
            _game.enabled = false; _game.queue = q; _game.grid = _grid; _grid.game = _game;
            _game.tower = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tower.prefab");
            _grid.cell = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Cell/Cell.prefab");
            _root.SetActive(true); // GameController.Start stays disabled; tower/obstacle Update remains real.
            _run = new LevelRunData { levelNumber = 0, movesRemaining = 20, attemptId = "synthetic-only" };
            PrefabRunPersistence.InitializeStartingBoard(_level, _run);
            _grid.Configure(_level); _game.ConfigurePrefabRun(_level, _run);
            _game.Load(new Data_Persistence.GameSaveData { score = _run.score, level = _run.highestTowerLevel }, new Data_Persistence.ProgressionData());
            _grid.LoadPrefabBoard(_run); _game.RebuildQueueFromSaved(); _game.state = GameController.GameState.play;
        }
        private static GameObject Resolve(SimulationPiece p)
        {
            if (p.Kind == BoardPieceKind.Tower) return _catalog.FindTower(p.Level);
            return _catalog.FindObstacle(p.Kind, p.Durability);
        }
        private static IEnumerator WaitForSettlement()
        {
            yield return null;
            double deadline = EditorApplication.timeSinceStartup + 8;
            while (_game.IsResolvingMove || !_grid.IsSettled())
            {
                if (EditorApplication.timeSinceStartup > deadline) throw new InvalidOperationException(CurrentCase + ": settlement deadline exceeded");
                yield return null;
            }
        }
        private static void Compare()
        {
            Check(_grid.IsSettled(), "runtime board settled");
            var towers = _grid.CapturePrefabTowerState(); var obstacles = _grid.CaptureObstacles();
            int expectedTowers = 0, expectedObstacles = 0;
            for (int c = 0; c < 3; c++) for (int r = 0; r < 3; r++)
            {
                var p = _numeric.Board[c, r];
                var tower = towers.Find(t => t.column == c && t.row == r);
                var obstacle = obstacles.Find(t => t.column == c && t.row == r);
                if (p == null) { Check(tower == null && obstacle == null, "empty cell " + c + ":" + r); continue; }
                if (p.Piece.Kind == BoardPieceKind.Tower)
                { expectedTowers++; Check(tower != null && obstacle == null && tower.towerLevel == p.Level, "tower " + c + ":" + r + " expected=" + p.Level + " actual=" + tower?.towerLevel); }
                else
                { expectedObstacles++; Check(obstacle != null && tower == null && obstacle.type == PrefabRunPersistence.ObstacleType(p.Piece.Kind) && obstacle.durability == p.Durability && obstacle.requiredPieceId == p.RequiredId, "obstacle " + c + ":" + r); }
            }
            Check(towers.Count == expectedTowers && obstacles.Count == expectedObstacles, "no stray spawn-row occupancy");
            Check(_game.score == _numeric.Score, "score expected=" + _numeric.Score + " actual=" + _game.score);
            Check(_game.level == _numeric.HighestLevel, "highest expected=" + _numeric.HighestLevel + " actual=" + _game.level);
            Check(_run.breakablesRemoved == _numeric.BreakablesRemoved && _run.fallingUnbreakablesRemoved == _numeric.FallingRemoved, "removal counters");
            Check(new HashSet<string>(_run.removedRequiredPieceIds).SetEquals(_numeric.RemovedRequired), "required occurrence progress");
            var queue = _game.CaptureQueuePieces(); Check(queue.Count == _numeric.Queue.Count && _game.QueueIndex == _numeric.QueueCursor, "queue count/cursor");
            for (int i = 0; i < queue.Count; i++) Check(queue[i].prefabId == _numeric.Queue[i].Piece.Id && queue[i].orderedEntryIndex == _numeric.Queue[i].OrderedIndex, "queue identity " + i);
            Check(_game.TotalMoves == _numeric.Placements, "placement counts");
            var session = _root.GetComponent<LevelSession>();
            if (session == null)
            {
                session = _root.AddComponent<LevelSession>();
                Field(session, "game", _game);
                typeof(LevelSession).GetProperty("Definition").SetValue(session, _level);
                typeof(LevelSession).GetProperty("Progress").SetValue(session, new LevelProgressData { activeRun = _run });
                // No Initialize(), ActiveSession registration, completed run or real persistence.
            }
            foreach (LevelObjectiveType type in Enum.GetValues(typeof(LevelObjectiveType)))
            {
                int target = type == LevelObjectiveType.ReachScore ? Math.Max(1, _numeric.Score) : type == LevelObjectiveType.ReachTowerLevel ? Math.Max(1, _numeric.HighestLevel) : 1;
                var goal = new LevelObjective { type = type, target = target, useRemovalTarget = true,
                    towerPrefab = type == LevelObjectiveType.ReachTowerLevel ? _catalog.FindTower(target) : null };
                Check(session.IsObjectiveMet(goal) == LevelSimulationEngine.ObjectiveMet(_numeric, new SimulationObjective(type, target, true)), "objective parity " + type);
                if (type == LevelObjectiveType.RemoveAllBreakables || type == LevelObjectiveType.RemoveAllFallingUnbreakables)
                {
                    goal.useRemovalTarget = false;
                    Check(session.IsObjectiveMet(goal) == LevelSimulationEngine.ObjectiveMet(_numeric, new SimulationObjective(type, 0)), "finite required objective parity " + type);
                }
            }
            Debug.Log("[LevelParity] " + CurrentCase + " matched settled board/score/queue/removals/objectives.");
}
        public static IEnumerator RunCases()
        {
            Assertions = 0;
            Check(CityBlocks.Testing.SyntheticLevelTestIsolation.IsActive, "service isolation armed");
            foreach (var component in UnityEngine.Object.FindObjectsByType<MonoBehaviour>())
                Check(component.GetType().Namespace != "CloudServices" && !(component is UnityAdsProvider) && !(component is UnityIapProvider), "no automatic services: " + component.GetType().Name);
for (int fixture = 0; fixture < 12; fixture++)
            {
                CurrentCase = "synthetic fixture " + fixture;
var board = new SimulationPiece[3, 3]; var incoming = LevelSimulationEngineTests.Tower(1);
                if (fixture == 1 || fixture == 2) board[1, 0] = LevelSimulationEngineTests.Tower(1);
                if (fixture == 2) board[0, 0] = LevelSimulationEngineTests.Tower(2);
                if (fixture == 3)
                {
                    board[1, 0] = LevelSimulationEngineTests.Tower(1); board[0, 0] = LevelSimulationEngineTests.Fixed; board[2, 0] = LevelSimulationEngineTests.Fixed;
                    board[0, 1] = LevelSimulationEngineTests.Tower(1); board[2, 1] = LevelSimulationEngineTests.Tower(1);
                }
                if (fixture == 4) { board[1, 0] = LevelSimulationEngineTests.Tower(5); board[1, 1] = LevelSimulationEngineTests.Tower(7); board[1, 2] = LevelSimulationEngineTests.Tower(1); }
                if (fixture == 5) { board[0, 0] = LevelSimulationEngineTests.Breakable(2); board[0, 1] = LevelSimulationEngineTests.Tower(1); board[1, 0] = LevelSimulationEngineTests.Tower(1); }
                if (fixture == 6) { board[1, 0] = LevelSimulationEngineTests.Falling; board[1, 1] = LevelSimulationEngineTests.Tower(4); }
                if (fixture == 7) { incoming = LevelSimulationEngineTests.Breakable(3); board[1, 0] = LevelSimulationEngineTests.Tower(5); }
                if (fixture == 8) incoming = LevelSimulationEngineTests.Falling;
                if (fixture == 9) { board[1, 0] = LevelSimulationEngineTests.Tower(1); board[1, 1] = LevelSimulationEngineTests.Tower(2); board[0, 0] = LevelSimulationEngineTests.Tower(3); board[2, 0] = LevelSimulationEngineTests.Tower(2); }
                if (fixture == 10) { board[1, 0] = LevelSimulationEngineTests.Tower(4); board[0, 0] = LevelSimulationEngineTests.Breakable(2); }
                if (fixture == 11)
                {
                    board[1, 0] = LevelSimulationEngineTests.Tower(1);
                    board[0, 0] = LevelSimulationEngineTests.Tower(2); board[2, 0] = LevelSimulationEngineTests.Tower(2);
                    board[0, 1] = LevelSimulationEngineTests.Tower(4); board[2, 1] = LevelSimulationEngineTests.Tower(4);
                }
                Setup(board, new[] { incoming, LevelSimulationEngineTests.Tower(9), LevelSimulationEngineTests.Tower(9) });
yield return WaitForSettlement(); Compare();
                SimulationAction action;
                if (fixture == 9 || fixture == 10)
                {
                    action = new SimulationAction(fixture == 9 ? SimulationActionKind.Delete : SimulationActionKind.LevelUp, 1, 0);
                    _game.powerUp = fixture == 9 ? GameController.PowerUpType.delete : GameController.PowerUpType.levelUp;
                    typeof(GameController).GetMethod(fixture == 9 ? "ApplyDeletePowerUp" : "ApplyLevelUpPowerUp", Flags).Invoke(_game, new object[] { 1, 0 });
                }
                else { action = new SimulationAction(SimulationActionKind.Place, 1); _game.GetCellHit(1, 0); }
                Check(LevelSimulationEngine.Apply(_numeric, action), "numeric action accepted");
                yield return WaitForSettlement(); Compare();
                Cleanup(); yield return null;
            }
        }
public static void Cleanup()
        {
            if (_game != null) _game.StopAllCoroutines();
            if (_root != null && CityBlocks.Testing.SyntheticLevelTestIsolation.IsActive)
                foreach (var obj in _root.scene.GetRootGameObjects()) UnityEngine.Object.Destroy(obj);
            if (_level != null) UnityEngine.Object.Destroy(_level);
            _game = null; _grid = null; _level = null; _root = null;
}
    }
}
