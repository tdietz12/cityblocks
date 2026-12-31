using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Gameplay
{
    public partial class GridController
    {
        private static readonly Vector2Int[] RezoneNeighbours =
        {
            Vector2Int.zero, Vector2Int.down, Vector2Int.up, Vector2Int.left, Vector2Int.right
        };
        private LevelDefinition _rezoneLevel;
        private readonly HashSet<string> _unlockedZones = new HashSet<string>(StringComparer.Ordinal);
        private int _lockedZoneCount;
        internal bool HasLockedZones => _lockedZoneCount > 0;
        internal bool RezoneInitialSettlementPending { get; set; }
        public event Action RezoneChanged;

        internal GameObject RezonePieceAt(int column, int row)
        {
            if (!IsRezoneLocked(column, row)) return null;
            GameObject tower = grid == null ? null : grid[column, row];
            if (tower != null) return tower;
            BoardObstacle obstacle = obstacles == null ? null : obstacles[column, row];
            return obstacle == null ? null : obstacle.gameObject;
        }

        public bool IsRezoneLocked(int column, int row)
        {
            if (_lockedZoneCount == 0) return false;
            string key = _rezoneLevel.RezoneKeyAt(column, row);
            return !string.IsNullOrEmpty(key) && !_unlockedZones.Contains(key);
        }

        internal void ResetRezone(LevelDefinition definition)
        {
            _rezoneLevel = definition.HasRezoneData ? definition : null;
            _unlockedZones.Clear();
            _lockedZoneCount = _rezoneLevel?.Rezones.Count ?? 0;
            RezoneInitialSettlementPending = false;
        }

        internal static string RezoneLayoutSignature(LevelDefinition definition)
        {
            if (!definition.HasRezoneData) return null;
            var layout = new StringBuilder().Append(definition.columns).Append(':').Append(definition.rows);
            var zones = new List<RezoneDefinition>(definition.Rezones);
            zones.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            foreach (RezoneDefinition zone in zones)
            {
                LevelObjective objective = zone.Objective;
                layout.Append('|').Append(zone.Key).Append(':').Append((int)objective.type).Append(':');
                if (objective.type == LevelObjectiveType.ReachTowerLevel)
                    layout.Append(objective.towerPrefab.GetComponent<BoardPieceDefinition>().TowerLevel);
                else if (objective.type == LevelObjectiveType.ReachScore || objective.useRemovalTarget)
                    layout.Append('T').Append(objective.target);
                else
                    layout.Append('F').Append(definition.RequiredRemovalCount(objective.type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable));
                for (int row = 0; row < definition.rows; row++)
                    for (int col = 0; col < definition.columns; col++)
                        if (definition.RezoneKeyAt(col, row) == zone.Key)
                            layout.Append(';').Append(col).Append(',').Append(row);
            }
            return layout.ToString();
        }

        internal static void PrepareRezoneRun(LevelDefinition definition, LevelRunData run, bool resume)
        {
            string signature = RezoneLayoutSignature(definition);
            if (!resume)
            {
                if (signature == null) return;
                run.rezoneSaveVersion = 1;
                run.rezoneLayoutSignature = signature;
                return;
            }
            if (signature == null && run.rezoneSaveVersion == 0 && string.IsNullOrEmpty(run.rezoneLayoutSignature) &&
                (run.unlockedRezoneKeys?.Count ?? 0) == 0) return;
            const string error = "This attempt cannot resume because its Rezone layout or saved unlocks do not match the level. The saved attempt was not changed.";
            if (signature == null || run.rezoneSaveVersion != 1 || run.rezoneLayoutSignature != signature || run.unlockedRezoneKeys == null)
                throw new InvalidOperationException(error);
            var known = new HashSet<string>();
            var unlocked = new HashSet<string>();
            foreach (RezoneDefinition zone in definition.Rezones) known.Add(zone.Key);
            foreach (string key in run.unlockedRezoneKeys)
                if (!known.Contains(key) || !unlocked.Add(key)) throw new InvalidOperationException(error);
        }

        internal void BindRezoneRun(LevelRunData run)
        {
            if (_rezoneLevel == null) return;
            _unlockedZones.Clear();
            _unlockedZones.UnionWith(run.unlockedRezoneKeys);
            _lockedZoneCount = _rezoneLevel.Rezones.Count - _unlockedZones.Count;
        }

        internal void CaptureRezoneRun(LevelRunData run)
        {
            if (_rezoneLevel == null) return;
            run.unlockedRezoneKeys.Clear();
            foreach (RezoneDefinition zone in _rezoneLevel.Rezones)
                if (_unlockedZones.Contains(zone.Key)) run.unlockedRezoneKeys.Add(zone.Key);
        }

        internal bool OpenCompletedRezones(Func<LevelObjective, bool> meetsObjective)
        {
            if (!HasLockedZones || !IsSettled()) return false;
            var openingKeys = new HashSet<string>();
            foreach (RezoneDefinition zone in _rezoneLevel.Rezones)
                if (!_unlockedZones.Contains(zone.Key) && meetsObjective(zone.Objective)) openingKeys.Add(zone.Key);
            if (openingKeys.Count == 0) return false;
            _unlockedZones.UnionWith(openingKeys);
            _lockedZoneCount -= openingKeys.Count;

            for (int col = 0; col < totalColumns; col++)
            {
                bool openedInColumn = false;
                for (int row = 0; row < totalRows - 1; row++)
                {
                    if (!openingKeys.Contains(_rezoneLevel.RezoneKeyAt(col, row))) continue;
                    openedInColumn = true;
                    foreach (Vector2Int offset in RezoneNeighbours)
                    {
                        int x = col + offset.x;
                        int y = row + offset.y;
                        if (IsAvailable(x, y) && !IsRezoneLocked(x, y) && grid[x, y] != null)
                            grid[x, y].GetComponent<TowerController>().merge = true;
                    }
                }
                if (openedInColumn) ResolveGravity(col);
            }
            RezoneChanged?.Invoke();
            return true;
        }
    }
}
