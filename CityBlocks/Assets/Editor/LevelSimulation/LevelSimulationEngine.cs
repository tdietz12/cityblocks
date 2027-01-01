using System;
using System.Collections.Generic;
using Gameplay;

namespace CityBlocks.LevelSimulation
{
    internal static class LevelSimulationEngine
    {
        internal const string Version = "numeric-engine-v14-continue-moves";
        internal static LevelSimulationState Create(LevelSimulationDefinition d, uint seed, int[] inventory = null)
        {
var s = new LevelSimulationState(d, seed);
            if (inventory != null)
            {
                if (inventory.Length != 4) throw new ArgumentException("Four booster counts required.");
                for (int i = 0; i < 4; i++) { if (inventory[i] < 0) throw new ArgumentException("Negative inventory."); s.Inventory[i] = inventory[i]; }
            }
            for (int r = 0; r < d.Rows; r++) for (int c = 0; c < d.Columns; c++)
            {
                var p = d.StartingAt(c, r); if (p == null) continue;
s.Board[c, r] = new SimulationCell(p, ++s.NextIdentity, "board:" + c + ":" + r);
                if (p.Kind == BoardPieceKind.Tower) s.HighestLevel = Math.Max(s.HighestLevel, p.Level);
            }
            FillQueue(s);
            EnqueueFallingUnbreakableReplacement(s);
            Settle(s); // Initial settlement alone does not auto-complete objectives.
            if (d.Zones.Count > 0 && BoardFull(s)) Evaluate(s); // Runtime checks board-full when play begins.
            return s;
        }
        private static void FillQueue(LevelSimulationState s)
        {
            while (s.Queue.Count < 3)
            {
                bool goalAllowsFalling = FallingUnbreakableGoalAllowsQueueing(s);
                bool excludeFalling = !goalAllowsFalling || HasActiveFallingUnbreakable(s);
                int index = s.QueueCursor;
                while (!goalAllowsFalling && IsOrderedFallingUnbreakable(s, index)) index++;
                bool deferred = excludeFalling && IsOrderedFallingUnbreakable(s, index);
                bool ordered = !deferred && index < s.Definition.Ordered.Count;
                var p = ordered ? s.Definition.Ordered[index] : s.Definition.SelectWeighted(s.EnvironmentRandom.NextUnit(), excludeFalling: true);
                s.Queue.Add(new SimulationQueueToken(p, ordered ? index : -1));
                if (!deferred) s.QueueCursor = index + 1;
            }
        }
        private static bool IsOrderedFallingUnbreakable(LevelSimulationState s, int index) =>
            index < s.Definition.Ordered.Count && s.Definition.Ordered[index].Kind == BoardPieceKind.FallingUnbreakable;

