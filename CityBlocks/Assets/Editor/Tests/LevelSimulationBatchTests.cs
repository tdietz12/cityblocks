using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Gameplay;
using UnityEngine;
using CityBlocks.LevelSimulation;

namespace CityBlocks.EditorTests
{
    public static class LevelSimulationBatchTests
    {
        public static int Assertions { get; private set; }
        public static string CurrentCase { get; private set; }
        private static SimulationPiece T(int level) => LevelSimulationEngineTests.Tower(level);
        private static void Check(bool value, string label)
        { Assertions++; if (!value) throw new InvalidOperationException(CurrentCase + ": " + label); }
        private static void Reject(Action action, string label)
        {
            bool rejected = false; try { action(); } catch (ArgumentException) { rejected = true; } catch (InvalidOperationException) { rejected = true; }
            Check(rejected, label);
        }
        private static LevelSimulationDefinition Definition(int moves = 5, SimulationPiece[,] board = null, SimulationPiece[] queue = null, SimulationObjective[] goals = null, SimulationWeight[] weights = null)
            => LevelSimulationEngineTests.Make(board ?? new SimulationPiece[3, 3], moves, queue,
                goals ?? new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 1) }, weights);
        private static LevelSimulationDefinition FallingOnly(int moves)
        {
            var falling = LevelSimulationEngineTests.Falling;
            return new LevelSimulationDefinition(0, moves, new SimulationPiece[7, 7], new[] { falling, falling, falling },
                new[] { new SimulationWeight(falling, 1) }, new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, int.MaxValue) },
                nonFallingQueueFallback: T(1));
        }
        private static SimulationBatchOptions Options(int runs = 4, int cap = 20, int continues = 3, BotPolicyMode[] policies = null, int[] inventory = null)
            => new SimulationBatchOptions(runs, 42, policies ?? new[] { BotPolicyMode.None }, inventory ?? new int[4], cap, continues, new BotSearchSettings(1, 16, 3, 1));
        private static SimulationBatchRecord Complete(LevelSimulationDefinition d, SimulationBatchOptions options)
        {
            var runner = new LevelSimulationBatchRunner(d, options); runner.Start(); int steps = 0;
            while (!runner.Finished) { runner.Step(50); if (++steps > 100000) throw new InvalidOperationException("Synthetic batch did not terminate."); }
            Check(runner.Report.status == "completed" && runner.CompletedRuns == runner.RequestedRuns, "complete requested synthetic runs");
            return runner.CaptureReport();
        }
        public static string Run()
        {
            Assertions = 0; var watch = Stopwatch.StartNew(); var notes = new List<string>();
            CurrentCase = "statistics"; Statistics();
            CurrentCase = "explicit start"; var idle = new LevelSimulationBatchRunner(Definition(), Options());
            Check(idle.Report.status == "ready" && idle.CompletedRuns == 0, "construction does not run anything");
            Reject(() => idle.Step(), "explicit start required"); idle.Cancel(); Check(idle.Finished && idle.Report.runs.Count == 0, "cancel before start creates no invented attempts");
            foreach (int count in new[] { 100, 1000 })
            {
                CurrentCase = "synthetic " + count + " runs"; var probe = Stopwatch.StartNew();
                var batch = Complete(Definition(), Options(count)); var summary = LevelSimulationReport.Summarize(batch, "None");
                Check(summary.BeforeContinues.Wins == count && summary.EventualCompletion.Value == 1 && summary.AllWinningMoves.Mean == 1, "known all-win/one-placement cohort");
                Check(summary.DuplicateTraces == count - 1, "deterministic duplicates labelled");
                var seeds = new HashSet<uint>();
                foreach (var row in batch.runs)
                {
                    Check(seeds.Add(row.environmentSeed), "independent environment seeds");
                    Check(row.outcome == "won" && row.beforeContinueOutcome == "won" && row.placements == 1 && row.continues == 0 && row.notionalCoins == 0, "uncontinued win summary");
                }
                var restored = LevelSimulationReplay.FromJson(LevelSimulationReplay.ToJson(batch));
                var replay = new LevelSimulationReplay(restored, count - 1); replay.Seek(replay.ActionCount);
                Check(replay.StateSnapshot.StateHash() == restored.runs[count - 1].finalHash, "portable last-run replay");
                notes.Add(count + " synthetic one-placement runs: " + probe.Elapsed.TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture) + " ms");
            }
            CurrentCase = "paired policies"; PairedPolicies();
            CurrentCase = "continues and caps"; ContinuesAndCaps();
            CurrentCase = "error/cancel"; ErrorAndCancel();
            CurrentCase = "replay/export"; ReplayAndExport();
            CurrentCase = "Stadium timing and replay"; StadiumBatches();
            CurrentCase = "Parking Structure replay"; ParkingStructureReplay();
            return "PASS: " + Assertions + " synthetic batch/statistics/replay assertions in " + watch.Elapsed.TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture) + " ms\n" + string.Join("\n", notes) + "\nNo published levels, player files or live services used.";
        }
        private static void ParkingStructureReplay()
        {
            var rowStadium = LevelSimulationEngineTests.Stadium(StadiumTargetPattern.Row);
            var structure = new SimulationPiece("parking-structure-3", BoardPieceKind.ParkingStructure, durability: 3);
            var board = new SimulationPiece[4, 3];
            board[0, 0] = rowStadium; board[1, 0] = rowStadium; board[3, 0] = structure;
            var goal = new[] { new SimulationObjective(LevelObjectiveType.RemoveAllBreakables, 0) };
            var d = Definition(2, board, new[] { rowStadium, T(9), T(9) }, goal);
            var search = new BotSearchSettings(3, 1000, 4, 1);
            var options = new SimulationBatchOptions(1, 42, new[] { BotPolicyMode.None }, new int[4], 2, 0, search);
            var json = LevelSimulationReplay.ToJson(Complete(d, options));
            var batch = LevelSimulationReplay.FromJson(json);
            var run = batch.runs[0];
            Check(run.outcome == "won" && run.placements == 1 && run.stadiumActivations == 3 && run.movesRemaining == 1 &&
                run.score == 50 && run.breakablesRemoved == 1, "multihit win consumes exactly one move and counts one removal");
            var replay = new LevelSimulationReplay(batch, 0);
            int taps = 0;
            Check(replay.StateSnapshot.Board[3, 0]?.Durability == 3, "capture restores authored structure durability");
            for (int i = 0; i < run.actions.Count; i++)
            {
                if (run.actions[i].ToAction().Kind == SimulationActionKind.ActivateStadium) taps++;
                replay.Seek(i + 1);
                var state = replay.StateSnapshot;
                Check(taps < 3 ? state.Board[3, 0]?.Durability == 3 - taps && state.Score == 0 && state.BreakablesRemoved == 0 :
                    state.Board[3, 0] == null && state.Score == 50 && state.BreakablesRemoved == 1, "replay applies each hit at the recorded step");
            }
            Check(replay.StateSnapshot.StateHash() == run.finalHash, "multihit final replay hash agrees");
            batch.policyVersion = "visible-expectimax-v2-stadium/" + LevelBotPolicy.Version;
            Reject(() => LevelSimulationReplay.ValidateBatch(batch), "incompatible prior policy archives are not reinterpreted");
        }
        private static void StadiumBatches()
        {
            var column = LevelSimulationEngineTests.Stadium(StadiumTargetPattern.Column);
            var board = new SimulationPiece[3, 3];
            board[0, 0] = column; board[1, 0] = T(4);
            var goal = new[] { new SimulationObjective(LevelObjectiveType.ReachScore, 50) };
            var d = Definition(2, board, new[] { T(3), T(9), T(9) }, goal);
            var search = new BotSearchSettings(2, 200, 3, 1);
            var s = LevelSimulationEngine.Create(d, 17);
            var observation = new LevelSimulationObservation(s);
            foreach (BotPolicyMode policy in Enum.GetValues(typeof(BotPolicyMode)))
            {
                var decision = LevelSearchBot.Choose(observation, policy, search);
                Check(decision.Action.Kind == SimulationActionKind.Place && decision.Action.Column == 0 && decision.Candidates[0].Value.Wins == 1,
                    "all policies set up the winning blast before tapping");
            }
            var batch = Complete(d, new SimulationBatchOptions(4, 42, new[] { BotPolicyMode.None }, new int[4], 3, 0, search));
            var summary = LevelSimulationReport.Summarize(batch, "None");
            Check(summary.BeforeContinues.Wins == 4 && summary.AllWinningMoves.Mean == 1, "winning move count excludes the Stadium tap");
            var json = LevelSimulationReplay.ToJson(batch);
            batch = LevelSimulationReplay.FromJson(json);
            var run = batch.runs[0];
            Check(run.placements == 1 && run.stadiumActivations == 1 && run.columnPlacements[0] == 1 && run.BoardMoves == 1 && run.movesRemaining == 1,
                "tap is tracked separately and does not spend a move");
            Check(run.actions[1].ToAction().Kind == SimulationActionKind.ActivateStadium && run.actions[1].pieceId == column.Id, "tap records actual Stadium and coordinates");
            var replay = new LevelSimulationReplay(batch, 0); replay.Seek(replay.ActionCount);
            Check(replay.StateSnapshot.StateHash() == run.finalHash && replay.StateSnapshot.Score == 50, "portable replay resolves the same blast and cascade");
            run.actions[1].row = 1;
            Reject(() => new LevelSimulationReplay(batch, 0).Seek(2), "reject invalid Stadium tap target");
            run.actions[1].row = 0;
            run.actions[1].pieceId = "wrong Stadium";
            Reject(() => new LevelSimulationReplay(batch, 0).Seek(2), "reject invalid Stadium source identity");
            batch = LevelSimulationReplay.FromJson(json);
            batch.runs[0].stadiumActivations = 0;
            Reject(() => LevelSimulationReplay.ValidateBatch(batch), "reject incorrect Stadium activation count");
            batch = LevelSimulationReplay.FromJson(json);
            batch.definition.board[0].stadiumPattern = (int)StadiumTargetPattern.Row;
            Reject(() => LevelSimulationReplay.ValidateBatch(batch), "reject changed Stadium footprint fingerprint");

            board = new SimulationPiece[3, 3];
            var rowStadium = LevelSimulationEngineTests.Stadium(StadiumTargetPattern.Row);
            board[0, 0] = column; board[1, 0] = rowStadium; board[2, 0] = LevelSimulationEngineTests.Breakable(1);
            s = LevelSimulationEngine.Create(Definition(1, board, goals: goal), 17);
            var immediateSearch = new BotSearchSettings(1, 200, 3, 1);
            Check(LevelSearchBot.Choose(new LevelSimulationObservation(s), settings: immediateSearch).Action.ToString() ==
                new SimulationAction(SimulationActionKind.ActivateStadium, 1, 0).ToString(), "choose the only immediately winning Stadium at a one-action horizon");

            board = new SimulationPiece[3, 3]; board[2, 0] = LevelSimulationEngineTests.Breakable(1);
            d = Definition(2, board, new[] { rowStadium, T(9), T(9) }, goal);
            batch = Complete(d, new SimulationBatchOptions(1, 42, new[] { BotPolicyMode.None }, new int[4], 3, 0, search));
            Check(batch.runs[0].outcome == "won" && batch.runs[0].placements == 1 && batch.runs[0].stadiumActivations == 1,
                "bot can place a queued Stadium then tap it to win");
            d = Definition(1, board, new[] { rowStadium, T(9), T(9) }, goal);
            batch = Complete(d, new SimulationBatchOptions(1, 42, new[] { BotPolicyMode.None }, new int[4], 3, 1, search));
            run = batch.runs[0];
            Check(run.outcome == "won" && run.beforeContinueOutcome == "moves_limit" && run.continueMovesGranted == 10 &&
                run.continueMovesUsed == 0 && run.stadiumActivations == 1 && run.movesRemaining == 10,
                "a Stadium tap leaves the virtual continue move bank intact");
            Check(LevelSimulationReport.RunsCsv(batch).Contains("stadium_activations,board_moves"), "CSV reports taps and total moves separately");
            replay = new LevelSimulationReplay(LevelSimulationReplay.FromJson(LevelSimulationReplay.ToJson(batch)), 0);
            replay.Seek(replay.ActionCount);
            Check(replay.StateSnapshot.BoardMoves == 1 && replay.StateSnapshot.MovesRemaining == 10, "continued Stadium win replays exactly");
        }
        private static void Statistics()
        {
            var zero = LevelSimulationReport.Wilson(0, 100); var all = LevelSimulationReport.Wilson(100, 100); var half = LevelSimulationReport.Wilson(50, 100);
            Check(zero.Value == 0 && zero.Lower == 0 && zero.Upper > 0.0369 && zero.Upper < 0.0371, "Wilson zero endpoint: value=" + zero.Value.ToString("R", CultureInfo.InvariantCulture) + " lower=" + zero.Lower.ToString("R", CultureInfo.InvariantCulture) + " upper=" + zero.Upper.ToString("R", CultureInfo.InvariantCulture));
            Check(all.Value == 1 && all.Upper > 0.999999999 && all.Lower > 0.9629 && all.Lower < 0.9631, "Wilson all-win endpoint");
Check(half.Value == 0.5 && half.Lower > 0.403 && half.Lower < 0.405 && half.Upper > 0.595 && half.Upper < 0.597, "Wilson known half cohort");
            Check(!LevelSimulationReport.Wilson(0, 0).HasSamples, "zero eligible trials is N/A");
            Reject(() => LevelSimulationReport.Wilson(2, 1), "reject invalid counts");
            var moves = LevelSimulationReport.Distribution(new[] { 4, 1, 2, 3 });
            Check(moves.Count == 4 && moves.Mean == 2.5 && moves.Median == 2.5 && moves.P90 == 4 && moves.Minimum == 1 && moves.Maximum == 4, "known mean/median/P90");
            Check(LevelSimulationReport.Distribution(Array.Empty<int>()).Count == 0, "no winners has zero samples, not mean zero evidence");
            var batch = new LevelSimulationBatchRunner(Definition(), Options(100)).CaptureReport();
            batch.runs.Add(Fake("won", "won", 2)); batch.runs.Add(Fake("won", "moves_limit", 8, 1, 500));
            batch.runs.Add(Fake("board_full", "board_full", 5)); batch.runs.Add(Fake("capped", "capped", 10, 2, 1500));
            batch.runs.Add(Fake("simulator_error", "simulator_error", 0)); batch.runs.Add(Fake("cancelled", "cancelled", 1));
            var summary = LevelSimulationReport.Summarize(batch, "None");
            Check(summary.Requested == 100 && summary.Recorded == 6 && summary.Eligible == 4 && summary.BeforeContinues.Samples == 4, "requested/recorded/eligible distinct");
            Check(summary.BeforeContinues.Value == 0.25 && summary.EventualCompletion.Value == 0.5, "before-continue and eventual rates distinct");
            Check(summary.Capped == 1 && summary.Errors == 1 && summary.Cancelled == 1 && summary.BoardFull == 1, "caps/errors/cancellation not gameplay losses");
            Check(summary.AllWinningMoves.Count == 2 && summary.AllWinningMoves.Mean == 5 && summary.AllWinningMoves.P90 == 8 && summary.BeforeContinueMoves.Mean == 2, "success-only move cohorts");
            Check(summary.MeanContinues == 0.75 && summary.MeanContinuesAmongWinners == 0.5 && summary.NotionalCoins == 2000, "virtual continuation metrics");
            Check(summary.ContinueHistogram[0] == 2 && summary.ContinueHistogram[1] == 1 && summary.ContinueHistogram[2] == 1, "continue histogram");
            batch.runs.Clear(); batch.runs.Add(Fake("board_full", "board_full", 3));
            Check(LevelSimulationReport.SummaryCsv(batch).Contains("N/A") && LevelSimulationReport.Summarize(batch, "None").AllWinningMoves.Count == 0, "all-loss success means N/A");
        }
        private static SimulationRunRecord Fake(string final, string first, int moves, int continues = 0, long coins = 0)
            => new SimulationRunRecord { policy = "None", outcome = final, beforeContinueOutcome = first, placements = moves, continues = continues,
                notionalCoins = coins, inventoryUsed = new int[4], columnPlacements = new int[3], traceComplete = false };
