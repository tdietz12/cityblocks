using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    [Serializable]
    public sealed class RezoneDefinition
    {
        [SerializeField] private string _key;
        [SerializeField] private int _rgb;
        [SerializeField] private LevelObjective _objective;

        public string Key => _key;
        public int Rgb => _rgb;
        public Color32 Color => new Color32((byte)(_rgb >> 16), (byte)(_rgb >> 8), (byte)_rgb, 255);
        public LevelObjective Objective => _objective;

        internal RezoneDefinition(int rgb)
        {
            _key = Guid.NewGuid().ToString("N");
            _rgb = rgb;
            _objective = new LevelObjective { type = LevelObjectiveType.ReachScore, target = 0 };
        }

        internal void Recolor(int rgb) => _rgb = rgb;
    }

    public partial class LevelDefinition
    {
        [Serializable]
        private sealed class RezoneRow
        {
            public string[] cells;
            public RezoneRow(int width) => cells = new string[width];
        }

        [SerializeField, HideInInspector] private List<RezoneRow> _rezoneGrid = new List<RezoneRow>();
        [SerializeField, HideInInspector] private List<RezoneDefinition> _rezones = new List<RezoneDefinition>();

        public IReadOnlyList<RezoneDefinition> Rezones => _rezones;
        public bool HasRezoneData => (_rezones?.Count ?? 0) > 0 || (_rezoneGrid?.Count ?? 0) > 0;
        public static int RezoneRgb(Color32 color) => (color.r << 16) | (color.g << 8) | color.b;

        public string RezoneKeyAt(int column, int row)
        {
            if (column < 0 || column >= columns || row < 0 || row >= rows || _rezoneGrid == null || row >= _rezoneGrid.Count) return null;
            string[] cells = _rezoneGrid[row]?.cells;
            return cells != null && column < cells.Length ? cells[column] : null;
        }

        public bool PaintRezoneCell(int column, int row, int? rgb)
        {
            if (!UsesPrefabDefinition || column < 0 || column >= columns || row < 0 || row >= rows) return false;
            if (rgb.HasValue && (rgb.Value < 0 || rgb.Value > 0xffffff)) return false;
            RezoneDefinition zone = rgb.HasValue ? _rezones.Find(item => item != null && item.Rgb == rgb.Value) : null;
            if ((!rgb.HasValue || zone != null) && string.IsNullOrEmpty(RezoneKeyAt(column, row)) && zone == null) return false;
            if (zone != null && RezoneKeyAt(column, row) == zone.Key) return false;
            if (rgb.HasValue && zone == null)
            {
                zone = new RezoneDefinition(rgb.Value);
                _rezones.Add(zone);
            }
            while (_rezoneGrid.Count < rows) _rezoneGrid.Add(new RezoneRow(columns));
            _rezoneGrid[row].cells[column] = zone?.Key;
            ResizeRezoneGrid(columns, rows);
            return true;
        }

        public bool RecolorRezone(string key, int rgb)
        {
            if (rgb < 0 || rgb > 0xffffff || _rezones.Exists(zone => zone != null && zone.Rgb == rgb)) return false;
            RezoneDefinition selected = _rezones.Find(zone => zone != null && zone.Key == key);
            if (selected == null) return false;
            selected.Recolor(rgb);
            return true;
        }

        private void ResizeRezoneGrid(int width, int height)
        {
            if (_rezoneGrid == null || _rezoneGrid.Count == 0) return;
            while (_rezoneGrid.Count > height) _rezoneGrid.RemoveAt(_rezoneGrid.Count - 1);
            while (_rezoneGrid.Count < height) _rezoneGrid.Add(new RezoneRow(width));
            var used = new HashSet<string>();
            for (int row = 0; row < height; row++)
            {
                if (_rezoneGrid[row] == null) _rezoneGrid[row] = new RezoneRow(width);
                string[] cells = _rezoneGrid[row].cells ?? Array.Empty<string>();
                Array.Resize(ref cells, width);
                _rezoneGrid[row].cells = cells;
                foreach (string key in cells) if (!string.IsNullOrEmpty(key)) used.Add(key);
            }
            _rezones.RemoveAll(zone => zone != null && !used.Contains(zone.Key));
            if (used.Count == 0) _rezoneGrid.Clear();
        }
    }
}