        private static bool HasActiveFallingUnbreakable(LevelSimulationState s)
        {
            foreach (var token in s.Queue)
                if (token.Piece.Kind == BoardPieceKind.FallingUnbreakable) return true;
            foreach (var cell in s.Board)
                if (cell?.Piece.Kind == BoardPieceKind.FallingUnbreakable) return true;
            return false;
        }
        private static void EnqueueFallingUnbreakableReplacement(LevelSimulationState s)
        {
            if (!FallingUnbreakableGoalAllowsQueueing(s) || HasActiveFallingUnbreakable(s)) return;
            if (IsOrderedFallingUnbreakable(s, s.QueueCursor))
            {
                int index = s.QueueCursor++;
                s.Queue.Add(new SimulationQueueToken(s.Definition.Ordered[index], index));
            }
            else if (s.Definition.FallingUnbreakableReplacement != null)
                s.Queue.Add(new SimulationQueueToken(s.Definition.FallingUnbreakableReplacement, -1));
        }
        private static bool FallingUnbreakableGoalAllowsQueueing(LevelSimulationState s)
        {
            // Search has a visible count, but not the hidden ordered entries or their provenance.
            if (s.ObservedFallingRemovalTarget.HasValue) return s.FallingRemoved < s.ObservedFallingRemovalTarget.Value;

            bool hasFallingObjective = false;
            foreach (var goal in s.Definition.Objectives)
            {
                if (goal.Type != LevelObjectiveType.RemoveAllFallingUnbreakables) continue;
                hasFallingObjective = true;
                if (goal.UseTarget)
                {
                    if (s.FallingRemoved < goal.Target) return true;
                }
                else
                {
                    if (s.FallingRemoved < s.Definition.RequiredFallingIds.Count) return true;
                    foreach (var id in s.Definition.RequiredFallingIds)
                        if (!s.RemovedRequired.Contains(id)) return true;
                }
            }
            return !hasFallingObjective;
        }
        internal static bool CanPlace(LevelSimulationState s, int c)
        {
            if (s.Outcome != SimulationOutcome.Playing || c < 0 || c >= s.Definition.Columns || s.Queue.Count == 0 ||
                (s.Definition.MoveLimit > 0 && s.MovesRemaining <= 0)) return false;
            if (s.IsLocked(c, s.Definition.Rows - 1)) return false;
            var top = s.Board[c, s.Definition.Rows - 1];
            return top == null || (top.Piece.Kind == BoardPieceKind.Tower && s.Queue[0].Piece.Kind == BoardPieceKind.Tower && top.Level == s.Queue[0].Piece.Level);
        }
        internal static bool IsLegal(LevelSimulationState s, SimulationAction a)
        {
            if (a.Kind == SimulationActionKind.Continue) return s.Outcome == SimulationOutcome.MovesLimit && s.Definition.MoveLimit > 0;
            if (s.Outcome != SimulationOutcome.Playing) return false;
            if (a.Kind == SimulationActionKind.Place) return CanPlace(s, a.Column);
            if (a.Kind == SimulationActionKind.ActivateStadium)
                return HasMovesRemaining(s) && a.Column >= 0 && a.Column < s.Definition.Columns &&
                    a.Row >= 0 && a.Row < s.Definition.Rows && !s.IsLocked(a.Column, a.Row) && s.Board[a.Column, a.Row]?.Piece.Kind == BoardPieceKind.Stadium;
            int slot = (int)a.Kind - 1;
            if (slot < 0 || slot >= 4 || s.Inventory[slot] <= 0) return false;
            if (a.Kind == SimulationActionKind.LookAhead) return s.LookAheadTurns == 0 && HasMovesRemaining(s);
            if (a.Kind == SimulationActionKind.ExtraTurns) return true; // Runtime can consume it on unlimited levels but grants nothing.
            return a.Column >= 0 && a.Column < s.Definition.Columns && a.Row >= 0 && a.Row < s.Definition.Rows &&
                !s.IsLocked(a.Column, a.Row) && s.Board[a.Column, a.Row]?.Piece.Kind == BoardPieceKind.Tower;
        }
        private static bool HasMovesRemaining(LevelSimulationState s) => s.Definition.MoveLimit == 0 || s.MovesRemaining > 0;

