using System;
using System.Collections.Generic;
using System.Diagnostics;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.LevelSimulation
{
    internal sealed class LevelSimulationBatchRunner
    {
        private readonly LevelSimulationDefinition _definition;
        private readonly SimulationBatchOptions _options;
        private readonly long _actionCap;
        private readonly SimulationBatchRecord _report;
        private readonly Func<LevelSimulationObservation, BotPolicyMode, BotSearchSettings, uint, Func<bool>, BotDecision> _decide;
        private LevelSimulationState _state;
private SimulationRunRecord _run;
        private readonly List<MoveBank> _banks = new List<MoveBank>();
        private Stopwatch _runWatch;
        private int _nextRun, _nextPolicy;
        private bool _cancelled, _attached;
        private sealed class MoveBank { internal int Kind, Remaining; }
        internal SimulationBatchRecord Report => _report;
        internal bool Finished => _report.status == "completed" || _report.status == "cancelled" || _report.status == "error";
        internal int CompletedRuns => _report.runs.Count;
internal int RequestedRuns => _options.Runs * _options.Policies.Count;
        internal int CurrentRunIndex => _nextRun;
        internal string CurrentPolicy => _options.Policies[_nextPolicy].ToString();
        internal int CurrentPlacements => _state?.Placements ?? 0;
        internal LevelSimulationBatchRunner(LevelSimulationDefinition definition, SimulationBatchOptions options,
            Func<LevelSimulationObservation, BotPolicyMode, BotSearchSettings, uint, Func<bool>, BotDecision> decisionProvider = null)
        {
            _definition = definition ?? throw new ArgumentNullException(nameof(definition));
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _actionCap = ActionCap(_definition, _options);
            _decide = decisionProvider ?? LevelSearchBot.Choose;
_report = new SimulationBatchRecord { simulatorVersion = LevelSimulationEngine.Version, policyVersion = LevelSearchBot.Version + "/" + LevelBotPolicy.Version,
                randomVersion = LevelSimulationRandom.Version, status = "ready", definition = LevelSimulationReplay.CaptureDefinition(definition), settings = options.Capture(),
                note = "One explicitly selected level. Virtual resources only. Before-continue results use the stated inventory; placement-capped runs are incomplete. Tool errors/cancellation are reported separately. No automatic catalog or real purchases." };
        }
        internal void Start()
        {
            if (_report.status != "ready") throw new InvalidOperationException("Batch must be explicitly started once.");
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Run numeric batches in Edit Mode after compilation.");
            _report.status = "running";
        }
        internal void StartEditorLoop()
        {
            if (_attached) throw new InvalidOperationException("Batch already attached to Editor updates.");
            if (_report.status == "ready") Start();
            if (_report.status != "running") throw new InvalidOperationException("Batch is not running.");
            _attached = true; EditorApplication.update += Tick; AssemblyReloadEvents.beforeAssemblyReload += Cancel;
        }
        private void Tick()
        {
            if (EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode) { Cancel(); return; }
            Step();
        }
        private void Detach()
        {
            if (!_attached) return;
            EditorApplication.update -= Tick; AssemblyReloadEvents.beforeAssemblyReload -= Cancel; _attached = false;
        }
        internal void Cancel()
        {
            if (Finished) return;
            _cancelled = true;
if (_run != null) FinishRun("cancelled", "batch_cancelled");
            _report.status = "cancelled"; Detach();
        }
        internal bool Step(int maximumActions = 1)
        {
            if (maximumActions < 1) throw new ArgumentOutOfRangeException(nameof(maximumActions));
            if (_report.status == "ready") throw new InvalidOperationException("Call Start explicitly; selection/construction never runs a batch.");
            if (Finished) return false;
            for (int i = 0; i < maximumActions && !Finished; i++)
            {
                try { ProcessOne(); }
                catch (Exception error)
                {
                    if (_run == null) throw;
                    _run.error = error.ToString(); FinishRun("simulator_error", "simulation_exception");
                    _report.status = "error";
}
            }
            if (Finished) Detach(); return !Finished;
        }
        private void BeginRun()
        {
            uint environment = LevelSimulationRandom.Derive(_options.BaseSeed, _nextRun);
            uint policy = LevelSimulationRandom.Derive(_options.BaseSeed ^ 0xa511e9b3u, _nextRun);
            _run = new SimulationRunRecord { runIndex = _nextRun, policy = CurrentPolicy, environmentSeed = environment, policySeed = policy,
                columnPlacements = new int[_definition.Columns], minimumLegalColumns = _definition.Columns, inventoryUsed = new int[4] };
            _runWatch = Stopwatch.StartNew(); _banks.Clear();
            if (_definition.MoveLimit > 0) _banks.Add(new MoveBank { Kind = 0, Remaining = _definition.MoveLimit });
            _state = LevelSimulationEngine.Create(_definition, environment, new List<int>(_options.Inventory).ToArray());
            foreach (ulong wave in _state.LastUnlockWaves) _run.initialUnlockWaves.Add((long)wave);
            _run.initialHash = _state.StateHash(); UpdateMetrics();
        }
        private static string Outcome(SimulationOutcome outcome)
        {
            switch (outcome)
            {
                case SimulationOutcome.Won: return "won";
                case SimulationOutcome.MovesLimit: return "moves_limit";
                case SimulationOutcome.BoardFull: return "board_full";
                case SimulationOutcome.Capped: return "capped";
                default: return "simulator_error";
            }
        }
        private void ProcessOne()
        {
            if (_cancelled) { Cancel(); return; }
            if (_run == null) BeginRun();
            if (_state.Outcome == SimulationOutcome.Won || _state.Outcome == SimulationOutcome.BoardFull)
            { FinishRun(Outcome(_state.Outcome), "gameplay_resolved"); return; }
            if (_state.Outcome == SimulationOutcome.MovesLimit)
            {
                if (string.IsNullOrEmpty(_run.beforeContinueOutcome)) _run.beforeContinueOutcome = "moves_limit";
                if (_state.Placements >= _options.MaxPlacements) { FinishRun("capped", "placement_cap"); return; }
                if (_state.Continues >= _options.MaxContinues) { FinishRun("moves_limit", "continue_cap"); return; }
                Apply(new SimulationAction(SimulationActionKind.Continue), $"Virtual +{LevelSession.CoinContinueMoves} moves; no coin wallet or purchase API."); return;
            }
            if (_state.Placements >= _options.MaxPlacements) { FinishRun("capped", "placement_cap"); return; }
            if (_run.actions.Count >= _actionCap)
            { FinishRun("capped", "action_cap"); return; }
            uint decisionSeed = LevelSimulationRandom.Derive(_run.policySeed, _run.decisions);
            var decision = _decide(new LevelSimulationObservation(_state), _options.Policies[_nextPolicy], _options.Search, decisionSeed, () => _cancelled);
            _run.decisions++; _run.searchNodes += decision.Nodes; _run.cacheHits += decision.CacheHits; _run.decisionMilliseconds += decision.Milliseconds;
if (decision.BudgetLimited) _run.budgetLimitedDecisions++;
            if (decision.TimedOut) _run.timedOutDecisions++;
            if (decision.Cancelled || _cancelled) { Cancel(); return; }
            if (decision.TimedOut) { FinishRun("search_timeout", "time_guard"); return; }
            if (!decision.HasAction)
            {
                if (LevelSimulationEngine.BoardFull(_state))
                { _state.Outcome = SimulationOutcome.BoardFull; if (!_state.FirstFailure.HasValue) _state.FirstFailure = SimulationOutcome.BoardFull; FinishRun("board_full", "no_legal_move"); }
                else { _run.error = "Bot returned no legal action on a playable board."; FinishRun("simulator_error", "no_bot_action"); _report.status = "error"; }
                return;
}
            Apply(decision.Action, decision.Candidates[0].Reason);
            if (_state.Outcome == SimulationOutcome.Won || _state.Outcome == SimulationOutcome.BoardFull) FinishRun(Outcome(_state.Outcome), "gameplay_resolved");
            else if (_state.Outcome == SimulationOutcome.MovesLimit && string.IsNullOrEmpty(_run.beforeContinueOutcome)) _run.beforeContinueOutcome = "moves_limit";
            else if (_state.Outcome == SimulationOutcome.Playing && _state.Placements >= _options.MaxPlacements) FinishRun("capped", "placement_cap");
        }
        internal static long ActionCap(LevelSimulationDefinition definition, SimulationBatchOptions options)
        {
            long cap = (long)options.MaxPlacements + options.MaxContinues;
            foreach (int n in options.Inventory) cap += n;
            for (int c = 0; c < definition.Columns; c++) for (int r = 0; r < definition.Rows; r++)
                if (definition.StartingAt(c, r)?.Kind == BoardPieceKind.Stadium) cap++;
            bool queuedStadium = definition.NonFallingQueueFallback?.Kind == BoardPieceKind.Stadium;
            foreach (var piece in definition.Ordered) queuedStadium |= piece.Kind == BoardPieceKind.Stadium;
            foreach (var weight in definition.Weighted) queuedStadium |= weight.Weight > 0 && weight.Piece.Kind == BoardPieceKind.Stadium;
            return cap + (queuedStadium ? options.MaxPlacements : 0);
        }
        private void Apply(SimulationAction action, string reason)
        {
            string before = _state.StateHash(); int score = _state.Score;
            if ((action.Kind == SimulationActionKind.Continue && _state.MovesRemaining > int.MaxValue - LevelSession.CoinContinueMoves) ||
                (action.Kind == SimulationActionKind.ExtraTurns && _state.MovesRemaining > int.MaxValue - 3)) throw new InvalidOperationException("Move grant would overflow.");
            try
            {
                if (!LevelSimulationEngine.IsLegal(_state, action)) throw new InvalidOperationException("Rejected bot/continue action.");
                string piece = action.Kind == SimulationActionKind.Place ? _state.Queue[0].Piece.Id :
                    action.Kind == SimulationActionKind.ActivateStadium ? _state.Board[action.Column, action.Row].Piece.Id : null;
                if (!LevelSimulationEngine.Apply(_state, action, false)) throw new InvalidOperationException("Rejected bot/continue action.");
                if (action.Kind == SimulationActionKind.Place) _run.columnPlacements[action.Column]++;
                if (action.IsBoardMove && _definition.MoveLimit > 0)
                {
                    var bank = _banks.Find(b => b.Remaining > 0);
                    if (bank == null) throw new InvalidOperationException("Virtual move-bank ledger drift.");
                    bank.Remaining--; if (bank.Kind == 1) _run.boosterMovesUsed++; if (bank.Kind == 2) _run.continueMovesUsed++;
                }
                if (action.Kind == SimulationActionKind.ExtraTurns && _definition.MoveLimit > 0)
                { _banks.Add(new MoveBank { Kind = 1, Remaining = 3 }); _run.boosterMovesGranted += 3; }
                if (action.Kind == SimulationActionKind.Continue)
                { _banks.Add(new MoveBank { Kind = 2, Remaining = LevelSession.CoinContinueMoves }); _run.continueMovesGranted += LevelSession.CoinContinueMoves; }
                var record = new SimulationActionRecord { kind = (int)action.Kind, column = action.Column, row = action.Row,
                    beforeHash = before, afterHash = _state.StateHash(), reason = reason, pieceId = piece, mergeEvents = _state.LastMerges.Count, scoreGain = _state.Score - score };
                foreach (ulong wave in _state.LastUnlockWaves) record.unlockWaves.Add((long)wave);
                foreach (var merge in _state.LastMerges) { record.absorbed += merge.Absorbed; _run.maximumBatch = Math.Max(_run.maximumBatch, merge.Absorbed); }
                _run.maximumChain = Math.Max(_run.maximumChain, record.mergeEvents); _run.mergeEvents += record.mergeEvents; _run.actions.Add(record); UpdateMetrics();
            }
            catch { _run.traceComplete = false; throw; }
        }
        private void UpdateMetrics()
        {
            int occupied = 0, legal = 0;
            foreach (var cell in _state.Board) if (cell != null) occupied++;
            for (int c = 0; c < _definition.Columns; c++)
            {
                var top = _state.Board[c, _definition.Rows - 1]; var incoming = _state.Queue[0].Piece;
                if (top == null || (top.Piece.Kind == BoardPieceKind.Tower && incoming.Kind == BoardPieceKind.Tower && top.Level == incoming.Level)) legal++;
            }
            _run.peakOccupancy = Math.Max(_run.peakOccupancy, occupied); _run.minimumLegalColumns = Math.Min(_run.minimumLegalColumns, legal);
        }
        private void FinishRun(string outcome, string reason)
        {
            if (_run == null) return;
            if (string.IsNullOrEmpty(_run.beforeContinueOutcome))
                _run.beforeContinueOutcome = _state != null && _state.FirstFailure.HasValue ? Outcome(_state.FirstFailure.Value) : outcome;
            _run.outcome = outcome; _run.finishReason = reason; _run.elapsedMilliseconds = _runWatch?.Elapsed.TotalMilliseconds ?? 0;
            if (_state == null) _run.traceComplete = false;
            else
            {
                _run.finalHash = _state.StateHash(); _run.placements = _state.Placements; _run.score = _state.Score; _run.highestLevel = _state.HighestLevel;
                _run.stadiumActivations = _state.StadiumActivations;
                _run.movesRemaining = _state.MovesRemaining; _run.continues = _state.Continues; _run.notionalCoins = _state.NotionalCoins;
                _run.breakablesRemoved = _state.BreakablesRemoved; _run.fallingRemoved = _state.FallingRemoved;
                _run.inventoryUsed = (int[])_state.UsedInventory.Clone();
                foreach (var goal in _definition.Objectives) if (!LevelSimulationEngine.ObjectiveMet(_state, goal))
                {
                    int target = goal.Target;
                    if (!goal.UseTarget && (goal.Type == LevelObjectiveType.RemoveAllBreakables || goal.Type == LevelObjectiveType.RemoveAllFallingUnbreakables))
                        target = _definition.RequiredIds(goal.Type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable).Count;
                    _run.unfinishedObjectives.Add(goal.Type + ": " + LevelSimulationEngine.ObjectiveCurrent(_state, goal) + " / " + target);
                }
            }
            _report.runs.Add(_run); _run = null; _state = null; _runWatch = null;
            _nextPolicy++; if (_nextPolicy >= _options.Policies.Count) { _nextPolicy = 0; _nextRun++; }
            if (_nextRun >= _options.Runs) _report.status = "completed";
        }
        internal SimulationBatchRecord CaptureReport() => JsonUtility.FromJson<SimulationBatchRecord>(JsonUtility.ToJson(_report));
    }
}
