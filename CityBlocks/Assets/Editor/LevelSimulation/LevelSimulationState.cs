using System;
using System.Collections.Generic;
using System.Text;
using Gameplay;

namespace CityBlocks.LevelSimulation
{
    internal enum SimulationOutcome { Playing, Won, MovesLimit, BoardFull, Error, Capped }
    internal enum SimulationActionKind { Place, Delete, LevelUp, LookAhead, ExtraTurns, Continue, ActivateStadium }
    internal readonly struct SimulationAction
    {
        internal readonly SimulationActionKind Kind;
        internal readonly int Column, Row;
        internal bool IsBoardMove => Kind == SimulationActionKind.Place;
        internal bool IsBoardAction => IsBoardMove || Kind == SimulationActionKind.ActivateStadium;
        internal SimulationAction(SimulationActionKind kind, int column = 0, int row = 0) { Kind = kind; Column = column; Row = row; }
        public override string ToString() => Kind + ":" + Column + ":" + Row;
    }
    internal sealed class SimulationCell
    {
        internal SimulationPiece Piece;
        internal int Level, Durability, Identity;
        internal bool MergeRequested;
        internal string RequiredId;
        internal SimulationCell(SimulationPiece piece, int identity, string required = null)
        { Piece = piece; Level = piece.Level; Durability = piece.Durability; Identity = identity; RequiredId = required; }
        internal SimulationCell Clone() => (SimulationCell)MemberwiseClone();
    }
    internal readonly struct SimulationQueueToken
    {
        internal readonly SimulationPiece Piece;
        internal readonly int OrderedIndex;
        internal SimulationQueueToken(SimulationPiece piece, int index) { Piece = piece; OrderedIndex = index; }
    }
    internal readonly struct SimulationMergeEvent
    {
        internal readonly int Column, Row, ResultLevel, Absorbed, Multiplier, Points;
        internal SimulationMergeEvent(int c, int r, int level, int absorbed, int multiplier, int points)
        { Column = c; Row = r; ResultLevel = level; Absorbed = absorbed; Multiplier = multiplier; Points = points; }
    }
    internal readonly struct SimulationVisibleCell
    {
        internal readonly SimulationPiece Piece;
        internal readonly int Level, Durability, CreationOrder;
        internal SimulationVisibleCell(SimulationCell p) { Piece = p?.Piece; Level = p?.Level ?? 0; Durability = p?.Durability ?? 0; CreationOrder = p?.Identity ?? 0; }
}
    internal sealed class LevelSimulationObservation
    {
        private readonly SimulationVisibleCell[,] _board;
        internal int Columns => _board.GetLength(0);
        internal int Rows => _board.GetLength(1);
        internal int MovesRemaining { get; }
        internal int MoveLimit { get; }
        internal int Placements { get; }
        internal int StadiumActivations { get; }
        internal int BoardMoves => Placements;
        internal SimulationOutcome Outcome { get; }
        internal int Score { get; }
internal int HighestLevel { get; }
        internal int LookAheadTurns { get; }
        internal System.Collections.ObjectModel.ReadOnlyCollection<SimulationPiece> VisibleQueue { get; }
        internal System.Collections.ObjectModel.ReadOnlyCollection<SimulationWeight> Weights { get; }
        internal SimulationPiece NonFallingQueueFallback { get; }
        internal System.Collections.ObjectModel.ReadOnlyCollection<int> Inventory { get; }
        internal System.Collections.ObjectModel.ReadOnlyCollection<int> ObjectiveProgress { get; }
        internal System.Collections.ObjectModel.ReadOnlyCollection<SimulationObjective> Objectives { get; }
        internal System.Collections.ObjectModel.ReadOnlyCollection<SimulationZone> Zones { get; }
        internal ulong OpenZones { get; }
        internal int BreakablesRemoved { get; }
        internal int FallingRemoved { get; }
        internal SimulationVisibleCell At(int c, int r) => _board[c, r];
        internal LevelSimulationObservation(LevelSimulationState state)
        {
            OpenZones = state.OpenZones;
            BreakablesRemoved = state.BreakablesRemoved;
            FallingRemoved = state.FallingRemoved;
            var zones = new List<SimulationZone>();
            foreach (var zone in state.Definition.Zones)
            {
                var goal = zone.Goal;
                int target = goal.Target;
                if (!goal.UseTarget && (goal.Type == LevelObjectiveType.RemoveAllBreakables || goal.Type == LevelObjectiveType.RemoveAllFallingUnbreakables))
                    target = state.Definition.RequiredIds(goal.Type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable).Count;
                zones.Add(new SimulationZone(zone.Key, zone.Rgb, new SimulationObjective(goal.Type, target, goal.UseTarget), zone.Cells));
            }
            Zones = zones.AsReadOnly();
            _board = new SimulationVisibleCell[state.Definition.Columns, state.Definition.Rows];
            for (int c = 0; c < Columns; c++) for (int r = 0; r < Rows; r++)
            {
                if (state.Board[c, r]?.MergeRequested == true) throw new InvalidOperationException("Observe only settled simulation boards.");
                _board[c, r] = new SimulationVisibleCell(state.Board[c, r]);
            }
            MoveLimit = state.Definition.MoveLimit; Placements = state.Placements; Outcome = state.Outcome;
            StadiumActivations = state.StadiumActivations;
            MovesRemaining = state.MovesRemaining; Score = state.Score; HighestLevel = state.HighestLevel; LookAheadTurns = state.LookAheadTurns;
var queue = new List<SimulationPiece>();
            for (int i = 0; i < Math.Min(state.Queue.Count, LookAheadTurns > 0 ? 3 : 2); i++) queue.Add(state.Queue[i].Piece);
            VisibleQueue = queue.AsReadOnly(); Weights = state.Definition.Weighted;
            NonFallingQueueFallback = state.Definition.NonFallingQueueFallback;
            Inventory = new List<int>(state.Inventory).AsReadOnly();
            var goals = new List<SimulationObjective>(); var progress = new List<int>();
            foreach (var goal in state.Definition.Objectives)
            {
                int target = goal.Target;
                if (!goal.UseTarget && (goal.Type == LevelObjectiveType.RemoveAllBreakables || goal.Type == LevelObjectiveType.RemoveAllFallingUnbreakables))
                    target = state.Definition.RequiredIds(goal.Type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable).Count;
                goals.Add(new SimulationObjective(goal.Type, target, goal.UseTarget));
                progress.Add(LevelSimulationEngine.ObjectiveCurrent(state, goal));
            }
            Objectives = goals.AsReadOnly(); ObjectiveProgress = progress.AsReadOnly();
        }
    }
    internal sealed class SimulationTransition
    {
internal SimulationAction Action { get; }
        internal string Before { get; }
        internal string After { get; }
        internal System.Collections.ObjectModel.ReadOnlyCollection<SimulationMergeEvent> Merges { get; }
        internal System.Collections.ObjectModel.ReadOnlyCollection<ulong> UnlockWaves { get; }
        internal SimulationTransition(SimulationAction action, string before, LevelSimulationState state)
        {
            Action = action; Before = before; After = state.ExactKey();
            Merges = new List<SimulationMergeEvent>(state.LastMerges).AsReadOnly();
            UnlockWaves = new List<ulong>(state.LastUnlockWaves).AsReadOnly();
        }
    }
    internal sealed class LevelSimulationState
    {
        internal LevelSimulationDefinition Definition { get; }
internal SimulationCell[,] Board;
        internal List<SimulationQueueToken> Queue = new List<SimulationQueueToken>();
        internal LevelSimulationRandom EnvironmentRandom;
        internal HashSet<string> RemovedRequired = new HashSet<string>();
        internal int MovesRemaining, Placements, Score, HighestLevel, QueueCursor, NextIdentity;
        internal int BreakablesRemoved, FallingRemoved, LookAheadTurns, Continues;
        internal int? ObservedFallingRemovalTarget;
        internal bool ObservedZoneBelief;
        internal long NotionalCoins;
        internal int[] Inventory = new int[4]; // Delete, LevelUp, LookAhead, ExtraTurns.
        internal int[] UsedInventory = new int[4];
        internal SimulationOutcome Outcome;
        internal SimulationOutcome? FirstFailure;
        internal List<SimulationMergeEvent> LastMerges = new List<SimulationMergeEvent>();
        internal string LastAction;
        internal int StadiumActivations;
        internal int BoardMoves => Placements;
        internal List<SimulationTransition> Trace = new List<SimulationTransition>();
        internal ulong OpenZones;
        internal List<ulong> LastUnlockWaves = new List<ulong>();
        internal bool IsLocked(int c, int r)
        {
            int zone = Definition.ZoneAt(c, r);
            return zone >= 0 && (OpenZones & (1UL << zone)) == 0;
        }
        internal LevelSimulationState(LevelSimulationDefinition definition, uint seed)
{ Definition = definition; Board = new SimulationCell[definition.Columns, definition.Rows]; EnvironmentRandom = new LevelSimulationRandom(seed); MovesRemaining = definition.MoveLimit; }
        internal LevelSimulationState Clone()
        {
            var copy = (LevelSimulationState)MemberwiseClone();
            copy.Board = new SimulationCell[Definition.Columns, Definition.Rows];
            for (int c = 0; c < Definition.Columns; c++) for (int r = 0; r < Definition.Rows; r++) copy.Board[c, r] = Board[c, r]?.Clone();
            copy.Queue = new List<SimulationQueueToken>(Queue); copy.RemovedRequired = new HashSet<string>(RemovedRequired);
            copy.Inventory = (int[])Inventory.Clone(); copy.UsedInventory = (int[])UsedInventory.Clone();
            copy.LastMerges = new List<SimulationMergeEvent>(LastMerges); copy.EnvironmentRandom = EnvironmentRandom.Clone();
            copy.Trace = new List<SimulationTransition>(Trace);
            copy.LastUnlockWaves = new List<ulong>(LastUnlockWaves);
            return copy;
}
        // Exact key for engine cloning/parity; NEVER provide this hidden-state key to policy observations.
        internal string ExactKey()
        {
            var s = new StringBuilder(Definition.Fingerprint);
            if (Definition.Zones.Count > 0) s.Append("|open-zones:").Append(OpenZones);
            s.Append('|').Append(MovesRemaining).Append('|').Append(Placements).Append('|').Append(Score).Append('|').Append(HighestLevel)
                .Append('|').Append(QueueCursor).Append('|').Append(NextIdentity).Append('|').Append(EnvironmentRandom.State)
                .Append('|').Append(BreakablesRemoved).Append('|').Append(FallingRemoved).Append('|').Append(LookAheadTurns)
                .Append('|').Append(Continues).Append('|').Append(NotionalCoins).Append('|').Append((int)Outcome).Append('|').Append(FirstFailure);
            if (StadiumActivations != 0) s.Append("|stadium-activations:").Append(StadiumActivations);
            foreach (var p in Board)
            {
                s.Append('|');
                if (p == null) continue;
                s.Append(p.Piece.Id.Length).Append(':').Append(p.Piece.Id).Append(':').Append(p.Level).Append(':')
                    .Append(p.Durability).Append(':').Append(p.Identity).Append(':').Append(p.MergeRequested).Append(':').Append(p.RequiredId);
                if (p.Piece.Kind == BoardPieceKind.Stadium) s.Append(":stadium:").Append((int)p.Piece.StadiumPattern);
            }
            foreach (var q in Queue)
            {
                s.Append('|').Append(q.Piece.Id.Length).Append(':').Append(q.Piece.Id).Append(':').Append(q.OrderedIndex);
                if (q.Piece.Kind == BoardPieceKind.Stadium) s.Append(":stadium:").Append((int)q.Piece.StadiumPattern);
            }
            foreach (var v in Inventory) s.Append('|').Append(v); foreach (var v in UsedInventory) s.Append('|').Append(v);
            var required = new List<string>(RemovedRequired); required.Sort(StringComparer.Ordinal);
            foreach (var id in required) s.Append('|').Append(id.Length).Append(':').Append(id);
            return s.ToString();
        }
        internal bool StateEquals(LevelSimulationState other) => other != null && ExactKey() == other.ExactKey();
        internal string StateHash()
        {
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(ExactKey())));
        }
    }
}