        internal static bool Apply(LevelSimulationState s, SimulationAction a, bool recordTrace = true)
        {
            if (!IsLegal(s, a)) return false;
            string before = recordTrace ? s.ExactKey() : null;
            bool accepted = ApplyCore(s, a);
            if (accepted && recordTrace) s.Trace.Add(new SimulationTransition(a, before, s));
            return accepted;
        }
        private static bool ApplyCore(LevelSimulationState s, SimulationAction a)
        {
            s.LastMerges.Clear(); s.LastUnlockWaves.Clear(); s.LastAction = a.ToString();
            if (a.Kind == SimulationActionKind.Continue)
            {
                s.Continues++; s.NotionalCoins += s.Continues == 1 ? 500 : s.Continues == 2 ? 1000 : 1500;
                s.MovesRemaining += LevelSession.CoinContinueMoves; s.Outcome = SimulationOutcome.Playing; return true;
            }
            if (a.Kind == SimulationActionKind.Place) Place(s, a.Column);
            else if (a.Kind == SimulationActionKind.ActivateStadium) ActivateStadium(s, a.Column, a.Row);
            else
            {
                int slot = (int)a.Kind - 1; s.Inventory[slot]--; s.UsedInventory[slot]++;
                switch (a.Kind)
                {
                    case SimulationActionKind.Delete: s.Board[a.Column, a.Row] = null; break;
                    case SimulationActionKind.LevelUp: s.Board[a.Column, a.Row].Level++; s.Board[a.Column, a.Row].MergeRequested = true; break;
                    case SimulationActionKind.LookAhead: s.LookAheadTurns = 3; return true;
                    case SimulationActionKind.ExtraTurns: if (s.Definition.MoveLimit > 0) s.MovesRemaining += 3; return true;
                }
            }
            Settle(s); Evaluate(s); return true;
        }
        private static void ActivateStadium(LevelSimulationState s, int sourceColumn, int sourceRow)
        {
            var pattern = s.Board[sourceColumn, sourceRow].Piece.StadiumPattern;
            var upgrades = new List<SimulationCell>();
            var breakables = new List<(int c, int r)>();
            for (int c = 0; c < s.Definition.Columns; c++)
                for (int r = 0; r < s.Definition.Rows; r++)
                {
                    if (s.IsLocked(c, r) || !BoardObstacle.StadiumTargetsOffset(pattern, c - sourceColumn, r - sourceRow)) continue;
                    var target = s.Board[c, r];
                    if (target?.Piece.Kind == BoardPieceKind.Tower && target.Level < int.MaxValue) upgrades.Add(target);
                    else if (target != null && BoardPieceDefinition.IsBreakableForObjectives(target.Piece.Kind)) breakables.Add((c, r));
                }

            s.Board[sourceColumn, sourceRow] = null;
            s.StadiumActivations++;
            foreach (var tower in upgrades)
            {
                tower.Level++;
                s.HighestLevel = Math.Max(s.HighestLevel, tower.Level);
                tower.MergeRequested = true;
            }
            foreach (var (c, r) in breakables)
            {
                var obstacle = s.Board[c, r];
                // Just like a one-hit structure, a pre-tier replay's zero record is removed immediately.
                if (obstacle.Durability > 1)
                {
                    obstacle.Durability--;
                    continue;
                }
                s.Board[c, r] = null;
                Remove(s, obstacle, GameController.StadiumRemovalPoints);
            }
        }
        private static void RecordBoardMove(LevelSimulationState s)
        {
            if (s.Definition.MoveLimit > 0) s.MovesRemaining = Math.Max(0, s.MovesRemaining - 1);
            if (s.LookAheadTurns > 0) s.LookAheadTurns--;
        }
        private static void Place(LevelSimulationState s, int c)
        {
            var token = s.Queue[0]; var p = token.Piece; int topRow = s.Definition.Rows - 1;
            var incoming = new SimulationCell(p, ++s.NextIdentity, token.OrderedIndex < 0 ? null : "queue:" + token.OrderedIndex);
            var top = s.Board[c, topRow];
            if (p.Kind == BoardPieceKind.Tower) s.HighestLevel = Math.Max(s.HighestLevel, p.Level);
            if (top != null)
            {
                s.Board[c, topRow] = incoming; incoming.Level++; incoming.MergeRequested = true;
                Award(s, c, topRow, incoming.Level, 1);
                MergeChain(s, c, topRow, incoming, new List<List<(int c, int r)>> { new List<(int c, int r)> { (c, topRow) } });
            }
            else
            {
                int landing = Landing(s, c, s.Definition.Rows);
                s.Board[c, landing] = incoming; incoming.MergeRequested = p.Kind == BoardPieceKind.Tower;
            }
            s.Placements++;
            s.Queue.RemoveAt(0); FillQueue(s);
            RecordBoardMove(s);
        }
        private static int Landing(LevelSimulationState s, int c, int from)
        {
            int result = from;
            for (int r = from - 1; r >= 0; r--) { if (s.IsLocked(c, r) || s.Board[c, r] != null) break; result = r; }
            return result;
        }
        private static void Remove(LevelSimulationState s, SimulationCell p, int points = GameController.ObstacleRemovalPoints)
        {
            bool breakable = BoardPieceDefinition.IsBreakableForObjectives(p.Piece.Kind);
            if (breakable) s.BreakablesRemoved++;
            else if (p.Piece.Kind == BoardPieceKind.FallingUnbreakable) s.FallingRemoved++;
            if (breakable || p.Piece.Kind == BoardPieceKind.FallingUnbreakable)
                s.Score = (int)Math.Min(int.MaxValue, (long)s.Score + points);
            if (!string.IsNullOrEmpty(p.RequiredId)) s.RemovedRequired.Add(p.RequiredId);
        }
        private static bool Gravity(LevelSimulationState s)
        {
            bool changed = false;
            // Falling obstacles resolve before tower drops, matching ResolveGravity's phases.
            for (int phase = 0; phase < 2; phase++)
                for (int c = 0; c < s.Definition.Columns; c++) for (int r = 0; r < s.Definition.Rows; r++)
                {
                    var p = s.Board[c, r]; if (p == null || s.IsLocked(c, r)) continue;
                    bool exits = p.Piece.Kind == BoardPieceKind.FallingUnbreakable;
                    if (phase == 0 ? !exits && p.Piece.Kind != BoardPieceKind.Stadium : p.Piece.Kind != BoardPieceKind.Tower) continue;
                    int landing = Landing(s, c, r);
                    if (landing != r) { s.Board[c, r] = null; s.Board[c, landing] = p; changed = true; if (phase == 1) p.MergeRequested = true; }
                    if (exits && (landing == 0 || (!s.IsLocked(c, landing - 1) && s.Board[c, landing - 1]?.Piece.Kind == BoardPieceKind.FixedUnbreakable)))
                    {
                        s.Board[c, landing] = null;
                        Remove(s, p);
                        changed = true;
                    }
                }
            return changed;
        }
        private static void Settle(LevelSimulationState s)
        {
            int fallingRemovedBefore = s.FallingRemoved;
            int operations = 0;
            while (++operations < 10000)
            {
                if (Gravity(s)) continue;
                SimulationCell next = null; int nc = 0, nr = 0;
                for (int c = 0; c < s.Definition.Columns; c++) for (int r = 0; r < s.Definition.Rows; r++)
                {
                    var p = s.Board[c, r]; if (p == null || !p.MergeRequested || s.IsLocked(c, r)) continue;
                    if ((next == null || p.Identity < next.Identity) && !HasLargerCompetingMerge(s, c, r, p.Level))
                    { next = p; nc = c; nr = r; }
                }
                if (next == null)
                {
                    if (s.FallingRemoved > fallingRemovedBefore) EnqueueFallingUnbreakableReplacement(s);
                    fallingRemovedBefore = s.FallingRemoved;
                    if (OpenCompletedZones(s)) continue;
                    return;
                }
                next.MergeRequested = false; MergeChain(s, nc, nr, next);
            }
            s.Outcome = SimulationOutcome.Error;
            throw new InvalidOperationException("Simulation settlement operation cap reached.");
        }

