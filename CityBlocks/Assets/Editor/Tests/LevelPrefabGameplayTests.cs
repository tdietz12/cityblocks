using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    public static class LevelPrefabGameplayTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static GameController _game;
        private static GridController _grid;
        private static QueueController _queue;
        private static BoardPieceCatalog _catalog;
        private static LevelDefinition _definition;
        private static GameObject _root;
        private static Camera _camera;
        private static int _assertions;
        public static string CurrentCase { get; private set; }
        public static int Assertions => _assertions;
        private static IList Queue => (IList)typeof(QueueController).GetField("towerQueue", Flags).GetValue(_queue);
        private static GameObject[,] Board => (GameObject[,])typeof(GridController).GetField("grid", Flags).GetValue(_grid);
        private static BoardObstacle[,] Obstacles => (BoardObstacle[,])typeof(GridController).GetField("obstacles", Flags).GetValue(_grid);

        public static IEnumerator RunCases()
        {
            _assertions = 0;
            CurrentCase = "setup";
            _catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
            Check(_catalog != null && _catalog.IsValid(out _), "Valid piece catalog");
            _root = new GameObject("Isolated prefab gameplay tests");
            _root.SetActive(false);
            _queue = _root.AddComponent<QueueController>();
            _grid = _root.AddComponent<GridController>();
            _game = _root.AddComponent<GameController>();
            _game.enabled = false; // Isolated fixture only: no Start/analytics/player-data writes.
            _game.queue = _queue;
            _game.grid = _grid;
            _game.tower = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tower.prefab");
            _grid.game = _game;
            _grid.cell = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Cell/Cell.prefab");
            var cameraObject = new GameObject("Prefab test camera");
            cameraObject.transform.SetParent(_root.transform);
            _camera = cameraObject.AddComponent<Camera>();
            _camera.fieldOfView = 45f;
            _camera.backgroundColor = new Color(0.12f, 0.15f, 0.18f);
            _camera.clearFlags = CameraClearFlags.SolidColor;
            cameraObject.transform.position = new Vector3(1.5f, 9.5f, -4.5f);
            cameraObject.transform.rotation = Quaternion.Euler(60f, 0f, 0f);
            var lightObject = new GameObject("Prefab test light");
            lightObject.transform.SetParent(_root.transform);
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 2f;
            light.transform.rotation = Quaternion.Euler(40f, -25f, 0f);
            _root.SetActive(true);

            CurrentCase = "initial canonical board and exact previews";
            _definition = MakeDefinition();
            _definition.PrefabGrid[0].cells[1] = _catalog.FindTower(2);
            _definition.PrefabGrid[1].cells[2] = _catalog.FindObstacle(BoardPieceKind.FixedUnbreakable);
            _definition.PrefabGrid[2].cells[2] = _catalog.FindObstacle(BoardPieceKind.Breakable, 2);
            LevelRunData run = new LevelRunData { levelNumber = 1, attemptId = "isolated-attempt", attemptNumber = 7, continuesUsed = 2, movesRemaining = 20 };
            PrefabRunPersistence.InitializeStartingBoard(_definition, run);
            LoadRun(run);
            for (int frame = 0; frame < 5; frame++) yield return null;
            Check(_game.QueueReady && Queue.Count == 3 && _game.QueueIndex == 3, "Initial three previews consume only three entries");
            Check(_game.ActiveOrderedEntryIndex == 0, "Front entry provenance separate from generation cursor");
            Check(RecordAt(0).prefabId == "tower-1" && RecordAt(1).prefabId == "breakable-3" && RecordAt(2).prefabId == "falling-unbreakable", "Exact heterogeneous queue sequence");
            Check(Board[1, 0].GetComponent<TowerController>().CurrentPrefabId == "tower-2", "Starting board exact tower art");
            Check(Obstacles[2, 1].Type == BoardObstacleType.FixedUnbreakable && Obstacles[2, 2].Durability == 2, "Fixed board-only and breakable defaults");
            Check(((GameObject)Queue[0]).GetComponentsInChildren<BoardPieceDefinition>().Length == 1, "No duplicate art instance beneath tower wrapper");
            Check(((GameObject)Queue[1]).GetComponent<TowerController>() == null, "Obstacle preview has no fake TowerController");
            Check(!((GameObject)Queue[1]).GetComponent<BoardObstacle>().enabled, "Obstacle preview cannot run board movement");
            Check(((GameObject)Queue[2]).transform.position.y < -900f, "Third preview is hidden without look-ahead");
            _game.GetQueueLevels(out int first, out int next, out int third);
            Check(first == 1 && next == 0 && third == 0, "Legacy integer API safely represents obstacle slots");

            CurrentCase = "tower placement and queue advance";
            GameObject incoming = (GameObject)Queue[0];
            int moves = _game.TotalMoves;
            _game.GetCellHit(0, 0);
            Check(!_grid.IsSettled() && _game.IsResolvingMove, "Tower placement holds settlement/save gate");
            Check(incoming.GetComponent<QueuePiecePresentation>().IsQueued == false, "Tower handoff disables preview driver");
            while (!_grid.IsSettled() || _game.IsResolvingMove) yield return null;
            float previewWaitEnd = Time.time + _game.tower.GetComponent<TowerController>().QueueAdvanceDuration;
            while (Time.time <= previewWaitEnd) yield return null;
            Check(Board[0, 0] == incoming && _game.TotalMoves == moves + 1, "Tower lands in logical bottom cell and records move");
            Check(_game.score == 0 && _game.level == 2, "Non-merging tower drop preserves score/highest level");
            Check(_game.ActiveOrderedEntryIndex == 1 && _game.QueueIndex == 4 && RecordAt(2).prefabId == "tower-2", "Queue replenishment preserves exact entry cursor");
            QueuePiecePresentation frontPresentation = ((GameObject)Queue[0]).GetComponent<QueuePiecePresentation>();
            Debug.Log("[Test] Front preview diagnostic: position=" + frontPresentation.transform.position + ", target=" + _queue.PositionForSlot(0) +
                ", elapsed=" + typeof(QueuePiecePresentation).GetField("_elapsed", Flags).GetValue(frontPresentation) + ", duration=" + typeof(QueuePiecePresentation).GetField("_duration", Flags).GetValue(frontPresentation) + ", deltaTime=" + Time.deltaTime);
            Check(Vector3.Distance(((GameObject)Queue[0]).transform.position, _queue.PositionForSlot(0)) < 0.01f, "Obstacle preview slides to front slot");
            Check(((GameObject)Queue[0]).transform.localScale == Vector3.one && ((GameObject)Queue[1]).transform.localScale == Vector3.one * 0.5f, "Mixed preview scales match existing queue layout");

            CurrentCase = "breakable obstacle placement and invalid columns";
            incoming = (GameObject)Queue[0];
            moves = _game.TotalMoves;
            int cursor = _game.QueueIndex;
            _game.GetCellHit(2, 2);
            Check((GameObject)Queue[0] == incoming && _game.TotalMoves == moves && _game.QueueIndex == cursor, "Blocked column consumes no obstacle/move/cursor");
            _game.GetCellHit(0, 0);
            Check(!_grid.IsSettled() && _game.IsResolvingMove, "Obstacle motion holds settlement/save gate");
            while (!_grid.IsSettled() || _game.IsResolvingMove) yield return null;
            previewWaitEnd = Time.time + _game.tower.GetComponent<TowerController>().QueueAdvanceDuration;
            while (Time.time <= previewWaitEnd) yield return null;
            Check(Obstacles[0, 1] != null && Obstacles[0, 1].gameObject == incoming && Obstacles[0, 1].Durability == 3, "Queued breakable lands above supporting tower with 3-hit default");
            Check(Obstacles[0, 1].RequiredPieceId == "queue:1" && _game.TotalMoves == moves + 1 && _game.score == 0, "Obstacle source provenance and zero merge score");
            Vector3 fixedPosition = incoming.transform.position;
            for (int frame = 0; frame < 5; frame++) yield return null;
            Check(incoming.transform.position == fixedPosition, "Breakable stays fixed after landing");

            CurrentCase = "falling obstacle placement and look-ahead preservation";
            incoming = (GameObject)Queue[0];
            _queue.visibleCount = 3; // Reveal already-generated third preview; no purchase/network request.
            cursor = _game.QueueIndex;
            for (int frame = 0; frame < 4; frame++) yield return null;
            Check(_game.QueueIndex == cursor && ((GameObject)Queue[2]).transform.position.y > -900f, "Look-ahead reveal neither rerolls nor skips a preview");
            _game.GetCellHit(0, 0);
            while (!_grid.IsSettled() || _game.IsResolvingMove) yield return null;
            Check(Obstacles[0, 2] != null && Obstacles[0, 2].gameObject == incoming && Obstacles[0, 2].Type == BoardObstacleType.FallingUnbreakable, "Falling unbreakable queues and lands on support");
            Check(_game.score == 0 && incoming.GetComponent<TowerController>() == null, "Falling obstacle is not a numbered scoring tower");

            CurrentCase = "partially damaged obstacles and JSON resume";
            Obstacles[0, 1].Damage();
            Check(Obstacles[0, 1].Durability == 2, "Fixture stores remaining rather than original durability");
            SaveInto(run);
            run.breakablesRemoved = 4;
            run.fallingUnbreakablesRemoved = 3;
            run.tutorialEntryIndex = 1;
            run.tutorialStepIndex = 2;
            run.tutorialEntryDismissed = true;
            run.removedRequiredPieceIds.Add("board:0:0");
            run.lookAheadTurnsRemaining = 2;
            run.lookAheadUsed = true;
            string snapshot = JsonUtility.ToJson(run);
            var restored = JsonUtility.FromJson<LevelRunData>(snapshot);
            LoadRun(restored);
            for (int frame = 0; frame < 5; frame++) yield return null;
            Check(_game.QueueIndex == restored.queueIndex && _game.ActiveOrderedEntryIndex == restored.queuePieces[0].orderedEntryIndex, "Resume retains cursor/front provenance");
            Check(JsonUtility.ToJson(new QueueWrapper { pieces = _game.CaptureQueuePieces() }) == JsonUtility.ToJson(new QueueWrapper { pieces = restored.queuePieces }), "Every saved preview identity restored without reroll");
            Check(_queue.visibleCount == 3 && _game.LookAheadTurnsRemaining == 2 && _game.LookAheadUsed, "Look-ahead turns and visibility survive resume");
            Check(Obstacles[0, 1].PrefabId == "breakable-3" && Obstacles[0, 1].Durability == 2 && Obstacles[0, 1].RequiredPieceId == "queue:1", "Exact obstacle prefab and remaining durability survive resume");
            Check(restored.breakablesRemoved == 4 && restored.fallingUnbreakablesRemoved == 3 && restored.requiredBreakables == run.requiredBreakables, "Removal counters and finite totals round-trip without reset");
            Check(restored.tutorialEntryIndex == 1 && restored.tutorialStepIndex == 2 && restored.tutorialEntryDismissed && restored.removedRequiredPieceIds.Count == 1, "Tutorial and required-source progress round-trip");
            Check(restored.attemptId == "isolated-attempt" && restored.attemptNumber == 7 && restored.continuesUsed == 2, "Attempt/continue identity preserved");
            GameObject preservedFront = (GameObject)Queue[0];
            var bad = JsonUtility.FromJson<LevelRunData>(snapshot);
            bad.queuePieces[0].prefabId = "missing-prefab";
            ExpectThrows(() => _game.ConfigurePrefabRun(_definition, bad), "Unknown queue ID fails before deleting current previews");
            Check((GameObject)Queue[0] == preservedFront, "Unknown saved ID does not reset current state");
            bad = JsonUtility.FromJson<LevelRunData>(snapshot);
            bad.towerPieces[0].prefabId = "unknown-art";
            ExpectThrows(() => _grid.LoadPrefabBoard(bad), "Unknown board ID fails before replacing current board");
            Check(Obstacles[0, 1] != null && Obstacles[0, 1].Durability == 2, "Unknown saved board ID leaves existing obstacle state intact");

            CurrentCase = "full-column legality for obstacle and tower queues";
            var full = NewRun();
            full.towerPieces = new List<TowerPieceSaveData>();
            for (int column = 0; column < 3; column++) for (int row = 0; row < 3; row++) full.towerPieces.Add(new TowerPieceSaveData { prefabId = "tower-1", towerLevel = 1, column = column, row = row });
            full.obstacles.Clear();
            full.queueIndex = 6;
            full.queuePieces = new List<QueuePieceSaveData> { new QueuePieceSaveData { prefabId = "breakable-1" }, new QueuePieceSaveData { prefabId = "tower-1" }, new QueuePieceSaveData { prefabId = "tower-2" } };
            LoadRun(full);
            for (int frame = 0; frame < 4; frame++) yield return null;
            Check((bool)Invoke(_game, "CheckLoseCondition_FullGrid"), "Full board has no legal move for an obstacle");
            moves = _game.TotalMoves;
            cursor = _game.QueueIndex;
            incoming = (GameObject)Queue[0];
            _game.GetCellHit(0, 0);
            Check((GameObject)Queue[0] == incoming && _game.TotalMoves == moves && _game.QueueIndex == cursor, "Obstacle cannot merge into a full tower column");
            full.queuePieces[0].prefabId = "tower-1";
            LoadRun(full);
            for (int frame = 0; frame < 3; frame++) yield return null;
            Check(!(bool)Invoke(_game, "CheckLoseCondition_FullGrid"), "Matching numbered top merge remains legal");
            incoming = (GameObject)Queue[0];
            _game.GetCellHit(0, 0);
            while (!_grid.IsSettled() || _game.IsResolvingMove) yield return null;
            Check(incoming.GetComponent<TowerController>().level >= 2 && incoming.GetComponent<TowerController>().CurrentPrefabId != "tower-1" && _game.score > 0, "Full-column numbered merge still levels, resolves art, and scores");

            CurrentCase = "weighted tail generation and fixed-unbreakable errors";
            run = NewRun();
            run.towerPieces.Clear();
            run.obstacles.Clear();
            LoadRun(run);
            for (int frame = 0; frame < 3; frame++) yield return null;
            for (int index = 0; index < 12; index++) Invoke(_game, "AddNextQueuePiece");
            List<QueuePieceSaveData> generated = _game.CaptureQueuePieces();
            Check(generated.Count == 15 && generated.Take(6).Select(record => record.prefabId).SequenceEqual(new[] { "tower-1", "breakable-3", "falling-unbreakable", "tower-2", "breakable-2", "tower-1" }), "Complete scripted queue precedes weighted tail");
            Check(generated.Skip(6).All(record => record.orderedEntryIndex == -1 && (record.prefabId == "tower-1" || record.prefabId == "tower-2")), "Weighted tail excludes zero-weight obstacles");
            GameObject forbidden = _catalog.FindObstacle(BoardPieceKind.FixedUnbreakable);
            ((List<PrefabQueueEntry>)_definition.OrderedQueue).Add(new PrefabQueueEntry { prefab = forbidden });
            ExpectThrows(() => Invoke(_game, "AddNextQueuePiece"), "Runtime rejects forbidden ordered fixed-unbreakable source");
            ((List<PrefabQueueEntry>)_definition.OrderedQueue).RemoveAt(6);
            ((List<WeightedPrefabEntry>)_definition.WeightedQueue).Add(new WeightedPrefabEntry { prefab = forbidden, weight = 0f });
            ExpectThrows(() => Invoke(_game, "AddNextQueuePiece"), "Runtime rejects zero-weight fixed-unbreakable source");
            ((List<WeightedPrefabEntry>)_definition.WeightedQueue).RemoveAt(3);

            CurrentCase = "old numeric queue and board migration";
            var legacyDefinition = MakeDefinition();
            ((List<PrefabQueueEntry>)legacyDefinition.OrderedQueue).Clear();
            ((List<PrefabQueueEntry>)legacyDefinition.OrderedQueue).Add(new PrefabQueueEntry { prefab = _catalog.FindTower(1) });
            ((List<PrefabQueueEntry>)legacyDefinition.OrderedQueue).Add(new PrefabQueueEntry { prefab = _catalog.FindTower(2) });
            legacyDefinition.PrefabGrid[1].cells[2] = forbidden;
            var legacy = new LevelRunData { levelNumber = 1, attemptId = "legacy-attempt", attemptNumber = 9, continuesUsed = 3, queueIndex = 2, firstInQueue = 1, nextInQueue = 2, board = new List<Vector3> { new Vector3(0, 0, 1) } };
            PrefabRunPersistence.UpgradeLegacyRun(legacyDefinition, legacy);
            Check(legacy.queuePieces.Count == 2 && legacy.queuePieces[0].orderedEntryIndex == 0 && legacy.queuePieces[1].orderedEntryIndex == 1 && legacy.queueIndex == 2, "Old two-slot queue upgrade preserves ordered cursor");
            Check(legacy.towerPieces[0].prefabId == "tower-1" && legacy.obstacles.Count == 1 && legacy.obstacles[0].type == BoardObstacleType.FixedUnbreakable, "Old numeric board and pre-obstacle-state save supported");
            Check(legacy.attemptId == "legacy-attempt" && legacy.continuesUsed == 3 && legacy.breakablesRemoved == 0 && legacy.fallingUnbreakablesRemoved == 0, "Upgrade preserves attempt/continue data without inventing removal counts");
            _definition = legacyDefinition;
            LoadRun(legacy);
            for (int frame = 0; frame < 4; frame++) yield return null;
            Check(_game.QueueIndex == 3 && RecordAt(0).prefabId == "tower-1" && RecordAt(1).prefabId == "tower-2" && RecordAt(2).orderedEntryIndex == -1, "Only missing third preview is generated after legacy resume");
            var unknownLegacy = new LevelRunData { firstInQueue = 999, nextInQueue = 1, queueIndex = 2, attemptId = "keep-me" };
            ExpectThrows(() => PrefabRunPersistence.UpgradeLegacyRun(legacyDefinition, unknownLegacy), "Unresolvable old queue does not silently substitute a tower");
            Check(unknownLegacy.pieceSaveVersion == 0 && unknownLegacy.attemptId == "keep-me", "Failed upgrade applies no partial version/account reset");
            Check(LevelCatalog.Levels.Count == 100 && LevelCatalog.Levels.All(level => level.UsesPrefabDefinition && level.IsValid(out _)), "Published migrated campaign catalog remains valid");

            CurrentCase = "mixed queue screenshot";
            UnityEngine.Object.Destroy(_definition);
            _definition = MakeDefinition();
            LoadRun(NewRun());
            _queue.visibleCount = 3;
            float screenshotReadyAt = Time.time + 0.35f; // Existing merge effects expire after 0.25 seconds.
            while (Time.time <= screenshotReadyAt) yield return null;
            ScreenCapture.CaptureScreenshot("Assets/LevelPrefabQueueVerification.png");
            SessionState.SetString("PlayModeTest.ScreenshotPath", "Assets/LevelPrefabQueueVerification.png");
            for (int frame = 0; frame < 2; frame++) yield return null;
            CurrentCase = "complete";
            Debug.Log("[Test] Step 2 complete: " + _assertions + " assertions. No player-data or network writes.");
        }

        public static void Cleanup()
        {
            if (_game != null) _game.StopAllCoroutines();
            if (_definition != null) UnityEngine.Object.Destroy(_definition);
            if (_root != null) UnityEngine.Object.Destroy(_root);
        }

        private static LevelDefinition MakeDefinition()
        {
            var level = ScriptableObject.CreateInstance<LevelDefinition>();
            level.columns = 3;
            level.rows = 3;
            level.moveLimit = 20;
            level.hideFlags = HideFlags.HideAndDontSave;
            var rows = new List<PrefabGridRow> { new PrefabGridRow(3), new PrefabGridRow(3), new PrefabGridRow(3) };
            var ordered = new List<PrefabQueueEntry> {
                new PrefabQueueEntry { prefab = _catalog.FindTower(1) },
                new PrefabQueueEntry { prefab = _catalog.FindObstacle(BoardPieceKind.Breakable, 3) },
                new PrefabQueueEntry { prefab = _catalog.FindObstacle(BoardPieceKind.FallingUnbreakable) },
                new PrefabQueueEntry { prefab = _catalog.FindTower(2) },
                new PrefabQueueEntry { prefab = _catalog.FindObstacle(BoardPieceKind.Breakable, 2) },
                new PrefabQueueEntry { prefab = _catalog.FindTower(1) } };
            var weighted = new List<WeightedPrefabEntry> { new WeightedPrefabEntry { prefab = _catalog.FindTower(1), weight = 1f }, new WeightedPrefabEntry { prefab = _catalog.FindTower(2), weight = 2f }, new WeightedPrefabEntry { prefab = _catalog.FindObstacle(BoardPieceKind.Breakable, 1), weight = 0f } };
            level.ConfigurePrefabData(_catalog, rows, ordered, weighted, new List<LevelObjective> { new LevelObjective { type = LevelObjectiveType.ReachScore, target = 100000 } });
            return level;
        }

        private static LevelRunData NewRun()
        {
            var run = new LevelRunData { levelNumber = 1, attemptId = "test", movesRemaining = 20 };
            PrefabRunPersistence.InitializeStartingBoard(_definition, run);
            return run;
        }

        private static void LoadRun(LevelRunData run)
        {
            _game.StopAllCoroutines();
            typeof(GameController).GetField("moveResolving", Flags).SetValue(_game, false);
            _grid.Configure(_definition);
            _game.ConfigurePrefabRun(_definition, run);
            _game.Load(new Data_Persistence.GameSaveData { score = run.score, level = run.highestTowerLevel, firstInQueue = run.firstInQueue, nextInQueue = run.nextInQueue }, new Data_Persistence.ProgressionData());
            _grid.LoadPrefabBoard(run);
            _game.RebuildQueueFromSaved();
            _game.state = GameController.GameState.play;
            BoardCameraFitter.Fit(_camera, 3, 3, _grid.WorldOffset);
        }

        private static void SaveInto(LevelRunData run)
        {
            run.queueIndex = _game.QueueIndex;
            run.queuePieces = _game.CaptureQueuePieces();
            run.towerPieces = _grid.CapturePrefabTowerState();
            run.obstacles = _grid.CaptureObstacles();
            run.board = _grid.CaptureBoardState();
            run.score = _game.score;
            run.highestTowerLevel = _game.level;
        }

        private static QueuePieceSaveData RecordAt(int index) => ((GameObject)Queue[index]).GetComponent<QueuePiecePresentation>().Record;
        private static object Invoke(object target, string name) => target.GetType().GetMethod(name, Flags).Invoke(target, null);
        private static void Check(bool value, string label)
        {
            _assertions++;
            Debug.Log("[Test] " + label + " = " + value);
            if (!value) throw new InvalidOperationException(CurrentCase + ": " + label);
        }
        private static void ExpectThrows(Action action, string label)
        {
            bool rejected = false;
            try { action(); }
            catch (InvalidOperationException) { rejected = true; }
            catch (TargetInvocationException exception) when (exception.InnerException is InvalidOperationException) { rejected = true; }
            Check(rejected, label);
        }
        [Serializable] private class QueueWrapper { public List<QueuePieceSaveData> pieces; }
    }
}
