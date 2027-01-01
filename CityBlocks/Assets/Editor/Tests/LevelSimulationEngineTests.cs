using System;
using System.Collections.Generic;
using Gameplay;
using CityBlocks.LevelSimulation;

namespace CityBlocks.EditorTests
{
    public static class LevelSimulationEngineTests
    {
        public static int Assertions { get; private set; }
        internal static SimulationPiece Tower(int level) => new SimulationPiece("tower-" + level, BoardPieceKind.Tower, level);
        internal static SimulationPiece Breakable(int hits) => new SimulationPiece("breakable-" + hits, BoardPieceKind.Breakable, 0, hits);
        internal static SimulationPiece Fixed => new SimulationPiece("fixed", BoardPieceKind.FixedUnbreakable);
        internal static SimulationPiece Falling => new SimulationPiece("falling", BoardPieceKind.FallingUnbreakable);
        internal static LevelSimulationDefinition Make(SimulationPiece[,] board, int moves = 20, SimulationPiece[] queue = null,
            SimulationObjective[] goals = null, SimulationWeight[] weighted = null)
        {
            return new LevelSimulationDefinition(0, moves, board, queue ?? new[] { Tower(1), Tower(9), Tower(9) },
                weighted ?? new[] { new SimulationWeight(Tower(9), 1) }, goals ?? new[] { new SimulationObjective(LevelObjectiveType.ReachScore, 100000) });
        }
        private static void Check(bool value, string label)
        {
            Assertions++; if (!value) throw new InvalidOperationException("Numeric engine: " + label);
        }
        private static void Reject(Action action, string label)
        { bool rejected = false; try { action(); } catch (ArgumentException) { rejected = true; } Check(rejected, label); }
        internal static LevelSimulationState Place(LevelSimulationDefinition d, int c = 1, int[] inventory = null)
        {
            var s = LevelSimulationEngine.Create(d, 17, inventory);
            Check(LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Place, c)), "placement accepted"); return s;
        }
        public static string Run()
        {
            Assertions = 0;
            var board = new SimulationPiece[3, 3];
            var d = Make(board); var s = LevelSimulationEngine.Create(d, 1);
            Check(s.QueueCursor == 3 && s.Queue.Count == 3, "three generated previews");
            Check(s.StateEquals(s.Clone()), "deep clone key exact");
            var key = s.ExactKey();
            Check(!LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Place, -1)) && key == s.ExactKey(), "invalid move changes nothing");
            var copy = s.Clone(); copy.Inventory[0] = 1; Check(!s.StateEquals(copy) && s.Inventory[0] == 0, "inventory cloned");
            LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Place, 1));
            Check(s.Board[1, 0].Level == 1 && s.Score == 0 && s.Placements == 1 && s.MovesRemaining == 19, "ordinary drop");
            Check(s.QueueCursor == 4 && s.Queue[0].Piece.Level == 9, "one queue advancement");
            board[1, 0] = Tower(1); s = Place(Make(board));
            Check(s.Board[1, 0].Level == 2 && s.Score == 20 && s.LastMerges.Count == 1, "single below merge");
            board[0, 0] = Tower(2); s = Place(Make(board));
            Check(s.Board[1, 0].Level == 3 && s.Score == 80 && s.LastMerges.Count == 2, "chain multiplier 20 + 60");
            board = new SimulationPiece[3, 3]; board[1, 0] = Tower(1);
            board[0, 0] = Fixed; board[2, 0] = Fixed; board[0, 1] = Tower(1); board[2, 1] = Tower(1);
            s = Place(Make(board)); Check(s.Board[1, 0].Level == 4 && s.Score == 40 && s.LastMerges[0].Absorbed == 3, "three-neighbour batch is one event");
            board = new SimulationPiece[3, 3]; board[1, 0] = Tower(5); board[1, 1] = Tower(7); board[1, 2] = Tower(1);
            s = Place(Make(board)); Check(s.Board[1, 2].Level == 2 && s.Score == 20, "special full-column merge");
            board[1, 2] = Fixed; s = LevelSimulationEngine.Create(Make(board), 1); key = s.ExactKey();
            Check(!LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Place, 1)) && s.ExactKey() == key, "obstacle blocks full column");
            board = new SimulationPiece[3, 3];
            board[0, 0] = Tower(1); board[0, 1] = Tower(2); board[2, 0] = Tower(2);
            s = Place(Make(board));
            Check(s.LastMerges.Count == 2 && s.LastMerges[1].Absorbed == 2 && s.LastMerges[1].ResultLevel == 4,
                "a tower above an absorbed piece falls before the next batch, joining the same two-sided match");
            Check(s.Board[0, 0] == null && s.Board[2, 0] == null && s.Board[1, 0]?.Level == 4 && s.Score == 100,
                "both side towers are gone and both batches keep their normal scoring");
            MoreRules();
            StadiumRules();
            ParkingStructureRules();
            return "PASS: " + Assertions + " synthetic numeric assertions; no published levels or services used.";
        }

        private static void ParkingStructureRules()
        {
            var parking = new SimulationPiece("parking-structure", BoardPieceKind.ParkingStructure);
            var finite = new SimulationObjective(LevelObjectiveType.RemoveAllBreakables, 0);
            var targeted = new SimulationObjective(LevelObjectiveType.RemoveAllBreakables, 2, true);
            foreach (StadiumTargetPattern pattern in Enum.GetValues(typeof(StadiumTargetPattern)))
            {
                var board = new SimulationPiece[5, 4];
                board[0, 0] = Stadium(pattern);
                int hitColumn = pattern == StadiumTargetPattern.Row ? 4 : pattern == StadiumTargetPattern.Column ? 0 : 1;
                int hitRow = pattern == StadiumTargetPattern.Row ? 0 : pattern == StadiumTargetPattern.Column ? 3 : 1;
                board[hitColumn, hitRow] = board[4, 3] = parking;
                var definition = Make(board, goals: new[] { finite, targeted });
                var record = UnityEngine.JsonUtility.FromJson<SimulationDefinitionRecord>(UnityEngine.JsonUtility.ToJson(LevelSimulationReplay.CaptureDefinition(definition)));
                var replay = LevelSimulationReplay.RestoreDefinition(record);
                var state = LevelSimulationEngine.Create(replay, 17, new[] { 1, 1, 0, 0 });
                Check(replay.Fingerprint == definition.Fingerprint && replay.RequiredIds(BoardPieceKind.Breakable).Count == 2, "Parking Structure replay and objective identity");
                Check(!LevelSimulationEngine.Apply(state, new SimulationAction(SimulationActionKind.Delete, hitColumn, hitRow)) &&
                      !LevelSimulationEngine.Apply(state, new SimulationAction(SimulationActionKind.LevelUp, hitColumn, hitRow)), "boosters cannot target a structure");
                var action = new SimulationAction(SimulationActionKind.ActivateStadium, 0, 0);
                Check(LevelSimulationEngine.Apply(state, action) && state.Score == 50 && state.BreakablesRemoved == 1 &&
                      state.Board[hitColumn, hitRow] == null && state.Board[4, 3].Piece.Kind == BoardPieceKind.ParkingStructure &&
                      !LevelSimulationEngine.ObjectiveMet(state, finite) && !LevelSimulationEngine.Apply(state, action), "only a direct " + pattern + " hit destroys a structure, once");
                record.ordered.Add(SimulationPieceRecord.Capture(parking));
                Reject(() => LevelSimulationReplay.RestoreDefinition(record), "ordered Parking Structure replay is invalid");
                Reject(() => Make(board, weighted: new[] { new SimulationWeight(Tower(9), 1), new SimulationWeight(parking, 0) }), "zero-weight Parking Structure is invalid");
            }

            var tiers = new SimulationPiece[5, 3];
            for (int column = 0; column < 3; column++) tiers[column, 0] = Stadium(StadiumTargetPattern.Row);
            tiers[4, 0] = new SimulationPiece("parking-structure-3", BoardPieceKind.ParkingStructure, durability: 3);
            tiers[4, 1] = Tower(5);
            var tierReplay = LevelSimulationReplay.RestoreDefinition(LevelSimulationReplay.CaptureDefinition(Make(tiers, goals: new[] { finite })));
            var tierState = LevelSimulationEngine.Create(tierReplay, 17);
            for (int hit = 0; hit < 3; hit++)
            {
                Check(LevelSimulationEngine.Apply(tierState, new SimulationAction(SimulationActionKind.ActivateStadium, hit, 0)), "tier Stadium tap accepted");
                if (hit < 2)
                    Check(tierState.Board[4, 0]?.Durability == 2 - hit && tierState.Board[4, 1]?.Level == 5 &&
                          tierState.BreakablesRemoved == 0 && tierState.Score == 0, "partial hit retains support with no reward");
            }
            Check(tierState.Board[4, 0]?.Level == 5 && tierState.BreakablesRemoved == 1 && tierState.Score == 50 &&
                  LevelSimulationEngine.ObjectiveMet(tierState, finite), "only final hit grants credit and releases support");
            Reject(() => new SimulationPiece("parking-structure-2", BoardPieceKind.ParkingStructure), "only original era replay metadata can use zero durability");

            var cascade = new SimulationPiece[5, 3];
            cascade[0, 0] = Stadium(StadiumTargetPattern.Row);
            cascade[1, 0] = cascade[4, 0] = cascade[2, 1] = parking;
            cascade[1, 1] = Tower(2); cascade[2, 0] = Tower(1);
            var settled = LevelSimulationEngine.Create(Make(cascade, goals: new[] { finite, targeted }), 17);
            Check(LevelSimulationEngine.Apply(settled, new SimulationAction(SimulationActionKind.ActivateStadium, 0, 0)) &&
                  settled.Score == 130 && settled.LastMerges.Count == 1 && settled.BreakablesRemoved == 2 &&
                  settled.Board[2, 1].Piece == parking && LevelSimulationEngine.ObjectiveMet(settled, targeted) &&
                  !LevelSimulationEngine.ObjectiveMet(settled, finite), "falling merge earns ordinary score but cannot destroy an off-footprint structure");
        }
        internal static SimulationPiece Stadium(StadiumTargetPattern pattern) =>
            new SimulationPiece("stadium-" + pattern, BoardPieceKind.Stadium, stadiumPattern: pattern);

        private static void StadiumRules()
        {
            var tap = new SimulationAction(SimulationActionKind.ActivateStadium, 1, 0);
            var next = new[] { Tower(9), Tower(8), Stadium(StadiumTargetPattern.Neighbors) };
            foreach (StadiumTargetPattern pattern in Enum.GetValues(typeof(StadiumTargetPattern)))
            {
                var board = new SimulationPiece[5, 4];
                board[1, 0] = Stadium(pattern); board[1, 1] = Tower(5);
                board[0, 0] = Breakable(1); board[2, 0] = Breakable(2); board[4, 0] = Tower(2);
                board[0, 1] = Tower(7); board[2, 1] = Stadium(StadiumTargetPattern.Row); board[3, 0] = Fixed;
                var s = LevelSimulationEngine.Create(Make(board, 1, next), 17);
                s.LookAheadTurns = 1;
                int cursor = s.QueueCursor; uint rng = s.EnvironmentRandom.State;
                string key = s.ExactKey();
                Check(!LevelSimulationEngine.Apply(s, new SimulationAction(tap.Kind, -1, 0)) && key == s.ExactKey(), "invalid Stadium tap changes nothing");
                Check(LevelSimulationEngine.Apply(s, tap) && s.StadiumActivations == 1 && s.Placements == 0 && s.BoardMoves == 0 && s.MovesRemaining == 1,
                    "Stadium activation preserves the last move");
                Check(s.LookAheadTurns == 1 && s.QueueCursor == cursor && s.EnvironmentRandom.State == rng && s.Queue.Count == 3 &&
                    s.Queue[2].Piece == next[2] && new LevelSimulationObservation(s).VisibleQueue.Count == 3, "tap preserves Look Ahead and the queue");
                bool row = pattern == StadiumTargetPattern.Row, column = pattern == StadiumTargetPattern.Column, adjacent = pattern == StadiumTargetPattern.Neighbors;
                Check(s.Board[1, 0]?.Level == (row ? 5 : 6) && s.Board[4, 0]?.Level == (row ? 3 : 2) &&
                    s.Board[0, column ? 1 : 0]?.Level == (adjacent ? 8 : 7), "only in-footprint towers upgrade; both supported and falling towers remain");
                Check(s.Board[2, 0]?.Durability == (column ? 2 : 1) && s.Board[2, 1]?.Piece.Kind == BoardPieceKind.Stadium &&
                    s.Board[3, 0]?.Piece.Kind == BoardPieceKind.FixedUnbreakable, "one hit to durable lot; no Stadium chain or fixed obstacle damage");
                Check(s.Score == (column ? 0 : 50) && s.BreakablesRemoved == (column ? 0 : 1) && s.LastMerges.Count == 0 &&
                    s.RemovedRequired.Contains("board:0:0") != column, "only direct final hits award score and removal provenance");
                Check(s.Outcome == SimulationOutcome.Playing && !LevelSimulationEngine.Apply(s, tap), "consumed Stadium cannot repeat and the attempt stays playable");
            }

            var cascade = new SimulationPiece[5, 3];
            cascade[1, 0] = Stadium(StadiumTargetPattern.Row); cascade[1, 1] = Tower(3);
            cascade[0, 0] = Tower(2); cascade[2, 0] = Breakable(1); cascade[2, 1] = Stadium(StadiumTargetPattern.Neighbors);
            cascade[1, 2] = Tower(7); cascade[0, 1] = Breakable(2);
            var state = LevelSimulationEngine.Create(Make(cascade, 0, next), 1);
            Check(LevelSimulationEngine.Apply(state, tap) && state.Outcome == SimulationOutcome.Playing && state.MovesRemaining == 0, "unlimited tap allowed");
            Check(state.Score == 90 && state.LastMerges.Count == 1 &&
                ((state.Board[1, 0]?.Level == 4) ^ (state.Board[0, 0]?.Level == 4)) && state.Board[0, 1]?.Durability == 1 &&
                state.Board[2, 0]?.Piece.StadiumPattern == StadiumTargetPattern.Neighbors,
                $"falling merge and off-footprint damage: score={state.Score}, merges={state.LastMerges.Count}, left={state.Board[0, 0]?.Level}, " +
                $"center={state.Board[1, 0]?.Level}, durability={state.Board[0, 1]?.Durability}, Stadium={state.Board[2, 0]?.Piece.StadiumPattern}");

            var full = new SimulationPiece[3, 3];
            for (int c = 0; c < 3; c++) for (int r = 0; r < 3; r++) full[c, r] = Fixed;
            full[1, 0] = Stadium(StadiumTargetPattern.Row);
            state = LevelSimulationEngine.Create(Make(full, 1, next), 1);
            Check(!LevelSimulationEngine.BoardFull(state), "legal Stadium prevents board-full loss");
            state.MovesRemaining = 0;
            Check(LevelSimulationEngine.BoardFull(state) && !LevelSimulationEngine.IsLegal(state, tap), "exhausted Stadium does not prevent board-full loss");
            full[0, 0] = Tower(3);
            state = LevelSimulationEngine.Create(Make(full, 1, next, new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 4) }), 1);
            Check(LevelSimulationEngine.Apply(state, tap) && state.Outcome == SimulationOutcome.Won && state.HighestLevel == 4 && state.Score == 0,
                "last-move direct tower upgrade wins before checking losses");

            var empty = new SimulationPiece[3, 3];
            var rowStadium = Stadium(StadiumTargetPattern.Row);
            var columnStadium = new SimulationPiece(rowStadium.Id, BoardPieceKind.Stadium, stadiumPattern: StadiumTargetPattern.Column);
            Reject(() => Make(empty, queue: new[] { rowStadium, columnStadium }), "same ID cannot describe conflicting Stadium footprints");
            Check(Make(empty, queue: new[] { rowStadium }).Fingerprint != Make(empty, queue: new[] { columnStadium }).Fingerprint,
                "definition fingerprint includes the Stadium footprint");
            state = LevelSimulationEngine.Create(Make(empty, queue: new[] { rowStadium }), 1);
            var twin = state.Clone(); twin.Queue[0] = new SimulationQueueToken(columnStadium, 0);
            Check(!state.StateEquals(twin), "state key distinguishes Stadium variants that exist only in visible queue");
            Check(!LevelSimulationEngine.IsLegal(state, tap) && LevelSimulationEngine.Apply(state, new SimulationAction(SimulationActionKind.Place, 1)) &&
                state.Board[1, 0]?.Piece == rowStadium && LevelSimulationEngine.IsLegal(state, tap), "queued Stadium is a drop before it is a tap");
            Check(LevelSimulationEngine.Apply(state, tap) && state.Board[1, 0] == null && state.Score == 0 && state.BoardMoves == 1,
                "only placing the queued Stadium costs a move; activating it is free and gives no score on an empty footprint");
        }
        internal static SimulationPiece[,] CenteredCascadeBoard(int columns = 3, int middle = 1)
        {
            var board = new SimulationPiece[columns, 5];
            for (int c = middle - 1; c <= middle + 1; c += 2)
            {
                board[c, 0] = Tower(1);
                board[c, 1] = Falling;
                board[c, 2] = Tower(3);
                board[c, 3] = Falling;
                board[c, 4] = Tower(5);
            }
            return board;
        }

        public static string RunCenteredCascade()
        {
            Assertions = 0;
            var s = Place(Make(CenteredCascadeBoard(), queue: new[] { Tower(1), Tower(4), Tower(2) },
                weighted: new[] { new SimulationWeight(Tower(9), 1), new SimulationWeight(Falling, 0) }));
            Check(s.Queue.Count == 4 && s.Queue[3].Piece.Kind == BoardPieceKind.FallingUnbreakable && s.QueueCursor == 4,
                "four exits in one cascade append only one replacement without consuming an extra draw");
            var opening= s.LastMerges[0];
            Check(opening.Column == 1 && opening.Row == 0 && opening.ResultLevel == 3 && opening.Absorbed == 2,
                "the opening creates a center tier 3");
            var cascade = s.LastMerges[1];
            Check(cascade.Column == 1 && cascade.Row == 0 && cascade.ResultLevel == 5 && cascade.Absorbed == 2 && cascade.Points == 100,
                $"tier-3 cascade should absorb both sides at center; got column {cascade.Column}, row {cascade.Row}, tier {cascade.ResultLevel}, absorbed {cascade.Absorbed}, score {cascade.Points}");
            Check(s.LastMerges.Count == 3 && s.LastMerges[2].Points == 210 && s.Board[0, 0] == null && s.Board[2, 0] == null && s.Board[1, 0]?.Level == 7 &&
                s.FallingRemoved == 4 && s.Score == 540, "three merge batches plus four flat falling-obstacle bonuses");
            s = Place(Make(CenteredCascadeBoard(5, 3)), 3);
            Check(s.LastMerges.Count == 3 && s.LastMerges[1].Column == 3 && s.LastMerges[1].Absorbed == 2 &&
                s.Board[3, 0]?.Level == 7, "the local match wins even when offset from the board center");
            return "PASS: " + Assertions + " centered cascade assertions.";
        }

        public static string RunMergeOrder()
        {
            Assertions = 0;
            var board = new SimulationPiece[3, 3];
            board[0, 0] = Fixed; board[0, 1] = Tower(1);
            board[1, 0] = Breakable(1);
            board[2, 0] = Fixed; board[2, 1] = Tower(2);
            var s = Place(Make(board));
            Check(s.LastMerges.Count == 2 && s.LastMerges[0].ResultLevel == 2 && s.LastMerges[1].ResultLevel == 3, "both chain merges precede support breaking");
            Check(s.LastMerges[0].Row == 1 && s.LastMerges[1].Row == 1, "chain stays at merge row until gravity");
            Check(s.Board[1, 0].Level == 3 && s.Board[2, 1] == null && s.BreakablesRemoved == 1 && s.Score == 130, "chain then break then drop final state");
            board[1, 0] = Breakable(2);
            s = Place(Make(board));
            Check(s.BreakablesRemoved == 1 && s.Board[1, 0].Level == 3 && s.Score == 130, "two hits yield one removal bonus");

            board = new SimulationPiece[3, 3];
            board[0, 0] = Fixed; board[0, 1] = Fixed; board[0, 2] = Tower(2);
            board[1, 1] = Breakable(1); board[1, 2] = Tower(1);
            s = Place(Make(board));
            Check(s.LastMerges.Count == 2 && s.LastMerges[0].Row == 2 && s.LastMerges[1].Row == 2, "full-column chain precedes support breaking");
            Check(s.Board[1, 0].Level == 3 && s.BreakablesRemoved == 1 && s.Score == 130, "full-column chain final state");

            board = new SimulationPiece[3, 3];
            board[0, 0] = Tower(2); board[0, 1] = Tower(1); board[1, 0] = Breakable(1);
            s = Place(Make(board));
            Check(s.LastMerges.Count == 2 && s.Board[1, 0].Level == 3 && s.LastMerges[0].Row == 1 && s.LastMerges[1].Row == 0, "gravity-created matches still resolve after initial batch");
            return "PASS: " + Assertions + " merge-order assertions on synthetic boards only.";
        }

        private static void MoreRules()
        {
            var board = new SimulationPiece[3, 3]; board[0, 0] = Breakable(2); board[0, 1] = Tower(1); board[1, 0] = Tower(1);
            var s = Place(Make(board)); Check(s.Board[0, 0].Durability == 1 && s.BreakablesRemoved == 0 && s.Score == 30, "per-event damage deduplicated and awards no bonus");
            board[0, 0] = Breakable(1); s = Place(Make(board)); Check(s.BreakablesRemoved == 1 && s.Score == 80 && s.RemovedRequired.Contains("board:0:0"), "removal awards 50 and records provenance");
            board = new SimulationPiece[3, 3]; board[1, 0] = Falling; board[1, 1] = Tower(4);
            s = LevelSimulationEngine.Create(Make(board), 2);
            Check(s.FallingRemoved == 1 && s.Score == 50 && s.Board[1, 0].Level == 4 && s.Queue.Count == 3, "unconfigured initial exit awards 50 without a replacement");
            Check(s.Outcome == SimulationOutcome.Playing, "no initial auto-win");
            var weights = new[] { new SimulationWeight(Tower(9), 1), new SimulationWeight(Falling, 0) };
            s = LevelSimulationEngine.Create(Make(board, weighted: weights), 2);
            Check(s.FallingRemoved == 1 && s.Queue.Count == 4 && s.QueueCursor == 3 &&
                s.Queue[3].Piece.Kind == BoardPieceKind.FallingUnbreakable && s.Queue[3].OrderedIndex == -1,
                "weighted-only configuration appends one replacement without an authored queue index or draw");
            uint randomBefore = s.EnvironmentRandom.State;
            LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Place, 0));
            Check(s.Queue.Count == 3 && s.QueueCursor == 3 && s.EnvironmentRandom.State == randomBefore,
                "an already-stocked queue does not consume a normal draw");
            board = new SimulationPiece[3, 3]; board[1, 0] = Fixed; board[1, 2] = Breakable(3);
            s = LevelSimulationEngine.Create(Make(board), 2); Check(s.Board[1, 2].Durability == 3 && s.Board[1, 1] == null, "fixed breakable does not fall");
            var removal = new[] { new SimulationObjective(LevelObjectiveType.RemoveAllFallingUnbreakables, 0) };
            s = Place(Make(new SimulationPiece[3, 3], queue: new[] { Falling, Falling, Tower(9) }, goals: removal));
            Check(s.FallingRemoved == 1 && s.Outcome == SimulationOutcome.Playing, "future ordered occurrence blocks premature win");
            Check(s.Queue.Count == 4 && s.Queue[3].Piece.Kind == BoardPieceKind.FallingUnbreakable && s.Queue[3].OrderedIndex == 1,
                "the next authored falling piece is released with its required ID only after the first exits");
            for (int i = 0; i < 3; i++)
                Check(LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Place, 0)), "advance filler previews to the second falling piece");
            LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Place, 2));
            Check(s.FallingRemoved == 2 && s.Outcome == SimulationOutcome.Won, "all required exits complete");
            Check(s.Queue.Count == 3 && !s.Queue.Exists(token => token.Piece.Kind == BoardPieceKind.FallingUnbreakable),
                "final required exit adds no replacement");
            var explicitTarget= new[] { new SimulationObjective(LevelObjectiveType.RemoveAllFallingUnbreakables, 1, true) };
            s = Place(Make(new SimulationPiece[3, 3], queue: new[] { Falling, Falling, Tower(9) }, goals: explicitTarget));
            Check(s.Outcome == SimulationOutcome.Won && !s.Queue.Exists(token => token.Piece.Kind == BoardPieceKind.FallingUnbreakable),
                "target completion does not release a deferred falling entry");
            board = new SimulationPiece[3, 3]; board[1, 0] = Fixed;
            var fallingFirst = new[] { Falling, Tower(9), Tower(9) };
            s = Place(Make(board, queue: fallingFirst));
            Check(s.Board[1, 0]?.Piece.Kind == BoardPieceKind.FixedUnbreakable && s.Board[1, 1] == null &&
                s.FallingRemoved == 1 && s.RemovedRequired.Contains("queue:0") && s.Queue.Count == 4 &&
                s.Queue[3].Piece.Kind == BoardPieceKind.FallingUnbreakable, "fixed support stays, falling piece is removed and replenished");
            board[1, 0] = Breakable(1);
            s = Place(Make(board, queue: fallingFirst));
            Check(s.Board[1, 1]?.Piece.Kind == BoardPieceKind.FallingUnbreakable && s.FallingRemoved == 0 && s.Queue.Count == 3,
                "falling piece stays on breakable support");
            s = Place(Make(new SimulationPiece[3, 3], moves: 1), inventory: new[] { 1, 1, 1, 1 });
            Check(s.Outcome == SimulationOutcome.MovesLimit && s.FirstFailure == SimulationOutcome.MovesLimit, "original budget failure");
            Check(!LevelSimulationEngine.IsLegal(s, new SimulationAction(SimulationActionKind.Delete, 1, 0)), "booster cannot resurrect failure");
            string queueId = s.Queue[0].Piece.Id;
            LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Continue));
            Check(s.MovesRemaining == 10 && s.Continues == 1 && s.NotionalCoins == 500 && s.Queue[0].Piece.Id == queueId && s.Board[1, 0].Level == 1, "same-board virtual +10");
            s.Outcome = SimulationOutcome.MovesLimit; LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Continue));
            s.Outcome = SimulationOutcome.MovesLimit; LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Continue));
            Check(s.NotionalCoins == 3000, "500/1000/1500 notional costs");
            s = LevelSimulationEngine.Create(Make(new SimulationPiece[3, 3]), 4, new[] { 1, 1, 1, 1 });
            int cursor = s.QueueCursor, moves = s.MovesRemaining;
            LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.LookAhead));
            Check(s.LookAheadTurns == 3 && s.QueueCursor == cursor && s.Inventory[2] == 0 && s.MovesRemaining == moves && s.BoardMoves == 0,
                "Look Ahead uses inventory but no move or queue piece");
            for (int i = 0; i < 3; i++) LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Place, i));
            Check(s.LookAheadTurns == 0 && s.MovesRemaining == moves - 3 && s.BoardMoves == 3, "three placements spend moves and expire Look Ahead");
            moves = s.MovesRemaining; cursor = s.QueueCursor;
            LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.ExtraTurns));
            Check(s.MovesRemaining == moves + 3 && s.QueueCursor == cursor && s.BoardMoves == 3, "Extra Turns grants three moves without counting as one");
            board = new SimulationPiece[3, 3]; board[1, 0] = Tower(4); board[0, 0] = Breakable(2);
            s = LevelSimulationEngine.Create(Make(board), 2, new[] { 1, 1, 0, 0 });
            moves = s.MovesRemaining;
            LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.LevelUp, 1, 0));
            Check(s.Board[1, 0].Level == 5 && s.HighestLevel == 4 && s.Board[0, 0].Durability == 2 && s.BoardMoves == 0 && s.MovesRemaining == moves,
                "Level Up mirrors historical level/damage semantics without spending a move");
            LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Delete, 1, 0));
            Check(s.Board[1, 0] == null && s.Inventory[0] == 0 && s.QueueCursor == 3 && s.BoardMoves == 0 && s.MovesRemaining == moves,
                "Delete uses inventory but no move or queue piece");
            Check(!LevelSimulationEngine.IsLegal(s, new SimulationAction(SimulationActionKind.Delete, 0, 0)), "cannot delete obstacle");
            RandomAndValidation();
        }
        private static void RandomAndValidation()
        {
            var weights = new[] { new SimulationWeight(Tower(1), 1), new SimulationWeight(Tower(2), 2), new SimulationWeight(Breakable(1), 0) };
            var d = Make(new SimulationPiece[3, 3], queue: Array.Empty<SimulationPiece>(), weighted: weights);
            Check(d.SelectWeighted(0).Level == 1 && d.SelectWeighted(1.0 / 3).Level == 2 && d.SelectWeighted(0.999999).Level == 2, "weight boundaries and zero exclusion");
            var random = new LevelSimulationRandom(42); var clone = random.Clone(); int count = 0;
            for (int i = 0; i < 10000; i++)
            {
                double x = random.NextUnit(); Check(x == clone.NextUnit() && x >= 0 && x < 1, "RNG clone exact");
                if (d.SelectWeighted(x).Level == 1) count++;
            }
            Check(count > 3100 && count < 3600, "seeded 1:2 distribution");
            var s = LevelSimulationEngine.Create(d, 42); var same = LevelSimulationEngine.Create(d, 42);
            Check(s.StateEquals(same), "same seed repeats exact state");
            var different = LevelSimulationEngine.Create(d, 43); Check(!s.StateEquals(different), "environment seeds distinct");
            clone = s.EnvironmentRandom.Clone(); var copy = s.Clone(); copy.EnvironmentRandom.NextUnit();
            Check(s.EnvironmentRandom.State == clone.State, "state RNG clone independent");
            Reject(() => Make(new SimulationPiece[3, 3], weighted: new[] { new SimulationWeight(Fixed, 0), new SimulationWeight(Tower(1), 1) }), "fixed even zero forbidden");
            Reject(() => Make(new SimulationPiece[3, 3], weighted: new[] { new SimulationWeight(Tower(1), double.NaN) }), "NaN forbidden");
            Reject(() => Make(new SimulationPiece[3, 3], weighted: new[] { new SimulationWeight(Tower(1), 0) }), "all zero forbidden");
            Reject(() => Make(new SimulationPiece[3, 3], goals: new[] { new SimulationObjective(LevelObjectiveType.RemoveAllBreakables, 2, true) }), "unattainable target forbidden");
            Reject(() => Make(new SimulationPiece[3, 3], goals: new[] { new SimulationObjective(LevelObjectiveType.RemoveAllFallingUnbreakables, 0) }, weighted: new[] { new SimulationWeight(Falling, 1) }), "unbounded no-target forbidden");
            var board = new SimulationPiece[3, 3]; board[1, 0] = Tower(1);
            s = Place(Make(board, moves: 1, goals: new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 2), new SimulationObjective(LevelObjectiveType.ReachScore, 20) }));
            Check(s.MovesRemaining == 0 && s.Outcome == SimulationOutcome.Won, "AND victory on final move wins over failure");
            s = Place(Make(board, goals: new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 3), new SimulationObjective(LevelObjectiveType.ReachScore, 20) }));
            Check(s.Outcome == SimulationOutcome.Playing, "one complete goal cannot mask incomplete goal");
            s = LevelSimulationEngine.Create(Make(board), 1); s.Score = int.MaxValue - 5;
            LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Place, 1));
            Check(s.Score == int.MaxValue && s.LastMerges[0].Points == 5, "score saturated safely");
            board = new SimulationPiece[3, 3];
            for (int c = 0; c < 3; c++) { board[c, 0] = Tower(5); board[c, 1] = Tower(7); board[c, 2] = Tower(1); }
            s = Place(Make(board, moves: 1));
            Check(s.Outcome == SimulationOutcome.BoardFull && !LevelSimulationEngine.IsLegal(s, new SimulationAction(SimulationActionKind.Continue)), "simultaneous board-full takes precedence");
            s = LevelSimulationEngine.Create(Make(new SimulationPiece[3, 3], moves: 0), 1, new[] { 0, 0, 0, 1 });
            LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.ExtraTurns));
            Check(s.MovesRemaining == 0 && s.Inventory[3] == 0, "unlimited budget unaffected (runtime may consume booster)");
            board = new SimulationPiece[3, 3]; board[0, 0] = Tower(1); board[1, 0] = Tower(1);
            s = LevelSimulationEngine.Create(Make(board), 2);
            Check(s.Board[0, 0].Level == 1 && s.Board[1, 0].Level == 1 && s.Score == 0, "passive equal neighbours do not auto-merge");
            copy = s.Clone(); copy.Queue[2] = new SimulationQueueToken(Tower(27), -1); copy.EnvironmentRandom.NextUnit();
            var visibleA = new LevelSimulationObservation(s); var visibleB = new LevelSimulationObservation(copy);
            Check(visibleA.VisibleQueue.Count == 2 && visibleB.VisibleQueue.Count == 2 && visibleA.VisibleQueue[0].Id == visibleB.VisibleQueue[0].Id && visibleA.VisibleQueue[1].Id == visibleB.VisibleQueue[1].Id, "hidden third and RNG not observed");
            copy.LookAheadTurns = 3; var revealed = new LevelSimulationObservation(copy);
            Check(revealed.VisibleQueue.Count == 3 && revealed.VisibleQueue[2].Level == 27, "third revealed only by look-ahead");
            s = LevelSimulationEngine.Create(Make(new SimulationPiece[3, 3]), 1);
            string before = s.ExactKey(); LevelSimulationEngine.Apply(s, new SimulationAction(SimulationActionKind.Place, 1));
            Check(s.Trace.Count == 1 && s.Trace[0].Before == before && s.Trace[0].After == s.ExactKey(), "action trace records exact transition");
            copy = s.Clone(); copy.Trace.Clear(); Check(s.Trace.Count == 1 && copy.StateHash() == s.StateHash(), "trace cloned and state hash stable");
        }
}
}
