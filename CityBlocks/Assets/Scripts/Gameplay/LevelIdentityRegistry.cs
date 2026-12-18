using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    public sealed class LevelIdentityRegistry : ScriptableObject
    {
        [Serializable]
        private sealed class Entry
        {
            public string assetGuid;
            public LevelDefinition definition;
            public int id;
        }

        [SerializeField, HideInInspector] private List<Entry> _entries = new List<Entry>();
        [SerializeField, HideInInspector] private int _nextId = 1;
        [SerializeField, HideInInspector] private List<int> _exportedIds = new List<int>();
        public IEnumerable<int> ExportedIds => _exportedIds ?? (IEnumerable<int>)new int[0];

        public bool ContainsId(int stableId)
        {
            foreach (Entry entry in _entries) if (entry.id == stableId) return true;
            return false;
        }

        // Explicit editor export/history import only; lookups and validation never write history.
        public void RecordExportedIds(IEnumerable<int> ids)
        {
            var incoming = new List<int>(ids);
            foreach (int id in incoming)
                if (!ContainsId(id)) throw new InvalidOperationException("Reward identity is not reserved in the catalog: " + id);
            if (_exportedIds == null) _exportedIds = new List<int>();
            foreach (int id in incoming) if (!_exportedIds.Contains(id)) _exportedIds.Add(id);
            _exportedIds.Sort();
        }

        public int GetId(LevelDefinition definition)
        {
            if (definition == null) return 0;
            foreach (Entry entry in _entries)
                if (entry.definition == definition) return entry.id;
            return 0;
        }

        public LevelDefinition GetDefinition(int id)
        {
            foreach (Entry entry in _entries)
                if (entry.id == id) return entry.definition;
            return null;
        }

        // Called only by explicit editor authoring; never by runtime lookup/validation.
        // This registry is a separate subasset so Undo of campaign membership never recycles IDs.
        public int Reserve(LevelDefinition definition, string assetGuid, int legacyId = 0)
        {
            if (definition == null || string.IsNullOrEmpty(assetGuid))
                throw new ArgumentException("A persistent level asset and GUID are required.");
            foreach (Entry entry in _entries)
            {
                if (entry.assetGuid != assetGuid) continue;
                if (legacyId > 0 && entry.id != legacyId)
                    throw new InvalidOperationException("Legacy identity conflicts with reserved identity.");
                entry.definition = definition;
                return entry.id;
            }
            int id = legacyId > 0 ? legacyId : _nextId;
            if (id <= 0 || id == int.MaxValue) throw new InvalidOperationException("Level identity allocation exhausted.");
            foreach (Entry entry in _entries)
                if (entry.id == id || entry.definition == definition)
                    throw new InvalidOperationException("Level identity is already reserved.");
            _entries.Add(new Entry { assetGuid = assetGuid, definition = definition, id = id });
            _nextId = Math.Max(_nextId, id + 1);
            return id;
        }

        public bool IsValid(out string error)
        {
            var ids = new HashSet<int>();
            var guids = new HashSet<string>();
            var definitions = new HashSet<LevelDefinition>();
            if (_entries == null || _nextId < 1) { error = "Identity registry is missing or invalid."; return false; }
            foreach (Entry entry in _entries)
            {
                if (entry == null || entry.id < 1 || entry.id >= _nextId || string.IsNullOrEmpty(entry.assetGuid) ||
                    !ids.Add(entry.id) || !guids.Add(entry.assetGuid) ||
                    (entry.definition != null && !definitions.Add(entry.definition)))
                { error = "Identity registry contains conflicting or invalid reserved identities."; return false; }
            }
            var exported = new HashSet<int>();
            if (_exportedIds != null) foreach (int id in _exportedIds)
                if (!ids.Contains(id) || !exported.Add(id))
                { error = "Exported reward history contains an unknown or duplicate stable identity."; return false; }
            error = null;
            return true;
        }
    }
}
