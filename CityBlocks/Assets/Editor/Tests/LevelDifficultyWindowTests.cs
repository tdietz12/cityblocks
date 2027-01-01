using System;
using System.Collections.Generic;
using System.IO;
using Gameplay;
using UnityEditor;
using UnityEngine;
using EditorTools;
using CityBlocks.LevelSimulation;

namespace CityBlocks.EditorTests
{
    [InitializeOnLoad]
    public static class LevelDifficultyWindowTests
    {
        private const string Key = "CityBlocks.DifficultyWindowTest.State";
        private static LevelDifficultySimulatorWindow _window;
        private static double _start, _stageAt;
        private static int _assertions, _stage;
private static readonly List<string> Logs = new List<string>();
        [Serializable] private sealed class Report { public bool success; public int assertions; public string error; public int windowId; public int runs; public int wins; public int losses; public string[] logs; }
        static LevelDifficultyWindowTests()
        {
            if (SessionState.GetString(Key, "Idle") == "Scheduled") EditorApplication.delayCall += Begin;
        }
        private static void Check(bool value, string label)
        { _assertions++; Logs.Add(label + "=" + value); if (!value) throw new InvalidOperationException(label); }
        public static void VerifyUnassistedHeadline()
        {
            var report = new SimulationBatchRecord { settings = new SimulationBatchSettingsRecord { runs = 4 } };
            report.runs.Add(new SimulationRunRecord { policy = "None", beforeContinueOutcome = "won", outcome = "won", placements = 8 });
            report.runs.Add(new SimulationRunRecord { policy = "None", beforeContinueOutcome = "moves_limit", outcome = "won", continues = 1, placements = 18 });
            report.runs.Add(new SimulationRunRecord { policy = "None", beforeContinueOutcome = "capped", outcome = "capped", placements = 15 });
            report.runs.Add(new SimulationRunRecord { policy = "None", beforeContinueOutcome = "cancelled", outcome = "cancelled" });
            report.runs.Add(new SimulationRunRecord { policy = "SearchSelected", beforeContinueOutcome = "won", outcome = "won", placements = 3 });
            var baseline = LevelSimulationReport.Summarize(report, "None");
            string headline = LevelDifficultySimulatorWindow.UnassistedHeadline(baseline);
            if (headline != "Completion rate without power-ups: 33.3%") throw new InvalidOperationException("Unexpected unassisted result: " + headline);
            string moves = LevelDifficultySimulatorWindow.UnassistedAverageMovesHeadline(baseline);
            if (moves != "Average moves: 8.0") throw new InvalidOperationException("Unexpected unassisted average: " + moves);
            if (!LevelDifficultySimulatorWindow.UnassistedHeadline(null).EndsWith("not measured", StringComparison.Ordinal) ||
                !LevelDifficultySimulatorWindow.UnassistedAverageMovesHeadline(null).EndsWith("not measured", StringComparison.Ordinal))
                throw new InvalidOperationException("A missing baseline must not show a percentage or an average.");
            if (!LevelDifficultySimulatorWindow.UnassistedHeadline(new SimulationPolicySummary()).EndsWith("no eligible attempts yet", StringComparison.Ordinal))
                throw new InvalidOperationException("A baseline with no eligible attempts must not show a percentage.");
            report.runs.RemoveAt(0);
            baseline = LevelSimulationReport.Summarize(report, "None");
            if (!LevelDifficultySimulatorWindow.UnassistedHeadline(baseline).EndsWith("0.0%", StringComparison.Ordinal) ||
                !LevelDifficultySimulatorWindow.UnassistedAverageMovesHeadline(baseline).EndsWith("no unassisted wins yet", StringComparison.Ordinal))
                throw new InvalidOperationException("An eligible baseline with no wins must show 0.0% and no average.");
        }
        public static void StartVerificationNow()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || _window != null)
                throw new InvalidOperationException("Start verification in Edit Mode without another verification window open.");
            SessionState.EraseString(Key + ".Result");
            Begin();
        }
        public static void ScheduleVerification()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Use Edit Mode after compilation.");
            SessionState.EraseString(Key + ".Result"); AssetDatabase.Refresh(); SessionState.SetString(Key, "Scheduled"); EditorUtility.RequestScriptReload();
        }
        private static void Begin()
        {
            _assertions = 0; _stage = 0; Logs.Clear();
            try
            {
                _window = ScriptableObject.CreateInstance<LevelDifficultySimulatorWindow>();
                SessionState.SetInt(Key + ".WindowId", _window.GetInstanceID());
                Check(_window.titleContent.text == "Playtest Tools", "shared window is titled Playtest Tools");
                _window.titleContent = new GUIContent("Difficulty — Synthetic Verification");
                _window.ShowUtility();
                _window.position = new Rect(new Vector2(60, 60), LevelDifficultySimulatorWindow.PreferredWindowSize);
                var defaults = _window.ReadOptions();
                Check(defaults.Policies.Count == 1 && defaults.Policies[0] == BotPolicyMode.None, "fresh settings use one policy: No power-ups");
                Check(defaults.Search.Horizon == 2, "fresh settings use a placement horizon of two");
                Check(_window.position.height > _window.position.width, "verification uses a tall window: " + _window.position.size);
                Check(!_window.HasSelectedLevel && !_window.CanRun && !_window.Running && _window.DisplayReport == null, "fresh window empty and Run disabled");
                Check(!_window.StartSelectedRun() && !_window.Running && _window.DisplayReport == null, "no-selection start cannot run a batch");
                var invalid = ScriptableObject.CreateInstance<LevelDefinition>(); invalid.hideFlags = HideFlags.HideAndDontSave;
                _window.SelectLevel(invalid); Check(!_window.CanRun && !_window.StartSelectedRun(), "invalid transient level cannot run");
                _window.SelectLevel(null); UnityEngine.Object.DestroyImmediate(invalid); _window.ClearResults();
                var one = LevelSimulationEngineTests.Tower(1); var nine = LevelSimulationEngineTests.Tower(9);
                var definition = LevelSimulationEngineTests.Make(new SimulationPiece[3, 3], 1, new[] { one },
                    new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 9) },
                    new[] { new SimulationWeight(one, 12), new SimulationWeight(nine, 1) });
                var options = new SimulationBatchOptions(32, 42, new[] { BotPolicyMode.None }, new int[4], 12, 1, new BotSearchSettings(1, 16, 3, 2));
                _window.BeginSyntheticVerification(definition, options);
                Check(_window.Running && !_window.HasSelectedLevel && !_window.CanRun, "synthetic job active with real Run still disabled");
                _start = EditorApplication.timeSinceStartup; SessionState.SetString(Key, "Running"); EditorApplication.update += Tick;
            }
            catch (Exception error) { Finish(error); }
        }
        private static void Tick()
        {
            try
            {
                double now = EditorApplication.timeSinceStartup;
                if (now - _start > 20) throw new InvalidOperationException("Synthetic editor-window verification deadline.");
                if (_stage == 0)
                {
                    if (_window.Running) return;
                    var report = _window.DisplayReport;
                    Check(report != null && report.status == "completed" && report.runs.Count == 32, "Editor updates finished requested synthetic runs");
                    int win = report.runs.FindIndex(r => r.outcome == "won"), loss = report.runs.FindIndex(r => r.outcome == "moves_limit");
                    Check(win >= 0 && loss >= 0, "synthetic dataset has both success and failure");
                    string json = LevelSimulationReplay.ToJson(report);
                    _window.ImportJson(json);
                    Check(!_window.Running && !_window.HasSelectedLevel && !_window.CanRun && _window.SelectedRun == -1 && _window.ReplayIndex == 0, "import starts neither batch nor replay nor level selection");
                    _window.SelectRun(loss); _window.SeekReplay(report.runs[loss].actions.Count);
                    Check(_window.ReplaySnapshot.Outcome == SimulationOutcome.MovesLimit, "failure replay shows actual terminal state");
                    _window.SelectRun(win);
                    int cont = report.runs[win].actions.FindIndex(a => a.kind == (int)SimulationActionKind.Continue);
                    Check(cont >= 0, "successful replay contains captured continue");
                    _window.SeekReplay(cont); var before = _window.ReplaySnapshot;
                    _window.AdvanceReplay(); var after = _window.ReplaySnapshot;
                    Check(after.Continues == before.Continues + 1 && after.MovesRemaining == before.MovesRemaining + 10 && after.NotionalCoins == 500 && after.Placements == before.Placements && after.QueueCursor == before.QueueCursor,
                        "UI stepping shows virtual continue with unchanged board/queue advancement");
                    _window.SeekReplay(report.runs[win].actions.Count);
                    Check(_window.ReplaySnapshot.Outcome == SimulationOutcome.Won, "success replay reaches captured win");
                    SessionState.SetInt(Key + ".SelectedRun", win); SessionState.SetString(Key + ".Archive", json);
                    _window.ScrollToReplayForVerification(); _window.Focus(); _stage = 1; _stageAt = now; return;
                }
                if (_stage == 1)
                {
                    if (now - _stageAt < 0.3 || _window.DrawnCellCount == 0) return;
                    Check(_window.DrawnCellCount == 9 && _window.ShownQueueCount == 2, "drawn grid and player-visible queue counts");
                    Check(_window.LastGridRect.width > 0 && _window.LastGridRect.height > 0, "grid has real layout area");
                    var bottom = _window.CellRectForVerification(0, 0); var top = _window.CellRectForVerification(0, 2);
                    Check(bottom.y > top.y && bottom.width > 0 && bottom.height > 0, "logical row zero rendered at bottom");
                    for (int c = 0; c < 3; c++) for (int r = 0; r < 3; r++)
                    { var rect = _window.CellRectForVerification(c, r); Check(_window.LastGridRect.Contains(rect.min) && _window.LastGridRect.Contains(rect.max), "cell inside grid " + c + ":" + r); }
                    string json = SessionState.GetString(Key + ".Archive", "");
                    _window.ClearResults(); Check(_window.DisplayReport == null && !_window.CanRun && !_window.Running, "clear cannot resurrect finished runner");
                    _window.ImportJson(json); Check(_window.SelectedRun == -1 && !_window.Running && !_window.CanRun, "reimport stays read-only");
                    int index = SessionState.GetInt(Key + ".SelectedRun", 0); _window.SelectRun(index); _window.SeekReplay(_window.DisplayReport.runs[index].actions.Count);
                    _window.ScrollToReplayForVerification(); _stage = 2; _stageAt = now; return;
                }
                if (now - _stageAt < 0.3) return;
                Check(!_window.Running && !_window.HasSelectedLevel && !_window.CanRun && !EditorApplication.isPlaying, "verification ends with no real level or Play Mode");
                Finish(null);
            }
            catch (Exception error) { Finish(error); }
        }
