using System;
using System.Collections.Generic;
using Gameplay;
using UnityEngine;

namespace CityBlocks.LevelSimulation
{
    [Serializable] internal sealed class SimulationPieceRecord
    {
        public string id;
        public int kind, level, durability, stadiumPattern, column = -1, row = -1;
        internal SimulationPiece ToPiece() => new SimulationPiece(id, (BoardPieceKind)kind, level, durability, (StadiumTargetPattern)stadiumPattern);
        internal static SimulationPieceRecord Capture(SimulationPiece p, int c = -1, int r = -1) => new SimulationPieceRecord
            { id = p.Id, kind = (int)p.Kind, level = p.Level, durability = p.Durability, stadiumPattern = (int)p.StadiumPattern, column = c, row = r };
    }
    [Serializable] internal sealed class SimulationWeightRecord { public SimulationPieceRecord piece; public double weight; }
    [Serializable] internal sealed class SimulationGoalRecord { public int type, target; public bool useTarget; }
    [Serializable] internal sealed class SimulationZoneRecord
    {
        public string key;
        public int rgb;
        public SimulationGoalRecord goal;
        public List<Vector2Int> cells;
    }
    [Serializable] internal sealed class SimulationDefinitionRecord
    {
        public int number, columns, rows, moveLimit;
        public int catalogMetadataVersion, campaignPosition;
        public string sourceGuid, fingerprint;
        public List<SimulationPieceRecord> board = new List<SimulationPieceRecord>();
        public List<SimulationPieceRecord> ordered = new List<SimulationPieceRecord>();
        public List<SimulationWeightRecord> weighted = new List<SimulationWeightRecord>();
        public List<SimulationPieceRecord> nonFallingFallback = new List<SimulationPieceRecord>();
        public List<SimulationGoalRecord> objectives = new List<SimulationGoalRecord>();
        public List<SimulationZoneRecord> zones = new List<SimulationZoneRecord>();
    }
    [Serializable] internal sealed class SimulationActionRecord
    {
        public int kind, column, row;
        public string beforeHash, afterHash, reason, pieceId;
        public int mergeEvents, absorbed, scoreGain;
        public List<long> unlockWaves = new List<long>();
internal SimulationAction ToAction() => new SimulationAction((SimulationActionKind)kind, column, row);
    }
    [Serializable] internal sealed class SimulationRunRecord
    {
        public int runIndex;
        public string policy, outcome, beforeContinueOutcome, finishReason, error, initialHash, finalHash;
        public uint environmentSeed, policySeed;
        public bool traceComplete = true;
        public List<long> initialUnlockWaves = new List<long>();
        public int placements, stadiumActivations, decisions, score, highestLevel, movesRemaining, continues, breakablesRemoved, fallingRemoved;
        internal int BoardMoves => placements;
public long notionalCoins;
        public int continueMovesGranted, continueMovesUsed, boosterMovesGranted, boosterMovesUsed;
        public int peakOccupancy, minimumLegalColumns, mergeEvents, maximumChain, maximumBatch;
        public long searchNodes, cacheHits;
        public int budgetLimitedDecisions, timedOutDecisions;
        public double decisionMilliseconds, elapsedMilliseconds;
        public int[] inventoryUsed, columnPlacements;
        public List<string> unfinishedObjectives = new List<string>();
        public List<SimulationActionRecord> actions = new List<SimulationActionRecord>();
    }
    [Serializable] internal sealed class SimulationBatchSettingsRecord
    {
        public int runs, maxPlacements, maxContinues;
        public uint baseSeed;
        public int horizon, nodeBudget, beamWidth, chanceSamples, boosterActionLimit, timeLimitMilliseconds;
        public int[] inventory;
        public string[] policies;
    }
    [Serializable] internal sealed class SimulationBatchRecord
    {
        public int formatVersion = LevelSimulationReplay.FormatVersion;
        public string simulatorVersion, policyVersion, randomVersion, status, note;
        public SimulationDefinitionRecord definition;
        public SimulationBatchSettingsRecord settings;
        public List<SimulationRunRecord> runs = new List<SimulationRunRecord>();
    }
    internal sealed class LevelSimulationReplay
    {
        internal const int FormatVersion = 3;
        private static SimulationGoalRecord CaptureGoal(SimulationObjective g) => new SimulationGoalRecord { type = (int)g.Type, target = g.Target, useTarget = g.UseTarget };
        private static SimulationObjective RestoreGoal(SimulationGoalRecord g) => new SimulationObjective((LevelObjectiveType)g.type, g.target, g.useTarget);
        private static void CheckWaves(List<long> recorded, List<ulong> actual)
        {
            if (recorded == null || recorded.Count != actual.Count) throw new ArgumentException("Captured zone unlock wave count does not match replay.");
            for (int i = 0; i < actual.Count; i++)
                if (recorded[i] < 0 || (ulong)recorded[i] != actual[i]) throw new ArgumentException("Captured zone unlock wave does not match replay.");
        }
        private static ulong ValidateWaves(List<long> waves, ulong open, ulong allowed)
        {
            if (waves == null) throw new ArgumentException("Missing zone unlock waves.");
            foreach (long raw in waves)
            {
                ulong wave = unchecked((ulong)raw);
                if (wave == 0 || (wave & ~allowed) != 0 || (wave & open) != 0) throw new ArgumentException("Invalid or repeated zone unlock in captured trace.");
                open |= wave;
            }
            return open;
        }
        internal static SimulationDefinitionRecord CaptureDefinition(LevelSimulationDefinition d)
        {
            var record = new SimulationDefinitionRecord { number = d.LevelNumber, columns = d.Columns, rows = d.Rows,
                moveLimit = d.MoveLimit, sourceGuid = d.SourceGuid, fingerprint = d.Fingerprint,
                catalogMetadataVersion = 1, campaignPosition = d.CampaignPosition };
            for (int c = 0; c < d.Columns; c++) for (int r = 0; r < d.Rows; r++)
                if (d.StartingAt(c, r) != null) record.board.Add(SimulationPieceRecord.Capture(d.StartingAt(c, r), c, r));
            foreach (var p in d.Ordered) record.ordered.Add(SimulationPieceRecord.Capture(p));
            foreach (var w in d.Weighted) record.weighted.Add(new SimulationWeightRecord { piece = SimulationPieceRecord.Capture(w.Piece), weight = w.Weight });
            if (d.NonFallingQueueFallback != null) record.nonFallingFallback.Add(SimulationPieceRecord.Capture(d.NonFallingQueueFallback));
            foreach (var g in d.Objectives) record.objectives.Add(CaptureGoal(g));
            foreach (var z in d.Zones) record.zones.Add(new SimulationZoneRecord { key = z.Key, rgb = z.Rgb, goal = CaptureGoal(z.Goal), cells = new List<Vector2Int>(z.Cells) });
            return record;
        }
        internal static LevelSimulationDefinition RestoreDefinition(SimulationDefinitionRecord record)
        {
            if (record == null || record.columns < 3 || record.columns > 7 || record.rows < 3 || record.rows > 7 || record.board == null ||
                record.ordered == null || record.weighted == null || record.objectives == null || string.IsNullOrEmpty(record.fingerprint))
                throw new ArgumentException("Incomplete/unsupported captured level definition.");
            var board = new SimulationPiece[record.columns, record.rows];
            foreach (var p in record.board)
            {
                if (p == null || p.column < 0 || p.column >= record.columns || p.row < 0 || p.row >= record.rows || board[p.column, p.row] != null)
                    throw new ArgumentException("Invalid/duplicate captured board coordinate.");
                board[p.column, p.row] = p.ToPiece();
            }
            var ordered = new List<SimulationPiece>(); foreach (var p in record.ordered)
            { if (p == null) throw new ArgumentException("Missing captured queue piece."); ordered.Add(p.ToPiece()); }
            var weighted = new List<SimulationWeight>(); foreach (var w in record.weighted)
            { if (w?.piece == null) throw new ArgumentException("Missing captured weighted source."); weighted.Add(new SimulationWeight(w.piece.ToPiece(), w.weight)); }
            var goals = new List<SimulationObjective>(); foreach (var g in record.objectives)
            { if (g == null) throw new ArgumentException("Missing captured objective."); goals.Add(new SimulationObjective((LevelObjectiveType)g.type, g.target, g.useTarget)); }
            if (record.catalogMetadataVersion < 0 || record.catalogMetadataVersion > 1 || record.campaignPosition < 0 ||
                (record.catalogMetadataVersion == 0 && record.campaignPosition != 0))
                throw new ArgumentException("Unsupported captured catalog metadata.");
            var fallback = record.nonFallingFallback;
            if (fallback != null && (fallback.Count > 1 || (fallback.Count == 1 && fallback[0] == null)))
                throw new ArgumentException("Invalid captured queue fallback.");
            var zones = new List<SimulationZone>();
            if (record.zones != null) foreach (var z in record.zones)
            {
                if (z?.goal == null || z.cells == null) throw new ArgumentException("Incomplete captured zone.");
                zones.Add(new SimulationZone(z.key, z.rgb, RestoreGoal(z.goal), z.cells));
            }
            var d = new LevelSimulationDefinition(record.number, record.moveLimit, board, ordered, weighted, goals, record.sourceGuid,
                record.catalogMetadataVersion == 1 ? record.campaignPosition : 0,
                fallback?.Count == 1 ? fallback[0].ToPiece() : null, zones);
            if (d.Fingerprint != record.fingerprint) throw new ArgumentException("Captured level fingerprint does not match its data.");
            return d;
        }
        internal static void ValidateBatch(SimulationBatchRecord batch)
        {
            if (batch == null || batch.formatVersion != FormatVersion || batch.simulatorVersion != LevelSimulationEngine.Version ||
                batch.randomVersion != LevelSimulationRandom.Version || batch.policyVersion != LevelSearchBot.Version + "/" + LevelBotPolicy.Version)
                throw new ArgumentException("Unsupported simulation/replay version.");
            if (batch.settings == null || batch.runs == null || batch.settings.inventory == null || batch.settings.inventory.Length != 4)
                throw new ArgumentException("Incomplete batch settings/run records.");
            if (batch.settings.policies == null || batch.settings.policies.Length == 0) throw new ArgumentException("Missing captured policy list.");
            var modes = new List<BotPolicyMode>();
            foreach (string name in batch.settings.policies)
            { if (!Enum.TryParse(name, false, out BotPolicyMode mode)) throw new ArgumentException("Unsupported captured policy."); modes.Add(mode); }
            var s = batch.settings;
            var options = new SimulationBatchOptions(s.runs, s.baseSeed, modes, s.inventory, s.maxPlacements, s.maxContinues,
                new BotSearchSettings(s.horizon, s.nodeBudget, s.beamWidth, s.chanceSamples, s.boosterActionLimit, s.timeLimitMilliseconds));
            if (Array.IndexOf(new[] { "ready", "running", "completed", "cancelled", "error" }, batch.status) < 0 || batch.runs.Count > options.Runs * options.Policies.Count ||
                (batch.status == "completed" && batch.runs.Count != options.Runs * options.Policies.Count))
                throw new ArgumentException("Invalid captured batch status/count.");
var definition = RestoreDefinition(batch.definition);
long actionCap = LevelSimulationBatchRunner.ActionCap(definition, options);
var unique = new HashSet<string>();
foreach (var row in batch.runs)
{
    if (row == null || row.runIndex < 0 || row.runIndex >= s.runs || Array.IndexOf(s.policies, row.policy) < 0 ||
        !unique.Add(row.runIndex + ":" + row.policy) || row.actions == null || row.actions.Count > actionCap ||
        row.placements < 0 || row.placements > s.maxPlacements || row.stadiumActivations < 0 ||
        row.stadiumActivations > row.placements + definition.Columns * definition.Rows ||
        row.continues < 0 || row.continues > s.maxContinues || row.score < 0 || row.highestLevel < 0 || row.notionalCoins < 0 ||
                    row.environmentSeed != LevelSimulationRandom.Derive(s.baseSeed, row.runIndex) || row.policySeed != LevelSimulationRandom.Derive(s.baseSeed ^ 0xa511e9b3u, row.runIndex))
                    throw new ArgumentException("Invalid captured run identity/seed/counters.");
                string[] outcomes = { "won", "moves_limit", "board_full", "capped", "cancelled", "simulator_error", "search_timeout", "invalid_definition" };
                if (Array.IndexOf(outcomes, row.outcome) < 0 || Array.IndexOf(outcomes, row.beforeContinueOutcome) < 0 || row.unfinishedObjectives == null ||
                    (row.continues > 0 && row.beforeContinueOutcome != "moves_limit") ||
                    (row.beforeContinueOutcome == "won" && (row.outcome != "won" || row.continues != 0)))
                    throw new ArgumentException("Invalid captured run outcome/objective diagnostics.");
if (row.inventoryUsed == null || row.inventoryUsed.Length != 4 || row.columnPlacements == null || row.columnPlacements.Length != batch.definition.columns)
                    throw new ArgumentException("Missing captured inventory/heatmap.");
                for (int i = 0; i < 4; i++) if (row.inventoryUsed[i] < 0 || row.inventoryUsed[i] > s.inventory[i]) throw new ArgumentException("Invalid captured inventory usage.");
                ulong allowedZones = (1UL << definition.Zones.Count) - 1;
                ulong openZones = ValidateWaves(row.initialUnlockWaves, 0, allowedZones);
                int placements = 0, activations = 0, continues = 0;
                foreach (var a in row.actions)
                {
                    if (a == null || !Enum.IsDefined(typeof(SimulationActionKind), a.kind) || a.column < 0 || a.column >= batch.definition.columns || a.row < 0 || a.row >= batch.definition.rows ||
                        string.IsNullOrEmpty(a.beforeHash) || string.IsNullOrEmpty(a.afterHash) || a.scoreGain < 0 || a.mergeEvents < 0 || a.absorbed < 0 ||
                        (a.ToAction().IsBoardAction && string.IsNullOrEmpty(a.pieceId)))
                        throw new ArgumentException("Invalid captured action/trace hash.");
                    openZones = ValidateWaves(a.unlockWaves, openZones, allowedZones);
                    if (a.kind == (int)SimulationActionKind.Place) placements++;
                    if (a.kind == (int)SimulationActionKind.ActivateStadium) activations++;
                    if (a.kind == (int)SimulationActionKind.Continue) continues++;
                }
                if (row.traceComplete && (string.IsNullOrEmpty(row.initialHash) || string.IsNullOrEmpty(row.finalHash) || placements != row.placements ||
                    activations != row.stadiumActivations || continues != row.continues))
                    throw new ArgumentException("Incomplete captured action accounting.");
                if (row.movesRemaining < 0 || row.decisions < 0 || row.searchNodes < 0 || row.cacheHits < 0 || row.budgetLimitedDecisions < 0 || row.budgetLimitedDecisions > row.decisions ||
                    row.timedOutDecisions < 0 || row.timedOutDecisions > row.decisions || row.peakOccupancy < 0 || row.peakOccupancy > batch.definition.columns * batch.definition.rows ||
                    row.minimumLegalColumns < 0 || row.minimumLegalColumns > batch.definition.columns || row.continueMovesUsed < 0 || row.boosterMovesUsed < 0 ||
                    row.continueMovesGranted < row.continueMovesUsed || row.boosterMovesGranted < row.boosterMovesUsed || double.IsNaN(row.decisionMilliseconds) || double.IsInfinity(row.decisionMilliseconds) ||
                    double.IsNaN(row.elapsedMilliseconds) || double.IsInfinity(row.elapsedMilliseconds) || row.decisionMilliseconds < 0 || row.elapsedMilliseconds < 0)
                    throw new ArgumentException("Invalid captured resource/timing/occupancy metrics.");
                int columns = 0; foreach (int n in row.columnPlacements) { if (n < 0) throw new ArgumentException("Invalid placement heatmap."); columns = checked(columns + n); }
                long coins = row.continues == 0 ? 0 : row.continues == 1 ? 500 : 1500L + (row.continues - 2L) * 1500;
                if (row.traceComplete && (columns != row.placements || row.notionalCoins != coins || row.continueMovesGranted != row.continues * LevelSession.CoinContinueMoves ||
                    row.boosterMovesGranted != (batch.definition.moveLimit > 0 ? row.inventoryUsed[3] * 3 : 0) ||
                    (definition.MoveLimit > 0 && (long)definition.MoveLimit + row.continueMovesGranted + row.boosterMovesGranted - row.BoardMoves != row.movesRemaining)))
                    throw new ArgumentException("Captured resource/heatmap totals do not match the complete trace.");
            }
        }
internal static string ToJson(SimulationBatchRecord batch) { ValidateBatch(batch); return JsonUtility.ToJson(batch, true); }
        internal static SimulationBatchRecord FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("Empty replay JSON.");
            var batch = JsonUtility.FromJson<SimulationBatchRecord>(json); ValidateBatch(batch); return batch;
        }
        private readonly SimulationBatchRecord _batch;
        private readonly SimulationRunRecord _run;
        private readonly LevelSimulationDefinition _definition;
        private LevelSimulationState _state;
        internal int ActionIndex { get; private set; }
        internal int ActionCount => _run.actions.Count;
        internal LevelSimulationState StateSnapshot => _state.Clone();
        internal bool SourceChanged(LevelSimulationDefinition current) => current == null || current.Fingerprint != _definition.Fingerprint || current.SourceGuid != _definition.SourceGuid;
        internal LevelSimulationReplay(SimulationBatchRecord batch, int runIndex)
        {
            ValidateBatch(batch);
            if (runIndex < 0 || runIndex >= batch.runs.Count) throw new ArgumentOutOfRangeException(nameof(runIndex));
            _batch = batch; _run = batch.runs[runIndex]; _definition = RestoreDefinition(batch.definition);
            if (_run == null || _run.actions == null || !_run.traceComplete) throw new ArgumentException("Run trace is incomplete; no verified replay is available.");
            Rewind();
        }
        internal void Rewind()
        {
            _state = LevelSimulationEngine.Create(_definition, _run.environmentSeed, _batch.settings.inventory);
            ActionIndex = 0;
            CheckWaves(_run.initialUnlockWaves, _state.LastUnlockWaves);
            if (_state.StateHash() != _run.initialHash) throw new ArgumentException("Initial replay state does not match its captured seed/settings.");
            if (ActionCount == 0) ValidateFinal();
        }
        internal bool Step()
        {
            if (ActionIndex >= ActionCount) return false;
            var record = _run.actions[ActionIndex];
            if (record == null || !Enum.IsDefined(typeof(SimulationActionKind), record.kind) || _state.StateHash() != record.beforeHash)
                throw new ArgumentException("Invalid action or pre-action hash at replay step " + ActionIndex);
            var action = record.ToAction();
            if (!LevelSimulationEngine.IsLegal(_state, action)) throw new ArgumentException("Illegal captured action at replay step " + ActionIndex);
            string sourceId = action.Kind == SimulationActionKind.Place ? _state.Queue[0].Piece.Id :
                action.Kind == SimulationActionKind.ActivateStadium ? _state.Board[action.Column, action.Row].Piece.Id : null;
            if (action.IsBoardAction && record.pieceId != sourceId)
                throw new ArgumentException("Captured board action piece identity mismatch at replay step " + ActionIndex);
            var next = _state.Clone();
            LevelSimulationEngine.Apply(next, action, false);
            CheckWaves(record.unlockWaves, next.LastUnlockWaves);
            int absorbed = 0; foreach (var merge in next.LastMerges) absorbed += merge.Absorbed;
            if (next.StateHash() != record.afterHash || next.Score - _state.Score != record.scoreGain || next.LastMerges.Count != record.mergeEvents || absorbed != record.absorbed)
                throw new ArgumentException("Post-action state/merge diagnostic mismatch at replay step " + ActionIndex);
            _state = next; ActionIndex++; if (ActionIndex == ActionCount) ValidateFinal(); return true;
}
        internal void Seek(int actionIndex)
        {
            if (actionIndex < 0 || actionIndex > ActionCount) throw new ArgumentOutOfRangeException(nameof(actionIndex));
            Rewind(); while (ActionIndex < actionIndex) Step();
        }
        private void ValidateFinal()
        {
            // Initial full boards can have no placement, so the runner records the legal-move failure explicitly.
            if (_run.outcome == "board_full" && _state.Outcome == SimulationOutcome.Playing && LevelSimulationEngine.BoardFull(_state))
            { _state.Outcome = SimulationOutcome.BoardFull; if (!_state.FirstFailure.HasValue) _state.FirstFailure = SimulationOutcome.BoardFull; }
            if (_state.StateHash() != _run.finalHash || _state.Placements != _run.placements || _state.StadiumActivations != _run.stadiumActivations || _state.Score != _run.score ||
                _state.HighestLevel != _run.highestLevel || _state.Continues != _run.continues || _state.NotionalCoins != _run.notionalCoins || _state.MovesRemaining != _run.movesRemaining ||
                _state.BreakablesRemoved != _run.breakablesRemoved || _state.FallingRemoved != _run.fallingRemoved)
                throw new ArgumentException("Final replay state/summary mismatch.");
            if ((_run.outcome == "won" && _state.Outcome != SimulationOutcome.Won) || (_run.outcome == "moves_limit" && _state.Outcome != SimulationOutcome.MovesLimit) ||
                (_run.outcome == "board_full" && _state.Outcome != SimulationOutcome.BoardFull) || (_run.outcome == "capped" && _state.Outcome == SimulationOutcome.Won))
                throw new ArgumentException("Recorded outcome does not match replayed gameplay.");
            if (_state.FirstFailure.HasValue && _run.beforeContinueOutcome != (_state.FirstFailure.Value == SimulationOutcome.MovesLimit ? "moves_limit" : "board_full"))
                throw new ArgumentException("Recorded first failure does not match replayed gameplay.");
            for (int i = 0; i < 4; i++) if (_state.UsedInventory[i] != _run.inventoryUsed[i]) throw new ArgumentException("Recorded inventory usage does not match replay.");
}
    }
}