        private static bool OpenCompletedZones(LevelSimulationState s)
        {
            ulong wave = 0;
            for (int i = 0; i < s.Definition.Zones.Count; i++)
            {
                ulong bit = 1UL << i;
                var goal = s.Definition.Zones[i].Goal;
                if (s.ObservedZoneBelief && !goal.UseTarget && (goal.Type == LevelObjectiveType.RemoveAllBreakables ||
                    goal.Type == LevelObjectiveType.RemoveAllFallingUnbreakables)) continue;
                if ((s.OpenZones & bit) == 0 && ObjectiveMet(s, goal)) wave |= bit;
            }
            if (wave == 0) return false;
            s.OpenZones |= wave;
            s.LastUnlockWaves.Add(wave);
            void Request(int c, int r)
            {
                if (c >= 0 && c < s.Definition.Columns && r >= 0 && r < s.Definition.Rows &&
                    !s.IsLocked(c, r) && s.Board[c, r]?.Piece.Kind == BoardPieceKind.Tower) s.Board[c, r].MergeRequested = true;
            }
            for (int i = 0; i < s.Definition.Zones.Count; i++)
                if ((wave & (1UL << i)) != 0)
                    foreach (var cell in s.Definition.Zones[i].Cells)
                    {
                        Request(cell.x, cell.y);
                        foreach (var offset in NeighbourOffsets) Request(cell.x + offset.c, cell.y + offset.r);
                    }
            return true;
        }

