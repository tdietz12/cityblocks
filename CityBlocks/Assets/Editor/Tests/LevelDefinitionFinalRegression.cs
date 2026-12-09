using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    [InitializeOnLoad]
    public static class LevelDefinitionFinalRegression
    {
        private const string Key = "LevelDefinitionFinalRegression";
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        [Serializable] private class Stage { public string name; public bool passed; public int checks; public string error; }
        [Serializable] private class Report { public bool success; public Stage[] stages; public string[] logs; }
        [Serializable] private class Saved { public SceneSetup[] scenes; }
        private static readonly List<Stage> Stages = new List<Stage>();
        private static readonly List<string> Logs = new List<string>();
        private static IEnumerator _cases;
        private static int _stage, _frame, _cleanupFrames;
        private static double _stageStarted;
        private static bool _previousSuppression;
        private static FieldInfo _suppression;
        private static readonly string[] RuntimeNames = { "Prefab queue/placement/save", "Obstacles/objectives/tutorials", "Legacy tower animation/camera", "Migrated campaign smoke" };

        static LevelDefinitionFinalRegression() { EditorApplication.playModeStateChanged += OnState; }

        public static void RunEditorChecks() { RunEditorChecks(true); }

        private static void RunEditorChecks(bool restoreScene)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run editor checks outside Play Mode.");
            for (int index = 0; index < UnityEngine.SceneManagement.SceneManager.sceneCount; index++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(index).isDirty) throw new InvalidOperationException("Save edited scenes before running editor checks.");
            var originalSetup = EditorSceneManager.GetSceneManagerSetup();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Stages.Clear(); Logs.Clear(); Application.logMessageReceived += Capture;
            try
            {
                RunStage("Prefab schema and full migration baseline", () => LevelDefinitionPrefabTests.Run(), typeof(LevelDefinitionPrefabTests), "_assertions");
                RunStage("UI motion/layout", () => InvokeRun(typeof(UIMotionConsistencyTests), "Run"), typeof(UIMotionConsistencyTests), "_checks");
                RunStage("Merge multiplier", () => InvokeRun(typeof(MergeMultiplierTests), "Run"), typeof(MergeMultiplierTests), "_checks");
                RunStage("Combo celebration", () => InvokeRun(typeof(ComboCelebrationTests), "Run"), typeof(ComboCelebrationTests), "_checks");
                RunStage("Analytics event contract", () => { InvokeRun(typeof(LevelAnalyticsTests), "Run"); if (!SessionState.GetString("LevelAnalyticsTest.Result", "").StartsWith("passed")) throw new InvalidOperationException(SessionState.GetString("LevelAnalyticsTest.Result", "Missing result")); }, typeof(LevelAnalyticsTests), "_checks");
                RunStage("No Ads/release routing", () => NoAdsInterstitialTests.RunReleaseRouting(), typeof(NoAdsInterstitialTests), "checks");
                RunStage("After-win ad/navigation routing", () => NoAdsInterstitialTests.RunWinNavigation(), typeof(NoAdsInterstitialTests), "checks");
                RunStage("Progress lifecycle/temp-file saves", () => { InvokeRun(typeof(ProgressLifecycleTests), "Run"); if (!SessionState.GetBool("ProgressLifecycleTests.Passed", false)) throw new InvalidOperationException("No passing lifecycle result."); }, null, null);
                RunStage("Progress merge compatibility", () => { InvokeRun(typeof(ProgressMergeTests), "Run"); if (!SessionState.GetBool("ProgressMergeTests.Passed", false)) throw new InvalidOperationException("No passing merge result."); }, null, null);
            }
            finally
            {
                Application.logMessageReceived -= Capture;
                if (restoreScene) EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
                SaveReport("step5-editor-tests.json");
            }
        }

        [MenuItem("Tools/City Blocks/Tests/Step 5 - Final Level Definition Regression")]
        public static void Launch()
        {
            SessionState.SetBool(Key + ".CampaignOnly", false);
            LaunchCore();
        }

        [MenuItem("Tools/City Blocks/Tests/Step 5 - Migrated Campaign Smoke Only")]
        public static void LaunchCampaignOnly()
        {
            SessionState.SetBool(Key + ".CampaignOnly", true);
            LaunchCore();
        }

        private static void LaunchCore()
        {
            for (int index = 0; index < UnityEngine.SceneManagement.SceneManager.sceneCount; index++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(index).isDirty) throw new InvalidOperationException("Save edited scenes before running the final regression.");
            if (EditorSettings.enterPlayModeOptionsEnabled && (EditorSettings.enterPlayModeOptions & EnterPlayModeOptions.DisableDomainReload) != 0)
                throw new InvalidOperationException("Domain Reload is required; no settings changed.");
            var originalSetup = EditorSceneManager.GetSceneManagerSetup();
            SessionState.SetString(Key + ".Scenes", JsonUtility.ToJson(new Saved { scenes = originalSetup }));
            try
            {
                LevelDefinitionReleaseAudit.VerifyEditorChecksPreservePlayerData(() => RunEditorChecks(false));
                if (Stages.Any(stage => !stage.passed)) throw new InvalidOperationException("An editor regression failed. Read Library/LevelDefinitionPrefabMigration/step5-editor-tests.json before entering Play Mode.");
                LevelDefinitionReleaseAudit.CaptureRuntimePlayerSnapshot();
                SessionState.SetInt(Key + ".FrameRate", Application.targetFrameRate);
                // Only disposable fixture objects are discarded here; saved user scenes are already closed.
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                SessionState.SetString(Key + ".State", "Armed");
                EditorApplication.isPlaying = true;
            }
            catch
            {
                SessionState.EraseString(Key + ".Scenes");
                EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
                throw;
            }
        }

        private static void OnState(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetString(Key + ".State", "") == "Armed")
            {
                Stages.Clear(); Logs.Clear(); _stage = SessionState.GetBool(Key + ".CampaignOnly", false) ? 2 : -1; _frame = -1; _cleanupFrames = 0; _cases = null;
                _suppression = typeof(LevelAnalytics).GetField("SuppressServiceSubmissionForEditorTests", Static);
                _previousSuppression = (bool)_suppression.GetValue(null); _suppression.SetValue(null, true);
                SessionState.SetString(Key + ".State", "Running");
                Application.logMessageReceived += Capture; EditorApplication.update += Tick;
            }
            else if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetString(Key + ".State", "") == "Done")
                EditorApplication.delayCall += Restore;
        }

        private static void Tick()
        {
            EditorApplication.QueuePlayerLoopUpdate();
            if (Time.frameCount == _frame) return;
            _frame = Time.frameCount;
            try
            {
                if (_cleanupFrames > 0) { _cleanupFrames--; return; }
                if (_cases == null)
                {
                    _stage++;
                    if (_stage >= RuntimeNames.Length) { Finish(); return; }
                    _stageStarted = EditorApplication.timeSinceStartup;
                    if (_stage == 0) _cases = LevelPrefabGameplayTests.RunCases();
                    else if (_stage == 1) _cases = LevelObstacleTutorialTests.RunCases();
                    else if (_stage == 2) _cases = (IEnumerator)typeof(TowerAnimationFeedbackTests).GetMethod("RunCases", Static).Invoke(null, null);
                    else _cases = LevelDefinitionCampaignSmokeTests.RunCases();
                }
                if (EditorApplication.timeSinceStartup - _stageStarted > 30d) throw new InvalidOperationException("Stage deadline exceeded: " + RuntimeNames[_stage]);
                if (!_cases.MoveNext())
                {
                    int count = _stage == 0 ? LevelPrefabGameplayTests.Assertions : _stage == 1 ? LevelObstacleTutorialTests.Assertions :
                        _stage == 2 ? (int)typeof(TowerAnimationFeedbackTests).GetField("_assertions", Static).GetValue(null) : LevelDefinitionCampaignSmokeTests.Assertions;
                    Stages.Add(new Stage { name = RuntimeNames[_stage], passed = true, checks = count });
                    if (_stage == 0) LevelPrefabGameplayTests.Cleanup();
                    else if (_stage == 1) LevelObstacleTutorialTests.Cleanup();
                    ClearIsolatedScene(); _cases = null; _cleanupFrames = 3;
                }
            }
            catch (Exception error)
            {
                Stages.Add(new Stage { name = _stage >= 0 ? RuntimeNames[_stage] : "Runtime setup", passed = false, error = error.ToString() });
                Finish();
            }
        }

        private static void ClearIsolatedScene()
        {
            foreach (GameObject root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            {
                foreach (MonoBehaviour component in root.GetComponentsInChildren<MonoBehaviour>(true)) if (component != null) component.enabled = false;
                UnityEngine.Object.Destroy(root);
            }
        }

        private static void Finish()
        {
            EditorApplication.update -= Tick; Application.logMessageReceived -= Capture;
            LevelPrefabGameplayTests.Cleanup(); LevelObstacleTutorialTests.Cleanup();
            if (_suppression != null) _suppression.SetValue(null, _previousSuppression);
            Application.targetFrameRate = SessionState.GetInt(Key + ".FrameRate", -1);
            try { LevelDefinitionReleaseAudit.VerifyRuntimePlayerSnapshot(); Stages.Add(new Stage { name = "Player save files unchanged", passed = true, checks = 1 }); }
            catch (Exception error) { Stages.Add(new Stage { name = "Player save files unchanged", passed = false, error = error.ToString() }); }
            SaveReport(SessionState.GetBool(Key + ".CampaignOnly", false) ? "step5-campaign-smoke-tests.json" : "step5-runtime-tests.json");
            SessionState.SetString(Key + ".State", "Done"); EditorApplication.isPlaying = false;
        }
        private static void Restore()
        {
            string json = SessionState.GetString(Key + ".Scenes", ""); SessionState.EraseString(Key + ".Scenes"); SessionState.SetString(Key + ".State", "Idle");
            if (!string.IsNullOrEmpty(json)) EditorSceneManager.RestoreSceneManagerSetup(JsonUtility.FromJson<Saved>(json).scenes);
        }
        private static void InvokeRun(Type type, string method) { type.GetMethod(method, Static).Invoke(null, null); }
        private static void RunStage(string name, Action run, Type type, string field)
        {
            try
            {
                run();
                int count = type == null ? -1 : (int)type.GetField(field, Static).GetValue(null);
                Stages.Add(new Stage { name = name, passed = true, checks = count });
            }
            catch (Exception error) { Stages.Add(new Stage { name = name, passed = false, error = (error.InnerException ?? error).ToString() }); }
        }
        private static void Capture(string message, string trace, LogType type)
        {
            if (Logs.Count < 300 && (type == LogType.Error || type == LogType.Exception || message.Contains("Test") || message.Contains("Verification"))) Logs.Add(type + ": " + message);
        }
        private static void SaveReport(string name)
        {
            Directory.CreateDirectory("Library/LevelDefinitionPrefabMigration");
            bool passed = Stages.Count > 0 && Stages.All(stage => stage.passed);
            File.WriteAllText("Library/LevelDefinitionPrefabMigration/" + name, JsonUtility.ToJson(new Report { success = passed, stages = Stages.ToArray(), logs = Logs.ToArray() }));
            Debug.Log("[Final Level Definition Regression] " + (passed ? "PASS" : "FAIL") + ": " + Stages.Count + " stages. Report: " + name);
        }
    }
}
