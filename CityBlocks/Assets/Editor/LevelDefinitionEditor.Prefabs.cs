using System;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace Editor
{
    public partial class LevelDefinitionEditor
    {
        private UnityEditorInternal.ReorderableList _orderedList;
        private UnityEditorInternal.ReorderableList _weightList;
        private UnityEditorInternal.ReorderableList _objectiveList;
        private Vector2 _gridScroll;
        private string _assignmentError;
        private const float Line = 20f;

        private void InitializePrefabInspector()
        {
            _orderedList = new UnityEditorInternal.ReorderableList(serializedObject, serializedObject.FindProperty("_orderedQueue"), true, true, true, true);
            _orderedList.drawHeaderCallback = rect => EditorGUI.LabelField(rect, "Ordered queue: exact prefab / tutorial steps");
            _orderedList.elementHeightCallback = index =>
            {
                var entry = _orderedList.serializedProperty.GetArrayElementAtIndex(index);
                return Line + 5f + (entry.isExpanded ? EditorGUI.GetPropertyHeight(entry.FindPropertyRelative("tutorialSteps"), true) + 4f : 0f);
            };
            _orderedList.drawElementCallback = (rect, index, active, focused) =>
            {
                var entry = _orderedList.serializedProperty.GetArrayElementAtIndex(index);
                DrawPieceField(new Rect(rect.x, rect.y + 2, rect.width * 0.63f, Line), entry.FindPropertyRelative("prefab"), true);
                entry.isExpanded = EditorGUI.Foldout(new Rect(rect.x + rect.width * 0.67f, rect.y + 2, rect.width * 0.33f, Line), entry.isExpanded, "Tutorial steps", true);
                if (entry.isExpanded) EditorGUI.PropertyField(new Rect(rect.x + 12, rect.y + Line + 5, rect.width - 12, EditorGUI.GetPropertyHeight(entry.FindPropertyRelative("tutorialSteps"), true)), entry.FindPropertyRelative("tutorialSteps"), true);
            };
            _orderedList.onAddCallback = list =>
            {
                int index = list.serializedProperty.arraySize++;
                var entry = list.serializedProperty.GetArrayElementAtIndex(index);
                entry.FindPropertyRelative("prefab").objectReferenceValue = null;
                entry.FindPropertyRelative("tutorialSteps").arraySize = 0;
                entry.isExpanded = false;
            };
            _weightList = new UnityEditorInternal.ReorderableList(serializedObject, serializedObject.FindProperty("_weightedQueue"), true, true, true, true);
            _weightList.drawHeaderCallback = rect => EditorGUI.LabelField(rect, "Weighted random queue: prefab / weight / chance");
            _weightList.elementHeight = Line + 5f;
            _weightList.drawElementCallback = (rect, index, active, focused) =>
            {
                var entry = _weightList.serializedProperty.GetArrayElementAtIndex(index);
                DrawPieceField(new Rect(rect.x, rect.y + 2, rect.width * 0.60f, Line), entry.FindPropertyRelative("prefab"), true);
                EditorGUI.PropertyField(new Rect(rect.x + rect.width * 0.62f, rect.y + 2, rect.width * 0.17f, Line), entry.FindPropertyRelative("weight"), GUIContent.none);
                double total = 0d;
                for (int i = 0; i < _weightList.serializedProperty.arraySize; i++)
                {
                    float weight = _weightList.serializedProperty.GetArrayElementAtIndex(i).FindPropertyRelative("weight").floatValue;
                    if (!float.IsNaN(weight) && !float.IsInfinity(weight) && weight > 0f) total += weight;
                }
                float value = entry.FindPropertyRelative("weight").floatValue;
                string chance = total > 0d && value >= 0f && !float.IsNaN(value) && !float.IsInfinity(value) ? (value / total * 100d).ToString("0.#") + "%" : "Invalid";
                EditorGUI.LabelField(new Rect(rect.x + rect.width * 0.81f, rect.y + 2, rect.width * 0.19f, Line), chance);
            };
            _weightList.onAddCallback = list =>
            {
                int index = list.serializedProperty.arraySize++;
                var entry = list.serializedProperty.GetArrayElementAtIndex(index);
                entry.FindPropertyRelative("prefab").objectReferenceValue = null;
                entry.FindPropertyRelative("weight").floatValue = 1f;
            };
            _objectiveList = new UnityEditorInternal.ReorderableList(serializedObject, serializedObject.FindProperty("objectives"), true, true, true, true);
            _objectiveList.drawHeaderCallback = rect => EditorGUI.LabelField(rect, "Objectives: all must be met");
            _objectiveList.elementHeight = Line * 2f + 8f;
            _objectiveList.drawElementCallback = (rect, index, active, focused) =>
            {
                var entry = _objectiveList.serializedProperty.GetArrayElementAtIndex(index);
                var type = entry.FindPropertyRelative("type");
                EditorGUI.PropertyField(new Rect(rect.x, rect.y + 2, rect.width, Line), type, GUIContent.none);
                var kind = (LevelObjectiveType)type.enumValueIndex;
                Rect second = new Rect(rect.x, rect.y + Line + 4, rect.width, Line);
                if (kind == LevelObjectiveType.ReachTowerLevel) DrawPieceField(second, entry.FindPropertyRelative("towerPrefab"), false, true);
                else if (kind == LevelObjectiveType.ReachScore) EditorGUI.PropertyField(second, entry.FindPropertyRelative("target"), new GUIContent("Score target"));
                else
                {
                    var use = entry.FindPropertyRelative("useRemovalTarget");
                    use.boolValue = EditorGUI.ToggleLeft(new Rect(second.x, second.y, 110f, Line), "Use target", use.boolValue);
                    Rect target = new Rect(second.x + 115f, second.y, second.width - 115f, Line);
                    if (use.boolValue) EditorGUI.PropertyField(target, entry.FindPropertyRelative("target"), GUIContent.none);
                    else EditorGUI.LabelField(target, "All starting + ordered pieces: " + levelDef.RequiredRemovalCount(kind == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable));
                }
            };
            _objectiveList.onAddCallback = list =>
            {
                int index = list.serializedProperty.arraySize++;
                var entry = list.serializedProperty.GetArrayElementAtIndex(index);
                entry.FindPropertyRelative("type").enumValueIndex = 0;
                entry.FindPropertyRelative("towerPrefab").objectReferenceValue = null;
                entry.FindPropertyRelative("target").intValue = 1;
                entry.FindPropertyRelative("useRemovalTarget").boolValue = false;
            };
        }

        private void DrawPieceField(Rect rect, SerializedProperty property, bool queued, bool numberedOnly = false)
        {
            GameObject old = property.objectReferenceValue as GameObject;
            Color previous = GUI.backgroundColor;
            if (BoardPieceDefinition.TryGet(old, out BoardPieceDefinition existing, out _))
            {
                switch (existing.Kind)
                {
                    case BoardPieceKind.Tower: GUI.backgroundColor = new Color(0.6f, 0.9f, 0.65f); break;
                    case BoardPieceKind.Breakable: GUI.backgroundColor = new Color(1f, 0.82f, 0.5f); break;
                    case BoardPieceKind.FixedUnbreakable: GUI.backgroundColor = new Color(0.75f, 0.85f, 0.95f); break;
                    case BoardPieceKind.FallingUnbreakable: GUI.backgroundColor = new Color(0.9f, 0.7f, 0.95f); break;
                }
            }
            GameObject chosen = EditorGUI.ObjectField(rect, old, typeof(GameObject), false) as GameObject;
            GUI.backgroundColor = previous;
            if (chosen == old) return;
            if (chosen != null)
            {
                if (!BoardPieceDefinition.TryGet(chosen, out BoardPieceDefinition piece, out string error)) { RejectAssignment(error); return; }
                if (queued && !piece.CanEnterQueue) { RejectAssignment("Level asset '" + levelDef.name + "': fixed unbreakable prefab '" + chosen.name + "' cannot enter either queue."); return; }
                if (numberedOnly && piece.Kind != BoardPieceKind.Tower) { RejectAssignment("Reach Tower requires a numbered tower prefab."); return; }
                if (queued && property.propertyPath.Contains("_weightedQueue"))
                    for (int index = 0; index < _weightList.serializedProperty.arraySize; index++)
                    {
                        var other = _weightList.serializedProperty.GetArrayElementAtIndex(index).FindPropertyRelative("prefab");
                        if (other.propertyPath != property.propertyPath && other.objectReferenceValue == chosen) { RejectAssignment("Weighted queue keys must be unique: '" + chosen.name + "'."); return; }
                    }
            }
            property.objectReferenceValue = chosen;
            _assignmentError = null;
        }

        private void RejectAssignment(string error)
        {
            _assignmentError = error;
            Debug.LogError(error, levelDef);
        }

        private void DrawPrefabInspector()
        {
            EditorGUILayout.LabelField("Level Information", EditorStyles.boldLabel);
            int campaignPosition = LevelCatalog.GetPosition(levelDef);
            EditorGUILayout.LabelField("Campaign Position", campaignPosition > 0 ? "Level " + campaignPosition : "Not in Level Catalog");
            if (GUILayout.Button("Open Level Catalog")) EditorTools.LevelCatalogMigration.OpenCatalog();
            EditorGUILayout.PropertyField(difficultyProp);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_pieceCatalog"), new GUIContent("Piece catalog"));
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Board Dimensions", EditorStyles.boldLabel);
            int newColumns = EditorGUILayout.IntSlider("Columns", columnsProp.intValue, 3, 7);
            int newRows = EditorGUILayout.IntSlider("Rows", rowsProp.intValue, 3, 7);
            if (newColumns != columnsProp.intValue || newRows != rowsProp.intValue)
            {
                serializedObject.ApplyModifiedProperties();
                Undo.RecordObject(levelDef, "Resize prefab board");
                levelDef.ResizePrefabGrid(newColumns, newRows);
                EditorUtility.SetDirty(levelDef);
                serializedObject.Update();
            }
            EditorGUILayout.HelpBox("Drag prefab assets into cells. None means empty. Row 0 is the far/bottom edge, shown at the top; the entry edge is nearest the player.", MessageType.Info);
            SerializedProperty board = serializedObject.FindProperty("_prefabGrid");
            if (board.arraySize == levelDef.rows)
            {
                _gridScroll = EditorGUILayout.BeginScrollView(_gridScroll, GUILayout.Height((levelDef.rows + 1) * 27f + 22f));
                EditorGUILayout.BeginHorizontal(); GUILayout.Label("", GUILayout.Width(105));
                for (int column = 0; column < levelDef.columns; column++) GUILayout.Label("Col " + column, EditorStyles.miniBoldLabel, GUILayout.Width(110));
                EditorGUILayout.EndHorizontal();
                for (int row = 0; row < levelDef.rows; row++)
                {
                    EditorGUILayout.BeginHorizontal();
                    GUILayout.Label(row == 0 ? "Row 0 (Far)" : row == levelDef.rows - 1 ? "Row " + row + " (Entry)" : "Row " + row, GUILayout.Width(105));
                    SerializedProperty cells = board.GetArrayElementAtIndex(row).FindPropertyRelative("cells");
                    for (int column = 0; column < Mathf.Min(cells.arraySize, levelDef.columns); column++)
                    {
                        Rect rect = GUILayoutUtility.GetRect(110, Line, GUILayout.Width(110));
                        DrawPieceField(rect, cells.GetArrayElementAtIndex(column), false);
                    }
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUILayout.EndScrollView();
            }
            if (GUILayout.Button("Clear board prefab references"))
            {
                if (EditorUtility.DisplayDialog("Clear board?", "Clear all starting prefab references? Undo is available.", "Clear", "Cancel"))
                    for (int row = 0; row < board.arraySize; row++)
                    {
                        var cells = board.GetArrayElementAtIndex(row).FindPropertyRelative("cells");
                        for (int column = 0; column < cells.arraySize; column++) cells.GetArrayElementAtIndex(column).objectReferenceValue = null;
                    }
            }
            EditorGUILayout.Space(6);
            _orderedList.DoLayoutList();
            _weightList.DoLayoutList();
            EditorGUILayout.HelpBox("Weights are relative chances; zero excludes a piece. Fixed unbreakables are board-only. Random removal-objective sources require an explicit target.", MessageType.Info);
            EditorGUILayout.PropertyField(moveLimitProp);
            _objectiveList.DoLayoutList();
            EditorGUILayout.HelpBox("A removal target counts pieces removed even when others remain. Without a target, all starting and ordered pieces of that type must be removed.", MessageType.Info);
            EditorGUILayout.PropertyField(showAdAfterWinProp, new GUIContent("Show Ad After Completion",
                "Check for an interstitial when returning to the main menu from this level, or when advancing after a win."));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(LevelDefinition.returnToMainMenuAfterCompletion)));
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("First Win Rewards", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true)) EditorGUILayout.IntField("Coins (difficulty)", (LevelDifficulty)difficultyProp.enumValueIndex == LevelDifficulty.VeryHard ? 100 : (LevelDifficulty)difficultyProp.enumValueIndex == LevelDifficulty.Hard ? 50 : 20);
            var rewards = serializedObject.FindProperty("firstWinRewards");
            foreach (string field in new[] { "deleteUses", "levelUpUses", "lookAheadUses", "extraTurnsUses" }) EditorGUILayout.PropertyField(rewards.FindPropertyRelative(field));
            EditorGUILayout.HelpBox("First-win only. Export reward configuration after changes; live deployment requires separate approval.", MessageType.Info);
            serializedObject.ApplyModifiedProperties();
            if (!string.IsNullOrEmpty(_assignmentError)) EditorGUILayout.HelpBox(_assignmentError, MessageType.Error);
            EditorGUILayout.HelpBox(levelDef.IsValid(out string error) ? "Level is valid. All " + levelDef.columns * levelDef.rows + " cells are playable when empty." : error, error == null ? MessageType.None : MessageType.Error);
        }
    }
}
