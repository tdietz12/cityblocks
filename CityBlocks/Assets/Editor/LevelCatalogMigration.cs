using System;
using System.Collections.Generic;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace EditorTools
{
    public static class LevelCatalogMigration
    {
        [MenuItem("Tools/City Blocks/Levels/Open Level Catalog")]
        public static void OpenCatalog()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<LevelCatalogDefinition>(LevelCatalog.AssetPath);
            if (catalog == null) { EditorUtility.DisplayDialog("Level Catalog", "Use Tools / City Blocks / Levels / Import Legacy Level Catalog first.", "OK"); return; }
            Selection.activeObject = catalog;
            EditorGUIUtility.PingObject(catalog);
        }

        public static List<LevelDefinition> DryRun()
        {
            var definitions = new List<LevelDefinition>();
            var ids = new HashSet<int>();
            foreach (string guid in AssetDatabase.FindAssets("t:LevelDefinition", new[] { "Assets/Resources/Levels" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var level = AssetDatabase.LoadAssetAtPath<LevelDefinition>(path);
                if (level == null || level.levelNumber < 1 || !ids.Add(level.levelNumber))
                    throw new InvalidOperationException("Ambiguous legacy level identity at " + path);
                if (!level.IsValid(out string error)) throw new InvalidOperationException(path + ": " + error);
                definitions.Add(level);
            }
            if (definitions.Count == 0) throw new InvalidOperationException("No legacy levels found.");
            definitions.Sort((a, b) => a.levelNumber.CompareTo(b.levelNumber));
            return definitions;
        }

        [MenuItem("Tools/City Blocks/Levels/Import Legacy Level Catalog")]
        public static void ImportLegacyCatalog()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Stop Play Mode and wait for compilation/import before editing the catalog.");
            var existing = AssetDatabase.LoadAssetAtPath<LevelCatalogDefinition>(LevelCatalog.AssetPath);
            if (existing != null)
            {
                if (!existing.IsValid(out string existingError)) throw new InvalidOperationException(existingError);
                Debug.Log("[LevelCatalog] Existing catalog kept unchanged; import never overwrites custom order.");
                return;
            }
            if (AssetDatabase.LoadMainAssetAtPath(LevelCatalog.AssetPath) != null)
                throw new InvalidOperationException("The canonical catalog path is occupied by another asset.");
            List<LevelDefinition> levels = DryRun();
            var registry = ScriptableObject.CreateInstance<LevelIdentityRegistry>();
            registry.name = "Reserved Level Identities";
            registry.hideFlags = HideFlags.HideInHierarchy;
            foreach (LevelDefinition level in levels)
                registry.Reserve(level, AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(level)), level.levelNumber);
            var catalog = ScriptableObject.CreateInstance<LevelCatalogDefinition>();
            catalog.name = "Level Catalog";
            catalog.Initialize(registry, levels);
            if (!catalog.IsValid(out string error)) throw new InvalidOperationException(error);
            AssetDatabase.CreateAsset(catalog, LevelCatalog.AssetPath);
            AssetDatabase.AddObjectToAsset(registry, catalog);
            EditorUtility.SetDirty(catalog);
            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssetIfDirty(catalog);
            AssetDatabase.SaveAssetIfDirty(registry);
            LevelCatalog.Invalidate();
            Debug.Log("[LevelCatalog] Imported " + levels.Count + " levels; original stable IDs and gameplay assets preserved.");
        }

        // Explicit list edit only. No Undo on the separate identity subasset: canceled/undone allocations stay reserved.
        public static void RegisterEditedLevels(LevelCatalogDefinition catalog)
        {
            if (catalog == null || catalog.Identities == null) throw new InvalidOperationException("Catalog identity registry is missing.");
            if (!catalog.Identities.IsValid(out string error)) throw new InvalidOperationException(error);
            foreach (LevelDefinition level in catalog.Levels)
            {
                if (level == null) continue;
                string path = AssetDatabase.GetAssetPath(level);
                if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("Only persistent project level assets can enter the catalog.");
                catalog.Identities.Reserve(level, AssetDatabase.AssetPathToGUID(path));
            }
            EditorUtility.SetDirty(catalog.Identities);
            AssetDatabase.SaveAssetIfDirty(catalog.Identities);
            LevelCatalog.Invalidate();
        }
    }

    [InitializeOnLoad]
    internal static class LevelCatalogEditorInvalidation
    {
        static LevelCatalogEditorInvalidation() { Undo.undoRedoPerformed += LevelCatalog.Invalidate; }
    }

    internal sealed class LevelCatalogAssetInvalidation : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (imported.Length + deleted.Length + moved.Length + movedFrom.Length > 0) LevelCatalog.Invalidate();
        }
    }
}
