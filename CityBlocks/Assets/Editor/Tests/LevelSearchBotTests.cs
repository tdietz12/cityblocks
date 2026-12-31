using System;
using System.Collections.Generic;
using System.Diagnostics;
using Gameplay;
using CityBlocks.LevelSimulation;

namespace CityBlocks.EditorTests
{
    public static class LevelSearchBotTests
    {
        public static int Assertions { get; private set; }
        public static string LastDecision { get; private set; }
        private static SimulationPiece T(int level) => LevelSimulationEngineTests.Tower(level);
private static SimulationPiece B(int hits) => LevelSimulationEngineTests.Breakable(hits);
        private static void Check(bool value, string label)
        { Assertions++; if (!value) throw new InvalidOperationException("Bot test: " + label + "; last decision=" + LastDecision); }
        private static LevelSimulationState State(SimulationPiece[,] board, int moves = 20, SimulationPiece[] queue = null,
SimulationObjective[] goals = null, int[] inventory = null, SimulationWeight[] weights = null)
        { return LevelSimulationEngine.Create(LevelSimulationEngineTests.Make(board, moves, queue, goals, weights), 17, inventory); }
        private static BotDecision Choose(LevelSimulationState s, BotPolicyMode mode = BotPolicyMode.None, int horizon = 1)
        {
            var result = LevelSearchBot.Choose(new LevelSimulationObservation(s), mode, new BotSearchSettings(horizon, 20000, 20, 4));
            LastDecision = Signature(result) + "; nodes=" + result.Nodes + "; cache=" + result.CacheHits + "; limited=" + result.BudgetLimited;
            return result;
        }
private static void Legal(LevelSimulationState state, BotDecision decision)
        {
            Check(decision.HasAction, "decision exists");
            foreach (var candidate in decision.Candidates)
            {
                Check(candidate.Action.Kind != SimulationActionKind.Continue && LevelSimulationEngine.IsLegal(state, candidate.Action), "candidate legal " + candidate.Action);
                Check(!double.IsNaN(candidate.Value.Wins) && candidate.Value.Wins >= 0 && candidate.Value.Wins <= 1.0000001, "bounded winning fraction");
            }
            Check(decision.Candidates[0].Reason.Length > 0, "explanation present");
        }
        public static string Run()
        {
            Assertions = 0; var watch = Stopwatch.StartNew();
            var board = new SimulationPiece[3, 3]; board[0, 0] = T(2); board[1, 0] = T(1);
            var s = State(board); string before = s.ExactKey(); var decision = Choose(s); Legal(s, decision);
            Check(decision.Action.Column == 1, "best settled score/cascade");
            Check(s.ExactKey() == before && s.Trace.Count == 0, "decision never mutates actual state/RNG/trace");
            board = new SimulationPiece[3, 3]; board[0, 0] = T(1); board[1, 0] = T(1); board[2, 0] = LevelSimulationEngineTests.Fixed; board[2, 1] = T(1);
            s = State(board); decision = Choose(s); Check(decision.Action.Column == 1, "multi-neighbour over single merge");
            board = new SimulationPiece[3, 3]; board[0, 0] = T(5); board[1, 0] = T(6); board[2, 0] = T(3);
            s = State(board, queue: new[] { T(4), T(9), T(9) }); decision = Choose(s); Check(decision.Action.Column == 0, "4 on 5 before 6 or 3");
            board[0, 2] = LevelSimulationEngineTests.Fixed;
            s = State(board, queue: new[] { T(4), T(9), T(9) }); decision = Choose(s); Legal(s, decision);
            Check(decision.Action.Column == 1, "next nearest higher avoids lower support");
            board = new SimulationPiece[3, 3]; for (int r = 0; r < 3; r++) { board[0, r] = LevelSimulationEngineTests.Fixed; board[1, r] = T(5); }
            s = State(board); decision = Choose(s); Check(decision.Action.Column == 2, "only legal column chosen");
            GoalsAndPlanning(); BoostersAndInformation(); Boundaries(); StadiumAndStructurePlanning(); FallingQueuePlanning();
            return "PASS: " + Assertions + " synthetic bot assertions in " + watch.Elapsed.TotalMilliseconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " ms; no published level runs.";
        }
        private static void FallingQueuePlanning()
        {
            var board = new SimulationPiece[3, 3];
            var defaultPool = new[] { new SimulationWeight(T(9), 1) };
            var mixed = new[] { new SimulationWeight(LevelSimulationEngineTests.Falling, 1e9), defaultPool[0] };
            var queue = new[] { T(1), T(2), T(9) };
            var inventory = new[] { 0, 0, 1, 0 };
            var control = State(board, queue: queue, inventory: inventory, weights: defaultPool);
            var comparison = State(board, queue: queue, inventory: inventory, weights: mixed);
            foreach (BotPolicyMode mode in Enum.GetValues(typeof(BotPolicyMode)))
                Check(Signature(Choose(control, mode, 3)) == Signature(Choose(comparison, mode, 3)),
                    "positive falling weight does not affect ordinary preview draws or Look Ahead");

            var onlyFalling = new[] { mixed[0] };
            board[0, 0] = LevelSimulationEngineTests.Stadium(StadiumTargetPattern.Row);
            board[0, 1] = LevelSimulationEngineTests.Falling;
            var goal = new SimulationObjective(LevelObjectiveType.RemoveAllFallingUnbreakables, 1, true);
            var definition = new LevelSimulationDefinition(0, 3, board, queue, onlyFalling,
                new[] { goal }, nonFallingQueueFallback: T(9));
            var state = LevelSimulationEngine.Create(definition, 17, inventory);
            var decision = Choose(state, BotPolicyMode.SearchSelected, 2);
            Legal(state, decision);
            Check(decision.Action.Kind == SimulationActionKind.ActivateStadium && decision.Candidates[0].Value.Wins == 1,
                "falling-only pool uses the catalog fallback and a Stadium can finish the falling goal");
            var belief = LevelBotPolicy.BuildBelief(new LevelSimulationObservation(state));
            Check(belief.Definition.SelectWeighted(0, excludeFalling: true).Id == T(9).Id, "belief preserves public catalog fallback");
            int previewCount = belief.Queue.Count;
            Check(LevelSimulationEngine.Apply(belief, decision.Action) && belief.FallingRemoved == 1 && belief.Queue.Count == previewCount,
                "a Stadium does not append a falling replacement after the visible target is met");
            var scoreGoal = new SimulationObjective(LevelObjectiveType.ReachScore, 2000);
            var noRemovalGoal = new LevelSimulationDefinition(0, 3, board, queue, onlyFalling,
                new[] { scoreGoal }, nonFallingQueueFallback: T(9));
            belief = LevelBotPolicy.BuildBelief(new LevelSimulationObservation(LevelSimulationEngine.Create(noRemovalGoal, 17)));
            Check(LevelSimulationEngine.Apply(belief, decision.Action) && belief.Queue.Count == previewCount + 1 &&
                belief.Queue[previewCount].Piece.Kind == BoardPieceKind.FallingUnbreakable,
                "a known falling replacement still appends after an exit when allowed");
        }
        private static void StadiumAndStructurePlanning()
        {
            var row = LevelSimulationEngineTests.Stadium(StadiumTargetPattern.Row);
            var column = LevelSimulationEngineTests.Stadium(StadiumTargetPattern.Column);
            var structure = new SimulationPiece("parking-structure-3", BoardPieceKind.ParkingStructure, durability: 3);
            var clear = new SimulationObjective(LevelObjectiveType.RemoveAllBreakables, 0);
            var board = new SimulationPiece[4, 3];
            board[0, 0] = row; board[1, 0] = column; board[2, 0] = row; board[3, 0] = structure;
            var state = State(board, moves: 1, queue: new[] { row, T(9), T(9) }, goals: new[] { clear });
            var observation = new LevelSimulationObservation(state);
            var belief = LevelBotPolicy.BuildBelief(observation);
            var finiteGoal = observation.Objectives[0];
            // Count alone is not proof that all authored pieces are gone in the belief.
            belief.BreakablesRemoved = finiteGoal.Target;
            Check(!LevelBotPolicy.Met(belief, finiteGoal), "finite clear requires structures to be absent despite a sufficient count");
            Check(LevelBotPolicy.Met(belief, new SimulationObjective(LevelObjectiveType.RemoveAllBreakables, 1, true)),
                "explicit removal target may be met while a structure remains");
            foreach (BotPolicyMode mode in Enum.GetValues(typeof(BotPolicyMode)))
            {
                var decision = Choose(state, mode);
                Legal(state, decision);
                Check(decision.Action.Kind == SimulationActionKind.ActivateStadium && decision.Action.Column != 1 &&
                    decision.Candidates[0].Value.Wins == 0 && decision.Candidates[0].Value.Progress > 0,
                    "prefer an effective partial hit over a wasted tap, without declaring a win");
            }
            for (int i = 0; i < 2; i++)
            {
                var decision = Choose(state);
                Check(LevelSimulationEngine.Apply(state, decision.Action) && state.BreakablesRemoved == 0 && state.Score == 0 &&
                    state.Board[3, 0].Durability == 2 - i && state.MovesRemaining == 1,
                    "partial hit stays uncredited and consumes no move");
            }
            Check(Choose(state, horizon: 2).Candidates[0].Value.Wins == 0,
                "placing a queued Stadium on the final move cannot be followed by activation");
            state.MovesRemaining = 2;
            var setup = Choose(state, horizon: 2);
            Check(setup.Action.Kind == SimulationActionKind.Place && setup.Candidates[0].Value.Wins == 1,
                "place the queued Stadium in a useful lane before it can activate");
            Check(LevelSimulationEngine.Apply(state, setup.Action), "queued Stadium placement legal");
            var finish = Choose(state);
            Check(finish.Action.Kind == SimulationActionKind.ActivateStadium && LevelSimulationEngine.Apply(state, finish.Action) &&
                state.Outcome == SimulationOutcome.Won && state.Score == 50 && state.Placements == 1 && state.StadiumActivations == 3,
                "final hit awards one removal and wins with placement-only move accounting");
        }
        private static void GoalsAndPlanning()
        {
            var board = new SimulationPiece[5, 3]; board[0, 0] = B(1); board[0, 1] = T(1); board[1, 0] = T(1);
            board[3, 0] = T(1); board[4, 0] = T(2);
            var goals = new[] { new SimulationObjective(LevelObjectiveType.ReachScore, 20), new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 3),
                new SimulationObjective(LevelObjectiveType.RemoveAllBreakables, 1, true) };
            var s = State(board, goals: goals); s.Score = 20;
            var decision = Choose(s); Legal(s, decision);
            Check(decision.Action.Column == 1 && decision.Candidates[0].Value.Wins == 1, "AND objective victory beats surplus-score chain");
            board = new SimulationPiece[5, 3]; board[0, 0] = T(3); board[0, 1] = B(1); board[1, 0] = T(2); board[4, 0] = T(1);
            goals = new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 4), new SimulationObjective(LevelObjectiveType.RemoveAllBreakables, 1, true) };