private static void PairedPolicies()
{
    var modes = new[] { BotPolicyMode.None, BotPolicyMode.Emergency, BotPolicyMode.SearchSelected };
    var batch = Complete(Definition(), Options(4, policies: modes, inventory: new[] { 1, 1, 1, 1 }));
    Check(batch.runs.Count == 12, "runs counted per policy");
    for (int i = 0; i < 4; i++)
    {
        var first = batch.runs[i * 3];
        for (int p = 0; p < 3; p++)
        {
            var row = batch.runs[i * 3 + p];
            Check(row.runIndex == i && row.policy == modes[p].ToString(), "stable paired ordering");
            Check(row.environmentSeed == first.environmentSeed && row.policySeed == first.policySeed && row.initialHash == first.initialHash, "shared environment/policy domains across policies");
            Check(row.environmentSeed != row.policySeed && row.continues == 0 && row.inventoryUsed[0] + row.inventoryUsed[1] + row.inventoryUsed[2] + row.inventoryUsed[3] == 0, "independent RNG domains and preserved inventory");
        }
    }
    var runner = new LevelSimulationBatchRunner(Definition(), Options(1)); runner.Start(); while (!runner.Finished) runner.Step();
    runner.Cancel(); Check(runner.Report.status == "completed", "late cancel cannot rewrite completed result");
    var mixed = Definition(queue: new[] { T(1), LevelSimulationEngineTests.Falling, T(9) },
        goals: new[] { new SimulationObjective(LevelObjectiveType.RemoveAllFallingUnbreakables, 0) });
    var mixedBatch = Complete(mixed, Options(2));
    foreach (var row in mixedBatch.runs) Check(row.outcome == "won" && row.fallingRemoved == 1 && row.placements == 2, "finite ordered falling objective");
    var replay = new LevelSimulationReplay(mixedBatch, 0); replay.Seek(replay.ActionCount);
    Check(replay.StateSnapshot.FallingRemoved == 1, "heterogeneous queue and removal replay");
}
private static void ContinuesAndCaps()
{
    var d = Definition(1, queue: new[] { T(1), T(1), T(9) }, goals: new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 2) });
    var batch = Complete(d, Options(4)); var summary = LevelSimulationReport.Summarize(batch, "None");
    Check(summary.BeforeContinues.Value == 0 && summary.EventualCompletion.Value == 1 && summary.AllWinningMoves.Mean == 2 && summary.MeanContinues == 1, "continued wins do not overwrite original losses");
    foreach (var row in batch.runs)
        Check(row.beforeContinueOutcome == "moves_limit" && row.outcome == "won" && row.continues == 1 && row.notionalCoins == 500 && row.continueMovesGranted == 10 && row.continueMovesUsed == 1, "same-board +10 grant and actual used moves");
    var replay = new LevelSimulationReplay(batch, 0); replay.Seek(1); var before = replay.StateSnapshot;
    replay.Step(); var after = replay.StateSnapshot;
    Check(before.Placements == after.Placements && before.Score == after.Score && before.QueueCursor == after.QueueCursor && before.EnvironmentRandom.State == after.EnvironmentRandom.State && before.Board[0, 0].Level == after.Board[0, 0].Level, "continue leaves board and queue stream unchanged");
    replay.Seek(replay.ActionCount); Check(replay.StateSnapshot.Outcome == SimulationOutcome.Won, "continued path replay");
    var support = new SimulationPiece[3, 3]; support[1, 0] = T(2);
    var boosterDefinition = Definition(1, support, new[] { T(1), T(1), T(9) }, new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 3) });
    var boosted = Complete(boosterDefinition, Options(2, policies: new[] { BotPolicyMode.Emergency }, inventory: new[] { 0, 0, 0, 1 }));
    foreach (var row in boosted.runs) Check(row.outcome == "won" && row.beforeContinueOutcome == "won" && row.placements == 2 && row.continues == 0 &&
        row.notionalCoins == 0 && row.boosterMovesGranted == 3 && row.boosterMovesUsed == 1 && row.inventoryUsed[3] == 1, "booster-only +3 recovery ledger");
    var boosterReplay = new LevelSimulationReplay(boosted, 0); boosterReplay.Seek(boosterReplay.ActionCount);
    Check(boosterReplay.StateSnapshot.MovesRemaining == 2, "booster moves replay independently from continues");
    var noScore = FallingOnly(1);
    batch = Complete(noScore, Options(2, cap: 100, continues: 3));
    foreach (var row in batch.runs)
        Check(row.outcome == "moves_limit" && row.continues == 3 && row.notionalCoins == 3000 && row.placements == 31 && row.continueMovesGranted == 30 && row.continueMovesUsed == 30, "500/1000/1500 exact recovery ledger");
    batch = Complete(noScore, Options(1, cap: 1));
    Check(batch.runs[0].outcome == "capped" && batch.runs[0].beforeContinueOutcome == "moves_limit" && batch.runs[0].continues == 0, "never buy a continue after placement cap");
    var full = new SimulationPiece[3, 3]; for (int c = 0; c < 3; c++) for (int r = 0; r < 3; r++) full[c, r] = LevelSimulationEngineTests.Fixed;
    batch = Complete(Definition(board: full), Options(2));
    foreach (var row in batch.runs) Check(row.outcome == "board_full" && row.continues == 0 && row.placements == 0 && row.notionalCoins == 0, "board-full cannot be rescued by more moves");
    replay = new LevelSimulationReplay(batch, 0); Check(replay.ActionCount == 0 && replay.StateSnapshot.Outcome == SimulationOutcome.BoardFull, "zero-action full-board replay");
    var unlimited = FallingOnly(0);
    batch = Complete(unlimited, Options(2, cap: 3)); summary = LevelSimulationReport.Summarize(batch, "None");
    Check(summary.Capped == 2 && summary.Errors == 0 && summary.Eligible == 2 && summary.EventualCompletion.Value == 0 && !summary.MeanContinues.HasValue, "caps are incomplete; unlimited continues N/A");
    Check(LevelSimulationReport.SummaryCsv(batch).Contains("N/A") && LevelSimulationReport.RunsCsv(batch).Contains("N/A"), "unlimited CSV fields N/A");
    replay = new LevelSimulationReplay(batch, 0); replay.Seek(replay.ActionCount);
    Check(replay.StateSnapshot.Placements == 3 && replay.StateSnapshot.Outcome == SimulationOutcome.Playing, "cap stops without fabricating a gameplay failure");
}
private static void ErrorAndCancel()
{
    var d = FallingOnly(0);
    var runner = new LevelSimulationBatchRunner(d, Options(100, cap: 10)); runner.Start(); runner.Step(); runner.Cancel();
    Check(runner.Report.status == "cancelled" && runner.Report.runs.Count == 1 && runner.Report.runs[0].outcome == "cancelled" && runner.Report.runs[0].placements == 1, "partial cancelled run retained, future runs not invented");
    var summary = LevelSimulationReport.Summarize(runner.Report, "None");
    Check(summary.Cancelled == 1 && summary.Eligible == 0 && summary.BeforeContinues.Samples == 0, "cancellation excluded from rates");
    var replay = new LevelSimulationReplay(runner.CaptureReport(), 0); replay.Seek(replay.ActionCount);
    Check(replay.StateSnapshot.Placements == 1, "partial trace remains replayable");
    var broken = new LevelSimulationBatchRunner(Definition(), Options(100), (o, p, s, seed, cancel) => { throw new InvalidOperationException("synthetic provider failure"); });
    broken.Start(); broken.Step(); summary = LevelSimulationReport.Summarize(broken.Report, "None");
    Check(broken.Finished && broken.Report.status == "error" && broken.Report.runs.Count == 1 && summary.Errors == 1 && summary.Eligible == 0, "simulator error stops batch without counting a loss");
    Check(broken.Report.runs[0].error.Contains("synthetic provider failure"), "actionable error retained");
    var timeout = new LevelSimulationBatchRunner(Definition(), Options(2), (o, p, s, seed, cancel) =>
        new BotDecision(new List<BotCandidate>(), 0, 0, false, true, false, 1, "synthetic timeout"));
    timeout.Start(); while (!timeout.Finished) timeout.Step(); summary = LevelSimulationReport.Summarize(timeout.Report, "None");
    Check(summary.Errors == 2 && summary.Eligible == 0 && timeout.Report.runs[0].outcome == "search_timeout", "search timeout separate from loss");
    var missing = new LevelSimulationBatchRunner(Definition(), Options(100), (o, p, s, seed, cancel) =>
        new BotDecision(new List<BotCandidate>(), 0, 0, false, false, false, 0, "synthetic no action"));
    missing.Start(); missing.Step(); Check(missing.Report.status == "error" && missing.Report.runs.Count == 1, "missing action on playable board is a stopped defect");
    Reject(() => new SimulationBatchOptions(0), "invalid run count rejected");
    Reject(() => new SimulationBatchOptions(policies: new[] { BotPolicyMode.None, BotPolicyMode.None }), "duplicate policies rejected");
    Reject(() => new SimulationBatchOptions(inventory: new[] { -1, 0, 0, 0 }), "invalid inventory rejected");
}
private static void ReplayAndExport()
{
    var d = Definition(1, queue: new[] { T(1), T(1), T(9) }, goals: new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 2) });
    var batch = Complete(d, Options(2)); string json = LevelSimulationReplay.ToJson(batch);
    var copy = LevelSimulationReplay.FromJson(json); var replay = new LevelSimulationReplay(copy, 0);
    var oldRules = JsonUtility.FromJson<SimulationBatchRecord>(json);
    oldRules.simulatorVersion = "numeric-engine-v2-merge-first";
    Reject(() => LevelSimulationReplay.ValidateBatch(oldRules), "old merge-rule captures are not replayed with new rules");
    Check(copy.definition.fingerprint == d.Fingerprint && copy.runs.Count == 2, "captured definition and runs survive JSON");
    var fractional = Definition(weights: new[] { new SimulationWeight(T(1), (double)0.1f), new SimulationWeight(T(2), (double)0.2f) });
    var weightsRecord = JsonUtility.FromJson<SimulationDefinitionRecord>(JsonUtility.ToJson(LevelSimulationReplay.CaptureDefinition(fractional)));
    Check(LevelSimulationReplay.RestoreDefinition(weightsRecord).Fingerprint == fractional.Fingerprint, "fractional authored weights retain exact fingerprint");
    replay.Seek(3); Check(replay.StateSnapshot.StateHash() == copy.runs[0].finalHash, "exact replay final hash");
