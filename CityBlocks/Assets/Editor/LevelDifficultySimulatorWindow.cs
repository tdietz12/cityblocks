using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Gameplay;
using UnityEditor;
using UnityEngine;
using CityBlocks.LevelSimulation;

namespace EditorTools
{
    public sealed class LevelDifficultySimulatorWindow : EditorWindow
    {
        public const string MenuPath = "CityBlocks/Level Testing/Difficulty Simulator";
        private LevelDefinition _selectedLevel;
        private LevelSimulationDefinition _selectedDefinition;
        private LevelSimulationBatchRunner _runner;
        private SimulationBatchRecord _archive;
        private LevelSimulationReplay _replay;
        private LevelSimulationState _replayState;
        private readonly List<SimulationPolicySummary> _summaries = new List<SimulationPolicySummary>();
        [SerializeField] private string _savedReportJson;
        private string _validation, _error, _message, _seed = "12345";
        private int _runs = 100, _placements = 1000, _continues = 20, _horizon = 4, _nodes = 2000, _beam = 3, _samples = 4, _boostActions = 4, _timeGuard;
        private int _delete = 1, _levelUp = 1, _lookAhead = 1, _extra = 1;
        private bool _none = true, _emergency = true, _search = true, _advanced, _playingReplay;
        private int _selectedRun = -1, _runPage, _cachedCount = -1;
        private double _lastSummary, _nextReplay;
        private Vector2 _scroll, _summaryScroll;
        private GUIStyle _cellStyle, _detailStyle;
        internal Rect LastGridRect { get; private set; }
        internal int DrawnCellCount { get; private set; }
        internal int ShownQueueCount { get; private set; }
        internal bool Running => _runner != null && !_runner.Finished;
        internal bool CanRun => !Running && !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling &&
            _selectedLevel != null && _selectedDefinition != null && (_none || _emergency || _search) && uint.TryParse(_seed, NumberStyles.None, CultureInfo.InvariantCulture, out _);
        internal SimulationBatchRecord DisplayReport => _runner?.Report ?? _archive;
        internal bool HasSelectedLevel => _selectedLevel != null;
        internal int ReplayIndex => _replay?.ActionIndex ?? 0;
        internal int SelectedRun => _selectedRun;
        internal LevelSimulationState ReplaySnapshot => _replayState?.Clone();
        internal Vector2 ScreenOrigin { get; private set; }
        [MenuItem(MenuPath)]
public static void Open() { var window = GetWindow<LevelDifficultySimulatorWindow>("Level Difficulty"); window.minSize = new Vector2(860, 600); window.Show(); }
        private void OnEnable()
        {
            minSize = new Vector2(860, 600); _selectedLevel = null; _selectedDefinition = null; _runner = null; _replay = null; _replayState = null;
            _selectedRun = -1; _playingReplay = false; _error = null; _validation = null; _message = null;
            if (!string.IsNullOrEmpty(_savedReportJson))
{
                try { _archive = LevelSimulationReplay.FromJson(_savedReportJson); RefreshSummaries(); }
                catch (Exception e) { _error = e.Message; _archive = null; _savedReportJson = null; }
            }
            EditorApplication.update += Poll; EditorApplication.projectChanged += RefreshSelected;
            AssemblyReloadEvents.beforeAssemblyReload += BeforeReload;
        }
        private void OnDisable()
        {
            StopAndCapture(); _playingReplay = false;
            EditorApplication.update -= Poll; EditorApplication.projectChanged -= RefreshSelected;
            AssemblyReloadEvents.beforeAssemblyReload -= BeforeReload;
        }
        private void BeforeReload() { StopAndCapture(); }
        private void RefreshSelected()
        {
            _selectedDefinition = null; _validation = null;
            if (_selectedLevel == null) return;
            try
            {
                if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(_selectedLevel))) throw new ArgumentException("Select one project LevelDefinition asset.");
                _selectedDefinition = LevelSimulationDefinition.Capture(_selectedLevel);
            }
            catch (Exception e) { _validation = e.Message; }
            Repaint();
        }
        private void Poll()
        {
            if (Running && EditorApplication.isPlayingOrWillChangePlaymode) StopAndCapture();
            if (_runner != null && _runner.Finished) StopAndCapture();
            var report = DisplayReport;
            if (report != null && report.runs.Count != _cachedCount && (EditorApplication.timeSinceStartup - _lastSummary > 0.25 || !Running)) RefreshSummaries();
            if (_playingReplay && _replay != null && EditorApplication.timeSinceStartup >= _nextReplay)
            { AdvanceReplay(); _nextReplay = EditorApplication.timeSinceStartup + 0.25; }
            if (Running || _playingReplay) Repaint();
        }
        private void RefreshSummaries()
        {
            _summaries.Clear(); var report = DisplayReport;
            if (report?.settings?.policies != null) foreach (var mode in report.settings.policies) _summaries.Add(LevelSimulationReport.Summarize(report, mode));
            _cachedCount = report?.runs.Count ?? -1; _lastSummary = EditorApplication.timeSinceStartup; Repaint();
        }
        private void StopAndCapture()
        {
            if (_runner == null) return;
            try
            {
                if (!_runner.Finished) _runner.Cancel();
                _archive = _runner.CaptureReport(); _savedReportJson = LevelSimulationReplay.ToJson(_archive);
                _message = "Batch " + _archive.status + ": " + _archive.runs.Count + " recorded attempts.";
            }
            catch (Exception e) { _error = e.Message; }
            finally { _runner = null; }
            RefreshSummaries();
        }
        private SimulationBatchOptions ReadOptions()
        {
            if (!uint.TryParse(_seed, NumberStyles.None, CultureInfo.InvariantCulture, out uint seed)) throw new ArgumentException("Seed must be an unsigned 32-bit decimal integer.");
            var modes = new List<BotPolicyMode>(); if (_none) modes.Add(BotPolicyMode.None); if (_emergency) modes.Add(BotPolicyMode.Emergency); if (_search) modes.Add(BotPolicyMode.SearchSelected);
            return new SimulationBatchOptions(_runs, seed, modes, new[] { _delete, _levelUp, _lookAhead, _extra }, _placements, _continues,
                new BotSearchSettings(_horizon, _nodes, _beam, _samples, _boostActions, _timeGuard));
        }
        internal void SelectLevel(LevelDefinition level) { if (Running) throw new InvalidOperationException("Cancel the active batch before changing its level."); _error = null; _selectedLevel = level; RefreshSelected(); }
        internal bool StartSelectedRun()
{
            if (!CanRun) { _error = "Select ONE valid level asset, at least one policy and a valid seed, in Edit Mode."; return false; }
            try { RefreshSelected(); if (_selectedDefinition == null) throw new ArgumentException(_validation); BeginJob(_selectedDefinition, ReadOptions()); return true; }
            catch (Exception e) { _error = e.Message; return false; }
        }
        private void BeginJob(LevelSimulationDefinition definition, SimulationBatchOptions options)
        {
            var runner = new LevelSimulationBatchRunner(definition, options); runner.StartEditorLoop();
            _runner = runner; _archive = null; _savedReportJson = null; _summaries.Clear(); _replay = null; _replayState = null;
            _selectedRun = -1; _playingReplay = false; _cachedCount = -1; _error = null; _message = "Running captured level " + definition.LevelNumber + "; all resources are virtual.";
        }
        internal void BeginSyntheticVerification(LevelSimulationDefinition definition, SimulationBatchOptions options)
        {
            if (definition.SourceGuid != "synthetic" || definition.LevelNumber != 0 || Running) throw new InvalidOperationException("Synthetic fixture only; published levels cannot use this verification entry.");
            _selectedLevel = null; _selectedDefinition = null; BeginJob(definition, options); _message = "SYNTHETIC VERIFICATION — no published level was selected or run.";
        }
        internal void CancelRun() { StopAndCapture(); }
        internal void ClearResults()
        {
            if (Running) throw new InvalidOperationException("Cancel first.");
            if (_runner != null) StopAndCapture();
            _archive = null; _savedReportJson = null; _replay = null; _replayState = null; _selectedRun = -1; _playingReplay = false;
_summaries.Clear(); _message = null; _error = null; Repaint();
        }
        internal void SelectRun(int index)
        {
            var report = DisplayReport; if (report == null || index < 0 || index >= report.runs.Count) throw new ArgumentOutOfRangeException(nameof(index));
            _playingReplay = false;
            try { _replay = new LevelSimulationReplay(report, index); _replayState = _replay.StateSnapshot; _selectedRun = index; _error = null; _scroll.y = 10000; }
            catch (Exception e) { _replay = null; _replayState = null; _selectedRun = index; _error = e.Message; _scroll.y = 0; }
Repaint();
        }
        internal void SeekReplay(int index)
        {
            if (_replay == null) return;
            try { _replay.Seek(index); _replayState = _replay.StateSnapshot; _error = null; }
            catch (Exception e) { _playingReplay = false; _error = e.Message; }
            Repaint();
        }
        internal void AdvanceReplay()
        {
            if (_replay == null) { _playingReplay = false; return; }
            try { if (!_replay.Step() || _replay.ActionIndex == _replay.ActionCount) _playingReplay = false; _replayState = _replay.StateSnapshot; }
            catch (Exception e) { _playingReplay = false; _error = e.Message; }
            Repaint();
        }
        internal void ImportJson(string json)
        {
            if (Running) throw new InvalidOperationException("Cancel before importing another report.");
            var report = LevelSimulationReplay.FromJson(json);
            if (_runner != null) StopAndCapture();
            _archive = report; _savedReportJson = json; _selectedLevel = null; _selectedDefinition = null;
_selectedRun = -1; _replay = null; _replayState = null; _playingReplay = false; _error = null; _message = "Loaded captured results; no batch or replay is automatically started.";
            RefreshSummaries();
        }
        private void ImportFile()
        {
            string path = EditorUtility.OpenFilePanel("Open captured simulation report", Path.GetFullPath("Temp/CityBlocksLevelSimulation"), "json");
            if (string.IsNullOrEmpty(path)) return;
            try { ImportJson(File.ReadAllText(path)); } catch (Exception e) { _error = e.Message; }
        }
        private void ExportFiles()
        {
            var report = DisplayReport; if (report == null) return;
            string path = EditorUtility.OpenFolderPanel("Export virtual simulation JSON and CSV", Path.GetFullPath("Temp/CityBlocksLevelSimulation"), "");
            if (string.IsNullOrEmpty(path)) return;
            try { var paths = LevelSimulationReport.Export(report, path); _message = "Exported JSON, summary CSV and run CSV to " + Path.GetDirectoryName(paths[0]); }
            catch (Exception e) { _error = e.Message; }
        }
        internal void ScrollToReplayForVerification() { _scroll.y = 10000; Repaint(); }
        internal void ScrollToOverviewForVerification() { _scroll.y = 0; Repaint(); }
        private void DrawSettings()
{
            GUILayout.Label("Configure next explicit run", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledGroupScope(Running))
            {
                EditorGUI.BeginChangeCheck();
                var level = (LevelDefinition)EditorGUILayout.ObjectField("ONE level asset", _selectedLevel, typeof(LevelDefinition), false);
                if (EditorGUI.EndChangeCheck()) { SelectLevel(level); GUIUtility.ExitGUI(); }
                _runs = EditorGUILayout.IntSlider("Runs per policy", _runs, 100, 1000);
                using (new EditorGUILayout.HorizontalScope())
                {
                    _seed = EditorGUILayout.TextField("Base seed", _seed);
                    _placements = Math.Max(1, Math.Min(100000, EditorGUILayout.IntField("Placement cap", _placements)));
                    _continues = EditorGUILayout.IntSlider("Continue cap", _continues, 0, 20);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("Policies", GUILayout.Width(80));
                    _none = GUILayout.Toggle(_none, "No boosters"); _emergency = GUILayout.Toggle(_emergency, "Emergency-only"); _search = GUILayout.Toggle(_search, "Search-selected");
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("Virtual inventory", GUILayout.Width(105));
                    _delete = Math.Clamp(EditorGUILayout.IntField("Delete", _delete), 0, 100); _levelUp = Math.Clamp(EditorGUILayout.IntField("LevelUp", _levelUp), 0, 100);
                    _lookAhead = Math.Clamp(EditorGUILayout.IntField("LookAhead", _lookAhead), 0, 100); _extra = Math.Clamp(EditorGUILayout.IntField("ExtraTurns", _extra), 0, 100);
                }
                _advanced = EditorGUILayout.Foldout(_advanced, "Bounded search settings", true);
                if (_advanced)
                {
                    _horizon = EditorGUILayout.IntSlider("Placement horizon", _horizon, 1, 8);
                    _nodes = Math.Clamp(EditorGUILayout.IntField("Expanded node cap", _nodes), 1, 20000);
                    _beam = EditorGUILayout.IntSlider("Beam width", _beam, 1, 20); _samples = EditorGUILayout.IntSlider("Chance samples", _samples, 1, 16);
                    _boostActions = EditorGUILayout.IntSlider("Booster action cap", _boostActions, 0, 8);
                    _timeGuard = Math.Clamp(EditorGUILayout.IntField("Optional decision time guard (ms; 0 = off)", _timeGuard), 0, 30000);
                }
            }
            if (_selectedLevel == null) EditorGUILayout.HelpBox("No level selected. Choose exactly one asset and press Run. No catalog/range runs or automatic pilots.", MessageType.Info);
            else if (_validation != null) EditorGUILayout.HelpBox(_validation, MessageType.Error);
            else if (_selectedDefinition != null) GUILayout.Label("Selected: level " + _selectedDefinition.LevelNumber + " • " + _selectedDefinition.Columns + "x" + _selectedDefinition.Rows +
                " • moves " + (_selectedDefinition.MoveLimit == 0 ? "unlimited" : _selectedDefinition.MoveLimit.ToString(CultureInfo.InvariantCulture)), EditorStyles.miniLabel);
            if (!uint.TryParse(_seed, NumberStyles.None, CultureInfo.InvariantCulture, out _)) EditorGUILayout.HelpBox("Seed must be a decimal integer from 0 to 4294967295.", MessageType.Error);
            bool run, cancel, import, export, clear;
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledGroupScope(!CanRun)) run = GUILayout.Button("Run selected level");
                using (new EditorGUI.DisabledGroupScope(!Running)) cancel = GUILayout.Button("Cancel");
                using (new EditorGUI.DisabledGroupScope(Running)) import = GUILayout.Button("Open report JSON");
                using (new EditorGUI.DisabledGroupScope(DisplayReport == null)) export = GUILayout.Button("Export JSON + CSV");
                using (new EditorGUI.DisabledGroupScope(Running || DisplayReport == null)) clear = GUILayout.Button("Clear results");
            }
            if (run) { StartSelectedRun(); GUIUtility.ExitGUI(); }
            if (cancel) { CancelRun(); GUIUtility.ExitGUI(); }
            if (import) { ImportFile(); GUIUtility.ExitGUI(); }
            if (export) { ExportFiles(); GUIUtility.ExitGUI(); }
            if (clear) { ClearResults(); GUIUtility.ExitGUI(); }
        }
        private static string Rate(SimulationRate rate) => rate.HasSamples ?
            (rate.Value * 100).ToString("F1", CultureInfo.InvariantCulture) + "% [" + (rate.Lower * 100).ToString("F1", CultureInfo.InvariantCulture) + "–" + (rate.Upper * 100).ToString("F1", CultureInfo.InvariantCulture) + "] n=" + rate.Samples : "N/A";
        private static string Moves(SimulationMoveDistribution moves) => moves.Count > 0 ? moves.Mean.ToString("F2", CultureInfo.InvariantCulture) + " / " + moves.P90.ToString("0", CultureInfo.InvariantCulture) + " n=" + moves.Count : "N/A";
        private void DrawReport()
        {
            var report = DisplayReport;
            if (report == null) { GUILayout.Label("Results are empty. No level has been run.", EditorStyles.centeredGreyMiniLabel); DrawnCellCount = 0; ShownQueueCount = 0; return; }
            bool synthetic = report.definition.sourceGuid == "synthetic" && report.definition.number == 0;
            GUILayout.Space(8); GUILayout.Label((synthetic ? "SYNTHETIC TEST DATA" : "Captured level " + report.definition.number) + " • " + report.status, EditorStyles.boldLabel);
            GUILayout.Label("Captured settings: " + report.settings.runs + " runs/policy • seed " + report.settings.baseSeed + " • horizon " + report.settings.horizon +
                " • nodes " + report.settings.nodeBudget + " • moves " + (report.definition.moveLimit > 0 ? report.definition.moveLimit.ToString(CultureInfo.InvariantCulture) : "unlimited") +
                " • continue cap " + report.settings.maxContinues + " • captured inventory D/U/L/E " + string.Join("/", report.settings.inventory), _detailStyle);
            var progress = GUILayoutUtility.GetRect(100, 20, GUILayout.ExpandWidth(true));
int total = report.settings.runs * report.settings.policies.Length;
            string text = "Recorded " + report.runs.Count + " / " + total;
            if (Running) text += " • run " + Math.Min(report.settings.runs, _runner.CurrentRunIndex + 1) + " • " + _runner.CurrentPolicy + " • placements " + _runner.CurrentPlacements;
            EditorGUI.ProgressBar(progress, total > 0 ? report.runs.Count / (float)total : 0, text);
            GUILayout.Label("Pre-coin results use the stated inventory. Win rates include placement-capped incomplete runs; errors/cancellation are separate. Moves are success-only. +3 booster ≠ +5 coin continue. Duplicate traces are not extra proof of difficulty.", _detailStyle);
            DrawSummaries(); DrawRuns(); DrawReplay();
        }
        private void DrawSummaries()
        {
            _summaryScroll = EditorGUILayout.BeginScrollView(_summaryScroll, GUILayout.Height(45 + _summaries.Count * 24));
            try
            {
                string[] headers = { "Policy", "Recorded", "Pre-coin win (95% CI)", "Win within caps (95% CI)", "Mean / P90 moves*", "Mean continues*", "Caps", "Errors", "Duplicates" };
                float[] widths = { 110, 80, 220, 220, 140, 120, 55, 55, 85 }; float width = 0; foreach (float w in widths) width += w;
                Rect area = GUILayoutUtility.GetRect(width, 24 * (_summaries.Count + 1), GUILayout.Width(width));
                float x = area.x;
                for (int i = 0; i < headers.Length; i++) { GUI.Label(new Rect(x, area.y, widths[i], 22), headers[i], EditorStyles.boldLabel); x += widths[i]; }
                for (int row = 0; row < _summaries.Count; row++)
                {
                    var s = _summaries[row]; string[] values = { s.Policy, s.Recorded + "/" + s.Requested, Rate(s.BeforeContinues), Rate(s.EventualCompletion), Moves(s.AllWinningMoves),
                        s.MeanContinues.HasValue ? s.MeanContinues.Value.ToString("F2", CultureInfo.InvariantCulture) : "N/A", s.Capped.ToString(), s.Errors.ToString(), s.DuplicateTraces.ToString() };
                    string detail = "Eligible: " + s.Eligible + "; cancelled: " + s.Cancelled + "; board full: " + s.BoardFull + "; move loss: " + s.MovesLimit +
                        "; virtual coins (all recorded): " + s.NotionalCoins + "; uses Delete/LevelUp/LookAhead/ExtraTurns: " + string.Join("/", s.BoosterUses) +
                        "; pre-coin winning moves: " + Moves(s.BeforeContinueMoves) + "; all-win median/min/max: " + (s.AllWinningMoves.Count > 0 ? s.AllWinningMoves.Median + "/" + s.AllWinningMoves.Minimum + "/" + s.AllWinningMoves.Maximum : "N/A");
                    x = area.x; for (int i = 0; i < values.Length; i++) { GUI.Label(new Rect(x, area.y + 24 * (row + 1), widths[i], 22), new GUIContent(values[i], detail), EditorStyles.miniLabel); x += widths[i]; }
                }
            }
            finally { EditorGUILayout.EndScrollView(); }
        }
        private void DrawRuns()
        {
            var report = DisplayReport; const int pageSize = 50;
            if (report.runs.Count == 0) { GUILayout.Label("Waiting for finalized runs…", EditorStyles.miniLabel); return; }
            int pages = (report.runs.Count + pageSize - 1) / pageSize; _runPage = Math.Clamp(_runPage, 0, pages - 1);
            bool previous, next;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Recorded runs • select to inspect captured actions", EditorStyles.boldLabel);
                using (new EditorGUI.DisabledGroupScope(_runPage == 0)) previous = GUILayout.Button("Previous page", GUILayout.Width(110));
                GUILayout.Label((_runPage + 1) + "/" + pages, GUILayout.Width(55));
                using (new EditorGUI.DisabledGroupScope(_runPage == pages - 1)) next = GUILayout.Button("Next page", GUILayout.Width(100));
            }
            if (previous || next) { _runPage += previous ? -1 : 1; GUIUtility.ExitGUI(); }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                int end = Math.Min(report.runs.Count, (_runPage + 1) * pageSize);
                for (int i = _runPage * pageSize; i < end; i++)
                {
                    var row = report.runs[i];
                    string text = (_selectedRun == i ? "▶ " : "") + "Row " + i + " • " + row.policy + " • trial " + (row.runIndex + 1) + " • seed " + row.environmentSeed +
                        " • " + row.beforeContinueOutcome + " → " + row.outcome + " • moves " + row.placements + " • continues " + (report.definition.moveLimit > 0 ? row.continues.ToString() : "N/A");
                    if (GUILayout.Button(new GUIContent(text, row.finishReason), EditorStyles.miniButton)) { SelectRun(i); GUIUtility.ExitGUI(); }
                }
            }
        }
        private void DrawReplay()
        {
            DrawnCellCount = 0; ShownQueueCount = 0;
            if (_replay == null || _replayState == null) { GUILayout.Label("Select a recorded run for numeric replay; playback never reruns the AI or changes the gameplay scene.", _detailStyle); return; }
            var report = DisplayReport; var row = report.runs[_selectedRun];
            GUILayout.Space(8); GUILayout.Label("Captured replay • row " + _selectedRun + " • " + row.outcome + " • " + row.finishReason, EditorStyles.boldLabel);
            bool back, forward, play, rewind;
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledGroupScope(_replay.ActionIndex == 0)) back = GUILayout.Button("Previous action");
                using (new EditorGUI.DisabledGroupScope(_replay.ActionIndex == _replay.ActionCount)) forward = GUILayout.Button("Next action");
                using (new EditorGUI.DisabledGroupScope(_replay.ActionCount == 0)) play = GUILayout.Button(_playingReplay ? "Pause replay" : "Play replay");
                rewind = GUILayout.Button("Rewind"); GUILayout.Label(_replay.ActionIndex + "/" + _replay.ActionCount, GUILayout.Width(80));
            }
            if (back) { _playingReplay = false; SeekReplay(_replay.ActionIndex - 1); GUIUtility.ExitGUI(); }
            if (forward) { _playingReplay = false; AdvanceReplay(); GUIUtility.ExitGUI(); }
            if (rewind) { _playingReplay = false; SeekReplay(0); GUIUtility.ExitGUI(); }
            if (play) { if (!_playingReplay && _replay.ActionIndex == _replay.ActionCount) SeekReplay(0); _playingReplay = !_playingReplay; _nextReplay = 0; GUIUtility.ExitGUI(); }
            if (_selectedDefinition != null && _replay.SourceChanged(_selectedDefinition)) EditorGUILayout.HelpBox("Selected source differs from this capture. Replay still uses its recorded definition.", MessageType.Warning);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(_replayState.Definition.Columns * 58 + 10))) DrawGrid();
                using (new EditorGUILayout.VerticalScope())
                {
                    var view = new LevelSimulationObservation(_replayState); var queue = new List<string>();
                    foreach (var p in view.VisibleQueue) queue.Add(PieceLabel(p.Kind, p.Level, p.Durability)); ShownQueueCount = queue.Count;
                    GUILayout.Label("Visible queue only: " + string.Join(" → ", queue), EditorStyles.boldLabel);
                    GUILayout.Label("Moves: " + (_replayState.Definition.MoveLimit > 0 ? _replayState.MovesRemaining.ToString() : "unlimited") + " • placed: " + _replayState.Placements +
                        " • score: " + _replayState.Score + " • highest: " + _replayState.HighestLevel, _detailStyle);
                    GUILayout.Label("Virtual coins: " + _replayState.NotionalCoins + " • continues: " + _replayState.Continues + " • inventory D/U/L/E: " + string.Join("/", _replayState.Inventory), _detailStyle);
                    GUILayout.Label("Environment seed: " + row.environmentSeed + " • policy seed: " + row.policySeed + " • nodes: " + row.searchNodes + " • budget-limited decisions: " + row.budgetLimitedDecisions, _detailStyle);
                    GUILayout.Label("Continue moves granted/used: " + row.continueMovesGranted + "/" + row.continueMovesUsed + " • booster moves granted/used: " + row.boosterMovesGranted + "/" + row.boosterMovesUsed, _detailStyle);
                    foreach (var g in _replayState.Definition.Objectives)
                    {
                        int target = g.Target;
                        if (!g.UseTarget && (g.Type == LevelObjectiveType.RemoveAllBreakables || g.Type == LevelObjectiveType.RemoveAllFallingUnbreakables))
                            target = _replayState.Definition.RequiredIds(g.Type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable).Count;
                        GUILayout.Label(g.Type + ": " + LevelSimulationEngine.ObjectiveCurrent(_replayState, g) + " / " + target + " • " + (LevelSimulationEngine.ObjectiveMet(_replayState, g) ? "complete" : "pending"), _detailStyle);
                    }
                    if (_replay.ActionIndex > 0) { var a = row.actions[_replay.ActionIndex - 1]; GUILayout.Label("Action: " + a.ToAction() + " • merges: " + a.mergeEvents + " • absorbed: " + a.absorbed + " • score gain: " + a.scoreGain + "\n" + a.reason, _detailStyle); }
else GUILayout.Label("Initial settled board. All subsequent actions are captured, not chosen again.", _detailStyle);
                    if (!string.IsNullOrEmpty(row.error)) GUILayout.Label(row.error, _detailStyle);
                }
            }
        }
        private static string PieceLabel(BoardPieceKind kind, int level, int durability) => kind == BoardPieceKind.Tower ? "T" + level : kind == BoardPieceKind.Breakable ? "B" + durability : kind == BoardPieceKind.FixedUnbreakable ? "X" : "F";
        internal Rect CellRectForVerification(int column, int row)
        {
            if (_replayState == null || column < 0 || column >= _replayState.Definition.Columns || row < 0 || row >= _replayState.Definition.Rows) throw new ArgumentOutOfRangeException("Cell coordinate");
            return new Rect(LastGridRect.x + column * 58, LastGridRect.y + (_replayState.Definition.Rows - 1 - row) * 42, 54, 38);
        }
        private void DrawGrid()
        {
            _cellStyle = _cellStyle ?? new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 12, normal = { textColor = Color.white } };
            int columns = _replayState.Definition.Columns, rows = _replayState.Definition.Rows;
            LastGridRect = GUILayoutUtility.GetRect(columns * 58, rows * 42, GUILayout.Width(columns * 58), GUILayout.Height(rows * 42));
            for (int c = 0; c < columns; c++) for (int r = 0; r < rows; r++)
            {
                var p = _replayState.Board[c, r]; string label = "·";
                Color color = new Color(0.14f, 0.14f, 0.16f);
                if (p != null)
                {
                    label = PieceLabel(p.Piece.Kind, p.Level, p.Durability);
                    if (p.Piece.Kind == BoardPieceKind.Tower && p.Level >= 10000) label = p.Level.ToString("0.##e+0", CultureInfo.InvariantCulture);
                    color = p.Piece.Kind == BoardPieceKind.Tower ? new Color(0.12f, 0.26f, 0.38f) : p.Piece.Kind == BoardPieceKind.Breakable ? new Color(0.45f, 0.28f, 0.05f) :
                        p.Piece.Kind == BoardPieceKind.FallingUnbreakable ? new Color(0.13f, 0.38f, 0.27f) : new Color(0.22f, 0.22f, 0.24f);
                }
                var rect = CellRectForVerification(c, r); EditorGUI.DrawRect(rect, color);
                GUI.Box(rect, new GUIContent(label, "Column " + c + ", row " + r + (p == null ? " (empty)" : " • " + p.Piece.Id + " • level " + p.Level + " • hits " + p.Durability)), _cellStyle);
                DrawnCellCount++;
            }
            GUILayout.Label("Row 0 is bottom. T = tower, B = remaining hits, X = fixed, F = falling. Numeric replay only; no gameplay objects are created.", _detailStyle);
        }
private void OnGUI()
        {
            ScreenOrigin = GUIUtility.GUIToScreenPoint(Vector2.zero);
            _detailStyle = _detailStyle ?? new GUIStyle(EditorStyles.wordWrappedMiniLabel);
            GUILayout.Label("Level Difficulty Simulator", EditorStyles.boldLabel);
EditorGUILayout.HelpBox("EDITOR ONLY • all coins, continues and inventory are virtual. No purchases, cloud calls, progress/rewards or gameplay scene changes. Strong bounded bot, not a proven optimal solver or a human difficulty estimate.", MessageType.Info);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            try
            {
                DrawSettings();
                if (!string.IsNullOrEmpty(_error)) EditorGUILayout.HelpBox(_error, MessageType.Error);
                if (!string.IsNullOrEmpty(_message)) GUILayout.Label(_message, _detailStyle);
                DrawReport();
}
            finally { EditorGUILayout.EndScrollView(); }
        }
    }
}
