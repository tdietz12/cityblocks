using System;
using System.Linq;
using System.Reflection;
using Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EditorTests
{
    public static class LevelEntryObjectivesTests
    {
        [MenuItem("Tools/City Blocks/Tests/Level Entry Objectives Checks")]
        public static void Run()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/EndlessMode.unity");
            var definition = ScriptableObject.CreateInstance<LevelDefinition>();
            try
            {
                var rules = scene.GetRootGameObjects()
                    .Select(root => root.GetComponentInChildren<global::UI.LevelRulesUI>(true))
                    .First(component => component != null);
                var rootObject = new GameObject("Level Entry Test");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(rootObject, scene);
                var game = rootObject.AddComponent<GameController>();
                var session = rootObject.AddComponent<LevelSession>();
                var definitionProperty = typeof(LevelSession).GetProperty(nameof(LevelSession.Definition));
                definitionProperty.SetValue(session, definition);
                var serialized = new SerializedObject(rules);
                var startPanel = (GameObject)serialized.FindProperty("startPanel").objectReferenceValue;
                var playPanel = (GameObject)serialized.FindProperty("playPanel").objectReferenceValue;
                var lossPanel = (GameObject)serialized.FindProperty("lossPanel").objectReferenceValue;
                var button = (UnityEngine.UI.Button)serialized.FindProperty("playButton").objectReferenceValue;
                var card = (global::UI.ObjectiveCardUI)serialized.FindProperty("startObjectivesCard").objectReferenceValue;

                foreach (int target in new[] { 1234, 5678, 1234 })
                {
                    definition.objectives = new System.Collections.Generic.List<LevelObjective>
                    {
                        new LevelObjective { type = LevelObjectiveType.ReachScore, target = target }
                    };
                    game.state = GameController.GameState.play;
                    rules.Bind(session, game);
                    Check(startPanel.activeInHierarchy && !playPanel.activeSelf && game.state == GameController.GameState.start,
                        "Objectives must block gameplay on each entry.");
                    Check(card.GetComponentsInChildren<TMPro.TMP_Text>().Any(text => text.text == target.ToString()),
                        "The modal must use the current level's objective target: " + target);
                    button.onClick.Invoke();
                    Check(!startPanel.activeSelf && playPanel.activeInHierarchy && game.state == GameController.GameState.play,
                        "Play must dismiss objectives and release gameplay.");
                }

                rules.Bind(session, game);
                typeof(LevelSession).GetField("awaitingFailureDecision", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(session, true);
                game.state = GameController.GameState.lose;
                rules.ShowLoss();
                rules.AdvanceResultPresentation(1f);
                Check(startPanel.activeInHierarchy && !lossPanel.activeSelf, "A restored loss must not cover the entry objectives.");
                button.onClick.Invoke();
                rules.AdvanceResultPresentation(1f);
                Check(!startPanel.activeSelf && lossPanel.activeInHierarchy && !playPanel.activeSelf && game.state == GameController.GameState.lose,
                    "Dismissing objectives must present the restored loss, not restart gameplay.");
                Debug.Log("Level Entry Objectives: three consecutive entries, objective rebinding, Play dismissal, and restored loss passed.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(definition);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