replay.Seek(1); Check(replay.StateSnapshot.Placements == 1 && replay.ActionIndex == 1, "backward seek rebuilds from capture");
    replay.Seek(3); Check(!replay.Step(), "end of replay is stable");
    Check(!replay.SourceChanged(d) && replay.SourceChanged(Definition(2, queue: new[] { T(1), T(1), T(9) }, goals: new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 2) })), "stale current source flagged without replacing capture");
    Reject(() => replay.Seek(4), "out-of-range seek rejected");
    var corrupt = LevelSimulationReplay.FromJson(json); corrupt.runs[0].actions[0].afterHash = "corrupt";
    var broken = new LevelSimulationReplay(corrupt, 0); string before = broken.StateSnapshot.StateHash();
    Reject(() => broken.Step(), "corrupt post-action hash rejected"); Check(broken.StateSnapshot.StateHash() == before && broken.ActionIndex == 0, "failed replay step preserves last valid board");
    corrupt = LevelSimulationReplay.FromJson(json); corrupt.definition.objectives[0].target++;
    Reject(() => LevelSimulationReplay.RestoreDefinition(corrupt.definition), "captured definition fingerprint validated");
    corrupt = LevelSimulationReplay.FromJson(json); corrupt.formatVersion = 999;
    Reject(() => LevelSimulationReplay.FromJson(JsonUtility.ToJson(corrupt)), "unsupported format rejected");
    corrupt = LevelSimulationReplay.FromJson(json); corrupt.runs[0].traceComplete = false;
    Reject(() => new LevelSimulationReplay(corrupt, 0), "incomplete trace cannot masquerade as verified replay");
    corrupt = LevelSimulationReplay.FromJson(json); corrupt.runs[0].environmentSeed++;
    Reject(() => LevelSimulationReplay.ValidateBatch(corrupt), "seed/settings mismatch rejected");
    corrupt = LevelSimulationReplay.FromJson(json); corrupt.runs[0].peakOccupancy = -1;
    Reject(() => LevelSimulationReplay.ValidateBatch(corrupt), "negative occupancy rejected");
    corrupt = LevelSimulationReplay.FromJson(json); corrupt.runs[0].columnPlacements[0]++;
    Reject(() => LevelSimulationReplay.ValidateBatch(corrupt), "heatmap totals validated");
    corrupt = LevelSimulationReplay.FromJson(json); corrupt.runs[0].outcome = "moves_limit";
