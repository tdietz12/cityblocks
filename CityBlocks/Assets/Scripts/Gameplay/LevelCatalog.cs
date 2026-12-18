using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    public static class LevelCatalog
    {
        public const string AssetPath = "Assets/Resources/LevelCatalog.asset";
        private static LevelCatalogDefinition _catalog;
        private static bool _validated;
        private static bool _valid;
        private static string _error;
        private static readonly LevelDefinition[] Empty = new LevelDefinition[0];

        public static LevelCatalogDefinition Definition
        {
            get
            {
                if (_catalog == null)
                {
#if UNITY_EDITOR
                    _catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<LevelCatalogDefinition>(AssetPath);
#else
                    _catalog = Resources.Load<LevelCatalogDefinition>("LevelCatalog");
#endif
                }
                return _catalog;
            }
        }

        public static IReadOnlyList<LevelDefinition> Levels => Definition != null ? Definition.Levels : Empty;
        public static bool IsReady(out string error)
        {
            if (!_validated)
            {
                _valid = Definition != null && Definition.IsValid(out _error);
                if (Definition == null) _error = "Level Catalog is missing. Import the existing levels using Tools / City Blocks / Levels / Import Legacy Level Catalog.";
                _validated = true;
            }
            error = _error;
            return _valid;
        }

        public static LevelDefinition GetByPosition(int position) => IsReady(out _) ? Definition.GetByPosition(position) : null;
        public static LevelDefinition GetById(int id) => IsReady(out _) ? Definition.GetById(id) : null;
        public static int GetPosition(LevelDefinition definition) => Definition != null ? Definition.GetPosition(definition) : 0;
        public static int GetId(LevelDefinition definition) => Definition != null ? Definition.GetId(definition) : 0;
        public static LevelDefinition NextInOrder(LevelDefinition definition) => IsReady(out _) ? Definition.NextInOrder(definition) : null;

        // Transitional identity adapters. Step 2 converts every caller explicitly.
        public static LevelDefinition Get(int stableId) => GetById(stableId);
        public static LevelDefinition Next(int stableId) => NextInOrder(GetById(stableId));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Invalidate()
        {
            _catalog = null;
            _validated = false;
            _valid = false;
            _error = null;
        }
    }
}
