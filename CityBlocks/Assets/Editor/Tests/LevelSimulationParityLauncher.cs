using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using CityBlocks.Testing;

namespace CityBlocks.EditorTests
{
    [InitializeOnLoad]
    public static class LevelSimulationParityLauncher
    {
        private const string ScenesKey = "CityBlocks.LevelParity.Scenes";
        private const string SettingsKey = "CityBlocks.LevelParity.RestoreSettings";
        public const string ResultKey = "CityBlocks.LevelParity.Result";
private static readonly Stack<IEnumerator> Work = new Stack<IEnumerator>();
        private static readonly List<string> Logs = new List<string>();
        private static double _start;
        private static int _frame = -1;
        private static string _runtimeError;
        [Serializable] private sealed class SavedScenes { public SceneSetup[] scenes; }
        [Serializable] private sealed class Report { public bool success; public int assertions; public string currentCase; public string error; public string[] logs; }
        static LevelSimulationParityLauncher()
        {
            EditorApplication.playModeStateChanged += OnState;
            string state = SessionState.GetString(SyntheticLevelTestIsolation.StateKey, "Idle");
            if (!EditorApplication.isPlaying && state == "Done") EditorApplication.delayCall += Restore;
            if (!EditorApplication.isPlaying && state == "Scheduled") EditorApplication.delayCall += Begin;
}
        [MenuItem("CityBlocks/Level Testing/Verify Synthetic Engine Parity")]
        public static void Launch()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Use Edit Mode after compilation.");
            if (EditorSettings.enterPlayModeOptionsEnabled && (EditorSettings.enterPlayModeOptions & EnterPlayModeOptions.DisableDomainReload) != 0)
                throw new InvalidOperationException("Domain Reload is required; no settings changed.");
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("Save modified scenes before isolated parity tests.");
            AssetDatabase.Refresh();
            SessionState.SetString(ScenesKey, JsonUtility.ToJson(new SavedScenes { scenes = EditorSceneManager.GetSceneManagerSetup() }));
            SessionState.EraseString(ResultKey);
            SessionState.SetString(SyntheticLevelTestIsolation.StateKey, "Scheduled");
            EditorUtility.RequestScriptReload();
        }
        public static void CancelAndRestore()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Let Play Mode finish before restoring.");
            EditorApplication.update -= Tick; Restore();
        }
// Call only after explicit permission for temporary settings; ordinary menu launch never changes settings.
        public static void LaunchWithApprovedTemporaryDomainReload()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Use Edit Mode.");
            SessionState.SetBool(SettingsKey, true);
            SessionState.SetBool(SettingsKey + ".enabled", EditorSettings.enterPlayModeOptionsEnabled);
            SessionState.SetInt(SettingsKey + ".options", (int)EditorSettings.enterPlayModeOptions);
            EditorSettings.enterPlayModeOptions &= ~EnterPlayModeOptions.DisableDomainReload;
            try { Launch(); }
            catch { RestoreSettings(); throw; }
        }
        private static void RestoreSettings()
        {
            if (!SessionState.GetBool(SettingsKey, false)) return;
            EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)SessionState.GetInt(SettingsKey + ".options", 0);
            EditorSettings.enterPlayModeOptionsEnabled = SessionState.GetBool(SettingsKey + ".enabled", false);
            SessionState.EraseBool(SettingsKey); SessionState.EraseBool(SettingsKey + ".enabled"); SessionState.EraseInt(SettingsKey + ".options");
        }
        private static void Begin()
        {
try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Play Mode changed before parity launch.");
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                SessionState.SetString(SyntheticLevelTestIsolation.DeadlineKey, (EditorApplication.timeSinceStartup + 180).ToString("R", CultureInfo.InvariantCulture));
                SessionState.SetString(SyntheticLevelTestIsolation.StateKey, "Armed");
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error) { Finish(error.ToString()); }
        }
        private static void OnState(PlayModeStateChange change)
        {
            string state = SessionState.GetString(SyntheticLevelTestIsolation.StateKey, "Idle");
            if (change == PlayModeStateChange.EnteredPlayMode && state == "Armed")
            {
                SessionState.SetString(SyntheticLevelTestIsolation.StateKey, "Running");
                Work.Clear(); Work.Push(LevelSimulationRuntimeParityTests.RunCases()); Logs.Clear(); _runtimeError = null;
                _start = EditorApplication.timeSinceStartup; _frame = -1;
                Application.logMessageReceived += Capture; EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                if (state == "Running" || state == "Armed") Finish("Play Mode ended before parity completed.");
                EditorApplication.delayCall += Restore;
            }
        }
        private static void Capture(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception) _runtimeError = message;
            if (Logs.Count < 100 && (message.Contains("[LevelParity]") || type == LogType.Error || type == LogType.Exception)) Logs.Add(type + ": " + message);
        }
        private static void Tick()
        {
            EditorApplication.QueuePlayerLoopUpdate();
            if (_frame == Time.frameCount) return; _frame = Time.frameCount;
            try
            {
                if (EditorApplication.timeSinceStartup - _start > 55) throw new InvalidOperationException("Synthetic parity deadline in " + LevelSimulationRuntimeParityTests.CurrentCase);
                if (_runtimeError != null) throw new InvalidOperationException("Runtime error: " + _runtimeError);
                while (Work.Count > 0)
                {
                    var routine = Work.Peek();
                    if (!routine.MoveNext()) { (routine as IDisposable)?.Dispose(); Work.Pop(); continue; }
                    if (routine.Current is IEnumerator nested) { Work.Push(nested); continue; }
                    return;
                }
                Finish(null);
            }
            catch (Exception error) { Finish(error.ToString()); }
        }
        private static void Finish(string error)
        {
            EditorApplication.update -= Tick; Application.logMessageReceived -= Capture;
            LevelSimulationRuntimeParityTests.Cleanup(); Work.Clear();
            var report = new Report { success = error == null, assertions = LevelSimulationRuntimeParityTests.Assertions, currentCase = LevelSimulationRuntimeParityTests.CurrentCase, error = error, logs = Logs.ToArray() };
            string json = JsonUtility.ToJson(report);
            SessionState.SetString(ResultKey, json); SessionState.SetString(SyntheticLevelTestIsolation.StateKey, "Done");
            Directory.CreateDirectory("Library/CityBlocksLevelSimulation"); File.WriteAllText("Library/CityBlocksLevelSimulation/parity-result.json", json);
            Debug.Log("[LevelParity] " + (report.success ? "PASS" : "FAIL") + " " + report.assertions + " assertions; " + report.currentCase);
            if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode(); else EditorApplication.delayCall += Restore;
        }
        private static void Restore()
        {
            if (EditorApplication.isPlaying) return;
            RestoreSettings();
            string saved = SessionState.GetString(ScenesKey, "");
            SessionState.EraseString(ScenesKey); SessionState.EraseString(SyntheticLevelTestIsolation.DeadlineKey);
            SessionState.SetString(SyntheticLevelTestIsolation.StateKey, "Idle");
            if (!string.IsNullOrEmpty(saved)) EditorSceneManager.RestoreSceneManagerSetup(JsonUtility.FromJson<SavedScenes>(saved).scenes);
        }
    }
}
