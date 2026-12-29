using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace CityBlocks.LevelSimulation
{
    internal sealed class SimulationBatchOptions
    {
        internal int Runs { get; }
        internal int MaxPlacements { get; }
        internal int MaxContinues { get; }
        internal uint BaseSeed { get; }
        internal ReadOnlyCollection<BotPolicyMode> Policies { get; }
        internal ReadOnlyCollection<int> Inventory { get; }
        internal BotSearchSettings Search { get; }
        internal SimulationBatchOptions(int runs = 100, uint baseSeed = 12345, IEnumerable<BotPolicyMode> policies = null,
            int[] inventory = null, int maxPlacements = 1000, int maxContinues = 20, BotSearchSettings search = null)
        {
            if (runs < 1 || runs > 1000 || maxPlacements < 1 || maxPlacements > 100000 || maxContinues < 0 || maxContinues > 100)
                throw new ArgumentOutOfRangeException("Invalid batch limits.");
            var modes = new List<BotPolicyMode>(policies ?? new[] { BotPolicyMode.None, BotPolicyMode.Emergency, BotPolicyMode.SearchSelected });
            var unique = new HashSet<BotPolicyMode>();
            foreach (var mode in modes) if (!Enum.IsDefined(typeof(BotPolicyMode), mode) || !unique.Add(mode)) throw new ArgumentException("Invalid/duplicate policy.");
            if (modes.Count == 0) throw new ArgumentException("At least one policy required.");
            var counts = inventory == null ? new[] { 1, 1, 1, 1 } : (int[])inventory.Clone();
            if (counts.Length != 4) throw new ArgumentException("Four inventory counts required.");
            foreach (int n in counts) if (n < 0 || n > 100) throw new ArgumentException("Inventory must be 0–100 each.");
            Runs = runs; BaseSeed = baseSeed; MaxPlacements = maxPlacements; MaxContinues = maxContinues;
            Policies = modes.AsReadOnly(); Inventory = new List<int>(counts).AsReadOnly(); Search = search ?? new BotSearchSettings();
        }
        internal SimulationBatchSettingsRecord Capture()
        {
            var names = new List<string>(); foreach (var mode in Policies) names.Add(mode.ToString());
            return new SimulationBatchSettingsRecord { runs = Runs, baseSeed = BaseSeed, maxPlacements = MaxPlacements, maxContinues = MaxContinues,
                inventory = new List<int>(Inventory).ToArray(), policies = names.ToArray(), horizon = Search.Horizon, nodeBudget = Search.NodeBudget,
                beamWidth = Search.BeamWidth, chanceSamples = Search.ChanceSamples, boosterActionLimit = Search.BoosterActionLimit, timeLimitMilliseconds = Search.TimeLimitMilliseconds };
        }
    }
    internal readonly struct SimulationRate
    {
        internal readonly int Wins, Samples;
        internal readonly double Value, Lower, Upper;
        internal bool HasSamples => Samples > 0;
        internal SimulationRate(int wins, int samples, double value, double lower, double upper)
        { Wins = wins; Samples = samples; Value = value; Lower = lower; Upper = upper; }
    }
    internal sealed class SimulationMoveDistribution
    {
        internal int Count;
        internal double Mean, Median, P90;
        internal int Minimum, Maximum;
    }
    internal sealed class SimulationPolicySummary
    {
        internal string Policy;
        internal int Requested, Recorded, Eligible, Errors, Cancelled, Capped, BoardFull, MovesLimit, DuplicateTraces;
        internal SimulationRate BeforeContinues, EventualCompletion;
        internal SimulationMoveDistribution BeforeContinueMoves, AllWinningMoves;
        internal double? MeanContinues, MeanContinuesAmongWinners;
        internal long NotionalCoins;
        internal int[] ContinueHistogram = new int[4];
        internal int[] BoosterUses = new int[4];
    }
    internal static class LevelSimulationReport
    {
        internal static SimulationRate Wilson(int wins, int samples)
        {
            if (samples < 0 || wins < 0 || wins > samples) throw new ArgumentException("Invalid binomial counts.");
            if (samples == 0) return new SimulationRate(0, 0, 0, 0, 0);
            const double z = 1.959963984540054;
            double p = wins / (double)samples, z2 = z * z, denominator = 1 + z2 / samples;
            double center = (p + z2 / (2 * samples)) / denominator;
            double half = z * Math.Sqrt(p * (1 - p) / samples + z2 / (4.0 * samples * samples)) / denominator;
            return new SimulationRate(wins, samples, p, wins == 0 ? 0 : Math.Max(0, center - half), wins == samples ? 1 : Math.Min(1, center + half));
        }
        internal static SimulationMoveDistribution Distribution(IEnumerable<int> placements)
{
            var values = new List<int>(placements); values.Sort();
            var result = new SimulationMoveDistribution { Count = values.Count }; if (values.Count == 0) return result;
            double sum = 0; foreach (int n in values) { if (n < 0) throw new ArgumentException("Negative move count."); sum += n; }
            result.Mean = sum / values.Count; result.Median = (values[(values.Count - 1) / 2] + (double)values[values.Count / 2]) / 2;
            result.P90 = values[Math.Max(0, (int)Math.Ceiling(values.Count * 0.9) - 1)]; result.Minimum = values[0]; result.Maximum = values[values.Count - 1]; return result;
        }
        private static bool GameOutcome(string status) => status == "won" || status == "moves_limit" || status == "board_full";
        internal static SimulationPolicySummary Summarize(SimulationBatchRecord batch, string policy)
        {
            if (batch?.settings == null || batch.runs == null) throw new ArgumentException("Missing batch data.");
            var result = new SimulationPolicySummary { Policy = policy, Requested = batch.settings.runs };
            var firstMoves = new List<int>(); var winningMoves = new List<int>();
            int firstEligible = 0, firstWins = 0, wins = 0; double continues = 0, winningContinues = 0;
            var signatures = new HashSet<string>();
            foreach (var row in batch.runs)
            {
                if (row == null || row.policy != policy) continue;
                if (row.placements < 0 || row.stadiumActivations < 0 || row.continues < 0 || row.notionalCoins < 0) throw new ArgumentException("Invalid run counters.");
                result.Recorded++; result.NotionalCoins = checked(result.NotionalCoins + row.notionalCoins);
                if (GameOutcome(row.beforeContinueOutcome) || row.beforeContinueOutcome == "capped")
                {
                    firstEligible++; if (row.beforeContinueOutcome == "won") { firstWins++; firstMoves.Add(row.BoardMoves); }
                }
                if (row.outcome == "cancelled") { result.Cancelled++; continue; }
                if (!GameOutcome(row.outcome) && row.outcome != "capped") { result.Errors++; continue; }
                result.Eligible++; continues += row.continues;
                result.ContinueHistogram[Math.Min(3, row.continues)]++;
                if (row.outcome == "won") { wins++; winningContinues += row.continues; winningMoves.Add(row.BoardMoves); }
                if (row.outcome == "capped") result.Capped++;
                if (row.outcome == "board_full") result.BoardFull++;
                if (row.outcome == "moves_limit") result.MovesLimit++;
                if (row.inventoryUsed != null) for (int i = 0; i < Math.Min(4, row.inventoryUsed.Length); i++) result.BoosterUses[i] += row.inventoryUsed[i];
                var text = new StringBuilder(row.outcome).Append('|').Append(row.score).Append('|').Append(row.highestLevel);
                if (row.actions != null) foreach (var a in row.actions)
                    text.Append('|').Append(a.kind).Append(':').Append(a.column).Append(':').Append(a.row).Append(':').Append(a.pieceId).Append(':').Append(a.mergeEvents).Append(':').Append(a.absorbed).Append(':').Append(a.scoreGain);
                if (row.traceComplete && !signatures.Add(text.ToString())) result.DuplicateTraces++;
}
            result.BeforeContinues = Wilson(firstWins, firstEligible); result.EventualCompletion = Wilson(wins, result.Eligible);
            result.BeforeContinueMoves = Distribution(firstMoves); result.AllWinningMoves = Distribution(winningMoves);
            if (batch.definition != null && batch.definition.moveLimit > 0)
            {
                if (result.Eligible > 0) result.MeanContinues = continues / result.Eligible;
                if (wins > 0) result.MeanContinuesAmongWinners = winningContinues / wins;
            }
            return result;
        }
        private static string Csv(string value)
        {
            value = value ?? "";
            if (value.Length > 0 && (value[0] == '=' || value[0] == '+' || value[0] == '-' || value[0] == '@')) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        private static string N(double? value) => value.HasValue ? value.Value.ToString("R", CultureInfo.InvariantCulture) : "N/A";
        internal static string SummaryCsv(SimulationBatchRecord batch)
        {
            var text = new StringBuilder("level,batch_status,policy,requested,recorded,before_continue_samples,before_continue_win_pct,ci_low_pct,ci_high_pct,eventual_samples,completion_within_caps_pct,eventual_ci_low_pct,eventual_ci_high_pct,before_win_moves_samples,before_win_mean_moves,before_win_median_moves,before_win_p90_moves,all_win_moves_samples,all_win_mean_moves,all_win_median_moves,all_win_p90_moves,mean_continues,mean_continues_winners,continues_0,continues_1,continues_2,continues_3plus,notional_coins_all_recorded,capped_incomplete,errors,cancelled,duplicate_traces,delete_uses,levelup_uses,lookahead_uses,extra_turns_uses,note,campaign_position\n");
            bool bounded = batch.definition.moveLimit > 0;
            foreach (string policy in batch.settings.policies)
{
                var s = Summarize(batch, policy); var a = s.BeforeContinues; var b = s.EventualCompletion;
                var row = new List<string> { batch.definition.number.ToString(CultureInfo.InvariantCulture), Csv(batch.status), Csv(policy), N(s.Requested), N(s.Recorded), N(a.Samples),
                    N(a.HasSamples ? (double?)(a.Value * 100) : null), N(a.HasSamples ? (double?)(a.Lower * 100) : null), N(a.HasSamples ? (double?)(a.Upper * 100) : null),
N(b.Samples), N(b.HasSamples ? (double?)(b.Value * 100) : null), N(b.HasSamples ? (double?)(b.Lower * 100) : null), N(b.HasSamples ? (double?)(b.Upper * 100) : null) };
                foreach (var moves in new[] { s.BeforeContinueMoves, s.AllWinningMoves })
                { row.Add(N(moves.Count)); row.Add(N(moves.Count > 0 ? (double?)moves.Mean : null)); row.Add(N(moves.Count > 0 ? (double?)moves.Median : null)); row.Add(N(moves.Count > 0 ? (double?)moves.P90 : null)); }
                row.Add(N(s.MeanContinues)); row.Add(N(s.MeanContinuesAmongWinners));
                foreach (int n in s.ContinueHistogram) row.Add(bounded ? N(n) : "N/A");
                row.Add(bounded ? s.NotionalCoins.ToString(CultureInfo.InvariantCulture) : "N/A");
                row.Add(N(s.Capped)); row.Add(N(s.Errors)); row.Add(N(s.Cancelled)); row.Add(N(s.DuplicateTraces));
                foreach (int n in s.BoosterUses) row.Add(N(n));
                row.Add(Csv("Before coin continues uses the stated inventory; completion rates include placement-capped incomplete runs, exclude tool errors/cancellation. Moves are success-only. Wilson intervals assume independent trials; repeated deterministic traces reduce evidence diversity. Virtual resources only."));
                row.Add(batch.definition.catalogMetadataVersion == 1 && batch.definition.campaignPosition > 0 ? N(batch.definition.campaignPosition) : "N/A");
                text.AppendLine(string.Join(",", row));
            }
            return text.ToString();
        }
        internal static string RunsCsv(SimulationBatchRecord batch)
        {
            var text = new StringBuilder("level,batch_status,policy,run_index,environment_seed,policy_seed,before_continue_outcome,final_outcome,finish_reason,placements,decisions,score,highest_level,moves_remaining,continues,notional_coins,continue_moves_granted,continue_moves_used,booster_moves_granted,booster_moves_used,peak_settled_occupancy,minimum_legal_columns,merge_events,maximum_chain,maximum_batch,search_nodes,cache_hits,budget_limited_decisions,timed_out_decisions,decision_ms,elapsed_ms,unfinished_objectives,error,initial_hash,final_hash,trace_complete,campaign_position,stadium_activations,board_moves\n");
            bool bounded = batch.definition.moveLimit > 0;
            foreach (var r in batch.runs)
{
                var values = new List<string> { N(batch.definition.number), Csv(batch.status), Csv(r.policy), N(r.runIndex), r.environmentSeed.ToString(CultureInfo.InvariantCulture), r.policySeed.ToString(CultureInfo.InvariantCulture),
                    Csv(r.beforeContinueOutcome), Csv(r.outcome), Csv(r.finishReason), N(r.placements), N(r.decisions), N(r.score), N(r.highestLevel), bounded ? N(r.movesRemaining) : "N/A",
bounded ? N(r.continues) : "N/A", bounded ? r.notionalCoins.ToString(CultureInfo.InvariantCulture) : "N/A", bounded ? N(r.continueMovesGranted) : "N/A", bounded ? N(r.continueMovesUsed) : "N/A",
                    bounded ? N(r.boosterMovesGranted) : "N/A", bounded ? N(r.boosterMovesUsed) : "N/A", N(r.peakOccupancy), N(r.minimumLegalColumns), N(r.mergeEvents), N(r.maximumChain), N(r.maximumBatch),
                    r.searchNodes.ToString(CultureInfo.InvariantCulture), r.cacheHits.ToString(CultureInfo.InvariantCulture), N(r.budgetLimitedDecisions), N(r.timedOutDecisions), N(r.decisionMilliseconds), N(r.elapsedMilliseconds),
                    Csv(string.Join("; ", r.unfinishedObjectives)), Csv(r.error), Csv(r.initialHash), Csv(r.finalHash), r.traceComplete ? "true" : "false" };
                values.Add(batch.definition.catalogMetadataVersion == 1 && batch.definition.campaignPosition > 0 ? N(batch.definition.campaignPosition) : "N/A");
                values.Add(N(r.stadiumActivations));
                values.Add(N(r.BoardMoves));
                text.AppendLine(string.Join(",", values));
            }
            return text.ToString();
        }
        internal static string[] Export(SimulationBatchRecord batch, string directory = "Temp/CityBlocksLevelSimulation", string name = null)
        {
            LevelSimulationReplay.ValidateBatch(batch);
            string full = Path.GetFullPath(directory);
            for (var ancestor = new DirectoryInfo(full); ancestor != null; ancestor = ancestor.Parent)
                if (ancestor.Exists && (ancestor.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new ArgumentException("Use a physical export directory, not a symbolic-link alias.");
            string project = Path.GetDirectoryName(Application.dataPath);
foreach (string forbidden in new[] { Application.dataPath, Application.persistentDataPath, Path.Combine(project, "Packages"), Path.Combine(project, "ProjectSettings") })
            {
                string root = Path.GetFullPath(forbidden).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if ((full.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar).StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Simulation exports cannot modify imported assets, settings, packages or real player saves.");
            }
            name = name ?? "level-" + batch.definition.number + "-simulation-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            if (name.Length == 0 || name.Length > 120) throw new ArgumentException("Invalid export name.");
            foreach (char c in name) if (!char.IsLetterOrDigit(c) && c != '-' && c != '_' && c != '.') throw new ArgumentException("Export name must be a plain filename.");
            string json = LevelSimulationReplay.ToJson(batch), summary = SummaryCsv(batch), runs = RunsCsv(batch);
            Directory.CreateDirectory(full);
            string stem = Path.Combine(full, name); int suffix = 0;
            while (File.Exists(stem + ".json") || File.Exists(stem + "-summary.csv") || File.Exists(stem + "-runs.csv")) stem = Path.Combine(full, name + "-" + (++suffix));
            var paths = new[] { stem + ".json", stem + "-summary.csv", stem + "-runs.csv" };
            File.WriteAllText(paths[0], json, new UTF8Encoding(false)); File.WriteAllText(paths[1], summary, new UTF8Encoding(false)); File.WriteAllText(paths[2], runs, new UTF8Encoding(false));
            return paths;
        }
    }
}
