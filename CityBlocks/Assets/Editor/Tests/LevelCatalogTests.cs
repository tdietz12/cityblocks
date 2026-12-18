using System;
using System.Collections.Generic;
using System.IO;
using Gameplay;
using UnityEditor;
using UnityEngine;
using CatalogMigration = global::EditorTools.LevelCatalogMigration;

namespace CityBlocks.EditorTests
{
    public static class LevelCatalogTests
    {
        private static int _assertions;
        private static void Check(bool condition, string message)
        {
            _assertions++;
            if (!condition) throw new InvalidOperationException("Catalog assertion failed: " + message);
        }

        [MenuItem("Tools/City Blocks/Tests/Level Catalog Foundation")]
        public static void Run() { Debug.Log("[LevelCatalogTests] " + Verify() + " assertions passed."); }

        public static int Verify()
        {
            _assertions = 0;
            Check(!EditorApplication.isPlaying && !EditorApplication.isCompiling, "Edit Mode only");
            var canonical = AssetDatabase.LoadAssetAtPath<LevelCatalogDefinition>(LevelCatalog.AssetPath);
            Check(canonical != null && canonical.IsValid(out _), "Canonical catalog validates");
            List<LevelDefinition> legacy = CatalogMigration.DryRun();
            Check(canonical.Count > 0 && legacy.Count > 0, "Current catalog and legacy identity baseline have entries");
            for (int index = 0; index < legacy.Count; index++)
            {
                int position = canonical.GetPosition(legacy[index]);
                Check(position == 0 || canonical.GetByPosition(position) == legacy[index], "Current membership/reference round trip " + index);
                Check(canonical.GetId(legacy[index]) == legacy[index].levelNumber, "Original ID " + index);
                Check(position > 0 ? canonical.GetById(legacy[index].levelNumber) == legacy[index] : canonical.GetById(legacy[index].levelNumber) == null, "Active/retired identity lookup " + index);
            }
            string originalJson = EditorJsonUtility.ToJson(canonical);
            CatalogMigration.ImportLegacyCatalog();
            Check(originalJson == EditorJsonUtility.ToJson(canonical), "Migration is idempotent");

            var objects = new List<UnityEngine.Object>();
            string folder = "Assets/Editor/Tests/__CatalogFixture_" + Guid.NewGuid().ToString("N");
            try
            {
                var a = UnityEngine.Object.Instantiate(legacy[0]); objects.Add(a); a.name = "A"; a.levelNumber = 0;
                var b = UnityEngine.Object.Instantiate(legacy[0]); objects.Add(b); b.name = "B"; b.levelNumber = 0;
                var c = UnityEngine.Object.Instantiate(legacy[0]); objects.Add(c); c.name = "C"; c.levelNumber = 0;
                Check(a.IsValid(out _), "Standalone level validates without authored number");
                var registry = ScriptableObject.CreateInstance<LevelIdentityRegistry>(); objects.Add(registry);
                Check(registry.Reserve(a, "a", 41) == 41 && registry.Reserve(b, "b", 7) == 7 && registry.Reserve(c, "c", 20) == 20, "Separate identities");
                Check(registry.IsValid(out _), "Registry validates");
                Check(registry.Reserve(a, "a") == 41, "Re-register retains identity");
                bool rejected = false;
                try { registry.Reserve(c, "another", 41); } catch (InvalidOperationException) { rejected = true; }
                Check(rejected, "Duplicate identity rejected");
                var catalog = ScriptableObject.CreateInstance<LevelCatalogDefinition>(); objects.Add(catalog);
                catalog.Initialize(registry, new[] { a, b, c });
                Check(catalog.IsValid(out _), "Synthetic catalog validates");
                Check(catalog.GetByPosition(1) == a && catalog.GetById(7) == b && catalog.GetPosition(c) == 3, "Position differs from ID");
                Check(catalog.NextInOrder(a) == b && catalog.NextInOrder(c) == null, "Next follows order; final has no next");
                Check(catalog.GetByPosition(0) == null && catalog.GetByPosition(4) == null && catalog.GetById(999) == null, "Bounds");

                var serialized = new SerializedObject(catalog);
                SerializedProperty list = serialized.FindProperty("_levels");
                Undo.IncrementCurrentGroup();
                Undo.SetCurrentGroupName("Synthetic Catalog Reorder");
                list.MoveArrayElement(2, 0);
                serialized.ApplyModifiedProperties();
                Undo.FlushUndoRecordObjects();
                Check(catalog.GetByPosition(1) == c && catalog.GetPosition(b) == 3, "Serialized drag-reorder model");
                Check(catalog.GetId(c) == 20 && catalog.GetById(41) == a && catalog.NextInOrder(c) == a, "Reorder preserves identities");
                Undo.PerformUndo();
                Check(catalog.GetByPosition(1) == a && catalog.GetPosition(c) == 3, "Undo restores order");
                Undo.PerformRedo();
                Check(catalog.GetByPosition(1) == c, "Redo restores reordered list");
                Undo.ClearUndo(catalog);
                serialized.Update(); list = serialized.FindProperty("_levels");
                list.GetArrayElementAtIndex(2).objectReferenceValue = null;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Check(!catalog.IsValid(out string missing) && missing.Contains("position 3"), "Null row remains numbered and invalid");
                Check(catalog.GetById(7) == null && registry.GetId(b) == 7, "Removed ID reserved but not playable");
                list.GetArrayElementAtIndex(2).objectReferenceValue = b;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Check(catalog.GetId(b) == 7 && catalog.IsValid(out _), "Re-add restores identity");
                list.GetArrayElementAtIndex(1).objectReferenceValue = c;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Check(!catalog.IsValid(out string duplicate) && duplicate.Contains("duplicate"), "Duplicate reference rejected");
                list.GetArrayElementAtIndex(1).objectReferenceValue = a;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                var d = UnityEngine.Object.Instantiate(a); objects.Add(d);
                int newId = registry.Reserve(d, "d");
                Check(newId > 41 && newId != 7 && registry.IsValid(out _), "Duplicate asset has new identity");
                var empty = ScriptableObject.CreateInstance<LevelCatalogDefinition>(); objects.Add(empty);
                empty.Initialize(registry, new LevelDefinition[0]);
                Check(!empty.IsValid(out _), "Empty campaign rejected");
                string before = EditorJsonUtility.ToJson(catalog);
                catalog.IsValid(out _);
                Check(before == EditorJsonUtility.ToJson(catalog), "Validation is pure");

                AssetDatabase.CreateFolder("Assets/Editor/Tests", Path.GetFileName(folder));
                var persisted = UnityEngine.Object.Instantiate(legacy[0]);
                AssetDatabase.CreateAsset(persisted, folder + "/Original.asset");
                var persistedRegistry = ScriptableObject.CreateInstance<LevelIdentityRegistry>();
                AssetDatabase.CreateAsset(persistedRegistry, folder + "/Identities.asset");
                string assetGuid = AssetDatabase.AssetPathToGUID(folder + "/Original.asset");
                int persistedId = persistedRegistry.Reserve(persisted, assetGuid);
                EditorUtility.SetDirty(persistedRegistry); AssetDatabase.SaveAssetIfDirty(persistedRegistry);
                Check(AssetDatabase.MoveAsset(folder + "/Original.asset", folder + "/Renamed.asset") == string.Empty, "Rename succeeds");
                var renamed = AssetDatabase.LoadAssetAtPath<LevelDefinition>(folder + "/Renamed.asset");
                Check(persistedRegistry.Reserve(renamed, AssetDatabase.AssetPathToGUID(folder + "/Renamed.asset")) == persistedId, "Rename keeps identity");
                var persistedCatalog = ScriptableObject.CreateInstance<LevelCatalogDefinition>();
                persistedCatalog.Initialize(persistedRegistry, new[] { renamed });
                AssetDatabase.CreateAsset(persistedCatalog, folder + "/Catalog.asset");
                AssetDatabase.ImportAsset(folder + "/Catalog.asset", ImportAssetOptions.ForceUpdate);
                var loaded = AssetDatabase.LoadAssetAtPath<LevelCatalogDefinition>(folder + "/Catalog.asset");
                Check(loaded.IsValid(out _) && loaded.GetId(loaded.GetByPosition(1)) == persistedId, "Save/reimport retains identity and order");
                Check(loaded.GetByPosition(1) == renamed, "Level outside Resources/Levels supported");
                var copied = UnityEngine.Object.Instantiate(renamed);
                AssetDatabase.CreateAsset(copied, folder + "/Copy.asset");
                int copiedId = persistedRegistry.Reserve(copied, AssetDatabase.AssetPathToGUID(folder + "/Copy.asset"));
                Check(copiedId != persistedId, "Persistent duplicate gets a new ID");
                EditorUtility.SetDirty(persistedRegistry); AssetDatabase.SaveAssetIfDirty(persistedRegistry);
                Check(AssetDatabase.DeleteAsset(folder + "/Renamed.asset"), "Fixture removal");
                Check(persistedRegistry.IsValid(out _) && persistedRegistry.GetDefinition(persistedId) == null, "Deleted references retain reserved IDs safely");
                var replacement = UnityEngine.Object.Instantiate(legacy[0]);
                AssetDatabase.CreateAsset(replacement, folder + "/Replacement.asset");
                Check(persistedRegistry.Reserve(replacement, AssetDatabase.AssetPathToGUID(folder + "/Replacement.asset")) > copiedId, "Deleted identity never reused");
            }
            finally
            {
                if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
                foreach (UnityEngine.Object item in objects) if (item != null) UnityEngine.Object.DestroyImmediate(item);
                LevelCatalog.Invalidate();
            }
            Check(LevelCatalog.IsReady(out _) && LevelCatalog.Levels.Count == canonical.Count, "Canonical lookup fresh after fixture imports");
            return _assertions;
        }

