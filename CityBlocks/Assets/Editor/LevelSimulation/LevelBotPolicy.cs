using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Gameplay;

namespace CityBlocks.LevelSimulation
{
    internal enum BotPolicyMode { None, Emergency, SearchSelected }
    internal sealed class BotSearchSettings
    {
        internal int Horizon { get; }
        internal int NodeBudget { get; }
        internal int BeamWidth { get; }
        internal int ChanceSamples { get; }
        internal int BoosterActionLimit { get; }
        internal int TimeLimitMilliseconds { get; }
        internal BotSearchSettings(int horizon = 4, int nodeBudget = 2000, int beamWidth = 3, int chanceSamples = 4,
            int boosterActionLimit = 4, int timeLimitMilliseconds = 0)
        {
            if (horizon < 1 || horizon > 8 || nodeBudget < 1 || beamWidth < 1 || chanceSamples < 1 || chanceSamples > 16 ||
                boosterActionLimit < 0 || timeLimitMilliseconds < 0) throw new ArgumentOutOfRangeException("Invalid bot search limits.");
            Horizon = horizon; NodeBudget = nodeBudget; BeamWidth = beamWidth; ChanceSamples = chanceSamples;
            BoosterActionLimit = boosterActionLimit; TimeLimitMilliseconds = timeLimitMilliseconds;
        }
    }
    internal readonly struct BotValue : IComparable<BotValue>
    {
        internal readonly double Wins, Survival, Progress, Cost, Utility;
        internal BotValue(double wins, double survival, double progress, double cost, double utility)
        { Wins = wins; Survival = survival; Progress = progress; Cost = cost; Utility = utility; }
        public int CompareTo(BotValue other)
        {
            foreach (var pair in new[] { (Wins, other.Wins), (Survival, other.Survival), (Progress, other.Progress), (-Cost, -other.Cost), (Utility, other.Utility) })
                if (Math.Abs(pair.Item1 - pair.Item2) > 1e-9) return pair.Item1.CompareTo(pair.Item2);
            return 0;
        }
        internal static BotValue Add(BotValue a, BotValue b, double weight) => new BotValue(a.Wins + b.Wins * weight,
            a.Survival + b.Survival * weight, a.Progress + b.Progress * weight, a.Cost + b.Cost * weight, a.Utility + b.Utility * weight);
    }
    internal sealed class BotCandidate
    {
        internal SimulationAction Action { get; }
        internal BotValue Value { get; }
        internal string Reason { get; }
        internal BotCandidate(SimulationAction action, BotValue value, string reason) { Action = action; Value = value; Reason = reason; }
    }
    internal sealed class BotDecision
    {
        internal bool HasAction => Candidates.Count > 0;
        internal SimulationAction Action => HasAction ? Candidates[0].Action : default;
        internal ReadOnlyCollection<BotCandidate> Candidates { get; }
        internal int Nodes { get; }
        internal int CacheHits { get; }
        internal bool BudgetLimited { get; }
        internal bool TimedOut { get; }
        internal bool Cancelled { get; }
        internal double Milliseconds { get; }
        internal string Note { get; }
        internal BotDecision(List<BotCandidate> candidates, int nodes, int hits, bool limited, bool timedOut,
            bool cancelled, double ms, string note)
        {
            candidates.Sort((a, b) => { int v = b.Value.CompareTo(a.Value); return v != 0 ? v : LevelBotPolicy.CompareActions(a.Action, b.Action); });
            Candidates = candidates.AsReadOnly(); Nodes = nodes; CacheHits = hits; BudgetLimited = limited;
            TimedOut = timedOut; Cancelled = cancelled; Milliseconds = ms; Note = note;
        }
    }
    internal static class LevelBotPolicy
    {
        internal const string Version = "goal-first-heuristic-v2-rezone";
        internal static int CompareActions(SimulationAction a, SimulationAction b)
        { int k = a.Kind.CompareTo(b.Kind); if (k != 0) return k; int c = a.Column.CompareTo(b.Column); return c != 0 ? c : a.Row.CompareTo(b.Row); }
        internal static LevelSimulationState BuildBelief(LevelSimulationObservation observation)
        {
            if (observation == null) throw new ArgumentNullException(nameof(observation));
            var board = new SimulationPiece[observation.Columns, observation.Rows];
            for (int c = 0; c < observation.Columns; c++) for (int r = 0; r < observation.Rows; r++)
            {
                var p = observation.At(c, r);
                if (p.Piece != null) board[c, r] = p.Piece.Kind == BoardPieceKind.Tower ?
                    new SimulationPiece("belief-tower-" + p.Level, BoardPieceKind.Tower, p.Level) : p.Piece;
            }
            // Placeholder rule prevents engine completion based on incomplete reconstructed provenance.
            // Actual visible objective rules are evaluated explicitly below, including finite required totals.
            var definition = new LevelSimulationDefinition(0, observation.MoveLimit, board, Array.Empty<SimulationPiece>(), observation.Weights,
                new[] { new SimulationObjective(LevelObjectiveType.ReachScore, int.MaxValue) },
                nonFallingQueueFallback: observation.NonFallingQueueFallback, zones: observation.Zones, observedZones: true);
            var state = new LevelSimulationState(definition, 1)
            {
                MovesRemaining = observation.MovesRemaining, Placements = observation.Placements,
                StadiumActivations = observation.StadiumActivations, OpenZones = observation.OpenZones,
                ObservedZoneBelief = observation.Zones.Count > 0, BreakablesRemoved = observation.BreakablesRemoved, FallingRemoved = observation.FallingRemoved,
                Score = observation.Score, HighestLevel = observation.HighestLevel, LookAheadTurns = observation.LookAheadTurns,
                Outcome = observation.Outcome, Inventory = new List<int>(observation.Inventory).ToArray()
            };
            for (int c = 0; c < observation.Columns; c++) for (int r = 0; r < observation.Rows; r++)
            {
                var p = observation.At(c, r); if (p.Piece == null) continue;
                state.Board[c, r] = new SimulationCell(board[c, r], p.CreationOrder, "board:" + c + ":" + r) { Durability = p.Durability };
                state.NextIdentity = Math.Max(state.NextIdentity, p.CreationOrder);
            }
            foreach (var p in observation.VisibleQueue) state.Queue.Add(new SimulationQueueToken(p, -1));
            for (int i = 0; i < observation.Objectives.Count; i++)
            {
                var type = observation.Objectives[i].Type;
                if (type == LevelObjectiveType.RemoveAllBreakables) state.BreakablesRemoved = observation.ObjectiveProgress[i];
                if (type == LevelObjectiveType.RemoveAllFallingUnbreakables)
                {
                    state.FallingRemoved = observation.ObjectiveProgress[i];
                    state.ObservedFallingRemovalTarget = Math.Max(state.ObservedFallingRemovalTarget ?? 0, observation.Objectives[i].Target);
                }
            }
            return state;
        }
        internal static List<SimulationAction> Actions(LevelSimulationState state, bool boosters)
        {
            var result = new List<SimulationAction>();
            for (int c = 0; c < state.Definition.Columns; c++)
            {
                var action = new SimulationAction(SimulationActionKind.Place, c);
                if (LevelSimulationEngine.IsLegal(state, action)) result.Add(action);
                for (int r = 0; r < state.Definition.Rows; r++)
                {
                    var tap = new SimulationAction(SimulationActionKind.ActivateStadium, c, r);
                    if (LevelSimulationEngine.IsLegal(state, tap)) result.Add(tap);
                }
            }
            if (!boosters) return result;
            for (int slot = 0; slot < 4; slot++)
            {
                if (state.Inventory[slot] <= 0) continue;
                var kind = (SimulationActionKind)(slot + 1);
                if (kind == SimulationActionKind.LookAhead || kind == SimulationActionKind.ExtraTurns)
                {
                    var action = new SimulationAction(kind);
                    if (kind == SimulationActionKind.ExtraTurns && state.Definition.MoveLimit == 0) continue;
                    if (LevelSimulationEngine.IsLegal(state, action)) result.Add(action);
                }
                else for (int c = 0; c < state.Definition.Columns; c++) for (int r = 0; r < state.Definition.Rows; r++)
                {
                    var action = new SimulationAction(kind, c, r);
                    if (LevelSimulationEngine.IsLegal(state, action)) result.Add(action);
                }
            }
            return result;
        }
        internal static bool Met(LevelSimulationState state, SimulationObjective goal)
        {
            if (LevelSimulationEngine.ObjectiveCurrent(state, goal) < goal.Target) return false;
            if (!goal.UseTarget && (goal.Type == LevelObjectiveType.RemoveAllBreakables || goal.Type == LevelObjectiveType.RemoveAllFallingUnbreakables))
            {
                var kind = goal.Type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable;
                foreach (var p in state.Board)
                    if (p != null && LevelSimulationDefinition.MatchesRemovalKind(p.Piece.Kind, kind)) return false;
            }
            return true;
        }
        private static double PartialStructureCredit(LevelSimulationState state)
        {
            // Structures are board-only. Normalize over the root's visible structures so all
            // partial hits together are worth less than one actual removal in search.
            int structures = 0;
            foreach (var piece in StartingStructures(state)) structures++;
            if (structures == 0) return 0;
            double credit = 0;
            foreach (var cell in state.Board)
                if (cell?.Piece.Kind == BoardPieceKind.ParkingStructure && cell.Piece.Durability > 1)
                    credit += (cell.Piece.Durability - cell.Durability) / (double)cell.Piece.Durability;
            return 0.5 * credit / structures;
        }
        private static IEnumerable<SimulationPiece> StartingStructures(LevelSimulationState state)
        {
            for (int c = 0; c < state.Definition.Columns; c++) for (int r = 0; r < state.Definition.Rows; r++)
            {
                var piece = state.Definition.StartingAt(c, r);
                if (piece?.Kind == BoardPieceKind.ParkingStructure) yield return piece;
            }
        }
        internal static void ResolveOutcome(LevelSimulationState state, LevelSimulationObservation rules)
        {
            bool win = true; foreach (var goal in rules.Objectives) win &= Met(state, goal);
            state.Outcome = win ? SimulationOutcome.Won : LevelSimulationEngine.BoardFull(state) ? SimulationOutcome.BoardFull :
                state.Definition.MoveLimit > 0 && state.MovesRemaining <= 0 ? SimulationOutcome.MovesLimit : SimulationOutcome.Playing;
        }
        internal static BotValue Evaluate(LevelSimulationState state, LevelSimulationObservation root)
{
                bool won = state.Outcome == SimulationOutcome.Won;
                bool live = won || state.Outcome == SimulationOutcome.Playing;
                double sum = 0, minimum = 1;
                foreach (var goal in root.Objectives)
                {
                    bool met = Met(state, goal);
                    double current = LevelSimulationEngine.ObjectiveCurrent(state, goal);
                    if (!met && goal.Type == LevelObjectiveType.RemoveAllBreakables) current += PartialStructureCredit(state);
                    double fraction = goal.Target <= 0 ? (met ? 1 : 0) :
                        Math.Min(1, Math.Max(0, current / goal.Target));
                    if (!met && fraction >= 1) fraction = 0.95;
                    sum += fraction; minimum = Math.Min(minimum, fraction);
                }
                double progress = root.Objectives.Count == 0 ? 0 : minimum * 0.7 + sum / root.Objectives.Count * 0.3;
                int spent = 0; foreach (var n in state.UsedInventory) spent += n;
                double cost = spent + Math.Max(0, state.BoardMoves - root.BoardMoves) * 0.05;
                double utility = BoardQuality(state) + Math.Min(20, Math.Max(0L, (long)state.Score - root.Score) / 100.0) * 0.05;
                foreach (var merge in state.LastMerges) utility += Math.Max(0, merge.Absorbed - 1) * 0.08;
                utility += Math.Max(0, state.LastMerges.Count - 1) * 0.12;
                if (!won && root.Zones.Count > 0)
                {
                    double gateValue = 0;
                    for (int i = 0; i < root.Zones.Count; i++)
                    {
                        ulong bit = 1UL << i;
                        if ((root.OpenZones & bit) != 0) continue;
                        var zone = root.Zones[i];
                        if ((state.OpenZones & bit) != 0) gateValue += 1;
                        else if (zone.Goal.Target > 0)
                            gateValue += 0.25 * Math.Max(0, Math.Min(1, LevelSimulationEngine.ObjectiveCurrent(state, zone.Goal) / (double)zone.Goal.Target));
                    }
                    utility += 0.2 * gateValue / root.Zones.Count;
                }
                return new BotValue(won ? 1 : 0, live ? 1 : 0, progress, cost, utility);
            }
            private static double BoardQuality(LevelSimulationState state)
            {
                double empty = 0, traps = 0, height = 0; int open = 0;
                for (int c = 0; c < state.Definition.Columns; c++)
                {
                    if (LevelSimulationEngine.CanPlace(state, c)) open++;
                    int top = -1;
                    for (int r = 0; r < state.Definition.Rows; r++)
                    {
                        if (state.IsLocked(c, r)) continue;
                        var p = state.Board[c, r]; if (p == null) { empty++; continue; } top = r;
                        if (r > 0 && p.Piece.Kind == BoardPieceKind.Tower)
                        {
                            var below = state.Board[c, r - 1];
                            if (below?.Piece.Kind == BoardPieceKind.Tower && p.Level < below.Level) traps += Math.Max(0, below.Level - p.Level - 1) * 0.02;
                            if (below?.Piece.Kind == BoardPieceKind.Tower && p.Level > below.Level) traps += 0.15;
                        }
                    }
                    height += (top + 1) * (top + 1);
                }
                return empty / (state.Definition.Columns * state.Definition.Rows) + open / (double)state.Definition.Columns -
                    traps - height / (state.Definition.Columns * state.Definition.Rows * state.Definition.Rows * 10.0);
            }
            internal static double SetupPreference(LevelSimulationState before, LevelSimulationState after, SimulationAction action)
            {
                if (action.Kind != SimulationActionKind.Place || before.Queue[0].Piece.Kind != BoardPieceKind.Tower) return 0;
                if (after.LastMerges.Count > 0)
                {
                    int absorbed = 0; foreach (var merge in after.LastMerges) absorbed += merge.Absorbed;
                    return 1 + absorbed * 0.1 + Math.Max(0, after.LastMerges.Count - 1) * 0.2;
                }
                int r = before.Definition.Rows - 1;
                while (r >= 0 && !before.IsLocked(action.Column, r) && before.Board[action.Column, r] == null) r--;
                 if (r >= 0 && before.IsLocked(action.Column, r)) return 0;
if (r < 0) return 0;
                var support = before.Board[action.Column, r]; if (support.Piece.Kind != BoardPieceKind.Tower) return -0.05;
                int gap = support.Level - before.Queue[0].Piece.Level;
                return gap > 0 ? 0.5 / gap : gap < 0 ? -0.5 : 0;
            }
            internal static string Explain(SimulationAction action, BotValue value, bool limited)
            {
                string resource = action.Kind == SimulationActionKind.Place ? "Place normally; preserve inventory" :
                    action.Kind == SimulationActionKind.ActivateStadium ? "Activate Stadium; spend no move or inventory" :
                    "Virtual " + action.Kind + "; spend one inventory use";
                return resource + ". Settled objective/bottleneck progress=" + value.Progress.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                    "; searched winning fraction=" + value.Wins.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                    "; surviving fraction=" + value.Survival.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                    (limited ? "; bounded/pruned estimate, not proven optimal." : "; horizon-limited estimate, not a calibrated player win rate.");
            }
        }
    }