s = State(board, queue: new[] { T(1), T(1), T(9) }, goals: goals);
            var greedy = LevelSearchBot.ChooseGreedy(new LevelSimulationObservation(s));
            var deep = Choose(s, horizon: 2); Legal(s, deep);
            Check(greedy.Action.Column == 3, "greedy takes immediate match");
            Check(deep.Action.Column == 1 && deep.Candidates[0].Value.Wins == 1, "two-placement planning chooses objective cascade");
            var oracle = OracleWinningFirstActions(s, 2);
            Check(oracle.Contains(deep.Action.ToString()) && !oracle.Contains(greedy.Action.ToString()), "tiny exhaustive oracle validates planning choice");
            s = State(new SimulationPiece[3, 3], queue: new[] { T(1), T(9), LevelSimulationEngineTests.Falling },
                goals: new[] { new SimulationObjective(LevelObjectiveType.RemoveAllFallingUnbreakables, 0) });
            decision = Choose(s, horizon: 2);
            foreach (var candidate in decision.Candidates) Check(candidate.Value.Wins == 0, "finite future ordered removal cannot be silently completed");
            var clone = s.Clone(); clone.Score = int.MaxValue;
            Check(Choose(clone).Candidates[0].Value.Wins == 0, "surplus score cannot complete unrelated removal goal");
        }
        private static HashSet<string> OracleWinningFirstActions(LevelSimulationState root, int depth)
        {
            var result = new HashSet<string>();
            foreach (var action in LevelBotPolicy.Actions(root, false))
            {
                var copy = root.Clone(); LevelSimulationEngine.Apply(copy, action, false);
                if (OracleWin(copy, depth - 1)) result.Add(action.ToString());
            }
            return result;
        }
        private static bool OracleWin(LevelSimulationState state, int depth)
        {
            if (state.Outcome == SimulationOutcome.Won) return true;
            if (state.Outcome != SimulationOutcome.Playing || depth <= 0) return false;
            foreach (var action in LevelBotPolicy.Actions(state, false))
            {
                var copy = state.Clone(); LevelSimulationEngine.Apply(copy, action, false); if (OracleWin(copy, depth - 1)) return true;
            }
            return false;
        }
