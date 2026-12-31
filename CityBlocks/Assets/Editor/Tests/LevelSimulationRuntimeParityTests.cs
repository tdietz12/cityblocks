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

        public static string RunMergeOwnershipEditMode()
        {
            Assertions = 0;
            CurrentCase = "settled runtime merge arbitration in Edit Mode";
            var root = new GameObject("Synthetic merge ownership", typeof(Transform)) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var gridObject = new GameObject("Inactive grid");
                gridObject.transform.SetParent(root.transform);
                gridObject.SetActive(false);
                var grid = gridObject.AddComponent<GridController>();
                var cells = new GameObject[7, 4];
                Field(grid, "grid", cells); Field(grid, "totalColumns", 7); Field(grid, "totalRows", 4);
                TowerController CreateTower(int column, int row, int level)
                {
                    var obj = new GameObject("Fixture tower"); obj.transform.SetParent(root.transform);
                    var tower = obj.AddComponent<TowerController>();
                    tower.col = column; tower.row = row; tower.level = level;
                    Field(tower, "grid", grid); Field(tower, "merge", true); cells[column, row] = obj;
                    return tower;
                }
                bool Claim(TowerController tower) => (bool)typeof(GridController).GetMethod("TryBeginOrdinaryMerge", Flags).Invoke(grid, new object[] { tower });
                void Release(TowerController tower) => typeof(GridController).GetMethod("EndMerge", Flags).Invoke(grid, new object[] { tower });
                var left = CreateTower(3, 0, 3); var middle = CreateTower(4, 0, 3); var right = CreateTower(5, 0, 3);
                var other = CreateTower(0, 0, 5); CreateTower(1, 0, 5);
                Check(!Claim(left) && !Claim(right), "both smaller ends defer regardless of which asks first");
                Check((bool)typeof(TowerController).GetField("merge", Flags).GetValue(left) &&
                    (bool)typeof(TowerController).GetField("merge", Flags).GetValue(right), "deferring keeps both requests pending");
                Check(Claim(other), "unrelated equal pair is not delayed by a larger match elsewhere"); Release(other);
                Field(right, "drop", true);
                Check(!Claim(left) && !Claim(middle), "do not resolve during a pending drop");
                Field(right, "drop", false);
                Check(Claim(middle) && !Claim(right), "middle acquires exclusive ownership once settled"); Release(middle);
                Field(middle, "merge", false);
                Check(Claim(right), "passive middle does not defer a ready side"); Release(right);
                Field(middle, "merge", true);
                right.level = 4;
                Check(Claim(left), "equal-sized claim keeps first-caller behavior"); Release(left);
                var above = CreateTower(4, 1, 3);
                Check(!Claim(above) && Claim(middle), "the same rule applies to a directly competing vertical neighbor"); Release(middle);
                Check(Claim(right), "a no-match request can still acquire and clear normally"); Release(right);
                return "PASS: " + Assertions + " runtime ownership assertions in Edit Mode.";
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        public static string RunMergeGravityEditMode()
        {
            Assertions = 0;
            CurrentCase = "runtime gravity handoff after an absorption";
            var root = new GameObject("Synthetic merge gravity") { hideFlags = HideFlags.HideAndDontSave };
            root.SetActive(false);
            try
            {
                var grid = root.AddComponent<GridController>();
                var towers = new GameObject[4, 5];
                var obstacles = new BoardObstacle[4, 5];
                Field(grid, "grid", towers);
                Field(grid, "obstacles", obstacles);
                Field(grid, "totalColumns", 4);
                Field(grid, "totalRows", 5);
                TowerController Tower(int c, int r)
                {
                    var obj = new GameObject("Fixture tower");
                    obj.transform.SetParent(root.transform);
                    var tower = obj.AddComponent<TowerController>();
                    tower.col = c; tower.row = r;
                    Field(tower, "grid", grid);
                    towers[c, r] = obj;
                    return tower;
                }
                BoardObstacle Obstacle(int c, int r, BoardObstacleType kind)
                {
                    var obj = new GameObject("Fixture obstacle");
                    obj.transform.SetParent(root.transform);
                    var obstacle = obj.AddComponent<BoardObstacle>();
                    obstacle.Initialize(kind, c, r, 0, grid.WorldPosition(c, r));
                    return obstacles[c, r] = obstacle;
                }
                var survivor = Tower(1, 0);
                var fallingTower = Tower(0, 2);
                var stadium = Obstacle(2, 2, BoardObstacleType.Stadium);
                var fixedObstacle = Obstacle(3, 2, BoardObstacleType.FixedUnbreakable);
                var merge = (IEnumerator)typeof(TowerController).GetMethod("Merge", Flags).Invoke(survivor, null);
                Check(merge.MoveNext(), "first batch starts");
                var damage = (List<List<Vector2Int>>)typeof(TowerController).GetField("_pendingMergeDamage", Flags).GetValue(survivor);
                // Represent the state immediately after absorption freed the three support cells.
                damage.Add(new List<Vector2Int> { new Vector2Int(1, 0), new Vector2Int(0, 1), new Vector2Int(2, 1), new Vector2Int(3, 1) });
                Check(!merge.MoveNext(), "leave the current chain before it can sample another batch");
                Check((bool)typeof(TowerController).GetField("drop", Flags).GetValue(fallingTower), "tower above a gap is scheduled to drop");
                Check(stadium.Row == 0 && obstacles[2, 0] == stadium && stadium.IsMoving, "movable Stadium falls into the opened column");
                Check(obstacles[3, 2] == fixedObstacle && fixedObstacle.Row == 2, "fixed obstacles do not fall even over a gap");
                Check(!grid.IsSettled(), "turn cannot settle during the drops");
                return "PASS: " + Assertions + " runtime merge gravity assertions in Edit Mode.";
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        public static string RunFallingObjectiveQueueEditMode()
        {
            Assertions = 0;
            CurrentCase = "falling objective queue cutoff";
            var previous = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
            var definition = ScriptableObject.CreateInstance<LevelDefinition>();
            var randomState = UnityEngine.Random.state;
            try
            {
                var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
                var falling = catalog.FindObstacle(BoardPieceKind.FallingUnbreakable);
                var tower = catalog.FindTower(9);
                string fallingId = falling.GetComponent<BoardPieceDefinition>().SaveId;
                string towerId = tower.GetComponent<BoardPieceDefinition>().SaveId;
                definition.columns = definition.rows = 3;
                var ordered = new List<PrefabQueueEntry>();
                foreach (var prefab in new[] { falling, falling, tower, tower, falling, tower })
                    ordered.Add(new PrefabQueueEntry { prefab = prefab });
                var weights = new List<WeightedPrefabEntry>
                {
                    new WeightedPrefabEntry { prefab = falling, weight = float.MaxValue },
                    new WeightedPrefabEntry { prefab = tower, weight = 1 }
                };
                var goal = new LevelObjective { type = LevelObjectiveType.RemoveAllFallingUnbreakables, target = 1, useRemovalTarget = true };
                definition.ConfigurePrefabData(catalog,
                    new List<PrefabGridRow> { new PrefabGridRow(3), new PrefabGridRow(3), new PrefabGridRow(3) }, ordered, weights,
                    new List<LevelObjective> { goal, new LevelObjective { type = LevelObjectiveType.ReachScore, target = 100000 } });

                var root = new GameObject("Isolated queue fixture"); root.SetActive(false);
                var game = root.AddComponent<GameController>();
                game.queue = root.AddComponent<QueueController>();
                game.grid = root.AddComponent<GridController>();
                game.grid.game = game;
                game.tower = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tower.prefab");
                var run = new LevelRunData();
                PrefabRunPersistence.InitializeStartingBoard(definition, run);
                game.grid.BindObstacleProgress(run);
                game.ConfigurePrefabRun(definition, run);
                game.RebuildQueueFromSaved();

                var add = typeof(GameController).GetMethod("AddNextQueuePiece", Flags);
                var replace = typeof(GameController).GetMethod("EnqueueFallingUnbreakableReplacement", Flags);
                var pieces = (List<GameObject>)typeof(QueueController).GetField("towerQueue", Flags).GetValue(game.queue);
                void ConsumePreview()
                {
                    var piece = pieces[0]; pieces.RemoveAt(0);
                    UnityEngine.Object.DestroyImmediate(piece);
                    add.Invoke(game, null);
                }
                Check(game.CaptureQueuePieces().FindAll(piece => piece.prefabId == fallingId).Count == 1 && game.QueueIndex == 1,
                    "the first preview reserves the slot without consuming the next authored entry");
                replace.Invoke(game, null);
                Check(pieces.Count == 3, "a queued falling obstacle blocks exit replacements");
                var marker = root.AddComponent<BoardObstacle>();
                marker.Initialize(BoardObstacleType.FallingUnbreakable, 0, 0, 0, Vector3.zero);
                marker.SetSaveIdentity(fallingId, "queue:0");
                var fallingBoard = new BoardObstacle[3, 3];
                fallingBoard[0, 0] = marker;
                Field(game.grid, "obstacles", fallingBoard);
                ConsumePreview();
                replace.Invoke(game, null);
                Check(game.QueueIndex == 1 && game.CaptureQueuePieces().TrueForAll(piece => piece.prefabId == towerId),
                    "a falling obstacle on the board blocks both regular refills and exit replacements");
                fallingBoard[0, 0] = null;
                typeof(GridController).GetMethod("RecordObstacleRemoval", Flags).Invoke(game.grid, new object[] { marker, true, true });
                replace.Invoke(game, null);
                Check(run.fallingUnbreakablesRemoved == 1 && pieces.Count == 3,
                    "completing the target prevents a replacement after exit");

                game.grid.BindObstacleProgress(JsonUtility.FromJson<LevelRunData>(JsonUtility.ToJson(run)));
                ConsumePreview();
                Check(game.QueueIndex == 3 && game.CaptureQueuePieces()[2].orderedEntryIndex == 2,
                    "the completed target skips the deferred entry on resume");
                ConsumePreview();
                ConsumePreview();
                var queue = game.CaptureQueuePieces();
                Check(game.QueueIndex == 6 && queue[2].orderedEntryIndex == 5 && queue[2].prefabId == towerId,
                    "saved completion skips the future authored falling entry without shifting the next ID");
                ConsumePreview();
                queue = game.CaptureQueuePieces();
                Check(queue[2].orderedEntryIndex == -1 && queue[2].prefabId == towerId,
                    "a positive-weight falling obstacle cannot appear in later weighted draws");

                var numeric = LevelSimulationEngine.Create(LevelSimulationDefinition.CaptureSynthetic(definition), 17);
                Check(numeric.QueueCursor == 1 && numeric.Queue.FindAll(token => token.Piece.Id == fallingId).Count == 1,
                    "numeric previews also reserve only one slot");
                Check(LevelSimulationEngine.Apply(numeric, new SimulationAction(SimulationActionKind.Place, 0)) &&
                    numeric.FallingRemoved == 1 && numeric.Score == 50 && numeric.Outcome == SimulationOutcome.Playing && numeric.Queue.Count == 3 &&
                    numeric.Queue.TrueForAll(token => token.Piece.Id == towerId), "numeric completion scores once and adds no replacement");
                LevelSimulationEngine.Apply(numeric, new SimulationAction(SimulationActionKind.Place, 0));
                LevelSimulationEngine.Apply(numeric, new SimulationAction(SimulationActionKind.Place, 0));
                Check(LevelSimulationEngine.Apply(numeric, new SimulationAction(SimulationActionKind.Place, 0)) &&
                    numeric.QueueCursor == 6 && numeric.Queue[2].OrderedIndex == 5, "numeric queue skips the same authored index");
                Check(LevelSimulationEngine.Apply(numeric, new SimulationAction(SimulationActionKind.Place, 0)) &&
                    numeric.Queue[2].Piece.Id == towerId, "numeric weighted draw preserves the remaining weighted piece");

                weights.RemoveAt(1);
                var fallback = definition.SelectWeightedPrefab(0, excludeFalling: true);
                ConsumePreview();
                Check(fallback == catalog.FindTower(1) && game.CaptureQueuePieces()[2].prefabId == fallback.GetComponent<BoardPieceDefinition>().SaveId &&
                    LevelSimulationDefinition.CaptureSynthetic(definition).SelectWeighted(0, excludeFalling: true).Id == fallback.GetComponent<BoardPieceDefinition>().SaveId,
                    "a falling-only weighted pool uses the same catalog fallback in gameplay and simulation");
                Check(game.score == 50 && game.DisplayedScore == 50 && game.TurnMergeCount == 0,
                    "each falling removal awards 50 without incrementing the combo");

                var breakableObject = new GameObject("Two-hit breakable");
                breakableObject.transform.SetParent(root.transform);
                var breakable = breakableObject.AddComponent<BoardObstacle>();
                breakable.Initialize(BoardObstacleType.Breakable, 0, 0, 2, Vector3.zero);
                var obstacles = new BoardObstacle[3, 4];
                obstacles[0, 0] = breakable;
                Field(game.grid, "totalColumns", 3);
                Field(game.grid, "totalRows", 4);
                Field(game.grid, "obstacles", obstacles);
                game.grid.DamageAdjacentBreakables(1, 0);
                Check(breakable.Durability == 1 && game.score == 50, "partial damage awards nothing");
                game.grid.DamageAdjacentBreakables(1, 0);
                game.grid.DamageAdjacentBreakables(1, 0);
                Check(obstacles[0, 0] == null && game.grid.ObstacleRun.breakablesRemoved == 1 && game.score == 100 &&
                    game.recordScore == 100 && game.DisplayedScore == 100 && game.TurnMergeCount == 0,
                    "the final hit awards 50 once and updates the displayed score and record");

                CurrentCase = "deterministic zero-weight falling source";
                foreach (var preview in pieces) UnityEngine.Object.DestroyImmediate(preview);
                pieces.Clear();
                ordered.Clear();
                weights[0].weight = 0;
                goal.target = 2;
                var freshRun = new LevelRunData();
                PrefabRunPersistence.InitializeStartingBoard(definition, freshRun);
                game.grid.BindObstacleProgress(freshRun);
                game.ConfigurePrefabRun(definition, freshRun);
                game.RebuildQueueFromSaved();
                replace.Invoke(game, null);
                queue = game.CaptureQueuePieces();
                string fallbackId = fallback.GetComponent<BoardPieceDefinition>().SaveId;
                Check(queue.Count == 4 && queue.GetRange(0, 3).TrueForAll(piece => piece.prefabId == fallbackId) &&
                    queue[3].prefabId == fallingId && queue[3].orderedEntryIndex == -1,
                    "zero weight still adds a single falling preview behind three regular fallbacks on startup");

                var atZero = LevelSimulationEngine.Create(LevelSimulationDefinition.CaptureSynthetic(definition), 17);
                weights[0].weight = float.MaxValue;
                var atMax = LevelSimulationEngine.Create(LevelSimulationDefinition.CaptureSynthetic(definition), 17);
                Check(atZero.Queue.Count == 4 && atMax.Queue.Count == 4 && atZero.QueueCursor == atMax.QueueCursor &&
                    atZero.EnvironmentRandom.State == atMax.EnvironmentRandom.State, "falling weight does not change initialization draws");
                for (int i = 0; i < queue.Count; i++)
                    Check(queue[i].prefabId == atZero.Queue[i].Piece.Id && queue[i].prefabId == atMax.Queue[i].Piece.Id,
                        "queue identity matches across both weights at slot " + i);
                return "PASS: " + Assertions + " falling queue and obstacle scoring assertions in Edit Mode.";
            }
            finally
            {
                UnityEngine.Random.state = randomState;
                UnityEngine.Object.DestroyImmediate(definition);
                UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(previous);
            }
        }

        private static void Setup(SimulationPiece[,] board, SimulationPiece[] queue = null, bool weightedFallingReplacement = false,
            Action<LevelDefinition> configureZones = null)
        {
            _catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
            _level = ScriptableObject.CreateInstance<LevelDefinition>(); _level.hideFlags = HideFlags.HideAndDontSave;
            _level.columns = board.GetLength(0); _level.rows = board.GetLength(1); _level.moveLimit = 20;
            var rows = new List<PrefabGridRow>();
            for (int r = 0; r < _level.rows; r++) rows.Add(new PrefabGridRow(_level.columns));
            for (int c = 0; c < _level.columns; c++) for (int r = 0; r < _level.rows; r++)
                if (board[c, r] != null) rows[r].cells[c] = Resolve(board[c, r]);
            var ordered = new List<PrefabQueueEntry>();
            foreach (var p in queue ?? new[] { LevelSimulationEngineTests.Tower(1), LevelSimulationEngineTests.Tower(9), LevelSimulationEngineTests.Tower(9) })
                ordered.Add(new PrefabQueueEntry { prefab = Resolve(p) });
            var weighted = new List<WeightedPrefabEntry> { new WeightedPrefabEntry { prefab = _catalog.FindTower(9), weight = 1 } };
            if (weightedFallingReplacement)
                weighted.Add(new WeightedPrefabEntry { prefab = _catalog.FindObstacle(BoardPieceKind.FallingUnbreakable), weight = 0 });
            _level.ConfigurePrefabData(_catalog, rows, ordered, weighted,
                new List<LevelObjective> { new LevelObjective { type = LevelObjectiveType.ReachScore, target = 100000 } });
            configureZones?.Invoke(_level);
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
            if (p.Kind == BoardPieceKind.Stadium)
            {
                foreach (var prefab in _catalog.Prefabs)
                    if (BoardPieceDefinition.TryGet(prefab, out var definition, out _) && definition.Kind == BoardPieceKind.Stadium &&
                        prefab.GetComponent<BoardObstacle>().TargetPattern == p.StadiumPattern) return prefab;
                throw new InvalidOperationException("Missing Stadium fixture prefab for " + p.StadiumPattern);
            }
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
            for (int c = 0; c < _level.columns; c++) for (int r = 0; r < _level.rows; r++)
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
            Check(_game.TotalMoves == _numeric.BoardMoves, "total board moves count placements only");
            Check(_game.LookAheadTurnsRemaining == _numeric.LookAheadTurns, "Look Ahead duration");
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
for (int fixture = 0; fixture < 14; fixture++)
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
                if (fixture == 5) { board[0, 0] = LevelSimulationEngineTests.Breakable(2); board[0, 1] = LevelSimulationEngineTests.Tower(1); board[1, 0] = LevelSimulationEngineTests.Tower(1); board[2, 0] = LevelSimulationEngineTests.Breakable(1); }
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
                if (fixture == 12) board[0, 0] = LevelSimulationEngineTests.Falling;
                if (fixture == 13)
                {
                    board[1, 0] = LevelSimulationEngineTests.Fixed;
                    incoming = LevelSimulationEngineTests.Falling;
                }
                Setup(board, new[] { incoming, LevelSimulationEngineTests.Tower(9), LevelSimulationEngineTests.Tower(9) }, fixture == 12);
                yield return WaitForSettlement(); Compare();
                if (fixture == 6 || fixture == 12)
                {
                    var previews = _game.CaptureQueuePieces();
                    Check(_run.fallingUnbreakablesRemoved == 1 && _game.QueueIndex == 3 && previews.Count == (fixture == 12 ? 4 : 3),
                        "initial exit appends only when the queue setting includes a falling unbreakable");
                    if (fixture == 12) Check(previews[3].prefabId == "falling-unbreakable" && previews[3].orderedEntryIndex == -1,
                        "weighted-only replacement is appended and has no ordered identity");
                }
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
                if (fixture == 8)
                {
                    var previews = _game.CaptureQueuePieces();
                    Check(_run.fallingUnbreakablesRemoved == 1 && _game.QueueIndex == 4 && previews.Count == 4 &&
                        previews[3].prefabId == "falling-unbreakable" && previews[3].orderedEntryIndex == -1,
                        "last authored falling unbreakable replaces itself after exit without using a regular draw");
                }
                if (fixture == 12)
                    Check(_game.QueueIndex == 3 && _game.CaptureQueuePieces().Count == 3, "stocked queue resumes regular draws only when it needs a refill");
                Cleanup(); yield return null;
            }

            CurrentCase = "one falling unbreakable across board and queue";
            var supportedFallingBoard = new SimulationPiece[3, 3];
            supportedFallingBoard[1, 0] = LevelSimulationEngineTests.Tower(4);
            Setup(supportedFallingBoard, new[] { LevelSimulationEngineTests.Falling, LevelSimulationEngineTests.Falling, LevelSimulationEngineTests.Tower(9) });
            yield return WaitForSettlement(); Compare();
            Check(_game.QueueIndex == 1, "the second authored falling piece is deferred while the first is queued");
            _game.GetCellHit(1, 0);
            Check(LevelSimulationEngine.Apply(_numeric, new SimulationAction(SimulationActionKind.Place, 1)), "numeric falling piece lands on support");
            yield return WaitForSettlement(); Compare();
            Check(_grid.RemainingObstacles(BoardObstacleType.FallingUnbreakable) == 1 && _game.QueueIndex == 1 &&
                _game.CaptureQueuePieces().TrueForAll(piece => piece.prefabId != "falling-unbreakable"), "settled board piece blocks another preview");
            _game.powerUp = GameController.PowerUpType.delete;
            typeof(GameController).GetMethod("ApplyDeletePowerUp", Flags).Invoke(_game, new object[] { 1, 0 });
            Check(LevelSimulationEngine.Apply(_numeric, new SimulationAction(SimulationActionKind.Delete, 1, 0)), "numeric support deletion accepted");
            yield return WaitForSettlement(); Compare();
            Check(_run.fallingUnbreakablesRemoved == 1 && _game.QueueIndex == 2 &&
                _game.CaptureQueuePieces().FindAll(piece => piece.prefabId == "falling-unbreakable" && piece.orderedEntryIndex == 1).Count == 1,
                "exit releases the next authored falling piece with its original identity");
            Cleanup(); yield return null;

            CurrentCase = "synthetic Level 11 centered cascade";
            Setup(LevelSimulationEngineTests.CenteredCascadeBoard(),
                new[] { LevelSimulationEngineTests.Tower(1), LevelSimulationEngineTests.Tower(4), LevelSimulationEngineTests.Tower(9) },
                weightedFallingReplacement: true);
            yield return WaitForSettlement(); Compare();
            var mergePoints = new List<int>();
            _game.onMergeScoreAwarded += (_, _, points, _, _) => mergePoints.Add(points);
            var batches = new List<(int centerTier, bool sidesCleared)>();
            _grid.onMergeCompleted += () =>
            {
                var towers = _grid.CapturePrefabTowerState();
                batches.Add((towers.Find(t => t.column == 1 && t.row == 0)?.towerLevel ?? 0,
                    !towers.Exists(t => t.column != 1 && t.row == 0)));
            };
            _game.GetCellHit(1, 0);
            Check(LevelSimulationEngine.Apply(_numeric, new SimulationAction(SimulationActionKind.Place, 1)), "numeric center placement accepted");
            yield return WaitForSettlement();
            Check(batches.Count == 3 && mergePoints.Count == 3, "exactly three runtime merge batches; actual=" + batches.Count);
            Check(batches[0] == (3, true) && mergePoints[0] == 30, "opening tier 3 in center; actual=" + batches[0]);
            Check(batches[1] == (5, true) && mergePoints[1] == 100, "both tier-3 sides absorbed by center; actual=" + batches[1]);
            Check(batches[2] == (7, true) && mergePoints[2] == 210, "both tier-5 sides absorbed; actual=" + batches[2]);
            Check(_run.fallingUnbreakablesRemoved == 4 && _game.score == 540 && _game.DisplayedScore == 540,
                "four exits award exactly 200 on top of 340 merge points; actual=" + _game.score);
            Compare();
           Cleanup(); yield return null;

           foreach (StadiumTargetPattern pattern in Enum.GetValues(typeof(StadiumTargetPattern)))
           {
               CurrentCase = "synthetic Stadium " + pattern;
               var board = new SimulationPiece[5, 4];
               board[1, 0] = LevelSimulationEngineTests.Stadium(pattern);
               board[1, 1] = LevelSimulationEngineTests.Tower(3);
               board[0, 0] = LevelSimulationEngineTests.Tower(2);
               board[2, 0] = LevelSimulationEngineTests.Breakable(1);
               board[2, 1] = LevelSimulationEngineTests.Stadium(StadiumTargetPattern.Neighbors);
               board[3, 0] = LevelSimulationEngineTests.Breakable(2);
               board[4, 0] = LevelSimulationEngineTests.Fixed;
               board[4, 1] = LevelSimulationEngineTests.Falling;
               Setup(board, new[] { LevelSimulationEngineTests.Stadium(StadiumTargetPattern.Column),
                   LevelSimulationEngineTests.Tower(9), LevelSimulationEngineTests.Tower(9) });
               yield return WaitForSettlement(); Compare();
               Field(_game, "lookAheadTurnsRemaining", 1);
               _numeric.LookAheadTurns = 1;
               typeof(GameController).GetMethod("TryActivateStadium", Flags).Invoke(_game, new object[] { 1, 0 });
               Check(LevelSimulationEngine.Apply(_numeric, new SimulationAction(SimulationActionKind.ActivateStadium, 1, 0)), "numeric Stadium tap accepted");
               yield return WaitForSettlement(); Compare();
               Check(_game.TotalMoves == 0 && _numeric.Placements == 0 && _numeric.StadiumActivations == 1,
                   "tap leaves the move count unchanged without placing the queued Stadium");
               Cleanup(); yield return null;
           }

           CurrentCase = "synthetic Parking Structure Stadium cascade";
           var parkingBoard = new SimulationPiece[5, 3];
           var parking = new SimulationPiece("parking-structure", BoardPieceKind.ParkingStructure);
           parkingBoard[0, 0] = LevelSimulationEngineTests.Stadium(StadiumTargetPattern.Row);
           parkingBoard[1, 0] = parking;
           parkingBoard[4, 0] = parking;
           parkingBoard[1, 1] = LevelSimulationEngineTests.Tower(2);
           parkingBoard[2, 0] = LevelSimulationEngineTests.Tower(1);
           parkingBoard[2, 1] = parking;
           Setup(parkingBoard);
           yield return WaitForSettlement(); Compare();
           typeof(GameController).GetMethod("TryActivateStadium", Flags).Invoke(_game, new object[] { 0, 0 });
           Check(LevelSimulationEngine.Apply(_numeric, new SimulationAction(SimulationActionKind.ActivateStadium, 0, 0)), "numeric Parking Structure blast accepted");
           yield return WaitForSettlement(); Compare();
           Check(_run.breakablesRemoved == 2 && _game.score == 130 &&
               _grid.RemainingObstacles(BoardObstacleType.ParkingStructure) == 1,
               "two structures earn 100, a falling merge earns 30, and its off-footprint neighboring structure survives");
           Cleanup(); yield return null;

            CurrentCase = "synthetic Rezone action and two-wave unlock";
            var zoneBoard = new SimulationPiece[3, 3];
            zoneBoard[0, 0] = LevelSimulationEngineTests.Tower(1);
            zoneBoard[1, 0] = LevelSimulationEngineTests.Tower(2);
            Setup(zoneBoard, configureZones: level =>
            {
                level.PaintRezoneCell(1, 0, 0xa42424);
                level.PaintRezoneCell(1, 2, 0xa42424);
                level.Rezones[0].Objective.target = 20;
                level.PaintRezoneCell(2, 2, 0x2442a4);
                level.Rezones[1].Objective.type = LevelObjectiveType.ReachTowerLevel;
                level.Rezones[1].Objective.towerPrefab = _catalog.FindTower(3);
            });
            yield return WaitForSettlement(); Compare();
            Check(_grid.IsRezoneLocked(1, 0) && _grid.TopPlayableRow(1) < 0 && _grid.TopPlayableRow(2) < 0, "occupied and empty cells share the runtime lock mask");
            _game.GetCellHit(1, 0);
            Check(_game.TotalMoves == 0 && !LevelSimulationEngine.CanPlace(_numeric, 1), "locked tap and entry reject a placement without charging it");
            var session = _root.GetComponent<LevelSession>();
            var waves = new List<ulong>();
            _grid.RezoneChanged += () => waves.Add((_grid.IsRezoneLocked(1, 0) ? 0UL : 1UL) | (_grid.IsRezoneLocked(2, 2) ? 0UL : 2UL));
            var activeSession = typeof(LevelFlow).GetProperty("ActiveSession");
            var priorSession = LevelFlow.ActiveSession;
            typeof(LevelSession).GetProperty("MovesRemaining").SetValue(session, _level.moveLimit);
            activeSession.SetValue(null, session);
            try
            {
                _game.GetCellHit(0, 0);
                Check(LevelSimulationEngine.Apply(_numeric, new SimulationAction(SimulationActionKind.Place, 0)), "numeric accepts the same open-column action");
                yield return WaitForSettlement();
                Compare();
                Check(session.MovesRemaining == _numeric.MovesRemaining, "cascade does not consume extra campaign moves");
            }
            finally { activeSession.SetValue(null, priorSession); }
            Check(waves.Count == 2 && waves[0] == 1 && waves[1] == 3 && _numeric.LastUnlockWaves.Count == 2 &&
                _numeric.LastUnlockWaves[0] == 1 && _numeric.LastUnlockWaves[1] == 2, "two distinct, ordered unlock waves agree");
            Check(_game.TotalMoves == 1 && _game.level == 3 && _grid.TopPlayableRow(1) == 2 && _grid.TopPlayableRow(2) == 2,
                "boundary merge released both entries without another placement");
            Cleanup(); yield return null;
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
