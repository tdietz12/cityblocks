using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    [InitializeOnLoad]
    public static class LevelObstacleTutorialTestLauncher
    {
        private const string StateKey = "ObstacleTutorialManualTest.State";
        private const string ScenesKey = "ObstacleTutorialManualTest.Scenes";
        private static IEnumerator _cases;
        private static double _start;
        private static int _frame = -1;
        private static readonly List<string> Logs = new List<string>();
        [Serializable] private class SavedScenes { public SceneSetup[] scenes; }
        [Serializable] private class Report { public bool success; public int assertions; public string error; public string[] logs; public string screenshotPath; }

        static LevelObstacleTutorialTestLauncher()
        {
            EditorApplication.playModeStateChanged += OnState;
            if (!EditorApplication.isPlaying && SessionState.GetString(StateKey, "Idle") == "Done")
                EditorApplication.delayCall += RestoreScenes;
        }

        [MenuItem("Tools/City Blocks/Tests/Step 3 - Obstacles and Queue Tutorials")]
        public static void Launch()
        {
            if (EditorApplication.isPlaying || EditorApplication.isCompiling)
                throw new InvalidOperationException("Exit Play Mode and wait for compilation before running the test.");
            if (EditorSettings.enterPlayModeOptionsEnabled && (EditorSettings.enterPlayModeOptions & EnterPlayModeOptions.DisableDomainReload) != 0)
                throw new InvalidOperationException("This test requires Domain Reload. No settings were changed.");
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty)
                    throw new InvalidOperationException("Save edited scenes before running isolated tests.");
            SessionState.SetString(ScenesKey, JsonUtility.ToJson(new SavedScenes { scenes = EditorSceneManager.GetSceneManagerSetup() }));
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SessionState.EraseString("PlayModeTest.ScreenshotPath");
            SessionState.SetString(StateKey, "Armed");
            // This runs from the user's menu command, not from the assistant's command executor.
            EditorApplication.isPlaying = true;
        }

        private static void OnState(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetString(StateKey, "Idle") == "Armed")
            {
                Logs.Clear();
                _cases = LevelObstacleTutorialTests.RunCases();
                _start = EditorApplication.timeSinceStartup;
                _frame = -1;
                SessionState.SetString(StateKey, "Running");
                Application.logMessageReceived += Capture;
                EditorApplication.update += Tick;
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                if (SessionState.GetString(StateKey, "Idle") == "Running") Finish("Play Mode was stopped before the test completed.");
                if (SessionState.GetString(StateKey, "Idle") == "Done") EditorApplication.delayCall += RestoreScenes;
            }
        }

        private static void Tick()
        {
            EditorApplication.QueuePlayerLoopUpdate();
            if (Time.frameCount == _frame) return;
            _frame = Time.frameCount;
            try
            {
                if (EditorApplication.timeSinceStartup - _start > 30d)
                    throw new InvalidOperationException("Test deadline exceeded in " + LevelObstacleTutorialTests.CurrentCase);
                if (!_cases.MoveNext()) Finish(null);
            }
            catch (Exception error) { Finish(error.ToString()); }
        }

        private static void Capture(string message, string stack, LogType type)
        {
            if (Logs.Count < 200 && (type == LogType.Error || type == LogType.Exception || message.Contains("[Test]")))
                Logs.Add(type + ": " + message);
        }

        private static void Finish(string error)
        {
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= Capture;
            var report = new Report { success = error == null, assertions = LevelObstacleTutorialTests.Assertions, error = error, logs = Logs.ToArray(),
                screenshotPath = SessionState.GetString("PlayModeTest.ScreenshotPath", "") };
            string json = JsonUtility.ToJson(report);
            Directory.CreateDirectory("Library/LevelDefinitionPrefabMigration");
            File.WriteAllText("Library/LevelDefinitionPrefabMigration/step3-runtime-tests.json", json);
            SessionState.SetString("ObstacleTutorialManualTest.Result", json);
            SessionState.SetString(StateKey, "Done");
            LevelObstacleTutorialTests.Cleanup();
            Debug.Log("[Step3 Verification] " + (report.success ? "PASS" : "FAIL") + ": " + report.assertions + " assertions. Report: Library/LevelDefinitionPrefabMigration/step3-runtime-tests.json");
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
        }

        private static void RestoreScenes()
        {
            if (EditorApplication.isPlaying) return;
            string saved = SessionState.GetString(ScenesKey, "");
            SessionState.EraseString(ScenesKey);
            SessionState.SetString(StateKey, "Idle");
            if (!string.IsNullOrEmpty(saved)) EditorSceneManager.RestoreSceneManagerSetup(JsonUtility.FromJson<SavedScenes>(saved).scenes);
        }
    }
}
