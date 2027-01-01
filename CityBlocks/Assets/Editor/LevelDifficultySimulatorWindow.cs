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
        private const string WindowTitle = "Playtest Tools";
        public const string MenuPath = "Tools/City Blocks/Playtest Tools";
        private readonly CityBlocks.EditorTools.PlayerTestToolsPanel _playerTools = new CityBlocks.EditorTools.PlayerTestToolsPanel();
        private LevelDefinition _selectedLevel;
        private LevelSimulationDefinition _selectedDefinition;
        private LevelSimulationBatchRunner _runner;
        private SimulationBatchRecord _archive;
        private LevelSimulationReplay _replay;
        private LevelSimulationState _replayState;
        private readonly List<SimulationPolicySummary> _summaries = new List<SimulationPolicySummary>();
        [SerializeField] private string _savedReportJson;
        private string _validation, _error, _message, _seed = "12345";
        internal static readonly Vector2 PreferredWindowSize = new Vector2(550, 820);
        private int _runs = 100, _placements = 1000, _continues = 20, _horizon = 2, _nodes = 2000, _beam = 3, _samples = 4, _boostActions = 4, _timeGuard;
        private int _delete = 1, _levelUp = 1, _lookAhead = 1, _extra = 1;
        private bool _advanced, _playingReplay;
        private int _selectedRun = -1, _runPage, _cachedCount = -1;
        private double _lastSummary, _nextReplay;
        private Vector2 _scroll, _summaryScroll, _gridScroll;
        private GUIStyle _cellStyle, _detailStyle, _wrappedBoldStyle, _runButtonStyle;
        internal Rect LastGridRect { get; private set; }
        internal int DrawnCellCount { get; private set; }
        internal int ShownQueueCount { get; private set; }
        internal bool Running => _runner != null && !_runner.Finished;
        internal bool CanRun => !Running && !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling &&
            _selectedLevel != null && _selectedDefinition != null && uint.TryParse(_seed, NumberStyles.None, CultureInfo.InvariantCulture, out _);
        internal SimulationBatchRecord DisplayReport => _runner?.Report ?? _archive;
        internal bool HasSelectedLevel => _selectedLevel != null;
        internal int ReplayIndex => _replay?.ActionIndex ?? 0;
        internal int SelectedRun => _selectedRun;
        internal LevelSimulationState ReplaySnapshot => _replayState?.Clone();
        internal Vector2 ScreenOrigin { get; private set; }

        [MenuItem("Tools/Playtest Tools", false, 10)]
        [MenuItem(MenuPath, false, 10)]
        public static void Open() => GetWindow<LevelDifficultySimulatorWindow>(WindowTitle);

        private void OnInspectorUpdate() => Repaint();

        private void OnEnable()
        {
            titleContent = new GUIContent(WindowTitle);
            minSize = new Vector2(480, 300);
            _selectedLevel = null; _selectedDefinition = null; _runner = null; _replay = null; _replayState = null;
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
        internal SimulationBatchOptions ReadOptions()
        {
            if (!uint.TryParse(_seed, NumberStyles.None, CultureInfo.InvariantCulture, out uint seed)) throw new ArgumentException("Seed must be an unsigned 32-bit decimal integer.");
            return new SimulationBatchOptions(_runs, seed, new[] { _policy }, new[] { _delete, _levelUp, _lookAhead, _extra }, _placements, _continues,
                new BotSearchSettings(_horizon, _nodes, _beam, _samples, _boostActions, _timeGuard));
        }
        internal void SelectLevel(LevelDefinition level) { if (Running) throw new InvalidOperationException("Cancel the active batch before changing its level."); _error = null; _selectedLevel = level; RefreshSelected(); }
        internal bool StartSelectedRun()
        {
            if (!CanRun) { _error = "Select one valid level asset and enter a valid seed in Edit Mode."; return false; }
            try { RefreshSelected(); if (_selectedDefinition == null) throw new ArgumentException(_validation); BeginJob(_selectedDefinition, ReadOptions()); return true; }
            catch (Exception e) { _error = e.Message; return false; }
        }
        private void BeginJob(LevelSimulationDefinition definition, SimulationBatchOptions options)
        {
            var runner = new LevelSimulationBatchRunner(definition, options); runner.StartEditorLoop();
            _runner = runner; _archive = null; _savedReportJson = null; _summaries.Clear(); _replay = null; _replayState = null;
            _selectedRun = -1; _playingReplay = false; _cachedCount = -1; _error = null; _message = "Running captured campaign position " + definition.CampaignPosition + " (stable ID " + definition.LevelNumber + "); all resources are virtual.";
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
        internal void ScrollToReplayForVerification() { _showReportDetails = true; _scroll.y = 10000; Repaint(); }
        internal void ScrollToOverviewForVerification() { _scroll.y = 0; Repaint(); }

        private static readonly GUIContent LevelLabel= new GUIContent("Level asset", "Choose one LevelDefinition asset. Selecting it does not start a simulation.");
        private static readonly GUIContent RunsLabel = new GUIContent("Runs", "Number of attempts for the selected policy. To compare policies on the same trial seeds, run them separately with the same base seed.");
        private static readonly GUIContent SeedLabel = new GUIContent("Base seed", "Unsigned decimal seed (0–4294967295) used to derive the board's random draws and the bot's search samples for each trial.");
        private static readonly GUIContent PlacementCapLabel = new GUIContent("Placement cap", "Maximum queue placements per attempt, including after continues. Stadium activations do not count as placements. Unfinished capped attempts count as non-wins.");
        private static readonly GUIContent ContinueCapLabel = new GUIContent("Continue cap", $"Maximum virtual +{LevelSession.CoinContinueMoves}-move coin continues after running out of moves. Applies even to the No power-ups policy. Set to 0 to disable continues.");
        private static readonly GUIContent NoBoostersLabel = new GUIContent("No power-ups", "Placements and free Stadium activations are allowed. The unassisted completion rate counts wins before any coin continue.");
        private static readonly GUIContent EmergencyLabel = new GUIContent("Emergency-only", "The bot considers power-ups only on the last move or when no safe board action is found.");
        private static readonly GUIContent SearchLabel = new GUIContent("Search-selected", "The bot can consider available power-ups alongside placements and Stadium activations on any turn, within the search limits.");
        private static readonly GUIContent DeleteLabel = new GUIContent("Delete", "Starting virtual uses per attempt of Delete, which removes an eligible piece from the board.");
        private static readonly GUIContent LevelUpLabel = new GUIContent("LevelUp", "Starting virtual uses per attempt of LevelUp, which upgrades an eligible tower by one level.");
        private static readonly GUIContent LookAheadLabel = new GUIContent("LookAhead", "Starting virtual uses per attempt of LookAhead, which temporarily reveals an extra piece in the queue.");
        private static readonly GUIContent ExtraTurnsLabel = new GUIContent("ExtraTurns", $"Starting virtual uses per attempt of ExtraTurns, which adds 3 moves on a move-limited level. This is separate from a +{LevelSession.CoinContinueMoves}-move coin continue.");
        private static readonly GUIContent AdvancedLabel = new GUIContent("Advanced", "Show or hide seed, attempt caps, and additional search limits.");
        private static readonly GUIContent HorizonLabel = new GUIContent("Board-action horizon", "Maximum number of placements and Stadium activations the bot looks ahead per decision. Power-ups do not consume this search depth.");
        private static readonly GUIContent NodeCapLabel = new GUIContent("Expanded node cap", "Maximum number of new simulated board transitions the bot evaluates per decision. Cached transitions do not count toward this cap.");
        private static readonly GUIContent BeamWidthLabel = new GUIContent("Beam width", "Number of top-ranked actions kept for deeper search at each non-root position.");
        private static readonly GUIContent ChanceSamplesLabel = new GUIContent("Chance samples", "Maximum number of samples for an unknown queue draw. If there are no more possible pieces than this, the bot evaluates all of them at their actual weights.");
        private static readonly GUIContent BoosterCapLabel = new GUIContent("Power-up action cap", "Maximum number of power-up actions in a single search path, not per attempt. Set to 0 to prevent the bot from considering power-ups.");
        private static readonly GUIContent TimeGuardLabel = new GUIContent("Decision time guard (ms)", "Optional elapsed-time limit per decision. If exceeded, the attempt is recorded as a timeout and excluded from the completion rate. Set to 0 to disable it.");

        private static readonly GUIContent PolicyFieldLabel = new GUIContent("Policy", "Choose one power-up policy for this batch. Select No power-ups to measure unassisted completion.");
        private static readonly GUIContent[] PolicyChoices = { NoBoostersLabel, EmergencyLabel, SearchLabel };
        private static readonly int[] PolicyValues = { (int)BotPolicyMode.None, (int)BotPolicyMode.Emergency, (int)BotPolicyMode.SearchSelected };
        private BotPolicyMode _policy = BotPolicyMode.None;

        private void DrawSettings()
        {
            GUILayout.Label("Configure next explicit run", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledGroupScope(Running))
            {
                EditorGUI.BeginChangeCheck();
                var level = (LevelDefinition)EditorGUILayout.ObjectField(LevelLabel, _selectedLevel, typeof(LevelDefinition), false);
                if (EditorGUI.EndChangeCheck()) { SelectLevel(level); GUIUtility.ExitGUI(); }
                _policy = (BotPolicyMode)EditorGUILayout.IntPopup(PolicyFieldLabel, (int)_policy, PolicyChoices, PolicyValues);
                GUILayout.Label(PolicyChoices[Array.IndexOf(PolicyValues, (int)_policy)].tooltip, _detailStyle);
                _runs = EditorGUILayout.IntSlider(RunsLabel, _runs, 100, 1000);
                _horizon = EditorGUILayout.IntSlider(HorizonLabel, _horizon, 1, 8);

                GUILayout.Space(6);
                GUILayout.Label("Virtual inventory", EditorStyles.boldLabel);
                _delete = Math.Clamp(EditorGUILayout.IntField(DeleteLabel, _delete), 0, 100);
                _levelUp = Math.Clamp(EditorGUILayout.IntField(LevelUpLabel, _levelUp), 0, 100);
                _lookAhead = Math.Clamp(EditorGUILayout.IntField(LookAheadLabel, _lookAhead), 0, 100);
                _extra = Math.Clamp(EditorGUILayout.IntField(ExtraTurnsLabel, _extra), 0, 100);

                GUILayout.Space(6);
                _advanced = EditorGUILayout.Foldout(_advanced, AdvancedLabel, true);
                if (_advanced)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        _seed = EditorGUILayout.TextField(SeedLabel, _seed);
                        _placements = Math.Clamp(EditorGUILayout.IntField(PlacementCapLabel, _placements), 1, 100000);
                        _continues = EditorGUILayout.IntSlider(ContinueCapLabel, _continues, 0, 20);
                        _nodes = Math.Clamp(EditorGUILayout.IntField(NodeCapLabel, _nodes), 1, 20000);
                        _beam = EditorGUILayout.IntSlider(BeamWidthLabel, _beam, 1, 20);
                        _samples = EditorGUILayout.IntSlider(ChanceSamplesLabel, _samples, 1, 16);
                        _boostActions = EditorGUILayout.IntSlider(BoosterCapLabel, _boostActions, 0, 8);
                        _timeGuard = Math.Clamp(EditorGUILayout.IntField(TimeGuardLabel, _timeGuard), 0, 30000);
                    }
                }
            }
            if (_selectedLevel == null) EditorGUILayout.HelpBox("No level selected. Choose exactly one asset and press Run. No catalog/range runs or automatic pilots.", MessageType.Info);
            else if (_validation != null) EditorGUILayout.HelpBox(_validation, MessageType.Error);
            else if (_selectedDefinition != null) GUILayout.Label("Selected: level " + _selectedDefinition.CampaignPosition + " (stable ID " + _selectedDefinition.LevelNumber + ") • " + _selectedDefinition.Columns + "x" + _selectedDefinition.Rows +
                " • moves " + (_selectedDefinition.MoveLimit == 0 ? "unlimited" : _selectedDefinition.MoveLimit.ToString(CultureInfo.InvariantCulture)), EditorStyles.miniLabel);
            if (!uint.TryParse(_seed, NumberStyles.None, CultureInfo.InvariantCulture, out _)) EditorGUILayout.HelpBox("Seed must be a decimal integer from 0 to 4294967295.", MessageType.Error);
            bool run, cancel, import, export, clear;
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledGroupScope(!CanRun)) run = GUILayout.Button("Run selected level");
                using (new EditorGUI.DisabledGroupScope(!Running)) cancel = GUILayout.Button("Cancel");
            }
            using (new EditorGUILayout.HorizontalScope())
            {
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
        private void DrawResultsOverview()
        {
            var report = DisplayReport;
            if (report == null) return;

            bool synthetic = report.definition.sourceGuid == "synthetic" && report.definition.number == 0;
            string capturedLabel = report.definition.catalogMetadataVersion == 1 && report.definition.campaignPosition > 0
                ? "Captured level " + report.definition.campaignPosition + " (stable ID " + report.definition.number + ")"
                : "Captured stable ID " + report.definition.number + " (position not recorded)";
            var baseline = _summaries.Find(s => s.Policy == nameof(BotPolicyMode.None));
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label((synthetic ? "SYNTHETIC TEST DATA" : capturedLabel) + " • " + report.status, _wrappedBoldStyle);
                GUILayout.Space(4);
                GUILayout.Label(UnassistedHeadline(baseline), _wrappedBoldStyle);
                GUILayout.Label(UnassistedAverageMovesHeadline(baseline), _wrappedBoldStyle);
                var rate = baseline?.BeforeContinues;
                string note = baseline == null
                    ? "Run the No power-ups policy to measure these results."
                    : "No coin continues. Average moves counts wins only.";
                if (rate.HasValue && rate.Value.HasSamples)
                    note = rate.Value.Wins + " wins / " + rate.Value.Samples + " eligible attempts. " + note;
                GUILayout.Label(note, _detailStyle);
            }

            var progress = GUILayoutUtility.GetRect(100, 20, GUILayout.ExpandWidth(true));
            int total = report.settings.runs * report.settings.policies.Length;
            string text = "Recorded " + report.runs.Count + " / " + total;
            if (Running) text += " • run " + Math.Min(report.settings.runs, _runner.CurrentRunIndex + 1) + " • " + PolicyLabel(_runner.CurrentPolicy.ToString()) + " • placements " + _runner.CurrentPlacements;
            EditorGUI.ProgressBar(progress, total > 0 ? report.runs.Count / (float)total : 0, text);
            GUILayout.Space(8);
        }

        private bool _showReportDetails;

        private void DrawReport()
        {
            var report = DisplayReport;
            if (report == null) { GUILayout.Label("Results are empty. No level has been run.", EditorStyles.centeredGreyMiniLabel); DrawnCellCount = 0; ShownQueueCount = 0; return; }

            GUILayout.Space(8);
            _showReportDetails = EditorGUILayout.Foldout(_showReportDetails, "Detailed results and replay", true);
            if (!_showReportDetails) { DrawnCellCount = 0; ShownQueueCount = 0; return; }

            GUILayout.Label("Captured settings: " + report.settings.runs + " runs/policy • seed " + report.settings.baseSeed + " • horizon " + report.settings.horizon +
                " • nodes " + report.settings.nodeBudget + " • moves " + (report.definition.moveLimit > 0 ? report.definition.moveLimit.ToString(CultureInfo.InvariantCulture) : "unlimited") +
                " • continue cap " + report.settings.maxContinues + " • captured inventory D/U/L/E " + string.Join("/", report.settings.inventory), _detailStyle);
            GUILayout.Label("The policy breakdown shows wins before coin continues and wins within all configured caps. Power-up policies can use power-ups in either column. Capped attempts count as non-wins; tool errors and cancellations are not counted for stages they did not resolve. *Move statistics are for wins only.", _detailStyle);
            DrawSummaries(); DrawRuns(); DrawReplay();
        }

        internal static string UnassistedHeadline(SimulationPolicySummary baseline)
        {
            const string label = "Completion rate without power-ups: ";
            if (baseline == null) return label + "not measured";
            var rate = baseline.BeforeContinues;
            if (!rate.HasSamples) return label + "no eligible attempts yet";
            return label + (rate.Value * 100).ToString("F1", CultureInfo.InvariantCulture) + "%";
        }

        internal static string UnassistedAverageMovesHeadline(SimulationPolicySummary baseline)
        {
            const string label = "Average moves: ";
            if (baseline == null) return label + "not measured";
            var moves = baseline.BeforeContinueMoves;
            return label + (moves != null && moves.Count > 0
                ? moves.Mean.ToString("F1", CultureInfo.InvariantCulture)
                : "no unassisted wins yet");
        }
        private static string PolicyLabel(string policy) => policy switch
        {
            nameof(BotPolicyMode.None) => NoBoostersLabel.text,
            nameof(BotPolicyMode.Emergency) => EmergencyLabel.text,
            nameof(BotPolicyMode.SearchSelected) => SearchLabel.text,
            _ => policy
        };
        private void DrawSummaries()
        {
            _summaryScroll = EditorGUILayout.BeginScrollView(_summaryScroll, GUILayout.Height(45 + _summaries.Count * 24));
            try
            {
                string[] headers = { "Policy", "Recorded", "Win before continues (95% CI)", "Win within caps (95% CI)", "Mean / P90 moves*", "Mean continues", "Caps", "Errors", "Duplicates" };
                float[] widths = { 110, 80, 220, 220, 140, 120, 55, 55, 85 }; float width = 0; foreach (float w in widths) width += w;
                Rect area = GUILayoutUtility.GetRect(width, 24 * (_summaries.Count + 1), GUILayout.Width(width));
                float x = area.x;
                for (int i = 0; i < headers.Length; i++) { GUI.Label(new Rect(x, area.y, widths[i], 22), headers[i], EditorStyles.boldLabel); x += widths[i]; }
                for (int row = 0; row < _summaries.Count; row++)
                {
                    var s = _summaries[row]; string[] values = { PolicyLabel(s.Policy), s.Recorded + "/" + s.Requested, Rate(s.BeforeContinues), Rate(s.EventualCompletion), Moves(s.AllWinningMoves),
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
            GUILayout.Label("Recorded runs • select to inspect captured actions", _wrappedBoldStyle);
            using (new EditorGUILayout.HorizontalScope())
            {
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
                    string text = (_selectedRun == i ? "▶ " : "") + "Row " + i + " • " + PolicyLabel(row.policy) + " • trial " + (row.runIndex + 1) + " • seed " + row.environmentSeed +
                        " • " + row.beforeContinueOutcome + " → " + row.outcome + " • moves " + row.BoardMoves + " • continues " + (report.definition.moveLimit > 0 ? row.continues.ToString() : "N/A");
                    if (GUILayout.Button(new GUIContent(text, row.finishReason), _runButtonStyle, GUILayout.ExpandWidth(true))) { SelectRun(i); GUIUtility.ExitGUI(); }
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
            int columns = _replayState.Definition.Columns, rows = _replayState.Definition.Rows;
            if (columns * 58 > position.width - 24)
            {
                _gridScroll = EditorGUILayout.BeginScrollView(_gridScroll, GUILayout.Height(rows * 42 + 22));
                try { DrawGrid(); }
                finally { EditorGUILayout.EndScrollView(); }
            }
            else DrawGrid();
            GUILayout.Label("Row 0 is bottom. T = tower, B# = lot hits left, X = fixed, F = falling, P# = Parking Structure hits left. Stadium: S-R row, S-C column, S-N neighbors.", _detailStyle);
            var view = new LevelSimulationObservation(_replayState); var queue = new List<string>();
            foreach (var p in view.VisibleQueue) queue.Add(PieceLabel(p, p.Level, p.Durability)); ShownQueueCount = queue.Count;
            GUILayout.Label("Visible queue only: " + string.Join(" → ", queue), _wrappedBoldStyle);
            GUILayout.Label("Moves left: " + (_replayState.Definition.MoveLimit > 0 ? _replayState.MovesRemaining.ToString() : "unlimited") +
                " • moves used: " + _replayState.BoardMoves + " (placements) • Stadium taps: " + _replayState.StadiumActivations +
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
            DrawReplayZones();
            if (_replay.ActionIndex > 0) { var a = row.actions[_replay.ActionIndex - 1]; GUILayout.Label("Action: " + a.ToAction() + " • merges: " + a.mergeEvents + " • absorbed: " + a.absorbed + " • score gain: " + a.scoreGain + "\n" + a.reason, _detailStyle); }
            else GUILayout.Label("Initial settled board. All subsequent actions are captured, not chosen again.", _detailStyle);
            if (!string.IsNullOrEmpty(row.error)) GUILayout.Label(row.error, _detailStyle);
        }
        private void DrawReplayZones()
        {
            var definition = _replayState.Definition;
            for (int i = 0; i < definition.Zones.Count; i++)
            {
                var zone = definition.Zones[i];
                var goal = zone.Goal;
                int target = goal.Target;
                if (!goal.UseTarget && (goal.Type == LevelObjectiveType.RemoveAllBreakables || goal.Type == LevelObjectiveType.RemoveAllFallingUnbreakables))
                    target = definition.RequiredIds(goal.Type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable).Count;
                bool open = (_replayState.OpenZones & (1UL << i)) != 0;
                GUILayout.Label("Zone " + (i + 1) + " • #" + zone.Rgb.ToString("X6") + " • " + (open ? "Open" : "Locked") +
                    " • " + goal.Type + ": " + LevelSimulationEngine.ObjectiveCurrent(_replayState, goal) + " / " + target, _detailStyle);
            }
            for (int wave = 0; wave < _replayState.LastUnlockWaves.Count; wave++)
            {
                var names = new List<string>();
                for (int i = 0; i < definition.Zones.Count; i++)
                    if ((_replayState.LastUnlockWaves[wave] & (1UL << i)) != 0) names.Add("Z" + (i + 1));
                GUILayout.Label("Unlock wave " + (wave + 1) + ": " + string.Join(", ", names), _detailStyle);
            }
        }
        private static string PieceLabel(SimulationPiece piece, int level, int durability) => piece.Kind switch
        {
            BoardPieceKind.Tower => "T" + level,
            BoardPieceKind.Breakable => "B" + durability,
            BoardPieceKind.FixedUnbreakable => "X",
            BoardPieceKind.ParkingStructure => "P" + Math.Max(1, durability),
            BoardPieceKind.Stadium => piece.StadiumPattern == StadiumTargetPattern.Row ? "S-R" :
                piece.StadiumPattern == StadiumTargetPattern.Column ? "S-C" : "S-N",
            _ => "F"
        };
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
                    label = PieceLabel(p.Piece, p.Level, p.Durability);
                    if (p.Piece.Kind == BoardPieceKind.Tower && p.Level >= 10000) label = p.Level.ToString("0.##e+0", CultureInfo.InvariantCulture);
                    color = p.Piece.Kind == BoardPieceKind.Tower ? new Color(0.12f, 0.26f, 0.38f) : p.Piece.Kind == BoardPieceKind.Breakable ? new Color(0.45f, 0.28f, 0.05f) :
                        p.Piece.Kind == BoardPieceKind.FallingUnbreakable ? new Color(0.13f, 0.38f, 0.27f) : new Color(0.22f, 0.22f, 0.24f);
                }
                var rect = CellRectForVerification(c, r);
                int zoneIndex = _replayState.Definition.ZoneAt(c, r);
                bool locked = zoneIndex >= 0 && _replayState.IsLocked(c, r);
                if (locked)
                {
                    int rgb = _replayState.Definition.Zones[zoneIndex].Rgb;
                    color = Color.Lerp(color, new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255), 0.33f);
                    label += "\nZ" + (zoneIndex + 1) + " locked";
                }
                EditorGUI.DrawRect(rect, color);
                GUI.Box(rect, new GUIContent(label, "Column " + c + ", row " + r + (p == null ? " (empty)" : " • " + p.Piece.Id + " • level " + p.Level + " • hits " + p.Durability)), _cellStyle);
                DrawnCellCount++;
            }
        }
        private void OnGUI()
        {
            ScreenOrigin = GUIUtility.GUIToScreenPoint(Vector2.zero);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            try
            {
                _playerTools.Draw();
                EditorGUILayout.Space(12);
                DrawDifficultyTools();
            }
            finally { EditorGUILayout.EndScrollView(); }
        }

        private void DrawDifficultyTools()
        {
            _detailStyle = _detailStyle ?? new GUIStyle(EditorStyles.wordWrappedMiniLabel);
            _wrappedBoldStyle = _wrappedBoldStyle ?? new GUIStyle(EditorStyles.boldLabel) { wordWrap = true };
            _runButtonStyle = _runButtonStyle ?? new GUIStyle(EditorStyles.miniButton) { wordWrap = true, fixedHeight = 0, alignment = TextAnchor.MiddleLeft };
            GUILayout.Label("Level Difficulty (Monte Carlo)", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("EDITOR ONLY • all coins, continues and inventory are virtual. No purchases, cloud calls, progress/rewards or gameplay scene changes. Strong bounded bot, not a proven optimal solver or a human difficulty estimate.", MessageType.Info);
            DrawResultsOverview();
            DrawSettings();
            if (!string.IsNullOrEmpty(_error)) EditorGUILayout.HelpBox(_error, MessageType.Error);
            if (!string.IsNullOrEmpty(_message)) GUILayout.Label(_message, _detailStyle);
            DrawReport();
        }
    }
}