        private static readonly (int c, int r)[] NeighbourOffsets = { (0, -1), (0, 1), (-1, 0), (1, 0) };

        private static SimulationCell MatchingNeighbour(LevelSimulationState s, int c, int r, int level)
        {
            if (c < 0 || c >= s.Definition.Columns || r < 0 || r >= s.Definition.Rows || s.IsLocked(c, r)) return null;
            var other = s.Board[c, r];
            return other?.Piece.Kind == BoardPieceKind.Tower && other.Level == level ? other : null;
        }

        private static int CountMatches(LevelSimulationState s, int c, int r, int level)
        {
            int count = 0;
            foreach (var offset in NeighbourOffsets)
                if (MatchingNeighbour(s, c + offset.c, r + offset.r, level) != null) count++;
            return count;
        }

        private static bool HasLargerCompetingMerge(LevelSimulationState s, int c, int r, int level)
        {
            int matches = CountMatches(s, c, r, level);
            foreach (var offset in NeighbourOffsets)
            {
                int x = c + offset.c, y = r + offset.r;
                if (MatchingNeighbour(s, x, y, level)?.MergeRequested == true && CountMatches(s, x, y, level) > matches)
                    return true;
            }
            return false;
        }

        private static bool HasGravityAfterMerge(LevelSimulationState s, List<(int c, int r)> footprint)
        {
            foreach (var cell in footprint)
                for (int row = 0; row < s.Definition.Rows; row++)
                {
                    if (s.IsLocked(cell.c, row)) continue;
                    var piece = s.Board[cell.c, row]?.Piece;
                    if (piece == null) continue;
                    bool fallingObstacle = piece.Kind == BoardPieceKind.FallingUnbreakable;
                    if ((piece.Kind == BoardPieceKind.Tower || fallingObstacle || piece.Kind == BoardPieceKind.Stadium) &&
                        Landing(s, cell.c, row) != row) return true;
                    if (fallingObstacle && (row == 0 || (!s.IsLocked(cell.c, row - 1) && s.Board[cell.c, row - 1]?.Piece.Kind == BoardPieceKind.FixedUnbreakable))) return true;
                }
            return false;
        }

        private static void MergeChain(LevelSimulationState s, int c, int r, SimulationCell p, List<List<(int c, int r)>> batches = null)
        {
            if (batches == null) batches = new List<List<(int c, int r)>>();
            if (batches.Count == 0 || !HasGravityAfterMerge(s, batches[batches.Count - 1]))
                while (true)
                {
                    int before = batches.Count;
                    p.MergeRequested = false;
                    Merge(s, c, r, p, batches);
                    if (batches.Count == before || HasGravityAfterMerge(s, batches[before])) break;
                    for (int row = 0; row < s.Definition.Rows; row++)
                        if (s.Board[c, row] == p) { r = row; break; }
                }
            foreach (var footprint in batches) Damage(s, footprint);
            if (batches.Count > 0) p.MergeRequested = true;
        }

