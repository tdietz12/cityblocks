using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    public static class LevelObstacleTutorialTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static GameController _game;
        private static GridController _grid;
        private static QueueController _queue;
        private static LevelSession _session;
        private static LevelDefinition _definition;
        private static LevelRunData _run;
        private static BoardPieceCatalog _catalog;
        private static GameObject _root, _canvasRoot;
        private static UI.LevelTutorialController _tutorial;
        private static UI.ObjectiveCardUI _card;
        private static int _assertions, _tutorialCompletions;
        private static FieldInfo _analyticsSuppression;
        private static bool _previousAnalyticsSuppression;
        public static int Assertions => _assertions;
        public static string CurrentCase { get; private set; }
        private static IList Queue => (IList)typeof(QueueController).GetField("towerQueue", Flags).GetValue(_queue);
        private static GameObject[,] Board => (GameObject[,])typeof(GridController).GetField("grid", Flags).GetValue(_grid);
        private static BoardObstacle[,] Obstacles => (BoardObstacle[,])typeof(GridController).GetField("obstacles", Flags).GetValue(_grid);

        public static IEnumerator RunCases()
        {
            _assertions = 0;
            _tutorialCompletions = 0;
            _analyticsSuppression = typeof(LevelAnalytics).GetField("SuppressServiceSubmissionForEditorTests", BindingFlags.Static | BindingFlags.NonPublic);
            _previousAnalyticsSuppression = (bool)_analyticsSuppression.GetValue(null);
            _analyticsSuppression.SetValue(null, true);
            Check((bool)_analyticsSuppression.GetValue(null), "Editor test analytics submission is isolated");
            _catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
            _root = new GameObject("Isolated obstacle tests");
            _root.SetActive(false);
            _queue = _root.AddComponent<QueueController>();
            _grid = _root.AddComponent<GridController>();
            _game = _root.AddComponent<GameController>();
            _session = _root.AddComponent<LevelSession>();
            _game.enabled = false;
            _session.enabled = false;
            _game.queue = _queue; _game.grid = _grid;
            _game.tower = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tower.prefab");
            _grid.game = _game; _grid.cell = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Cell/Cell.prefab");
            _root.SetActive(true);
            LevelAnalytics.EventRecorded += Analytics;

            for (int hits = 1; hits <= 3; hits++)
            {
                CurrentCase = hits + "-hit adjacent merge sequence";
                _definition = MakeDefinition();
                _definition.PrefabGrid[0].cells[0] = _catalog.FindTower(1);
                _definition.PrefabGrid[0].cells[1] = _catalog.FindObstacle(BoardPieceKind.Breakable, hits);
                LoadFresh();
                for (int frame = 0; frame < 3; frame++) yield return null;
                for (int merge = 1; merge <= hits; merge++)
                {
                    _game.GetCellHit(0, 0);
                    while (!_grid.IsSettled() || _game.IsResolvingMove) yield return null;
                    Check(Board[0, 0].GetComponent<TowerController>().level == merge + 1, "Adjacent actual merge level " + merge);
                    if (merge < hits) Check(Obstacles[1, 0].Durability == hits - merge && _run.breakablesRemoved == 0, "One damage per merge, no premature removal");
                    else Check(Obstacles[1, 0] == null && _run.breakablesRemoved == 1 && _run.removedRequiredPieceIds.Contains("board:1:0"), "One removal at zero durability");
                }
            }

            CurrentCase = "deduplication, diagonals and power-up-only level change";
            _definition = MakeDefinition();
            _definition.PrefabGrid[0].cells[0] = _catalog.FindTower(1);
            _definition.PrefabGrid[0].cells[1] = _catalog.FindObstacle(BoardPieceKind.Breakable, 3);
            LoadFresh();
            for (int frame = 0; frame < 3; frame++) yield return null;
            _grid.DamageAdjacentBreakables(new List<Vector2Int> { new Vector2Int(0, 0), new Vector2Int(0, 0), new Vector2Int(2, 0) });
            Check(Obstacles[1, 0].Durability == 2, "Batch cells deduplicate obstacle damage");
            _grid.DamageAdjacentBreakables(0, 1);
            Check(Obstacles[1, 0].Durability == 2, "Diagonal cell does not damage obstacle");
            typeof(GameController).GetMethod("ApplyLevelUpPowerUp", Flags).Invoke(_game, new object[] { 0, 0 });
            while (!_grid.IsSettled() || _game.IsResolvingMove) yield return null;
            Check(Board[0, 0].GetComponent<TowerController>().level == 2 && Obstacles[1, 0].Durability == 2, "Level-up power-up alone causes no damage");

            CurrentCase = "initial falling exits, stacked obstacles and gravity cascade";
            _definition = MakeDefinition();
            _definition.PrefabGrid[0].cells[0] = _catalog.FindObstacle(BoardPieceKind.FallingUnbreakable);
            _definition.PrefabGrid[1].cells[0] = _catalog.FindObstacle(BoardPieceKind.FallingUnbreakable);
            _definition.PrefabGrid[2].cells[0] = _catalog.FindTower(1);
            _definition.PrefabGrid[1].cells[2] = _catalog.FindObstacle(BoardPieceKind.FixedUnbreakable);
            LoadFresh();
            Check(!_grid.IsSettled() && _run.fallingUnbreakablesRemoved == 0, "Exit animation blocks settlement and does not count early");
            Vector3 fixedPosition = Obstacles[2, 1].transform.position;
            while (!_grid.IsSettled()) yield return null;
            Check(_run.fallingUnbreakablesRemoved == 2 && _grid.RemainingObstacles(BoardObstacleType.FallingUnbreakable) == 0, "Stacked falling pieces each exit once");
            Check(Board[0, 0] != null && Board[0, 0].GetComponent<TowerController>().level == 1, "Tower above departing stack settles at bottom");
            Check(Obstacles[2, 1].transform.position == fixedPosition, "Fixed unbreakable remains fixed when unsupported");
            var removal = new LevelObjective { type = LevelObjectiveType.RemoveAllFallingUnbreakables };
            Check(_session.IsObjectiveMet(removal), "No-target falling objective includes all initial sources");
            string saved = JsonUtility.ToJson(_run);
            _run.towerPieces = _grid.CapturePrefabTowerState(); _run.obstacles = _grid.CaptureObstacles();
            _grid.LoadPrefabBoard(_run);
            while (!_grid.IsSettled()) yield return null;
            Check(_run.fallingUnbreakablesRemoved == 2, "Restoring a cleared board does not recount exits");

            CurrentCase = "queued bottom exit and finite future objective sources";
            _definition = MakeDefinition();
            var ordered = (List<PrefabQueueEntry>)_definition.OrderedQueue;
            ordered.Clear();
            ordered.Add(new PrefabQueueEntry { prefab = _catalog.FindObstacle(BoardPieceKind.FallingUnbreakable) });
            ordered.Add(new PrefabQueueEntry { prefab = _catalog.FindObstacle(BoardPieceKind.Breakable, 1) });
            ordered.Add(new PrefabQueueEntry { prefab = _catalog.FindTower(1) });
            LoadFresh();
            for (int frame = 0; frame < 3; frame++) yield return null;
            var allBreakables = new LevelObjective { type = LevelObjectiveType.RemoveAllBreakables };
            Check(!_session.IsObjectiveMet(allBreakables) && _session.ObjectiveTarget(allBreakables) == 1, "Future ordered breakable prevents an empty-board win");
            _game.GetCellHit(0, 0);
            while (!_grid.IsSettled() || _game.IsResolvingMove) yield return null;
            Debug.Log("[Test] Queued exit state: removed=" + _run.fallingUnbreakablesRemoved + ", required IDs=" + string.Join(",", _run.removedRequiredPieceIds) + ", remaining=" + _grid.RemainingObstacles(BoardObstacleType.FallingUnbreakable));
            Check(_run.fallingUnbreakablesRemoved == 1 && _run.removedRequiredPieceIds.Contains("queue:0"), "Queued falling piece exits bottom with ordered provenance");
            Check(_session.IsObjectiveMet(new LevelObjective { type = LevelObjectiveType.RemoveAllFallingUnbreakables }), "Finite falling objective completes after queued source exits");
            _game.GetCellHit(1, 0);
            while (!_grid.IsSettled() || _game.IsResolvingMove) yield return null;
            _grid.DamageAdjacentBreakables(0, 0);
            Check(_session.IsObjectiveMet(allBreakables), "All-source breakable objective waits for actual queued removal");

            CurrentCase = "target-only, AND objectives and saved removal progress";
            _definition = MakeDefinition();
            _definition.PrefabGrid[0].cells[1] = _catalog.FindObstacle(BoardPieceKind.Breakable, 1);
            _definition.PrefabGrid[0].cells[2] = _catalog.FindObstacle(BoardPieceKind.Breakable, 1);
            LoadFresh();
            for (int frame = 0; frame < 3; frame++) yield return null;
            var target = new LevelObjective { type = LevelObjectiveType.RemoveAllBreakables, useRemovalTarget = true, target = 1 };
            _grid.DamageAdjacentBreakables(0, 0);
            Check(_session.IsObjectiveMet(target) && _grid.RemainingObstacles(BoardObstacleType.Breakable) == 1, "Target count completes even with another breakable remaining");
            Check(!_session.IsObjectiveMet(new LevelObjective { type = LevelObjectiveType.RemoveAllBreakables }), "No-target mode still waits for every required source");
            _run.breakablesRemoved = 2;
            Check(!_session.IsObjectiveMet(new LevelObjective { type = LevelObjectiveType.RemoveAllBreakables }), "Unrelated counts cannot replace an unremoved required source");
            _definition.objectives = new List<LevelObjective> { target, new LevelObjective { type = LevelObjectiveType.ReachScore, target = 10 } };
            Check(!_session.ObjectivesMet(), "Every objective must be satisfied");
            _game.score = 10;
            Check(_session.ObjectivesMet(), "Mixed removal and score objectives use AND semantics");
            _game.level = 3;
            Check(_session.IsObjectiveMet(new LevelObjective { type = LevelObjectiveType.ReachTowerLevel, towerPrefab = _catalog.FindTower(3) }), "Reach Tower resolves prefab threshold");
            _run.towerPieces = _grid.CapturePrefabTowerState(); _run.obstacles = _grid.CaptureObstacles();
            var restored = JsonUtility.FromJson<LevelRunData>(JsonUtility.ToJson(_run));
            _grid.LoadPrefabBoard(restored);
            Check(restored.breakablesRemoved == 2 && restored.removedRequiredPieceIds.Contains("board:1:0"), "Removal counters and provenance survive JSON resume");

            CurrentCase = "entry-bound tutorial buttons, placement and resume";
            _canvasRoot = new GameObject("Test Canvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler), typeof(UnityEngine.UI.GraphicRaycaster));
            _canvasRoot.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = _canvasRoot.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(540, 960);
            var eventRoot = new GameObject("Test EventSystem", typeof(UnityEngine.EventSystems.EventSystem), typeof(UnityEngine.EventSystems.StandaloneInputModule)); eventRoot.transform.SetParent(_root.transform);
            var templates = new GameObject("Inactive tutorial templates", typeof(RectTransform)); templates.transform.SetParent(_canvasRoot.transform); templates.SetActive(false);
            GameObject buttonStep = MakeStep(templates.transform, "Press Continue", false);
            GameObject moveStep = MakeStep(templates.transform, "Place this tower", true);
            _definition = MakeDefinition();
            ordered = (List<PrefabQueueEntry>)_definition.OrderedQueue;
            ordered[0].tutorialSteps.Add(buttonStep); ordered[0].tutorialSteps.Add(moveStep);
            ordered[2].prefab = ordered[0].prefab; ordered[2].tutorialSteps.Add(moveStep);
            LoadFresh();
            for (int frame = 0; frame < 3; frame++) yield return null;
            _tutorial = _canvasRoot.AddComponent<UI.LevelTutorialController>();
            _tutorial.StartTutorial(_session, _game);
            Check(_tutorial.CurrentEntryIndex == 0 && _tutorial.CurrentStepIndex == 0 && _tutorial.IsTutorialActive, "Guidance shows only for front ordered entry");
            int moves = _game.TotalMoves; GameObject head = (GameObject)Queue[0];
            _game.GetCellHit(0, 0);
            Check(_game.TotalMoves == moves && (GameObject)Queue[0] == head, "Required button gates placement without consuming queue");
            _tutorial.CurrentStepInstance.GetComponentInChildren<UnityEngine.UI.Button>().onClick.Invoke();
            Check(_tutorial.CurrentStepIndex == 1 && (GameObject)Queue[0] == head && _run.tutorialStepIndex == 1, "Button advances within same entry and persists substep");
            _game.state = GameController.GameState.powerUp;
            for (int frame = 0; frame < 3; frame++) yield return null;
            Check(_game.state == GameController.GameState.powerUp && !_tutorial.CurrentStepInstance.activeSelf, "Tutorial cannot override power-up state");
            _game.state = GameController.GameState.play;
            _tutorial.StartTutorial(_session, _game);
            Check(_tutorial.CurrentStepIndex == 1, "Rebinding tutorial resumes active substep");
            _game.GetCellHit(0, 0);
            while (!_grid.IsSettled() || _game.IsResolvingMove) yield return null;
            Check(!_tutorial.IsTutorialActive && _tutorial.CurrentEntryIndex == 1 && _tutorialCompletions == 0, "Empty next entry does not complete future guidance");
            _game.GetCellHit(1, 0);
            while (!_grid.IsSettled() || _game.IsResolvingMove) yield return null;
            Check(_tutorial.IsTutorialActive && _tutorial.CurrentEntryIndex == 2, "Repeated prefab gets independent later-entry guidance");
            _tutorial.AdvanceStep();
            Check(!_tutorial.IsTutorialActive && _run.tutorialEntryDismissed && _tutorialCompletions == 1, "Last button dismissal completes guidance without consuming piece");
            _tutorial.StartTutorial(_session, _game);
            Check(!_tutorial.IsTutorialActive && _run.tutorialEntryDismissed, "Dismissed guidance does not restart on resume");
            _game.state = GameController.GameState.win;
            for (int frame = 0; frame < 3; frame++) yield return null;
            Check(_game.state == GameController.GameState.win, "Tutorial cannot revive play after win");

            CurrentCase = "all objective HUD rows and screenshot";
            _definition.objectives = new List<LevelObjective> {
                new LevelObjective { type = LevelObjectiveType.ReachTowerLevel, towerPrefab = _catalog.FindTower(3) },
                new LevelObjective { type = LevelObjectiveType.ReachScore, target = 100 },
                new LevelObjective { type = LevelObjectiveType.RemoveAllBreakables, useRemovalTarget = true, target = 2 },
                new LevelObjective { type = LevelObjectiveType.RemoveAllFallingUnbreakables, useRemovalTarget = true, target = 1 } };
            var uiPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/LevelRulesUI.prefab");
            var cardTemplate = uiPrefab.GetComponentsInChildren<UI.ObjectiveCardUI>(true)[0];
            _card = UnityEngine.Object.Instantiate(cardTemplate, _canvasRoot.transform);
            RectTransform cardRect = _card.GetComponent<RectTransform>(); cardRect.anchorMin = cardRect.anchorMax = new Vector2(0, 1); cardRect.pivot = new Vector2(0, 1); cardRect.anchoredPosition = new Vector2(25, -30); cardRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 250);
            Sprite breakableIcon = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/BreakableObjectiveIcon.png"); Sprite fallingIcon = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/FallingUnbreakableObjectiveIcon.png");
            _card.BindWithRemovalObjectives(_definition, true, breakableIcon, fallingIcon, breakableIcon, fallingIcon, _session);
            _run.breakablesRemoved = 1; _run.fallingUnbreakablesRemoved = 1;
            _card.Refresh(3, 50);
            var labels = _card.GetComponentsInChildren<TMPro.TMP_Text>(true).Select(text => text.text).ToArray();
            Check(labels.Contains("3 / 3") && labels.Contains("50 / 100") && labels.Contains("Breakables: 1 / 2") && labels.Contains("Falling: 1 / 1"), "HUD supports all four objective types and progress counts");
            _run.breakablesRemoved = 2; _card.Refresh(3, 50); _card.Advance(0.04f);
            Check(_card.GetComponentsInChildren<RectTransform>(true).Any(rect => rect.localScale.x > 1f), "Removal progress uses existing row pulse");
            var cameraObject = new GameObject("Test camera"); cameraObject.transform.SetParent(_root.transform); var camera = cameraObject.AddComponent<Camera>(); camera.transform.position = new Vector3(1.5f, 9.5f, -4.5f); camera.transform.rotation = Quaternion.Euler(60, 0, 0); camera.backgroundColor = new Color(0.12f,0.15f,0.18f); camera.clearFlags = CameraClearFlags.SolidColor;
            BoardCameraFitter.Fit(camera, 3, 3, _grid.WorldOffset);
            float ready = Time.time + 0.35f; while (Time.time < ready) yield return null;
            ScreenCapture.CaptureScreenshot("Assets/LevelObstacleTutorialVerification.png"); SessionState.SetString("PlayModeTest.ScreenshotPath", "Assets/LevelObstacleTutorialVerification.png");
            for (int frame = 0; frame < 2; frame++) yield return null;
            Check(LevelCatalog.Levels.Count == 100 && LevelCatalog.Levels.All(level => level.UsesPrefabDefinition && level.IsValid(out _)), "Published migrated levels remain valid");
            CurrentCase = "complete";
        }

        private static LevelDefinition MakeDefinition()
        {
            var level = ScriptableObject.CreateInstance<LevelDefinition>(); level.hideFlags = HideFlags.HideAndDontSave; level.columns = level.rows = 3;
            var ordered = new List<PrefabQueueEntry>(); for (int index = 1; index <= 6; index++) ordered.Add(new PrefabQueueEntry { prefab = _catalog.FindTower(index) });
            level.ConfigurePrefabData(_catalog, new List<PrefabGridRow> { new PrefabGridRow(3), new PrefabGridRow(3), new PrefabGridRow(3) }, ordered,
                new List<WeightedPrefabEntry> { new WeightedPrefabEntry { prefab = _catalog.FindTower(1) } }, new List<LevelObjective> { new LevelObjective { type = LevelObjectiveType.ReachScore, target = 100000 } }); return level;
        }
        private static void LoadFresh()
        {
            _game.StopAllCoroutines(); typeof(GameController).GetField("moveResolving", Flags).SetValue(_game, false);
            _run = new LevelRunData { levelNumber = 1, attemptId = "isolated", movesRemaining = 20 }; PrefabRunPersistence.InitializeStartingBoard(_definition, _run);
            typeof(LevelSession).GetField("<Definition>k__BackingField", Flags).SetValue(_session, _definition);
            typeof(LevelSession).GetField("<Progress>k__BackingField", Flags).SetValue(_session, new LevelProgressData { activeRun = _run, levelTutorialComplete = true }); // Skip persistence in this isolated fixture.
            typeof(LevelSession).GetField("game", Flags).SetValue(_session, _game);
            _grid.Configure(_definition); _game.ConfigurePrefabRun(_definition, _run);
            _game.Load(new Data_Persistence.GameSaveData { level = _run.highestTowerLevel }, new Data_Persistence.ProgressionData());
            _grid.LoadPrefabBoard(_run); _game.RebuildQueueFromSaved(); _game.state = GameController.GameState.play;
        }
        private static GameObject MakeStep(Transform parent, string title, bool move)
        {
            var step = new GameObject(title, typeof(RectTransform)); step.transform.SetParent(parent, false);
            RectTransform rect = step.GetComponent<RectTransform>(); rect.sizeDelta = new Vector2(280, 100); rect.anchoredPosition = new Vector2(0, 200);
            var button = new GameObject("Continue", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button)); button.transform.SetParent(step.transform, false); button.GetComponent<RectTransform>().sizeDelta = new Vector2(180, 50);
            var component = step.AddComponent<UI.TutorialStep>(); component.continueButton = button.GetComponent<UnityEngine.UI.Button>(); component.advanceOnGameMove = move; return step;
        }
        private static void Analytics(string name, IDictionary<string, object> parameters) { if (name == "tutorial_complete") _tutorialCompletions++; }
        private static void Check(bool value, string message) { _assertions++; Debug.Log("[Test] " + CurrentCase + ": " + message + " = " + value); if (!value) throw new InvalidOperationException(message); }
        public static void Cleanup()
        {
            LevelAnalytics.EventRecorded -= Analytics;
            if (_analyticsSuppression != null)
            {
                _analyticsSuppression.SetValue(null, _previousAnalyticsSuppression);
                _analyticsSuppression = null;
            }
            if (_tutorial != null) UnityEngine.Object.Destroy(_tutorial); if (_game != null) _game.StopAllCoroutines();
            if (_canvasRoot != null) UnityEngine.Object.Destroy(_canvasRoot); if (_root != null) UnityEngine.Object.Destroy(_root);
        }
    }
}