private static void BoostersAndInformation()
{
    var board = new SimulationPiece[3, 3]; board[0, 0] = T(5); board[1, 0] = T(4);
    var goals = new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 6), new SimulationObjective(LevelObjectiveType.ReachScore, 60) };
    var s = State(board, moves: 1, goals: goals, inventory: new[] { 0, 1, 0, 0 });
    var winningActions = new HashSet<string>();
    foreach (var action in LevelBotPolicy.Actions(s, true))
    {
        var candidate = s.Clone(); LevelSimulationEngine.Apply(candidate, action, false);
        if (candidate.Outcome == SimulationOutcome.Won) winningActions.Add(action.ToString());
    }
    Check(winningActions.Count == 1, "tiny exhaustive booster oracle has one winning target");
    foreach (var mode in new[] { BotPolicyMode.Emergency, BotPolicyMode.SearchSelected })
{
        var decision = Choose(s, mode); Legal(s, decision);
        Check(decision.Action.Kind == SimulationActionKind.LevelUp && decision.Action.Column == 1 && decision.Action.Row == 0, "level-up best target " + mode);
        Check(winningActions.Contains(decision.Action.ToString()), "booster search agrees with exhaustive oracle " + mode);
        var copy = s.Clone(); LevelSimulationEngine.Apply(copy, decision.Action, false);
Check(copy.Outcome == SimulationOutcome.Won && copy.Inventory[1] == 0 && copy.Placements == 0, "virtual booster wins without placement");
    }
    var none = Choose(s); foreach (var candidate in none.Candidates) Check(candidate.Action.Kind == SimulationActionKind.Place, "no-booster policy ignores inventory");
    board = new SimulationPiece[3, 3]; board[1, 0] = T(1);
    s = State(board, goals: new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 2) }, inventory: new[] { 1, 1, 1, 1 });
    foreach (var mode in new[] { BotPolicyMode.Emergency, BotPolicyMode.SearchSelected })
        Check(Choose(s, mode).Action.Kind == SimulationActionKind.Place, "save boosters when normal placement wins " + mode);
    board = new SimulationPiece[3, 3]; for (int c = 0; c < 3; c++) for (int r = 0; r < 3; r++) board[c, r] = T(2);
    s = State(board, goals: new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 3) }, inventory: new[] { 1, 0, 0, 0 });
    var rescue = Choose(s, BotPolicyMode.Emergency, 2); Legal(s, rescue);
    Check(rescue.Action.Kind == SimulationActionKind.Delete, "pre-failure delete rescue");
    var rescued = s.Clone(); LevelSimulationEngine.Apply(rescued, rescue.Action, false);
    Check(rescued.Outcome == SimulationOutcome.Won, "delete support cascade wins");
    board = new SimulationPiece[3, 3]; board[1, 0] = T(2);
    s = State(board, moves: 1, queue: new[] { T(1), T(1), T(9) }, goals: new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 3) }, inventory: new[] { 0, 0, 0, 1 });
    var extra = Choose(s, BotPolicyMode.Emergency, 2); Legal(s, extra);
    Check(extra.Action.Kind == SimulationActionKind.ExtraTurns && extra.Candidates[0].Value.Wins == 1, "+3 enables two-placement win");
    InformationValue();
}
private static void InformationValue()
{
    var board = new SimulationPiece[5, 3]; board[0, 0] = T(1); board[2, 0] = T(2);
    board[1, 2] = LevelSimulationEngineTests.Fixed; board[3, 2] = LevelSimulationEngineTests.Fixed; board[4, 2] = LevelSimulationEngineTests.Fixed;
    var weights = new[] { new SimulationWeight(T(1), 1), new SimulationWeight(T(2), 1) };
var goals = new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 3) };
    var s = State(board, moves: 3, queue: new[] { T(1), LevelSimulationEngineTests.Falling, T(1) }, goals: goals, inventory: new[] { 0, 0, 1, 0 }, weights: weights);
    var other = s.Clone(); other.Queue[2] = new SimulationQueueToken(T(2), 2); other.EnvironmentRandom.NextUnit();