        public static string AuditBaseline()
        {
            string folder = SessionState.GetString("CityBlocks.LevelCatalog.Evidence", string.Empty);
            if (string.IsNullOrEmpty(folder)) throw new InvalidOperationException("Catalog baseline evidence is missing.");
            var changed = new List<string>();
            var unexpected = new List<string>();
            var before = new HashSet<string>();
            var allowed = new HashSet<string>
            {
                "Assets/Scripts/Gameplay/LevelCatalog.cs", "Assets/Scripts/Gameplay/LevelDefinition.cs",
                "Assets/Scripts/Gameplay/LevelDefinition.Prefabs.cs", "Assets/Editor/LevelDefinitionEditor.Prefabs.cs"
            };
            foreach (string line in File.ReadAllLines(folder + "/baseline-hashes.tsv"))
            {
                int split = line.LastIndexOf('\t');
                string path = line.Substring(0, split);
                before.Add(path);
                string hash = "MISSING";
                if (File.Exists(path))
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                        hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", string.Empty);
                if (hash == line.Substring(split + 1)) continue;
                changed.Add(path);
                if (!allowed.Contains(path)) unexpected.Add(path);
            }
            var created = new List<string>();
            foreach (string root in new[] { "Assets/Scripts", "Assets/Editor", "Assets/Resources", "Assets/Prefabs", "Assets/Scenes", "ProjectSettings", "Packages" })
                foreach (string path in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                    if (!before.Contains(path)) created.Add(path);
            File.WriteAllLines(folder + "/changed-files.txt", changed);
            File.WriteAllLines(folder + "/created-files.txt", created);
            File.WriteAllLines(folder + "/unexpected-differences.txt", unexpected);
            string summary = "Changed existing: " + string.Join(", ", changed.ToArray()) +
                "\nUnexpected: " + string.Join(", ", unexpected.ToArray()) +
                "\nCreated: " + string.Join(", ", created.ToArray()) +
                "\nScene: " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path +
                "; dirty=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty +
                "; playing=" + EditorApplication.isPlaying + "; reload=" + EditorSettings.enterPlayModeOptions;
            File.WriteAllText(folder + "/audit-summary.txt", summary);
            return summary;
        }
    }
}
