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
    public static class LevelDefinitionCampaignSmokeTests
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static int _checks;
        public static int Assertions => _checks;

        public static IEnumerator RunCases()
        {
            _checks = 0;
            var levels = LevelCatalog.Levels;
            var selected = new List<LevelDefinition> { levels.First(level => level.levelNumber == 1) };
            selected.Add(levels.First(level => level.difficulty == LevelDifficulty.Hard));
            selected.Add(levels.First(level => level.difficulty == LevelDifficulty.VeryHard));
            selected.Add(levels.First(level => level.PrefabGrid.Any(row => row.cells.Any(prefab => prefab != null && prefab.GetComponent<BoardPieceDefinition>().Kind != BoardPieceKind.Tower))));
            foreach (LevelDefinition definition in selected.Distinct())
            {
                var root = new GameObject("Migrated level " + definition.levelNumber + " smoke fixture");
                root.SetActive(false);
                var queue = root.AddComponent<QueueController>();
                var grid = root.AddComponent<GridController>();
                var game = root.AddComponent<GameController>(); game.enabled = false;
                var session = root.AddComponent<LevelSession>(); session.enabled = false;
                game.queue = queue; game.grid = grid; grid.game = game;
                game.tower = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tower.prefab");
                grid.cell = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Cell/Cell.prefab");
                root.SetActive(true);
                var run = new LevelRunData { levelNumber = definition.levelNumber, attemptId = "isolated-campaign-smoke", movesRemaining = definition.moveLimit };
                PrefabRunPersistence.InitializeStartingBoard(definition, run);
                typeof(LevelSession).GetField("<Definition>k__BackingField", Instance).SetValue(session, definition);
                typeof(LevelSession).GetField("<Progress>k__BackingField", Instance).SetValue(session, new LevelProgressData { activeRun = run, levelTutorialComplete = true });
                typeof(LevelSession).GetField("game", Instance).SetValue(session, game);
                grid.Configure(definition); game.ConfigurePrefabRun(definition, run);
                game.Load(new Data_Persistence.GameSaveData { level = run.highestTowerLevel }, new Data_Persistence.ProgressionData());
                grid.LoadPrefabBoard(run); game.RebuildQueueFromSaved(); game.state = GameController.GameState.play;
                while (!grid.IsSettled()) yield return null;
                Check(game.QueueReady && game.CaptureQueuePieces().Count == 3, "Level " + definition.levelNumber + " initializes an exact three-piece queue");
                Check(definition.firstWinRewards.coins == definition.FirstWinCoins, "Difficulty reward matches actual definition " + definition.levelNumber);
                Check(definition.showAdAfterWin == (definition.levelNumber > 9), "Approved first-nine-level ad exception " + definition.levelNumber);
                var records = game.CaptureQueuePieces();
                for (int index = 0; index < Math.Min(3, definition.OrderedQueue.Count); index++)
                    Check(records[index].prefabId == definition.OrderedQueue[index].prefab.GetComponent<BoardPieceDefinition>().SaveId, "Actual authored ordered prefix " + definition.levelNumber);

                UI.LevelTutorialController tutorial = null;
                if (definition.OrderedQueue.Any(entry => entry.tutorialSteps.Count > 0))
                {
                    var canvas = new GameObject("Actual tutorial fixture", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler), typeof(UnityEngine.UI.GraphicRaycaster));
                    canvas.transform.SetParent(root.transform); canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                    var eventSystem = new GameObject("Tutorial EventSystem", typeof(UnityEngine.EventSystems.EventSystem), typeof(UnityEngine.EventSystems.StandaloneInputModule)); eventSystem.transform.SetParent(root.transform);
                    tutorial = canvas.AddComponent<UI.LevelTutorialController>(); tutorial.StartTutorial(session, game);
                    Check(tutorial.IsTutorialActive, "Actual level tutorial prefab appears at queue front");
                    for (int step = 0; step < definition.OrderedQueue[0].tutorialSteps.Count && tutorial.IsTutorialActive; step++)
                    {
                        var component = tutorial.CurrentStepInstance.GetComponent<UI.TutorialStep>();
                        if (component == null || component.advanceOnGameMove) break;
                        component.continueButton.onClick.Invoke();
                    }
                }
                int moves = definition.levelNumber == 1 ? 2 : 1;
                for (int move = 0; move < moves; move++)
                {
                    int before = game.TotalMoves;
                    int preferred = definition.levelNumber == 1 ? 1 : 0;
                    for (int offset = 0; offset < definition.columns && game.TotalMoves == before; offset++) game.GetCellHit((preferred + offset) % definition.columns, 0);
                    Check(game.TotalMoves == before + 1, "Actual level accepts a legal placement " + definition.levelNumber);
                    session.RecordMove();
                    while (!grid.IsSettled() || game.IsResolvingMove) yield return null;
                }
                if (definition.levelNumber == 1) Check(session.ObjectivesMet(), "Migrated Level001 can reach its prefab tower objective with its authored queue");
                run.queuePieces = game.CaptureQueuePieces(); run.queueIndex = game.QueueIndex;
                run.towerPieces = grid.CapturePrefabTowerState(); run.obstacles = grid.CaptureObstacles();
                var restored = JsonUtility.FromJson<LevelRunData>(JsonUtility.ToJson(run));
                game.ConfigurePrefabRun(definition, restored); grid.LoadPrefabBoard(restored); game.RebuildQueueFromSaved();
                while (!grid.IsSettled()) yield return null;
                Check(game.CaptureQueuePieces().Select(record => record.prefabId).SequenceEqual(restored.queuePieces.Select(record => record.prefabId)), "Actual level queue resume preserves saved draws " + definition.levelNumber);
                Check(restored.attemptId == "isolated-campaign-smoke", "Resume retains attempt identity " + definition.levelNumber);
                game.StopAllCoroutines();
                if (tutorial != null) UnityEngine.Object.Destroy(tutorial);
                foreach (GameObject sceneRoot in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()) UnityEngine.Object.Destroy(sceneRoot);
                for (int frame = 0; frame < 3; frame++) yield return null;
            }
        }
        private static void Check(bool condition, string message) { _checks++; Debug.Log("[Campaign Smoke] " + message + " = " + condition); if (!condition) throw new InvalidOperationException(message); }
    }
}
