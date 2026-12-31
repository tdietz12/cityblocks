using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.LevelSimulation
{
    internal sealed class SimulationPiece
    {
        internal string Id { get; }
        internal BoardPieceKind Kind { get; }
        internal int Level { get; }
        internal int Durability { get; }
        internal StadiumTargetPattern StadiumPattern { get; }
        internal SimulationPiece(string id, BoardPieceKind kind, int level = 0, int durability = 0,
            StadiumTargetPattern stadiumPattern = StadiumTargetPattern.Row)
        {
            // Pre-tier replays stored zero for the original one-hit structure; retain it for replay hashes.
            bool invalidStructure = kind == BoardPieceKind.ParkingStructure &&
                (durability < 0 || durability > 3 || (durability == 0 && id != "parking-structure"));
            if (string.IsNullOrEmpty(id) || !Enum.IsDefined(typeof(BoardPieceKind), kind) || invalidStructure ||
                (kind == BoardPieceKind.Tower && level < 1) || (kind == BoardPieceKind.Breakable && durability < 1) ||
                (kind == BoardPieceKind.Stadium ? !Enum.IsDefined(typeof(StadiumTargetPattern), stadiumPattern) : stadiumPattern != StadiumTargetPattern.Row))
                throw new ArgumentException("Invalid piece metadata.");
            Id = id; Kind = kind; Level = level; Durability = durability; StadiumPattern = stadiumPattern;
        }
    }
    internal sealed class SimulationObjective
    {
        internal LevelObjectiveType Type { get; }
        internal int Target { get; }
        internal bool UseTarget { get; }
        internal SimulationObjective(LevelObjectiveType type, int target, bool useTarget = false)
        { Type = type; Target = target; UseTarget = useTarget; }
    }
    internal sealed class SimulationWeight
    {
        internal SimulationPiece Piece { get; }
        internal double Weight { get; }
        internal SimulationWeight(SimulationPiece piece, double weight) { Piece = piece; Weight = weight; }
    }
    internal sealed class SimulationZone
    {
        internal string Key { get; }
        internal int Rgb { get; }
        internal SimulationObjective Goal { get; }
        internal ReadOnlyCollection<Vector2Int> Cells { get; }
        internal SimulationZone(string key, int rgb, SimulationObjective goal, IEnumerable<Vector2Int> cells)
        { Key = key; Rgb = rgb; Goal = goal; Cells = new List<Vector2Int>(cells).AsReadOnly(); }
    }
    internal sealed class LevelSimulationDefinition
    {
        private readonly SimulationPiece[,] _board;
        private readonly int[,] _zoneMap;
        internal ReadOnlyCollection<SimulationZone> Zones { get; }
        internal int ZoneAt(int x, int y) => _zoneMap == null ? -1 : _zoneMap[x, y] - 1;
        internal int Columns => _board.GetLength(0);
        internal int Rows => _board.GetLength(1);
        internal int MoveLimit { get; }
        // LevelNumber is the stable identity retained by existing report formats, not a list position.
        internal int LevelNumber { get; }
        internal int CampaignPosition { get; }
        internal string SourceGuid { get; }
        internal string Fingerprint { get; }
        internal ReadOnlyCollection<SimulationPiece> Ordered { get; }
        internal ReadOnlyCollection<SimulationWeight> Weighted { get; }
        internal ReadOnlyCollection<SimulationObjective> Objectives { get; }
        internal SimulationPiece FallingUnbreakableReplacement { get; }
        internal SimulationPiece NonFallingQueueFallback => _nonFallingQueueFallback;
        private readonly SimulationPiece _nonFallingQueueFallback;
        internal IReadOnlyList<string> RequiredFallingIds { get; }
        internal SimulationPiece StartingAt(int c, int r) => _board[c, r];
        internal LevelSimulationDefinition(int number, int moves, SimulationPiece[,] board,
            IEnumerable<SimulationPiece> ordered, IEnumerable<SimulationWeight> weighted,
            IEnumerable<SimulationObjective> goals, string guid = "synthetic", int campaignPosition = 0,
            SimulationPiece nonFallingQueueFallback = null, IEnumerable<SimulationZone> zones = null, bool observedZones = false)
        {
            if (board == null || moves < 0 || campaignPosition < 0) throw new ArgumentException("Invalid board/move limit/position.");
            _board = (SimulationPiece[,])board.Clone();
            Zones = new List<SimulationZone>(zones ?? Array.Empty<SimulationZone>()).AsReadOnly();
            if (Zones.Count > 0)
            {
                _zoneMap = new int[Columns, Rows];
                var keys = new HashSet<string>(StringComparer.Ordinal);
                var colors = new HashSet<int>();
                for (int i = 0; i < Zones.Count; i++)
                {
                    var zone = Zones[i];
                    if (zone == null || !Guid.TryParseExact(zone.Key, "N", out _) || !keys.Add(zone.Key) ||
                        zone.Rgb < 0 || zone.Rgb > 0xffffff || !colors.Add(zone.Rgb) || zone.Cells.Count == 0)
                        throw new ArgumentException("Invalid or duplicate zone.");
                    foreach (var cell in zone.Cells)
                    {
                        if (cell.x < 0 || cell.x >= Columns || cell.y < 0 || cell.y >= Rows || _zoneMap[cell.x, cell.y] != 0)
                            throw new ArgumentException("Invalid or overlapping zone cell.");
                        _zoneMap[cell.x, cell.y] = i + 1;
                    }
                }
            }
            LevelNumber = number; CampaignPosition = campaignPosition; MoveLimit = moves; SourceGuid = guid;
            Ordered = new List<SimulationPiece>(ordered).AsReadOnly();
            Weighted = new List<SimulationWeight>(weighted).AsReadOnly();
            Objectives = new List<SimulationObjective>(goals).AsReadOnly();
            _nonFallingQueueFallback = nonFallingQueueFallback;
            Validate(observedZones);
            RequiredFallingIds = RequiredIds(BoardPieceKind.FallingUnbreakable).AsReadOnly();
            foreach (var piece in Ordered)
                if (piece.Kind == BoardPieceKind.FallingUnbreakable) { FallingUnbreakableReplacement = piece; break; }
            if (FallingUnbreakableReplacement == null)
                foreach (var entry in Weighted)
                    if (entry.Piece.Kind == BoardPieceKind.FallingUnbreakable) { FallingUnbreakableReplacement = entry.Piece; break; }
            var text = new StringBuilder();
            text.Append("definition-v1|").Append(number).Append('|').Append(moves).Append('|').Append(Columns).Append('|').Append(Rows);
            Action<SimulationPiece> append = p =>
            {
                text.Append('|');
                if (p == null) return;
                text.Append(p.Id.Length).Append(':').Append(p.Id).Append(':').Append((int)p.Kind).Append(':').Append(p.Level).Append(':').Append(p.Durability);
                if (p.Kind == BoardPieceKind.Stadium) text.Append(':').Append((int)p.StadiumPattern);
            };
            foreach (var p in _board) append(p);
            text.Append("|ordered"); foreach (var p in Ordered) append(p);
            text.Append("|weighted"); foreach (var w in Weighted) { append(w.Piece); text.Append(':').Append(w.Weight.ToString("R", System.Globalization.CultureInfo.InvariantCulture)); }
            if (_nonFallingQueueFallback != null) { text.Append("|fallback"); append(_nonFallingQueueFallback); }
            foreach (var g in Objectives) text.Append('|').Append((int)g.Type).Append(':').Append(g.Target).Append(':').Append(g.UseTarget);
            foreach (var zone in Zones)
            {
                text.Append("|zone:").Append(zone.Key).Append(':').Append((int)zone.Goal.Type).Append(':').Append(zone.Goal.Target).Append(':').Append(zone.Goal.UseTarget);
                for (int r = 0; r < Rows; r++) for (int c = 0; c < Columns; c++)
                    if (ZoneAt(c, r) >= 0 && Zones[ZoneAt(c, r)] == zone) text.Append(';').Append(c).Append(',').Append(r);
            }
            using (var hash = System.Security.Cryptography.SHA256.Create()) Fingerprint = Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())));
        }

        private void Validate(bool observedZones)
        {
            if (Columns < 3 || Columns > 7 || Rows < 3 || Rows > 7 || Objectives.Count == 0) throw new ArgumentException("Invalid dimensions/objectives.");
            var identities = new Dictionary<string, SimulationPiece>();
            Action<SimulationPiece> inspect = p =>
            {
                if (p == null) return;
                if (identities.TryGetValue(p.Id, out var old) && (p.Kind != old.Kind || p.Level != old.Level || p.Durability != old.Durability || p.StadiumPattern != old.StadiumPattern))
                    throw new ArgumentException("Conflicting piece ID " + p.Id);
                identities[p.Id] = p;
            };
            if (_nonFallingQueueFallback?.Kind == BoardPieceKind.ParkingStructure)
                throw new ArgumentException("Parking Structures cannot be a queue fallback.");
            inspect(_nonFallingQueueFallback);
            foreach (var p in _board) inspect(p);
            foreach (var p in Ordered)
            {
                if (p == null || !BoardPieceDefinition.IsQueueEligible(p.Kind)) throw new ArgumentException("Invalid ordered piece: board-only pieces cannot enter the queue.");
                inspect(p);
            }
            double nonFallingTotal = 0;
            bool hasWeightedFalling = false;
            var keys = new HashSet<string>();
            foreach (var w in Weighted)
            {
                if (w == null || w.Piece == null || !BoardPieceDefinition.IsQueueEligible(w.Piece.Kind) || !keys.Add(w.Piece.Id) ||
                    double.IsNaN(w.Weight) || double.IsInfinity(w.Weight) || w.Weight < 0) throw new ArgumentException("Invalid weighted source.");
                inspect(w.Piece);
                if (w.Piece.Kind == BoardPieceKind.FallingUnbreakable) hasWeightedFalling = true;
                else nonFallingTotal += w.Weight;
            }
            if (double.IsInfinity(nonFallingTotal) || (nonFallingTotal <= 0 && (!hasWeightedFalling || _nonFallingQueueFallback == null)))
                throw new ArgumentException("A positive non-falling queue weight or catalog fallback is required.");
            var allGoals = new List<SimulationObjective>(Objectives);
            if (!observedZones) foreach (var zone in Zones) allGoals.Add(zone.Goal);
            else foreach (var zone in Zones)
                if (zone.Goal == null || !Enum.IsDefined(typeof(LevelObjectiveType), zone.Goal.Type) || zone.Goal.Target < 0)
                    throw new ArgumentException("Invalid observed zone objective.");
            foreach (var g in allGoals)
            {
                if (g == null || !Enum.IsDefined(typeof(LevelObjectiveType), g.Type)) throw new ArgumentException("Invalid objective.");
                bool removal = g.Type == LevelObjectiveType.RemoveAllBreakables || g.Type == LevelObjectiveType.RemoveAllFallingUnbreakables;
                if (!removal) { if (g.Target < 1) throw new ArgumentException("Positive target required."); continue; }
                var kind = g.Type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable;
                bool hasRecurringSource = kind == BoardPieceKind.FallingUnbreakable && hasWeightedFalling;
                if (kind == BoardPieceKind.Breakable)
                    foreach (var w in Weighted) hasRecurringSource |= w.Weight > 0 && w.Piece.Kind == kind;
                if (!g.UseTarget && hasRecurringSource) throw new ArgumentException("No-target removal has an infinite queue source.");
                if (g.UseTarget && (g.Target < 1 || (!hasRecurringSource && g.Target > RequiredIds(kind).Count))) throw new ArgumentException("Unattainable removal target.");
            }
        }
        internal static bool MatchesRemovalKind(BoardPieceKind piece, BoardPieceKind requested) =>
            requested == BoardPieceKind.Breakable ? BoardPieceDefinition.IsBreakableForObjectives(piece) : piece == requested;

        internal List<string> RequiredIds(BoardPieceKind kind)
        {
            var ids = new List<string>();
            for (int c = 0; c < Columns; c++) for (int r = 0; r < Rows; r++)
                if (_board[c, r] != null && MatchesRemovalKind(_board[c, r].Kind, kind)) ids.Add("board:" + c + ":" + r);
            for (int i = 0; i < Ordered.Count; i++) if (MatchesRemovalKind(Ordered[i].Kind, kind)) ids.Add("queue:" + i);
            return ids;
        }
        internal SimulationPiece SelectWeighted(double sample, bool excludeFalling = false)
        {
            if (double.IsNaN(sample) || sample < 0 || sample >= 1) throw new ArgumentOutOfRangeException(nameof(sample));
            double total = 0;
            foreach (var w in Weighted)
                if (!excludeFalling || w.Piece.Kind != BoardPieceKind.FallingUnbreakable) total += w.Weight;
            if (total == 0) return _nonFallingQueueFallback ?? throw new InvalidOperationException("A non-falling queue fallback is required.");
            double value = sample * total; SimulationPiece last = null;
            foreach (var w in Weighted)
            {
                if (w.Weight <= 0 || (excludeFalling && w.Piece.Kind == BoardPieceKind.FallingUnbreakable)) continue;
                last = w.Piece; if (value < w.Weight) return w.Piece; value -= w.Weight;
            }
            return last;
        }
        internal static LevelSimulationDefinition Capture(LevelDefinition level)
        {
            if (level == null || string.IsNullOrEmpty(AssetDatabase.GetAssetPath(level))) throw new ArgumentException("Select one project level asset.");
            if (!LevelCatalog.IsReady(out string catalogError)) throw new ArgumentException(catalogError);
            int position = LevelCatalog.GetPosition(level);
            int stableId = LevelCatalog.GetId(level);
            if (position <= 0 || stableId <= 0) throw new ArgumentException("Add this level asset to the Level Catalog before capturing it.");
            return CaptureData(level, stableId, AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(level)), position);
        }

        internal static LevelSimulationDefinition CaptureSynthetic(LevelDefinition level, int fixtureId = 0)
        {
            if (level == null || !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(level))) throw new ArgumentException("Synthetic capture requires an in-memory fixture, not a published asset.");
            return CaptureData(level, fixtureId, "synthetic", 0);
        }

        private static LevelSimulationDefinition CaptureData(LevelDefinition level, int stableId, string sourceGuid, int position)
        {
            if (level == null || !level.UsesPrefabDefinition) throw new ArgumentException("Select a prefab-format level.");
            if (!level.IsValid(out string error)) throw new ArgumentException(error);
            Func<GameObject, SimulationPiece> convert = prefab =>
            {
                if (prefab == null) return null;
                if (!BoardPieceDefinition.TryGet(prefab, out var p, out string issue)) throw new ArgumentException(issue);
                var pattern = StadiumTargetPattern.Row;
                if (p.Kind == BoardPieceKind.Stadium)
                {
                    if (!prefab.TryGetComponent(out BoardObstacle stadium))
                        throw new ArgumentException("Missing Stadium configuration on " + p.SaveId);
                    pattern = stadium.TargetPattern;
                }
                return new SimulationPiece(p.SaveId, p.Kind, p.TowerLevel, p.Durability, pattern);
            };
            var board = new SimulationPiece[level.columns, level.rows];
            for (int c = 0; c < level.columns; c++) for (int r = 0; r < level.rows; r++) board[c, r] = convert(level.StartingPrefabAt(c, r));
            var ordered = new List<SimulationPiece>(); foreach (var q in level.OrderedQueue) ordered.Add(convert(q.prefab));
            var weighted = new List<SimulationWeight>(); foreach (var w in level.WeightedQueue) weighted.Add(new SimulationWeight(convert(w.prefab), w.weight));
            var goals = new List<SimulationObjective>(); foreach (var g in level.objectives)
                goals.Add(new SimulationObjective(g.type, g.type == LevelObjectiveType.ReachTowerLevel ? convert(g.towerPrefab).Level : g.target, g.useRemovalTarget));
            var fallback = !weighted.Exists(w => w.Weight > 0 && w.Piece.Kind != BoardPieceKind.FallingUnbreakable)
                ? convert(level.SelectWeightedPrefab(0, excludeFalling: true)) : null;
            var zones = new List<SimulationZone>();
            foreach (var zone in level.Rezones)
            {
                var cells = new List<Vector2Int>();
                for (int r = 0; r < level.rows; r++) for (int c = 0; c < level.columns; c++)
                    if (level.RezoneKeyAt(c, r) == zone.Key) cells.Add(new Vector2Int(c, r));
                var goal = zone.Objective;
                zones.Add(new SimulationZone(zone.Key, zone.Rgb, new SimulationObjective(goal.type,
                    goal.type == LevelObjectiveType.ReachTowerLevel ? convert(goal.towerPrefab).Level : goal.target, goal.useRemovalTarget), cells));
            }
            return new LevelSimulationDefinition(stableId, level.moveLimit, board, ordered, weighted, goals,
                sourceGuid, position, fallback, zones);
        }
    }
}
