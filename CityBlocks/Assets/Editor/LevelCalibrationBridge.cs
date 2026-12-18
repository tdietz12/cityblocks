using System;
using System.IO;
using CityBlocks.LevelSimulation;
using Gameplay;
using UnityEditor;

namespace EditorTools
{
    // Explicit, single-level operation only. This file is excluded from player builds by its Editor folder.
    public static class LevelCalibrationBridge
    {
        private static LevelSimulationBatchRunner _runner;
        private static string _directory;
        private static int _levelNumber;
        private static int _stableId;
        private static double _startedAt;
        private static string _lastStatus = "Idle; no level has been run.";

        public static bool Running => _runner != null && !_runner.Finished;
        public static string LastJsonPath { get; private set; }
        public static string LastSummaryCsv { get; private set; }
        public static string Status => _runner == null ? _lastStatus :
            "Level " + _levelNumber + " (stable ID " + _stableId + "): " + _runner.CompletedRuns + "/" + _runner.RequestedRuns +
            ", current placements " + _runner.CurrentPlacements + ", elapsed seconds " +
            (EditorApplication.timeSinceStartup - _startedAt).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);

        public static void Start(int levelNumber, int runs, uint seed)
        {
            if (_runner != null) throw new InvalidOperationException("Finish or cancel the active single-level job first.");
            if (levelNumber < 10 || levelNumber > 20) throw new ArgumentOutOfRangeException(nameof(levelNumber), "Only explicitly authorized levels 10–20 are supported.");
            if (runs != 100 && runs != 1000) throw new ArgumentOutOfRangeException(nameof(runs), "Use the approved 100-run tuning or 1000-run verification cohort.");
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Run in idle Edit Mode only.");

            var level = LevelCatalog.GetByPosition(levelNumber);
            if (level == null) throw new InvalidOperationException("The requested campaign position is not available in the Level Catalog.");
            var definition = LevelSimulationDefinition.Capture(level);
            var options = new SimulationBatchOptions(runs, seed, new[] { BotPolicyMode.None },
                new[] { 0, 0, 0, 0 }, 100, 0, new BotSearchSettings(4, 2000, 3, 4, 4, 0));
            var runner = new LevelSimulationBatchRunner(definition, options);
            _directory = "Temp/CityBlocksLevelSimulation/Levels10-20/" + levelNumber + "/" +
                runs + "-seed-" + seed + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            _levelNumber = levelNumber;
            _stableId = definition.LevelNumber;
            _startedAt = EditorApplication.timeSinceStartup;
            LastJsonPath = null;
            LastSummaryCsv = null;
            runner.StartEditorLoop();
            _runner = runner;
            EditorApplication.update += Poll;
            AssemblyReloadEvents.beforeAssemblyReload += Cancel;
        }

        public static string CaptureCurrentJson()
        {
            if (_runner != null) return LevelSimulationReplay.ToJson(_runner.CaptureReport());
            return string.IsNullOrEmpty(LastJsonPath) ? null : File.ReadAllText(LastJsonPath);
        }

        public static void Cancel()
        {
            if (_runner == null) return;
            if (!_runner.Finished) _runner.Cancel();
            Finish();
        }

        private static void Poll()
        {
            if (_runner == null) return;
            // Same decisions/settings; batch a few transitions without monopolizing the Editor.
            double deadline = EditorApplication.timeSinceStartup + 0.02;
            for (int action = 0; action < 16 && !_runner.Finished; action++)
            {
                _runner.Step();
                if (EditorApplication.timeSinceStartup >= deadline) break;
            }
            if (_runner.Finished) Finish();
        }

        private static void Finish()
        {
            var runner = _runner;
            EditorApplication.update -= Poll;
            AssemblyReloadEvents.beforeAssemblyReload -= Cancel;
            _runner = null;
            try
            {
                var report = runner.CaptureReport();
                string[] paths = LevelSimulationReport.Export(report, _directory);
                LastJsonPath = paths[0];
                LastSummaryCsv = File.ReadAllText(paths[1]);
                _lastStatus = "Level " + _levelNumber + " " + report.status + ": " + report.runs.Count +
                    "/" + report.settings.runs + "; " + LastJsonPath;
            }
            catch (Exception error)
            {
                _lastStatus = "Level " + _levelNumber + " export failed: " + error;
                UnityEngine.Debug.LogError(_lastStatus);
            }
        }
    }
}