private static void Finish(Exception error)
        {
            EditorApplication.update -= Tick;
            var report = new Report { success = error == null, assertions = _assertions, error = error?.ToString(), windowId = _window == null ? 0 : _window.GetInstanceID(), logs = Logs.ToArray() };
            if (_window?.DisplayReport != null)
            {
                report.runs = _window.DisplayReport.runs.Count;
                report.wins = _window.DisplayReport.runs.FindAll(r => r.outcome == "won").Count;
                report.losses = _window.DisplayReport.runs.FindAll(r => r.outcome == "moves_limit" || r.outcome == "board_full").Count;
            }
            string json = JsonUtility.ToJson(report, true); Directory.CreateDirectory("Library/CityBlocksLevelSimulation");
            File.WriteAllText("Library/CityBlocksLevelSimulation/step4-window-tests.json", json); SessionState.SetString(Key + ".Result", json); SessionState.SetString(Key, "Done");
            if (error != null && _window != null) _window.CancelRun();
        }
        private static void ResolveWindow()
        {
            if (_window == null) _window = EditorUtility.InstanceIDToObject(SessionState.GetInt(Key + ".WindowId", 0)) as LevelDifficultySimulatorWindow;
            if (_window == null) throw new InvalidOperationException("Synthetic verification window is unavailable.");
        }
        public static void PrepareOverviewCapture() { ResolveWindow(); _window.ScrollToOverviewForVerification(); _window.Focus(); _window.Repaint(); }
        public static void PrepareReplayCapture()
        {
            ResolveWindow(); int index = SessionState.GetInt(Key + ".SelectedRun", 0);
            if (_window.SelectedRun != index) _window.SelectRun(index);
            _window.SeekReplay(_window.DisplayReport.runs[index].actions.Count); _window.ScrollToReplayForVerification(); _window.Focus(); _window.Repaint();
        }
        public static int CaptureWindow(string assetPath)
        {
            ResolveWindow();
            if (!assetPath.StartsWith("Assets/Editor/Tests/LevelDifficultyWindow_Verification", StringComparison.Ordinal) || !assetPath.EndsWith(".png", StringComparison.Ordinal) ||
                assetPath.Contains("..") || File.Exists(assetPath)) throw new ArgumentException("New synthetic verification screenshot path required; no overwrite.");
            var rect = _window.position; float scale = EditorGUIUtility.pixelsPerPoint;
            int width = (int)(rect.width * scale), height = (int)(rect.height * scale);
            var pixels = UnityEditorInternal.InternalEditorUtility.ReadScreenPixel(_window.ScreenOrigin * scale, width, height);
            if (pixels == null || pixels.Length != width * height) throw new InvalidOperationException("Editor screen capture unavailable.");
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
image.SetPixels(pixels); image.Apply(); File.WriteAllBytes(assetPath, image.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(image);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            importer.npotScale = TextureImporterNPOTScale.None; importer.mipmapEnabled = false; importer.textureCompression = TextureImporterCompression.Uncompressed; importer.maxTextureSize = 4096;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath).GetInstanceID();
}
        public static void Cleanup()
        {
            EditorApplication.update -= Tick;
            if (_window == null) _window = EditorUtility.InstanceIDToObject(SessionState.GetInt(Key + ".WindowId", 0)) as LevelDifficultySimulatorWindow;
            if (_window != null) _window.Close(); _window = null;
            foreach (var window in Resources.FindObjectsOfTypeAll<LevelDifficultySimulatorWindow>())
                if (window.titleContent.text == "Difficulty — Synthetic Verification") window.Close();
            SessionState.EraseString(Key); SessionState.EraseInt(Key + ".WindowId"); SessionState.EraseInt(Key + ".SelectedRun"); SessionState.EraseString(Key + ".Archive");
}
    }
}
