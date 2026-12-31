using System;
using System.Collections.Generic;
using System.Diagnostics;
using Gameplay;

namespace CityBlocks.LevelSimulation
{
    internal sealed class LevelSearchBot
    {
        internal const string Version = "visible-expectimax-v3-structure-refills";
        private readonly LevelSimulationObservation _root;
        private readonly BotSearchSettings _settings;
        private readonly BotPolicyMode _mode;
        private readonly uint _seed;
        private readonly Func<bool> _cancel;
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private readonly Dictionary<string, LevelSimulationState> _transitions = new Dictionary<string, LevelSimulationState>();
        private readonly Dictionary<string, BotValue> _values = new Dictionary<string, BotValue>();
        private int _nodes, _hits, _candidateEnd;
        private bool _limited, _timeout, _cancelled, _pruned;
        private readonly struct Chance
        {
            internal readonly SimulationPiece Piece;
            internal readonly double Probability;
            internal Chance(SimulationPiece piece, double probability) { Piece = piece; Probability = probability; }
        }
        private LevelSearchBot(LevelSimulationObservation root, BotPolicyMode mode, BotSearchSettings settings, uint seed, Func<bool> cancel)
        { _root = root; _mode = mode; _settings = settings; _seed = seed; _cancel = cancel; _candidateEnd = settings.NodeBudget; }
        private bool Stopped()
        {
            if (_cancel != null && _cancel()) _cancelled = true;
            if (_settings.TimeLimitMilliseconds > 0 && _watch.Elapsed.TotalMilliseconds >= _settings.TimeLimitMilliseconds) _timeout = true;
            return _cancelled || _timeout;
        }
        private static bool NeedsChance(LevelSimulationState state, SimulationAction action) => action.Kind == SimulationActionKind.LookAhead ||
            (action.Kind == SimulationActionKind.Place && state.LookAheadTurns != 1);
        private List<Chance> Chances(LevelSimulationState state, SimulationAction action)
        {
            if (!NeedsChance(state, action)) return new List<Chance> { new Chance(null, 1) };
            var positive = new List<SimulationWeight>(); double total = 0;
            // Approximate unseen entries with ordinary refill sources, never with a falling replacement draw.
            foreach (var w in state.Definition.Weighted)
                if (w.Weight > 0 && w.Piece.Kind != BoardPieceKind.FallingUnbreakable) { positive.Add(w); total += w.Weight; }
            var result = new List<Chance>();
            if (positive.Count == 0) return new List<Chance> { new Chance(state.Definition.SelectWeighted(0, excludeFalling: true), 1) };
            if (positive.Count <= _settings.ChanceSamples)
            { foreach (var w in positive) result.Add(new Chance(w.Piece, w.Weight / total)); return result; }
            uint hash = _seed; unchecked { foreach (char c in state.ExactKey()) hash = (hash ^ c) * 16777619u; }
            double offset = new LevelSimulationRandom(hash).NextUnit();
            for (int i = 0; i < _settings.ChanceSamples; i++)
            {
                var p = state.Definition.SelectWeighted((i + offset) / _settings.ChanceSamples, excludeFalling: true);
                int found = result.FindIndex(x => x.Piece.Id == p.Id);
                if (found < 0) result.Add(new Chance(p, 1.0 / _settings.ChanceSamples));
                else result[found] = new Chance(p, result[found].Probability + 1.0 / _settings.ChanceSamples);
            }
            return result;
        }
        private LevelSimulationState Transition(LevelSimulationState source, SimulationAction action, SimulationPiece reveal)
        {
            string key = source.ExactKey() + "|action=" + action + "|reveal=" + reveal?.Id;
            if (_transitions.TryGetValue(key, out var cached)) { _hits++; return cached; }
            if (Stopped() || _nodes >= _settings.NodeBudget || _nodes >= _candidateEnd) { _limited = true; return null; }
            _nodes++;
            var next = source.Clone(); next.Trace.Clear();
            int visible = source.LookAheadTurns > 0 ? 3 : 2;
            if (next.Queue.Count > visible) next.Queue.RemoveRange(visible, next.Queue.Count - visible);
            if (action.Kind == SimulationActionKind.LookAhead && next.Queue.Count < 3) next.Queue.Add(new SimulationQueueToken(reveal, -1));
            if (!LevelSimulationEngine.Apply(next, action, false)) throw new InvalidOperationException("Bot generated an illegal action.");
            if (action.Kind == SimulationActionKind.Place && reveal != null)
            {
                int index = next.LookAheadTurns > 0 ? 2 : source.LookAheadTurns == 0 ? 1 : -1;
                if (index >= 0) next.Queue[index] = new SimulationQueueToken(reveal, -1);
            }
            visible = next.LookAheadTurns > 0 ? 3 : 2;
            if (next.Queue.Count > visible) next.Queue.RemoveRange(visible, next.Queue.Count - visible);
            if (action.IsBoardAction || action.Kind == SimulationActionKind.Delete || action.Kind == SimulationActionKind.LevelUp)
                LevelBotPolicy.ResolveOutcome(next, _root);
            _transitions[key] = next;
            return next;
        }
        private bool AllowBoosters(LevelSimulationState state, int boosterActionsLeft)
        {
            if (_mode == BotPolicyMode.None || boosterActionsLeft <= 0) return false;
            if (_mode == BotPolicyMode.SearchSelected) return true;
            if (state.Definition.MoveLimit > 0 && state.MovesRemaining <= 1) return true;
            var boardMoves = LevelBotPolicy.Actions(state, false); if (boardMoves.Count == 0) return true;
            // Immediate failure depends on the visible current/next pieces, not hidden draws.
            foreach (var action in boardMoves)
            {
                var next = Transition(state, action, NeedsChance(state, action) ? state.Definition.SelectWeighted(0.5, excludeFalling: true) : null);
                if (next != null && (next.Outcome == SimulationOutcome.Playing || next.Outcome == SimulationOutcome.Won)) return false;
            }
            return true;
        }
        private BotValue ActionValue(LevelSimulationState state, SimulationAction action, int depth, int boostersLeft)
        {
            var value = new BotValue();
            foreach (var chance in Chances(state, action))
            {
                var next = Transition(state, action, chance.Piece);
                BotValue branch;
                if (next == null) branch = LevelBotPolicy.Evaluate(state, _root);
                else
                {
                    int remainingDepth = depth - (action.IsBoardAction ? 1 : 0);
                    int remainingBoosters = boostersLeft - (action.IsBoardAction ? 0 : 1);
                    branch = remainingDepth <= 0 || Stopped() ? LevelBotPolicy.Evaluate(next, _root) : Search(next, remainingDepth, remainingBoosters);
                    if (depth == 1 || next.Outcome != SimulationOutcome.Playing)
                        branch = new BotValue(branch.Wins, branch.Survival, branch.Progress, branch.Cost,
                            branch.Utility + LevelBotPolicy.SetupPreference(state, next, action));
                }
                value = BotValue.Add(value, branch, chance.Probability);
            }
            return value;
        }
        private BotValue Search(LevelSimulationState state, int depth, int boostersLeft)
        {
            var leaf = LevelBotPolicy.Evaluate(state, _root);
            if (Stopped() || state.Outcome != SimulationOutcome.Playing || depth <= 0 || _nodes >= _candidateEnd) return leaf;
            string key = state.ExactKey() + "|depth=" + depth + "|boosters=" + boostersLeft;
            if (_values.TryGetValue(key, out var cached)) { _hits++; return cached; }
            var actions = LevelBotPolicy.Actions(state, AllowBoosters(state, boostersLeft));
            if (actions.Count == 0) return new BotValue(0, 0, leaf.Progress, leaf.Cost, leaf.Utility);
            var ranked = new List<BotCandidate>();
            foreach (var action in actions)
            {
                // Booster-only paths are finite even though they do not consume placement depth.
                var estimate = ActionValue(state, action, 1, 0);
                ranked.Add(new BotCandidate(action, estimate, ""));
            }
            ranked.Sort((a, b) => { int v = b.Value.CompareTo(a.Value); return v != 0 ? v : LevelBotPolicy.CompareActions(a.Action, b.Action); });
            int count = Math.Min(_settings.BeamWidth, ranked.Count); if (count < ranked.Count) _pruned = true;
            BotValue best = ranked[0].Value;
            for (int i = 0; i < count; i++)
            {
                if (Stopped() || _nodes >= _candidateEnd) { _limited = true; break; }
                var candidate = ActionValue(state, ranked[i].Action, depth, boostersLeft);
                if (i == 0 || candidate.CompareTo(best) > 0) best = candidate;
            }
            if (!Stopped() && _nodes < _candidateEnd) _values[key] = best;
            return best;
        }
        internal static BotDecision Choose(LevelSimulationObservation observation, BotPolicyMode mode = BotPolicyMode.None,
            BotSearchSettings settings = null, uint policySeed = 12345, Func<bool> cancel = null)
        {
            return new LevelSearchBot(observation, mode, settings ?? new BotSearchSettings(), policySeed, cancel).Decide();
        }
        internal static BotDecision ChooseGreedy(LevelSimulationObservation observation, BotPolicyMode mode = BotPolicyMode.None, uint policySeed = 12345)
        { return Choose(observation, mode, new BotSearchSettings(1, 2000, 3, 4, 0), policySeed); }
        private BotDecision Decide()
        {
            var candidates = new List<BotCandidate>();
            if (_root == null) throw new ArgumentNullException(nameof(_root));
            var state = LevelBotPolicy.BuildBelief(_root);
            if (state.Outcome == SimulationOutcome.Playing && !Stopped())
            {
                var actions = LevelBotPolicy.Actions(state, AllowBoosters(state, _settings.BoosterActionLimit));
                // Every root action gets a one-ply estimate before deepening. Root actions are not beam-pruned.
                foreach (var action in actions)
                {
                    if (Stopped() || _nodes >= _settings.NodeBudget) { _limited = true; break; }
                    var value = ActionValue(state, action, 1, _settings.BoosterActionLimit);
                    candidates.Add(new BotCandidate(action, value, ""));
                }
                for (int depth = 2; depth <= _settings.Horizon; depth++)
                {
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        if (Stopped() || _nodes >= _settings.NodeBudget) { _limited = true; break; }
                        int remaining = _settings.NodeBudget - _nodes;
                        _candidateEnd = _nodes + Math.Max(1, remaining / (candidates.Count - i));
                        var value = ActionValue(state, candidates[i].Action, depth, _settings.BoosterActionLimit);
                        candidates[i] = new BotCandidate(candidates[i].Action, value, "");
                    }
                    _candidateEnd = _settings.NodeBudget;
                    if (Stopped() || _nodes >= _settings.NodeBudget) break;
                }
            }
            for (int i = 0; i < candidates.Count; i++) candidates[i] = new BotCandidate(candidates[i].Action, candidates[i].Value,
                LevelBotPolicy.Explain(candidates[i].Action, candidates[i].Value, _limited || _pruned));
            return new BotDecision(candidates, _nodes, _hits, _limited, _timeout, _cancelled, _watch.Elapsed.TotalMilliseconds,
                "Player-visible queue only; unknown future entries use weighted-source sampling, not the authored future. " +
                "Winning fractions describe this search horizon, not human difficulty. " + (_pruned ? "Beam-pruned. " : "") +
                (_limited ? "Node/branch budget limited. " : "") + (_timeout ? "Time guard stopped search. " : ""));
        }
    }
}
