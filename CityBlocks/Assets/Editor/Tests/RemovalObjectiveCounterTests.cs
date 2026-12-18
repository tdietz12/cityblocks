using System;
using System.Collections.Generic;
using System.Reflection;
using Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    public static class RemovalObjectiveCounterTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static int _checks;

        [MenuItem("Tools/City Blocks/Tests/Removal Objective Counter Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Run these isolated logic checks in Edit Mode.");
            var previous = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
            _checks = 0;
            try
            {
                CheckLevel12();
                EditorSceneManager.CloseScene(scene, true);
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
                CheckIndependentCounters();
                Debug.Log("[RemovalCounters] PASS: " + _checks + " checks; no player progress or level assets changed.");
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(previous);
            }
        }

        private static void CheckLevel12()
        {
            var definition = LevelCatalog.Definition?.GetById(12);
            Check(definition != null, "Level ID 12 is in the catalog");
            CreateFixture(definition, out var game, out var grid, out var session, out var progress, out var ui, out var card);
            LevelRunData run = progress.activeRun;
            Check(run.requiredBreakables == 11, "Level 12 starts with eleven required parking lots");
            Check(Text(card, 0) == "11", "Level 12 HUD starts at eleven");
            var obstacles = (BoardObstacle[,])typeof(GridController).GetField("obstacles", Flags).GetValue(grid);
            for (int row = 0; row < definition.rows; row++)
                for (int column = 0; column < definition.columns; column++)
                {
                    BoardObstacle obstacle = obstacles[column, row];
                    if (obstacle == null || obstacle.Type != BoardObstacleType.Breakable) continue;
                    for (int hit = 0; hit < 3 && obstacle.Durability > 0; hit++)
                        grid.DamageAdjacentBreakables(column - 1, row, false);
                    Check(obstacle.Durability == 0, "Actual board damage removes lot at " + column + "," + row);
                    Check(Text(card, 0) == Mathf.Max(0, 11 - run.breakablesRemoved).ToString(),
                        "Removal event refreshes level 12 HUD; removed=" + run.breakablesRemoved);
                }
            Check(run.breakablesRemoved == 11 && Text(card, 0) == "0", "All eleven lots removed, HUD zero");
            Check(session.IsObjectiveMet(definition.objectives[0]), "Level 12 removal objective met");
            progress.Complete(12, 13);
            Check(progress.activeRun == null, "Completion clears persisted active run");
            ui.Refresh();
            Check(Text(card, 0) == "0", "Completion does not reset counter to eleven");
            Check(session.IsObjectiveMet(definition.objectives[0]), "Completed objective remains met for HUD presentation");
            Debug.Log("[RemovalCounters] Level 12: real damage -> removal events -> HUD countdown -> completion preserved at zero.");
        }

        private static void CheckIndependentCounters()
        {
            var definition = ScriptableObject.CreateInstance<LevelDefinition>();
            try
            {
                definition.levelNumber = 12;
                definition.columns = definition.rows = 3;
                var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
                definition.ConfigurePrefabData(catalog,
                    new List<PrefabGridRow> { new PrefabGridRow(3), new PrefabGridRow(3), new PrefabGridRow(3) },
                    new List<PrefabQueueEntry>(), new List<WeightedPrefabEntry>(),
                    new List<LevelObjective>
                    {
                        new LevelObjective { type = LevelObjectiveType.RemoveAllBreakables, target = 3, useRemovalTarget = true },
                        new LevelObjective { type = LevelObjectiveType.RemoveAllFallingUnbreakables, target = 2, useRemovalTarget = true }
                    });
                CreateFixture(definition, out var game, out var grid, out var session, out var progress, out var ui, out var card);
                Check(Text(card, 0) == "3" && Text(card, 1) == "2", "Both removal targets show remaining counts");
                var removal = typeof(GridController).GetMethod("RecordObstacleRemoval", Flags);
                var marker = new GameObject("Removal record fixture").AddComponent<BoardObstacle>();
                marker.enabled = false;
                marker.Initialize(BoardObstacleType.Breakable, 0, 0, 1, Vector3.zero);
                removal.Invoke(grid, new object[] { marker });
                Check(Text(card, 0) == "2" && Text(card, 1) == "2", "Breakable removal decrements only matching counter");
                marker.Initialize(BoardObstacleType.FallingUnbreakable, 0, 0, 0, Vector3.zero);
                removal.Invoke(grid, new object[] { marker });
                Check(Text(card, 0) == "2" && Text(card, 1) == "1", "Falling removal decrements only matching counter");

                // Simulate the JSON reload performed by an extra-moves continue, without touching player files.
                var reloaded = JsonUtility.FromJson<LevelProgressData>(JsonUtility.ToJson(progress));
                typeof(LevelSession).GetProperty("Progress").SetValue(session, reloaded);
                grid.BindObstacleProgress(reloaded.activeRun);
                removal.Invoke(grid, new object[] { marker });
                Check(ReferenceEquals(grid.ObstacleRun, session.ActiveRun), "Reloaded session and grid track the same run");
                Check(Text(card, 0) == "2" && Text(card, 1) == "0", "Removal after run rebind updates HUD and reloaded progress");
                marker.Initialize(BoardObstacleType.Breakable, 0, 0, 1, Vector3.zero);
                removal.Invoke(grid, new object[] { marker });
                removal.Invoke(grid, new object[] { marker });
                removal.Invoke(grid, new object[] { marker });
                Check(Text(card, 0) == "0" && Text(card, 1) == "0", "Counters clamp at zero even beyond targets");
                reloaded.Complete(12, 13);
                ui.Refresh();
                Check(Text(card, 0) == "0" && Text(card, 1) == "0", "Both completed removal counters retain zero");
                Debug.Log("[RemovalCounters] Both counter types: independent events, reloaded-run rebind, zero clamp, and completion preserved.");
            }
            finally { UnityEngine.Object.DestroyImmediate(definition); }
        }

        private static void CreateFixture(LevelDefinition definition, out GameController game, out GridController grid,
            out LevelSession session, out LevelProgressData progress, out global::UI.LevelRulesUI ui, out global::UI.ObjectiveCardUI card)
        {
            var root = new GameObject("Isolated objective fixture");
            root.SetActive(false);
            grid = root.AddComponent<GridController>();
            game = root.AddComponent<GameController>();
            game.enabled = false; // No gameplay Start, analytics or saves in this fixture.
            session = root.AddComponent<LevelSession>();
            session.enabled = false;
            game.grid = grid;
            grid.game = game;
            game.tower = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tower.prefab");
            grid.cell = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Cell/Cell.prefab");
            var run = new LevelRunData { levelNumber = definition.levelNumber, attemptId = "isolated-removal-check" };
            PrefabRunPersistence.InitializeStartingBoard(definition, run);
            progress = new LevelProgressData { activeRun = run };
            typeof(LevelSession).GetProperty("Progress").SetValue(session, progress);
            typeof(LevelSession).GetProperty("Definition").SetValue(session, definition);
            typeof(LevelSession).GetField("game", Flags).SetValue(session, game);
            grid.Configure(definition);
            root.SetActive(true);
            grid.LoadPrefabBoard(run);
            var canvas = new GameObject("Counter canvas", typeof(RectTransform), typeof(Canvas));
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/LevelRulesUI.prefab");
            ui = UnityEngine.Object.Instantiate(prefab, canvas.transform).GetComponent<global::UI.LevelRulesUI>();
            typeof(global::UI.LevelRulesUI).GetField("game", Flags).SetValue(ui, game);
            typeof(global::UI.LevelRulesUI).GetField("session", Flags).SetValue(ui, session);
            typeof(global::UI.LevelRulesUI).GetMethod("BindObjectiveCards", Flags).Invoke(ui, new object[] { definition });
            typeof(global::UI.LevelRulesUI).GetMethod("BindObstaclePresentation", Flags).Invoke(ui, null);
            card = (global::UI.ObjectiveCardUI)new SerializedObject(ui).FindProperty("scoreObjectivesCard").objectReferenceValue;
            ui.Refresh();
        }

        private static string Text(global::UI.ObjectiveCardUI card, int index)
        {
            var row = new SerializedObject(card).FindProperty("rows").GetArrayElementAtIndex(index);
            return ((TMPro.TMP_Text)row.FindPropertyRelative("label").objectReferenceValue).text;
        }

        private static void Check(bool condition, string label)
        {
            _checks++;
            if (!condition) throw new InvalidOperationException("[RemovalCounters] " + label);
        }
    }
}