var normal = Choose(s, horizon: 3); var sameNormal = Choose(other, horizon: 3);
    Check(Signature(normal) == Signature(sameNormal), "hidden third cannot change normal decision");
    var reveal = Choose(s, BotPolicyMode.SearchSelected, 3); var sameReveal = Choose(other, BotPolicyMode.SearchSelected, 3);
    Check(Signature(reveal) == Signature(sameReveal), "purchase evaluated before hidden reveal");
    Check(reveal.Action.Kind == SimulationActionKind.LookAhead && reveal.Candidates[0].Value.Wins == 1, "look-ahead contingent win: " + Signature(reveal));
    Check(normal.Candidates[0].Value.Wins == 0.5, "average over hidden outcomes, not clairvoyant max: " + Signature(normal));
    s.LookAheadTurns = 3; other.LookAheadTurns = 3;
    var visibleOne = Choose(s, horizon: 3); var visibleTwo = Choose(other, horizon: 3);
    Check(visibleOne.Action.Column == 2 && visibleTwo.Action.Column == 0, "reveal changes placement: " + visibleOne.Action + "/" + visibleTwo.Action);
    Check(visibleOne.Candidates[0].Value.Wins == 1 && visibleTwo.Candidates[0].Value.Wins == 1, "contingent placements both win");
}
private static string Signature(BotDecision decision)
{
    var values = new List<string>();
    foreach (var c in decision.Candidates) values.Add(c.Action + ":" + c.Value.Wins.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
        ":" + c.Value.Survival.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ":" + c.Value.Progress.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
        ":" + c.Value.Cost.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ":" + c.Value.Utility.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
    return string.Join(";", values);
}
private static void Boundaries()
{
    var board = new SimulationPiece[3, 3]; var weights = new List<SimulationWeight>();
    for (int i = 1; i <= 6; i++) weights.Add(new SimulationWeight(T(i), i));
    var first = State(board, queue: new[] { T(1), T(2), T(7) }, weights: weights.ToArray());
    var second = State(board, queue: new[] { T(1), T(2), T(8) }, weights: weights.ToArray());
    second.QueueCursor = 999; second.EnvironmentRandom.NextUnit();
    for (uint seed = 10; seed < 16; seed++)
    {
        var settings = new BotSearchSettings(2, 300, 3, 4);
        var a = LevelSearchBot.Choose(new LevelSimulationObservation(first), settings: settings, policySeed: seed);
        var b = LevelSearchBot.Choose(new LevelSimulationObservation(second), settings: settings, policySeed: seed);
        Check(Signature(a) == Signature(b), "hidden authored sequence/cursor/RNG omitted, seed=" + seed);
        Check(Signature(a) == Signature(LevelSearchBot.Choose(new LevelSimulationObservation(first), settings: settings, policySeed: seed)), "same seed repeats exact decisions");
        Check(a.Nodes <= settings.NodeBudget && a.CacheHits > 0, "node cap/cache accounting");
    }
    var low = LevelSearchBot.Choose(new LevelSimulationObservation(first), settings: new BotSearchSettings(4, 1));
    Check(low.HasAction && low.Nodes == 1 && low.BudgetLimited, "one-node budget returns legal tagged fallback");
    Check(LevelSimulationEngine.IsLegal(first, low.Action), "low-budget action legal");
    var cancelled = LevelSearchBot.Choose(new LevelSimulationObservation(first), cancel: () => true);
    Check(cancelled.Cancelled && !cancelled.HasAction && cancelled.Nodes == 0, "cancel before search");
    var timed = LevelSearchBot.Choose(new LevelSimulationObservation(first), settings: new BotSearchSettings(timeLimitMilliseconds: 1),
        cancel: () => { System.Threading.Thread.Sleep(5); return false; });
    Check(timed.TimedOut && !timed.HasAction && timed.Nodes == 0, "explicit time guard stops expensive callbacks");
    var terminal = first.Clone(); terminal.Outcome = SimulationOutcome.BoardFull;
    Check(!Choose(terminal, BotPolicyMode.SearchSelected).HasAction, "no post-loss booster resurrection");
    terminal.Outcome = SimulationOutcome.MovesLimit;
    Check(!Choose(terminal, BotPolicyMode.SearchSelected).HasAction, "no automatic continues in bot policy");
    terminal.Outcome = SimulationOutcome.Won;
    Check(!Choose(terminal).HasAction, "stop on victory");
    var unlimited = State(board, moves: 0, inventory: new[] { 0, 0, 0, 1 });
    foreach (var c in Choose(unlimited, BotPolicyMode.SearchSelected).Candidates) Check(c.Action.Kind != SimulationActionKind.ExtraTurns, "do not waste +3 on unlimited level");
    var pruned = LevelSearchBot.Choose(new LevelSimulationObservation(first), settings: new BotSearchSettings(3, 300, 1));
    Check(pruned.Note.Contains("Beam-pruned"), "pruning disclosed");
    var finite = State(board, inventory: new[] { 20, 20, 20, 20 });
    var limited = LevelSearchBot.Choose(new LevelSimulationObservation(finite), BotPolicyMode.SearchSelected, new BotSearchSettings(4, 30, 2, 2, 2));
    Check(limited.Nodes <= 30 && limited.HasAction, "large inventory cannot cause unbounded booster-only search");
}
        public static string Benchmarks()
        {
            var lines = new List<string>();
            foreach (int size in new[] { 3, 7 })
            {
                var board = new SimulationPiece[size, size];
                if (size == 7) for (int c = 0; c < size; c++) for (int r = 0; r < size; r++) board[c, r] = T((c * 3 + r) % 6 + 1);
                else { board[0, 0] = T(2); board[1, 0] = T(1); }
                var weights = new List<SimulationWeight>(); for (int i = 1; i <= 6; i++) weights.Add(new SimulationWeight(T(i), 1));
                var s = State(board, queue: new[] { T(1), T(2), T(9) }, inventory: new[] { 1, 1, 1, 1 }, weights: weights.ToArray(),
                    goals: new[] { new SimulationObjective(LevelObjectiveType.ReachScore, 2000), new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 9) });
                string before = s.ExactKey();
                foreach (var mode in new[] { BotPolicyMode.None, BotPolicyMode.Emergency, BotPolicyMode.SearchSelected })
                {
                    var decision = LevelSearchBot.Choose(new LevelSimulationObservation(s), mode);
                    if (decision.Nodes > 2000 || s.ExactKey() != before || (decision.HasAction && !LevelSimulationEngine.IsLegal(s, decision.Action)))
                        throw new InvalidOperationException("Synthetic benchmark violated safety/legality/budget.");
                    lines.Add(size + "x" + size + " " + mode + ": " + (decision.HasAction ? decision.Action.ToString() : "no action") +
                        "; " + decision.Milliseconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " ms; nodes=" + decision.Nodes +
                        "; cache hits=" + decision.CacheHits + "; budget limited=" + decision.BudgetLimited);
                }
            }
            return string.Join("\n", lines);
        }
}
}
