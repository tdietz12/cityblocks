using System;
using System.Collections.Generic;
using System.Reflection;
using Gameplay;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using CityBlocks.LevelSimulation;

namespace CityBlocks.EditorTests
{
    public static class LevelSimulationParityTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        public static int Assertions { get; private set; }
        public const string RuntimeBlocker = "Full coroutine parity is not verified: CloudBootstrap creates itself BeforeSceneLoad and Awake calls EnsureSignedInAsync even in an empty Play Mode scene. A separately approved no-service test isolation approach is required before entering Play Mode.";
        private static object Invoke(object target, string method, params object[] args)
        {
            var types = Array.ConvertAll(args, argument => argument.GetType());
            var found = target.GetType().GetMethod(method, Flags, null, types, null);
            if (found == null) throw new MissingMethodException(target.GetType().Name, method);
            return found.Invoke(target, args);
        }
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, Flags).SetValue(target, value);
        private static void Check(bool value, string label) { Assertions++; if (!value) throw new InvalidOperationException("Safe controller comparison: " + label); }
public static string RunEditModeChecks()
        {
            if (Application.isPlaying) throw new InvalidOperationException("This safe comparison runs only in Edit Mode.");
            Assertions = 0; var scene = EditorSceneManager.NewPreviewScene(); GameObject root = null; LevelDefinition level = null;
            try
            {
                root = new GameObject("Isolated numeric controller comparison") { hideFlags = HideFlags.HideAndDontSave };
                root.SetActive(false); SceneManager.MoveGameObjectToScene(root, scene);
                var game = root.AddComponent<GameController>(); game.enabled = false;
                var grid = root.AddComponent<GridController>(); grid.enabled = false;
                var queue = root.AddComponent<QueueController>(); queue.enabled = false;
                game.grid = grid; game.queue = queue; grid.game = game;
                level = ScriptableObject.CreateInstance<LevelDefinition>(); level.hideFlags = HideFlags.HideAndDontSave; level.columns = 3; level.rows = 3;
                grid.Configure(level);
                var board = new GameObject[3, 4]; var obstacles = new BoardObstacle[3, 4];
                Set(grid, "grid", board); Set(grid, "obstacles", obstacles);
                var run = new LevelRunData(); grid.BindObstacleProgress(run);
                Invoke(game, "BeginComboTurn", true);
                game.AwardMergeScore(2, Vector3.zero); game.AwardMergeScore(3, Vector3.zero);
                var numericBoard = new SimulationPiece[3, 3]; numericBoard[1, 0] = LevelSimulationEngineTests.Tower(1); numericBoard[0, 0] = LevelSimulationEngineTests.Tower(2);
                var definition = LevelSimulationEngineTests.Make(numericBoard);
                var s = LevelSimulationEngine.Create(definition, 1);
                LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Place, 1));
                Check(game.score == s.Score && game.TurnMergeCount == s.LastMerges.Count, "runtime event multipliers match numeric chain");
game.score = int.MaxValue - 5; game.AwardMergeScore(4, Vector3.zero);
                Check(game.score == int.MaxValue, "runtime saturation");
                var bObject = new GameObject("B2") { hideFlags = HideFlags.HideAndDontSave }; bObject.transform.SetParent(root.transform);
                var b = bObject.AddComponent<BoardObstacle>(); b.enabled = false;
                b.Initialize(BoardObstacleType.Breakable, 0, 0, 2, Vector3.zero); b.SetSaveIdentity("breakable-2", "board:0:0"); obstacles[0, 0] = b;
                grid.DamageAdjacentBreakables(new List<Vector2Int> { new Vector2Int(0, 1), new Vector2Int(1, 0), new Vector2Int(1, 1) }, false);
                Check(b.Durability == 1 && run.breakablesRemoved == 0, "runtime footprint deduplicates hits");
                grid.DamageAdjacentBreakables(0, 1, false);
                Check(obstacles[0, 0] == null && run.breakablesRemoved == 1 && run.removedRequiredPieceIds.Contains("board:0:0"), "runtime removal and provenance");
                var front = new GameObject("Next tower") { hideFlags = HideFlags.HideAndDontSave }; front.transform.SetParent(root.transform);
                var next = front.AddComponent<TowerController>(); next.level = 9;
                Set(queue, "towerQueue", new List<GameObject> { front });
                for (int c = 0; c < 3; c++) for (int r = 0; r < 3; r++)
                {
                    var go = new GameObject("Board tower") { hideFlags = HideFlags.HideAndDontSave }; go.transform.SetParent(root.transform);
                    var tower = go.AddComponent<TowerController>(); tower.level = r == 0 ? 5 : r == 1 ? 7 : 1;
                    board[c, r] = go;
                    s.Board[c, r] = new SimulationCell(LevelSimulationEngineTests.Tower(tower.level), c * 3 + r);
                }
                s.Queue[0] = new SimulationQueueToken(LevelSimulationEngineTests.Tower(9), -1);
                Check((bool)Invoke(game, "CheckLoseCondition_FullGrid") == LevelSimulationEngine.BoardFull(s), "full-grid mismatch blocks both implementations");
                board[1, 2].GetComponent<TowerController>().level = 9; s.Board[1, 2].Level = 9;
                Check(!(bool)Invoke(game, "CheckLoseCondition_FullGrid") && !LevelSimulationEngine.BoardFull(s), "matching top permits full-column move");
                board[1, 2] = null; s.Board[1, 2] = null;
                Check(!(bool)Invoke(game, "CheckLoseCondition_FullGrid") && !LevelSimulationEngine.BoardFull(s), "empty top permits move");
                Check(grid.FindLandingRow(1, 3) == 2, "landing above occupied support");
                var survivor = board[1, 1].GetComponent<TowerController>(); survivor.level = 7;
                Set(survivor, "grid", grid);
                var matches = new List<TowerController>();
                Invoke(survivor, "AddMatchingNeighbour", matches, 0, 1);
                Check(matches.Count == 1, "equal orthogonal neighbour eligible");
                board[0, 1].GetComponent<TowerController>().enabled = false; matches.Clear();
                Invoke(survivor, "AddMatchingNeighbour", matches, 0, 1);
                Check(matches.Count == 0, "disabled/absorbing neighbour ineligible");
                return "PASS: " + Assertions + " safe Edit Mode controller checks. FULL RUNTIME PARITY BLOCKED: " + RuntimeBlocker;
}
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                if (level != null) UnityEngine.Object.DestroyImmediate(level);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
