using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    [Serializable]
    public sealed class PrefabGridRow
    {
        public GameObject[] cells = new GameObject[0];
        public PrefabGridRow() { }
        public PrefabGridRow(int columns) { cells = new GameObject[columns]; }
    }

    [Serializable]
    public sealed class PrefabQueueEntry
    {
        public GameObject prefab;
        public List<GameObject> tutorialSteps = new List<GameObject>();
    }

    [Serializable]
    public sealed class WeightedPrefabEntry
    {
        public GameObject prefab;
        [Min(0f)] public float weight = 1f;
    }

    public partial class LevelDefinition
    {
        public const int CurrentPrefabFormatVersion = 1;
        [SerializeField, HideInInspector] private int _formatVersion;
        [SerializeField, HideInInspector] private BoardPieceCatalog _pieceCatalog;
        [SerializeField, HideInInspector] private List<PrefabGridRow> _prefabGrid = new List<PrefabGridRow>();
        [SerializeField, HideInInspector] private List<PrefabQueueEntry> _orderedQueue = new List<PrefabQueueEntry>();
        [SerializeField, HideInInspector] private List<WeightedPrefabEntry> _weightedQueue = new List<WeightedPrefabEntry>();

        public int FormatVersion => _formatVersion;
        public bool UsesPrefabDefinition => _formatVersion == CurrentPrefabFormatVersion;
        public BoardPieceCatalog PieceCatalog => _pieceCatalog;
        public IReadOnlyList<PrefabGridRow> PrefabGrid => _prefabGrid;
        public IReadOnlyList<PrefabQueueEntry> OrderedQueue => _orderedQueue;
        public IReadOnlyList<WeightedPrefabEntry> WeightedQueue => _weightedQueue;
        public int FirstWinCoins => difficulty == LevelDifficulty.VeryHard ? 100 : difficulty == LevelDifficulty.Hard ? 50 : 20;

        public void SynchronizeFirstWinCoins()
        {
            if (firstWinRewards == null) firstWinRewards = new RewardAmounts();
            firstWinRewards.coins = FirstWinCoins;
        }

        public RewardAmounts ExportFirstWinRewards()
        {
            return new RewardAmounts { coins = FirstWinCoins, deleteUses = firstWinRewards.deleteUses,
                levelUpUses = firstWinRewards.levelUpUses, lookAheadUses = firstWinRewards.lookAheadUses,
                extraTurnsUses = firstWinRewards.extraTurnsUses };
        }

        // Explicit main-thread authoring/migration operation. Never called by serialization callbacks.
        public void ConfigurePrefabData(BoardPieceCatalog catalog, List<PrefabGridRow> board,
            List<PrefabQueueEntry> ordered, List<WeightedPrefabEntry> weighted, List<LevelObjective> newObjectives)
        {
            _pieceCatalog = catalog;
            _prefabGrid = board;
            _orderedQueue = ordered;
            _weightedQueue = weighted;
            objectives = newObjectives;
            _formatVersion = CurrentPrefabFormatVersion;
        }

        public void ResizePrefabGrid(int newColumns, int newRows)
        {
            newColumns = Mathf.Clamp(newColumns, 3, 7);
            newRows = Mathf.Clamp(newRows, 3, 7);
            if (_prefabGrid == null) _prefabGrid = new List<PrefabGridRow>();
            while (_prefabGrid.Count < newRows) _prefabGrid.Add(new PrefabGridRow(newColumns));
            while (_prefabGrid.Count > newRows) _prefabGrid.RemoveAt(_prefabGrid.Count - 1);
            for (int row = 0; row < newRows; row++)
            {
                if (_prefabGrid[row] == null) _prefabGrid[row] = new PrefabGridRow(newColumns);
                GameObject[] old = _prefabGrid[row].cells;
                if (old != null && old.Length == newColumns) continue;
                var resized = new GameObject[newColumns];
                if (old != null) Array.Copy(old, resized, Math.Min(old.Length, newColumns));
                _prefabGrid[row].cells = resized;
            }
            ResizeRezoneGrid(newColumns, newRows);
            columns = newColumns;
            rows = newRows;
        }

        public GameObject StartingPrefabAt(int column, int row)
        {
            return UsesPrefabDefinition && row >= 0 && row < rows && column >= 0 && column < columns &&
                _prefabGrid != null && row < _prefabGrid.Count && _prefabGrid[row] != null &&
                _prefabGrid[row].cells != null && column < _prefabGrid[row].cells.Length ? _prefabGrid[row].cells[column] : null;
        }

        private static bool MatchesRemovalKind(BoardPieceKind piece, BoardPieceKind requested) =>
            requested == BoardPieceKind.Breakable ? BoardPieceDefinition.IsBreakableForObjectives(piece) : piece == requested;

        public int RequiredRemovalCount(BoardPieceKind kind)
        {
            int count = 0;
            if (_prefabGrid != null) foreach (PrefabGridRow row in _prefabGrid)
                if (row != null && row.cells != null) foreach (GameObject prefab in row.cells)
                    if (BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out _) && MatchesRemovalKind(piece.Kind, kind)) count++;
            if (_orderedQueue != null) foreach (PrefabQueueEntry entry in _orderedQueue)
                if (entry != null && BoardPieceDefinition.TryGet(entry.prefab, out BoardPieceDefinition piece, out _) && MatchesRemovalKind(piece.Kind, kind)) count++;
            return count;
        }

        public bool HasRandomSource(BoardPieceKind kind)
        {
            if (_weightedQueue != null) foreach (WeightedPrefabEntry entry in _weightedQueue)
                if (entry != null && entry.weight > 0f && BoardPieceDefinition.TryGet(entry.prefab, out BoardPieceDefinition piece, out _) && piece.Kind == kind) return true;
            return false;
        }

        private bool HasWeightedFallingUnbreakable() => _weightedQueue.Exists(entry =>
            entry.prefab.GetComponent<BoardPieceDefinition>().Kind == BoardPieceKind.FallingUnbreakable);

        public bool ValidatePrefabQueue(out string error)
        {
            if (_orderedQueue == null || _weightedQueue == null)
            {
                error = "Level asset '" + name + "': queue collections are missing.";
                return false;
            }
            for (int index = 0; index < _orderedQueue.Count; index++)
            {
                PrefabQueueEntry entry = _orderedQueue[index];
                if (!ValidatePiece(entry == null ? null : entry.prefab, "ordered queue entry " + index, true, out error)) return false;
                if (entry.tutorialSteps == null)
                {
                    error = "Level asset '" + name + "': tutorial list is missing at ordered entry " + index;
                    return false;
                }
                for (int step = 0; step < entry.tutorialSteps.Count; step++)
                    if (entry.tutorialSteps[step] == null)
                    {
                        error = "Level asset '" + name + "': missing tutorial prefab at entry " + index + ", step " + step;
                        return false;
                    }
            }
            var keys = new HashSet<GameObject>();
            double total = 0d;
            for (int index = 0; index < _weightedQueue.Count; index++)
            {
                WeightedPrefabEntry entry = _weightedQueue[index];
                if (!ValidatePiece(entry == null ? null : entry.prefab, "weighted queue entry " + index, true, out error)) return false;
                if (!keys.Add(entry.prefab) || float.IsNaN(entry.weight) || float.IsInfinity(entry.weight) || entry.weight < 0f)
                {
                    error = "Level asset '" + name + "': duplicate key or invalid weight at weighted queue entry " + index + " ('" + entry.prefab.name + "').";
                    return false;
                }
                total += entry.weight;
            }
            if (total <= 0d && !HasWeightedFallingUnbreakable())
            {
                error = "Level asset '" + name + "': weighted queue needs a positive weight or a falling unbreakable source.";
                return false;
            }
            error = null;
            return true;
        }

        internal bool HasRemovedRequiredPieces(BoardPieceKind kind, LevelRunData run)
        {
            for (int row = 0; row < rows; row++)
                for (int column = 0; column < columns; column++)
                {
                    GameObject prefab = StartingPrefabAt(column, row);
                    if (prefab != null && MatchesRemovalKind(prefab.GetComponent<BoardPieceDefinition>().Kind, kind) &&
                        !run.removedRequiredPieceIds.Contains("board:" + column + ":" + row)) return false;
                }
            for (int entry = 0; entry < OrderedQueue.Count; entry++)
                if (MatchesRemovalKind(OrderedQueue[entry].prefab.GetComponent<BoardPieceDefinition>().Kind, kind) &&
                    !run.removedRequiredPieceIds.Contains("queue:" + entry)) return false;
            return true;
        }

        internal GameObject NonFallingQueueFallback()
        {
            GameObject fallback = null;
            int lowestTower = int.MaxValue;
            foreach (GameObject prefab in PieceCatalog.Prefabs)
            {
                BoardPieceDefinition piece = prefab.GetComponent<BoardPieceDefinition>();
                if (!piece.CanEnterQueue || piece.Kind == BoardPieceKind.FallingUnbreakable || piece.Kind == BoardPieceKind.Stadium) continue;
                if (fallback == null) fallback = prefab;
                if (piece.Kind != BoardPieceKind.Tower || piece.TowerLevel >= lowestTower) continue;
                fallback = prefab;
                lowestTower = piece.TowerLevel;
            }
            return fallback;
        }

        public GameObject SelectWeightedPrefab(double sample) => SelectWeightedPrefab(sample, false);

        public GameObject SelectWeightedPrefab(double sample, bool excludeFalling)
        {
            if (!ValidatePrefabQueue(out string error)) throw new InvalidOperationException(error);
            if (double.IsNaN(sample) || double.IsInfinity(sample) || sample < 0d || sample >= 1d)
                throw new ArgumentOutOfRangeException(nameof(sample), "Selection sample must be in [0, 1).");
            double total = 0d;
            foreach (WeightedPrefabEntry entry in _weightedQueue)
                if (IsEligibleQueueWeight(entry, excludeFalling)) total += entry.weight;
            if (total == 0d) return NonFallingQueueFallback();
            double threshold = sample * total;
            GameObject lastPositive = null;
            foreach (WeightedPrefabEntry entry in _weightedQueue)
            {
                if (!IsEligibleQueueWeight(entry, excludeFalling)) continue;
                lastPositive = entry.prefab;
                if (threshold < entry.weight) return entry.prefab;
                threshold -= entry.weight;
            }
            return lastPositive;
        }

        private static bool IsEligibleQueueWeight(WeightedPrefabEntry entry, bool excludeFalling) =>
            entry.weight > 0f && (!excludeFalling || entry.prefab.GetComponent<BoardPieceDefinition>().Kind != BoardPieceKind.FallingUnbreakable);

        private bool ValidatePiece(GameObject prefab, string location, bool queued, out string error)
        {
            string prefix = "Level asset '" + name + "', " + location + ": ";
            if (!BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out error))
            {
                error = prefix + error;
                return false;
            }
            if (queued && !piece.CanEnterQueue)
            {
                string kind = piece.Kind == BoardPieceKind.ParkingStructure ? "Parking Structure" : "fixed unbreakable";
                error = prefix + kind + " prefab '" + prefab.name + "' cannot enter the queue.";
                return false;
            }
            if (_pieceCatalog == null || !_pieceCatalog.Contains(prefab))
            {
                error = prefix + "prefab '" + prefab.name + "' is not registered in the piece catalog.";
                return false;
            }
            if (piece.Kind != BoardPieceKind.Tower && prefab.GetComponent<BoardObstacle>() == null)
            {
                error = prefix + "obstacle prefab '" + prefab.name + "' has no root BoardObstacle.";
                return false;
            }
            error = null;
            return true;
        }

        public bool IsPrefabDefinitionValid(out string error)
        {
            if (!UsesPrefabDefinition)
            {
                error = "Level asset '" + name + "': unsupported prefab format " + _formatVersion;
                return false;
            }
            if (columns < 3 || columns > 7 || rows < 3 || rows > 7 || moveLimit < 0 || !Enum.IsDefined(typeof(LevelDifficulty), difficulty))
            {
                error = "Difficulty, dimensions, or move limit is invalid.";
                return false;
            }
            if (_pieceCatalog == null)
            {
                error = "Level asset '" + name + "': missing piece catalog.";
                return false;
            }
            if (!_pieceCatalog.IsValid(out error)) return false;
            if (_prefabGrid == null || _prefabGrid.Count != rows)
            {
                error = "Level asset '" + name + "': prefab grid row count does not match dimensions.";
                return false;
            }
            for (int row = 0; row < rows; row++)
            {
                if (_prefabGrid[row] == null || _prefabGrid[row].cells == null || _prefabGrid[row].cells.Length != columns)
                {
                    error = "Level asset '" + name + "': prefab grid width is invalid at row " + row;
                    return false;
                }
                for (int column = 0; column < columns; column++)
                    if (_prefabGrid[row].cells[column] != null && !ValidatePiece(_prefabGrid[row].cells[column], "cell (" + column + ", " + row + ")", false, out error)) return false;
            }
            if (!ValidatePrefabQueue(out error)) return false;
            if (objectives == null || objectives.Count == 0)
            {
                error = "Level asset '" + name + "': at least one objective is required.";
                return false;
            }
            foreach (LevelObjective objective in objectives)
                if (!ValidatePrefabObjective(objective, out error)) return false;
            if (!_weightedQueue.Exists(entry => IsEligibleQueueWeight(entry, true)) && NonFallingQueueFallback() == null)
            {
                error = "The piece catalog needs a non-falling queue piece for refills while falling unbreakables are blocked.";
                return false;
            }
            if (firstWinRewards == null || !firstWinRewards.IsValid)
            {
                error = "Level asset '" + name + "': first-win rewards are missing or negative.";
                return false;
            }
            return ValidateRezones(out error);
        }

        private bool ValidatePrefabObjective(LevelObjective objective, out string error)
        {
            error = null;
            if (objective == null || !Enum.IsDefined(typeof(LevelObjectiveType), objective.type))
                error = "Missing or unsupported objective.";
            else if (objective.type == LevelObjectiveType.ReachTowerLevel)
            {
                if (!ValidatePiece(objective.towerPrefab, "Reach Tower objective", false, out error)) return false;
                if (objective.towerPrefab.GetComponent<BoardPieceDefinition>().Kind != BoardPieceKind.Tower)
                    error = "Reach Tower requires a numbered tower prefab, not an obstacle.";
            }
            else if (objective.type == LevelObjectiveType.ReachScore)
            {
                if (objective.target < 1) error = "Score target must be positive.";
            }
            else
            {
                BoardPieceKind kind = objective.type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable;
                bool recurring = kind == BoardPieceKind.FallingUnbreakable ? HasWeightedFallingUnbreakable() : HasRandomSource(kind);
                if (objective.useRemovalTarget && (objective.target < 1 || (!recurring && objective.target > RequiredRemovalCount(kind))))
                    error = objective.type + " target must be positive and available from starting/ordered pieces or a recurring queue source.";
                if (!objective.useRemovalTarget && recurring)
                    error = objective.type + " requires a target because its queue source has no finite total.";
            }
            if (error == null) return true;
            error = "Level asset '" + name + "': " + error;
            return false;
        }

        private bool ValidateRezones(out string error)
        {
            error = null;
            if (!HasRezoneData) return true;
            if (_rezoneGrid == null || _rezoneGrid.Count != rows || _rezones == null || _rezones.Count == 0)
            {
                error = "Rezone grid is missing rows or zone definitions.";
                return false;
            }
            var colors = new HashSet<int>();
            var zones = new Dictionary<string, RezoneDefinition>();
            foreach (RezoneDefinition zone in _rezones)
            {
                if (zone == null || !Guid.TryParseExact(zone.Key, "N", out _) || zones.ContainsKey(zone.Key) ||
                    zone.Rgb < 0 || zone.Rgb > 0xffffff || !colors.Add(zone.Rgb))
                {
                    error = "Rezone has a missing or duplicate key or an invalid or duplicate color.";
                    return false;
                }
                zones.Add(zone.Key, zone);
                if (!ValidatePrefabObjective(zone.Objective, out error))
                {
                    error = "Rezone #" + zone.Rgb.ToString("X6") + ": " + error;
                    return false;
                }
            }
            var used = new HashSet<string>();
            for (int row = 0; row < rows; row++)
            {
                if (_rezoneGrid[row]?.cells == null || _rezoneGrid[row].cells.Length != columns)
                {
                    error = "Rezone grid width is invalid at row " + row + ".";
                    return false;
                }
                for (int col = 0; col < columns; col++)
                {
                    string key = RezoneKeyAt(col, row);
                    if (string.IsNullOrEmpty(key)) continue;
                    if (!zones.ContainsKey(key))
                    {
                        error = "Rezone cell (" + col + ", " + row + ") has no matching zone.";
                        return false;
                    }
                    used.Add(key);
                }
            }
            foreach (RezoneDefinition zone in _rezones)
            {
                if (!used.Contains(zone.Key))
                {
                    error = "Rezone #" + zone.Rgb.ToString("X6") + " has no painted cells.";
                    return false;
                }
                if (zone.Objective.type != LevelObjectiveType.RemoveAllBreakables && zone.Objective.type != LevelObjectiveType.RemoveAllFallingUnbreakables) continue;
                BoardPieceKind kind = zone.Objective.type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable;
                int protectedCount = 0;
                for (int row = 0; row < rows; row++)
                    for (int col = 0; col < columns; col++)
                        if (RezoneKeyAt(col, row) == zone.Key && BoardPieceDefinition.TryGet(StartingPrefabAt(col, row), out BoardPieceDefinition piece, out _) && MatchesRemovalKind(piece.Kind, kind))
                            protectedCount++;
                bool recurring = kind == BoardPieceKind.FallingUnbreakable ? HasWeightedFallingUnbreakable() : HasRandomSource(kind);
                if ((!zone.Objective.useRemovalTarget && protectedCount > 0) ||
                    (zone.Objective.useRemovalTarget && !recurring && zone.Objective.target > RequiredRemovalCount(kind) - protectedCount))
                {
                    error = "Rezone #" + zone.Rgb.ToString("X6") + " cannot open: its objective needs pieces protected by this same zone.";
                    return false;
                }
            }
            return true;
        }
    }
}