var wrongOutcome = new LevelSimulationReplay(corrupt, 0);
    Reject(() => wrongOutcome.Seek(wrongOutcome.ActionCount), "summary outcome cross-checked against gameplay");
    var culture = CultureInfo.CurrentCulture;
    try
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        var metric = new LevelSimulationBatchRunner(Definition(), Options()).CaptureReport();
        metric.runs.Add(Fake("won", "won", 1)); metric.runs.Add(Fake("won", "won", 4));
        Check(LevelSimulationReport.SummaryCsv(metric).Contains(",2.5,2.5,4,"), "CSV numeric culture invariant");
        var quoted = LevelSimulationReplay.FromJson(json); quoted.runs[0].error = "=bad, \"fixture\"\nline";
        string csv = LevelSimulationReport.RunsCsv(quoted);
        Check(csv.Contains("\"\"fixture\"\"") && csv.Contains("\"'=bad,"), "CSV quoting and formula-safe text");
        var paths = LevelSimulationReport.Export(batch, "Temp/CityBlocksLevelSimulation/Step3Tests", "synthetic-step3");
        foreach (string path in paths) Check(File.Exists(path), "export written outside imported assets");
        Check(LevelSimulationReplay.FromJson(File.ReadAllText(paths[0])).runs.Count == 2, "exported JSON replayable");
        var second = LevelSimulationReport.Export(batch, "Temp/CityBlocksLevelSimulation/Step3Tests", "synthetic-step3");
        Check(paths[0] != second[0] && File.Exists(paths[0]), "repeat export does not overwrite prior output");
    }
    finally { CultureInfo.CurrentCulture = culture; }
    Reject(() => LevelSimulationReport.Export(batch, Application.persistentDataPath, "forbidden"), "real save directory protected");
    Reject(() => LevelSimulationReport.Export(batch, Application.dataPath, "forbidden"), "imported Assets protected");
    Reject(() => LevelSimulationReport.Export(batch, "ProjectSettings", "forbidden"), "settings protected");
    Reject(() => LevelSimulationReport.Export(batch, "Packages", "forbidden"), "packages protected");
    Reject(() => LevelSimulationReport.Export(batch, "Temp/CityBlocksLevelSimulation", "../forbidden"), "filename traversal rejected");
}
}
}