        private static void Merge(LevelSimulationState s, int c, int r, SimulationCell p, List<List<(int c, int r)>> batches)
{
            var matches = new List<(int c, int r)>();
            foreach (var offset in NeighbourOffsets)
            {
                int x = c + offset.c, y = r + offset.r;
                if (MatchingNeighbour(s, x, y, p.Level) != null) matches.Add((x, y));
            }
            if (matches.Count == 0) return;
            var footprint = new List<(int c, int r)>(matches) { (c, r) };
            int target = r;
            foreach (var pos in matches) { s.Board[pos.c, pos.r] = null; if (pos.c == c && pos.r == r - 1) target = pos.r; }
            s.Board[c, r] = null; s.Board[c, target] = p; p.Level += matches.Count;
            batches.Add(footprint);
            Award(s, c, target, p.Level, matches.Count); p.MergeRequested = true;
        }
        private static void Damage(LevelSimulationState s, List<(int c, int r)> footprint)
        {
            var visited = new HashSet<(int c, int r)>();
            foreach (var pos in footprint) foreach (var offset in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
            {
                int c = pos.c + offset.Item1, r = pos.r + offset.Item2;
                if (c < 0 || c >= s.Definition.Columns || r < 0 || r >= s.Definition.Rows || s.IsLocked(c, r) || !visited.Add((c, r))) continue;
                var obstacle = s.Board[c, r]; if (obstacle?.Piece.Kind != BoardPieceKind.Breakable) continue;
                if (--obstacle.Durability == 0) { s.Board[c, r] = null; Remove(s, obstacle); }
            }
        }
        private static void Award(LevelSimulationState s, int c, int r, int level, int absorbed)
        {
            int multiplier = s.LastMerges.Count + 1;
            long basePoints = Math.Min(int.MaxValue, Math.Max(0L, (long)level * 10));
            int points = (int)Math.Min(basePoints * multiplier, int.MaxValue - (long)s.Score);
            s.Score += points; s.HighestLevel = Math.Max(s.HighestLevel, level);
            s.LastMerges.Add(new SimulationMergeEvent(c, r, level, absorbed, multiplier, points));
        }
        internal static int ObjectiveCurrent(LevelSimulationState s, SimulationObjective g)
        {
            switch (g.Type)
            {
                case LevelObjectiveType.ReachScore: return s.Score;
                case LevelObjectiveType.ReachTowerLevel: return s.HighestLevel;
                case LevelObjectiveType.RemoveAllBreakables: return s.BreakablesRemoved;
                case LevelObjectiveType.RemoveAllFallingUnbreakables: return s.FallingRemoved;
                default: throw new ArgumentException("Unsupported objective.");
            }
        }
        internal static bool ObjectiveMet(LevelSimulationState s, SimulationObjective g)
        {
            if (g.Type == LevelObjectiveType.ReachScore || g.Type == LevelObjectiveType.ReachTowerLevel || g.UseTarget)
                return ObjectiveCurrent(s, g) >= g.Target;
            var kind = g.Type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable;
            foreach (var id in s.Definition.RequiredIds(kind)) if (!s.RemovedRequired.Contains(id)) return false;
            foreach (var p in s.Board) if (p != null && LevelSimulationDefinition.MatchesRemovalKind(p.Piece.Kind, kind)) return false;
            return true;
        }
        internal static bool BoardFull(LevelSimulationState s)
        {
            if (HasMovesRemaining(s))
                for (int c = 0; c < s.Definition.Columns; c++) for (int r = 0; r < s.Definition.Rows; r++)
                    if (!s.IsLocked(c, r) && s.Board[c, r]?.Piece.Kind == BoardPieceKind.Stadium) return false;
            for (int c = 0; c < s.Definition.Columns; c++)
            {
                if (s.IsLocked(c, s.Definition.Rows - 1)) continue;
                var p = s.Board[c, s.Definition.Rows - 1];
                if (p == null || (p.Piece.Kind == BoardPieceKind.Tower && s.Queue[0].Piece.Kind == BoardPieceKind.Tower && p.Level == s.Queue[0].Piece.Level)) return false;
            }
            return true;
        }
        private static void Evaluate(LevelSimulationState s)
        {
            bool win = true; foreach (var g in s.Definition.Objectives) win &= ObjectiveMet(s, g);
            s.Outcome = win ? SimulationOutcome.Won : BoardFull(s) ? SimulationOutcome.BoardFull :
                s.Definition.MoveLimit > 0 && s.MovesRemaining <= 0 ? SimulationOutcome.MovesLimit : SimulationOutcome.Playing;
            if ((s.Outcome == SimulationOutcome.BoardFull || s.Outcome == SimulationOutcome.MovesLimit) && !s.FirstFailure.HasValue) s.FirstFailure = s.Outcome;
        }
}
}
