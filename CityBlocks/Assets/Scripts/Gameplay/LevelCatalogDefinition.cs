using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    public sealed class LevelCatalogDefinition : ScriptableObject
    {
        [SerializeField] private List<LevelDefinition> _levels = new List<LevelDefinition>();
        [SerializeField, HideInInspector] private LevelIdentityRegistry _identities;
        public IReadOnlyList<LevelDefinition> Levels => _levels;
        public LevelIdentityRegistry Identities => _identities;
        public int Count => _levels != null ? _levels.Count : 0;

        public LevelDefinition GetByPosition(int position) => position > 0 && position <= Count ? _levels[position - 1] : null;
        public int GetPosition(LevelDefinition definition)
        {
            if (definition == null || _levels == null) return 0;
            int index = _levels.IndexOf(definition);
            return index < 0 ? 0 : index + 1;
        }
        public int GetId(LevelDefinition definition) => _identities != null ? _identities.GetId(definition) : 0;
        public LevelDefinition GetById(int id)
        {
            LevelDefinition definition = _identities != null ? _identities.GetDefinition(id) : null;
            return GetPosition(definition) > 0 ? definition : null;
        }
        public LevelDefinition NextInOrder(LevelDefinition definition)
        {
            int position = GetPosition(definition);
            return position > 0 ? GetByPosition(position + 1) : null;
        }

        // Explicit editor migration only; normal list editing uses SerializedProperty and Undo.
        public void Initialize(LevelIdentityRegistry identities, IList<LevelDefinition> levels)
        {
            if (_identities != null || Count > 0) throw new InvalidOperationException("Catalog already initialized; preserve its custom order.");
            if (identities == null || levels == null) throw new ArgumentNullException();
            _identities = identities;
            _levels = new List<LevelDefinition>(levels);
        }

        public bool IsValid(out string error)
        {
            if (_identities == null) { error = "Catalog identity registry is missing."; return false; }
            if (!_identities.IsValid(out error)) return false;
            if (Count == 0) { error = "Add at least one level to the catalog."; return false; }
            var seen = new HashSet<LevelDefinition>();
            for (int index = 0; index < Count; index++)
            {
                LevelDefinition definition = _levels[index];
                string prefix = "Catalog position " + (index + 1) + ": ";
                if (definition == null) { error = prefix + "missing level asset."; return false; }
                if (!seen.Add(definition)) { error = prefix + "duplicate level asset '" + definition.name + "'."; return false; }
                if (GetId(definition) <= 0) { error = prefix + "stable identity is missing; register this asset in the catalog editor."; return false; }
                if (!definition.IsValid(out error)) { error = prefix + definition.name + ": " + error; return false; }
            }
            error = null;
            return true;
        }
    }
}
