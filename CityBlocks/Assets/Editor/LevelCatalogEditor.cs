using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Gameplay;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EditorTools
{
    [CustomEditor(typeof(LevelCatalogDefinition))]
    public sealed class LevelCatalogEditor : UnityEditor.Editor
    {
        private ReorderableList _list;
        private SerializedProperty _levels;
        private string _editError;
        private string _renameStatus;
        private static readonly GUIContent CampaignLevelsLabel = new GUIContent("Campaign Levels — drag handles to reorder", "List order controls campaign position and unlock order. Reordering preserves stable IDs used for completions and first-win rewards.");
        private static readonly GUIContent LevelReferenceHint = new GUIContent(string.Empty, "Level Definition asset at this campaign position. Reordering does not change this asset's stable ID.");
        private static readonly GUIContent SelectLevelLabel = new GUIContent("Select", "Open the referenced level in the Inspector.");
        private static readonly GUIContent RegisterIdentitiesLabel = new GUIContent("Register Missing Identities", "Assign stable IDs to catalog levels that don't have one yet. Existing IDs are preserved.");
        private static readonly GUIContent AppendLevelsLabel = new GUIContent("Drop level assets here to append them", "Drag Level Definition assets from the Project window to add them at the end of the campaign.");

        private void OnEnable()
        {
            _levels = serializedObject.FindProperty("_levels");
            _list = new ReorderableList(serializedObject, _levels, true, true, true, true);
            _list.drawHeaderCallback = rect => EditorGUI.LabelField(rect, CampaignLevelsLabel);
            _list.elementHeight = EditorGUIUtility.singleLineHeight + 6f;
            _list.drawElementCallback = (rect, index, active, focused) =>
            {
                rect.y += 2f;
                rect.height = EditorGUIUtility.singleLineHeight;
                EditorGUI.LabelField(new Rect(rect.x, rect.y, 75f, rect.height), new GUIContent("Level " + (index + 1), "Campaign position, not the level's stable ID."));
                var property = _levels.GetArrayElementAtIndex(index);
                var referenceRect = new Rect(rect.x + 78f, rect.y, Mathf.Max(40f, rect.width - 136f), rect.height);
                EditorGUI.PropertyField(referenceRect, property, GUIContent.none);
                GUI.Label(referenceRect, LevelReferenceHint, GUIStyle.none);
                using (new EditorGUI.DisabledScope(property.objectReferenceValue == null))
                    if (GUI.Button(new Rect(rect.xMax - 52f, rect.y, 52f, rect.height), SelectLevelLabel)) Selection.activeObject = property.objectReferenceValue;
            };
            _list.onAddCallback = list =>
            {
                int index = _levels.arraySize;
                _levels.arraySize++;
                _levels.GetArrayElementAtIndex(index).objectReferenceValue = null;
                list.index = index;
            };
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var catalog = (LevelCatalogDefinition)target;
            EditorGUILayout.HelpBox("Player unlocks follow list position. Reordering changes which puzzles existing players can access. Completions, active runs and first-win rewards retain their original identities.\n\nNew reward-bearing entries require an explicit reward configuration export and deployment; reordering does not create a new reward identity.", MessageType.Info);
            bool busy = EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating;
            using (new EditorGUI.DisabledScope(busy))
            {
                bool registerIdentities = GUILayout.Button(RegisterIdentitiesLabel);
                bool rename;
                using (new EditorGUI.DisabledScope(catalog.Count == 0))
                    rename = GUILayout.Button(new GUIContent("Rename Level Files by Position", "Rename level assets and their attached tutorial prefabs in catalog order. Prefabs shared by multiple catalog levels are left unchanged."));
                if (!string.IsNullOrEmpty(_renameStatus)) EditorGUILayout.HelpBox(_renameStatus, MessageType.Info);
                if (!string.IsNullOrEmpty(_editError)) EditorGUILayout.HelpBox(_editError, MessageType.Error);
 
                EditorGUI.BeginChangeCheck();
                _list.DoLayoutList();
                bool changed = EditorGUI.EndChangeCheck();
                Rect drop = GUILayoutUtility.GetRect(0f, 38f, GUILayout.ExpandWidth(true));
                GUI.Box(drop, AppendLevelsLabel);
                Event current = Event.current;
                if (!busy && drop.Contains(current.mousePosition) && (current.type == EventType.DragUpdated || current.type == EventType.DragPerform))
                {
                    bool accepted = DragAndDrop.objectReferences.Length > 0;
                    foreach (Object item in DragAndDrop.objectReferences) if (!(item is LevelDefinition) || !EditorUtility.IsPersistent(item)) accepted = false;
                    DragAndDrop.visualMode = accepted ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
                    if (accepted && current.type == EventType.DragPerform)
                    {
                        DragAndDrop.AcceptDrag();
                        foreach (Object item in DragAndDrop.objectReferences)
                        {
                            int index = _levels.arraySize++;
                            _levels.GetArrayElementAtIndex(index).objectReferenceValue = item;
                        }
                        changed = true;
                    }
                    current.Use();
                }
                if (serializedObject.ApplyModifiedProperties() || changed)
                {
                    _renameStatus = null;
                    try { LevelCatalogMigration.RegisterEditedLevels(catalog); _editError = null; }
                    catch (Exception exception) { _editError = exception.Message; }
                    LevelCatalog.Invalidate();
                }
                if (registerIdentities)
                {
                    try { LevelCatalogMigration.RegisterEditedLevels(catalog); _editError = null; }
                    catch (Exception exception) { _editError = exception.Message; }
                }
                if (rename)
                {
                    _renameStatus = null;
                    try
                    {
                        int count = RenameLevelFiles(catalog, count => EditorUtility.DisplayDialog("Rename Level Files",
                            $"Rename {count} level or tutorial files to match the current catalog order and append Notes to level asset names? Files stay in their folders. Shared tutorial prefabs, stable IDs and Unity references are unchanged. File renames are not recorded in Unity Undo.",
                            "Rename Files", "Cancel"));
                        if (count >= 0)
                            _renameStatus = count == 0 ? "File names already match the catalog order and level notes." : $"Renamed {count} level or tutorial files.";
                        _editError = null;
                    }
                    catch (Exception exception) { _editError = exception.Message; }
                }
            }
            if (catalog.IsValid(out string error)) EditorGUILayout.HelpBox("Ready: " + catalog.Count + " levels. Stable identities are automatic.", MessageType.Info);
            else EditorGUILayout.HelpBox(error, MessageType.Error);
        }

        public static int RenameLevelFiles(LevelCatalogDefinition catalog, Func<int, bool> confirm)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Stop Play Mode and wait for compilation/import before renaming level files.");
            var moves = new List<(string source, string destination, string staging)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var tutorialOwners = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var tutorials = new List<(GameObject prefab, string path, int owner)>();
            for (int position = 1; position <= catalog.Count; position++)
            {
                var level = catalog.GetByPosition(position);
                if (level == null)
                    throw new InvalidOperationException($"Catalog position {position} is empty. Fill or remove it before renaming.");
                string source = AssetDatabase.GetAssetPath(level);
                if (string.IsNullOrEmpty(source) || !source.StartsWith("Assets/", StringComparison.Ordinal) ||
                    !source.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) || !AssetDatabase.IsMainAsset(level))
                    throw new InvalidOperationException($"Catalog position {position} must reference a standalone .asset file under Assets.");
                if (!seen.Add(source))
                    throw new InvalidOperationException($"Catalog position {position} repeats '{source}'. Remove the duplicate before renaming.");

                string notes = (level.Notes ?? string.Empty).Trim();
                const string invalidFilenameCharacters = "<>:\"/\\|?*";
                char[] suffix = notes.ToCharArray();
                for (int i = 0; i < suffix.Length; i++)
                    if (char.IsControl(suffix[i]) || invalidFilenameCharacters.IndexOf(suffix[i]) >= 0)
                        suffix[i] = '_';
                notes = new string(suffix).TrimEnd(' ', '.');
                AddMove(level, source, LevelFileStem(position) + (notes.Length == 0 ? "" : " - " + notes) + ".asset");
                if (level.OrderedQueue != null)
                    foreach (PrefabQueueEntry entry in level.OrderedQueue) CollectTutorials(entry?.tutorialSteps, position);
                CollectTutorials(level.tutorialSteps, position);
            }

            var tutorialNumbers = new int[catalog.Count + 1];
            foreach (var tutorial in tutorials)
            {
                if (tutorialOwners[tutorial.path] != tutorial.owner) continue;
                string number = (++tutorialNumbers[tutorial.owner]).ToString(CultureInfo.InvariantCulture);
                AddMove(tutorial.prefab, tutorial.path, LevelFileStem(tutorial.owner) + "_Tutorial" + number + ".prefab");
            }

            var moving = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var move in moves) moving.Add(move.source);
            foreach (var move in moves)
            {
                string guid = AssetDatabase.AssetPathToGUID(move.destination, AssetPathToGUIDOptions.OnlyExistingAssets);
                if (!string.IsNullOrEmpty(guid) ? !moving.Contains(AssetDatabase.GUIDToAssetPath(guid)) :
                    File.Exists(move.destination) || File.Exists(move.destination + ".meta") || Directory.Exists(move.destination))
                    throw new InvalidOperationException($"Cannot rename to '{move.destination}': it is occupied by an asset outside this rename. Move or rename that asset first.");
            }
            if (moves.Count == 0) return 0;
            if (!confirm(moves.Count)) return -1;

            // Vacate all numbered paths first so swaps and shifts cannot collide.
            // Keep imports enabled: each new path must be registered before it can be moved again.
            var completed = new List<(string from, string to)>(moves.Count * 2);
            try
            {
                foreach (var move in moves) Move(move.source, move.staging);
                foreach (var move in moves) Move(move.staging, move.destination);
            }
            catch (Exception exception)
            {
                var rollbackErrors = new List<string>();
                for (int i = completed.Count - 1; i >= 0; i--)
                {
                    var (from, to) = completed[i];
                    try
                    {
                        string error = AssetDatabase.MoveAsset(to, from);
                        if (!string.IsNullOrEmpty(error)) rollbackErrors.Add($"{to} → {from}: {error}");
                    }
                    catch (Exception rollbackException) { rollbackErrors.Add($"{to} → {from}: {rollbackException.Message}"); }
                }
                string recovery = rollbackErrors.Count == 0 ? "Original paths restored." :
                    "Some files could not be restored:\n" + string.Join("\n", rollbackErrors);
                throw new InvalidOperationException(exception.Message + "\n" + recovery, exception);
            }
            return moves.Count;

            void CollectTutorials(IReadOnlyList<GameObject> steps, int owner)
            {
                if (steps == null) return;
                foreach (GameObject prefab in steps)
                {
                    if (prefab == null) continue;
                    string path = AssetDatabase.GetAssetPath(prefab);
                    if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                        !path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) || !AssetDatabase.IsMainAsset(prefab))
                        throw new InvalidOperationException($"Catalog position {owner}: tutorial '{prefab.name}' must be a standalone .prefab file under Assets.");
                    if (tutorialOwners.TryGetValue(path, out int firstOwner))
                    {
                        if (firstOwner != owner) tutorialOwners[path] = 0; // No single level number applies.
                        continue;
                    }
                    tutorialOwners.Add(path, owner);
                    tutorials.Add((prefab, path, owner));
                }
            }

            void AddMove(Object asset, string source, string filename)
            {
                string folder = source.Substring(0, source.LastIndexOf('/') + 1);
                string destination = folder + filename;
                if (source == destination) return;
                if (!AssetDatabase.IsOpenForEdit(source, out string reason) || !AssetDatabase.IsMetaFileOpenForEdit(asset))
                    throw new InvalidOperationException($"'{source}' is not open for edit. {reason}");
                string stageName = "__LevelRename_" + Guid.NewGuid().ToString("N") + Path.GetExtension(source);
                string staging = AssetDatabase.GenerateUniqueAssetPath(folder + stageName);
                moves.Add((source, destination, staging));
            }

            static string LevelFileStem(int position) => "Level" + position.ToString("D3", CultureInfo.InvariantCulture);

            void Move(string from, string to)
            {
                string error = AssetDatabase.MoveAsset(from, to);
                if (!string.IsNullOrEmpty(error))
                    throw new InvalidOperationException($"Could not move '{from}' to '{to}': {error}");
                completed.Add((from, to));
            }
        }
    }
}
