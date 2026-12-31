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
        private static readonly GUIContent OrderedQueueLabel = new GUIContent("Ordered queue: exact prefab / tutorial steps", "Pieces supplied in this order before the weighted random queue is used. Drag the handles to reorder entries.");
        private static readonly GUIContent TutorialStepsLabel = new GUIContent("Tutorial steps", "Tutorial prefabs shown in order when this queue entry is reached. Leave empty for no tutorial.");
        private static readonly GUIContent WeightedQueueLabel = new GUIContent("Weighted random queue: prefab / weight / chance", "Pool of pieces drawn at random after the ordered queue runs out. Each prefab may appear only once here.");
        private static readonly GUIContent ObjectivesLabel = new GUIContent("Objectives: all must be met", "Every objective in this list must be satisfied to win the level.");
        private static readonly GUIContent ScoreTargetLabel = new GUIContent("Score target", "Minimum score the player must reach to satisfy this objective.");
        private static readonly GUIContent RemovalTargetToggle = new GUIContent("Use target", "Require a specific count instead of removing every matching starting and ordered piece. Required if matching pieces can come from the random queue.");
        private const string BoardDragKey = "CityBlocks.LevelDefinitionEditor.BoardCell";
        private static string BoardCopyShortcut => Application.platform == RuntimePlatform.OSXEditor ? "Cmd-drag" : "Ctrl-drag";
        private static readonly GUIContent BoardCellHint = new GUIContent(string.Empty, "Click to choose a board piece, right-click to clear, or drag to move it and replace the destination. Hold the copy modifier (Cmd on Mac, Ctrl elsewhere) while starting a drag to replace the destination without clearing the source.");
        private int _boardPressControl;
        private Vector2 _boardPressPosition;

        private sealed class BoardCellDrag
        {
            public LevelDefinitionEditor Inspector;
            public string SourcePath;
            public GameObject Prefab;
            public bool Copy;
        }
        private static readonly GUIContent OrderedPieceHint = new GUIContent(string.Empty, "Exact prefab supplied at this position in the ordered queue. Fixed unbreakables and Parking Structures are board-only.");
        private static readonly GUIContent WeightedPieceHint = new GUIContent(string.Empty, "Prefab eligible for random draws after the ordered queue runs out. Fixed unbreakables and Parking Structures are board-only.");
        private static readonly GUIContent TowerTargetHint = new GUIContent(string.Empty, "Numbered tower prefab the player must reach to satisfy this objective.");
        private static readonly GUIContent WeightHint = new GUIContent(string.Empty, "Relative likelihood of drawing this prefab. Zero excludes it from random draws.");
        private static readonly GUIContent ObjectiveTypeHint = new GUIContent(string.Empty, "Select what the player must do: reach a tower level or score, or remove the specified type of obstacle.");
        private static readonly GUIContent RemovalCountHint = new GUIContent(string.Empty, "Minimum number of matching obstacles to remove. Other obstacles of that type may remain.");

        // Register a tooltip over an unlabeled control without adding a label or taking input.
        private static void DrawFieldHint(Rect rect, GUIContent hint)
        {
            GUI.Label(rect, hint, GUIStyle.none);
        }

        private void InitializePrefabInspector()
        {
            _orderedList = new UnityEditorInternal.ReorderableList(serializedObject, serializedObject.FindProperty("_orderedQueue"), true, true, true, true);
            _orderedList.drawHeaderCallback = rect => EditorGUI.LabelField(rect, OrderedQueueLabel);
            _orderedList.elementHeightCallback = index =>
            {
                var entry = _orderedList.serializedProperty.GetArrayElementAtIndex(index);
                return Line + 5f + (entry.isExpanded ? EditorGUI.GetPropertyHeight(entry.FindPropertyRelative("tutorialSteps"), true) + 4f : 0f);
            };
            _orderedList.drawElementCallback = (rect, index, active, focused) =>
            {
                var entry = _orderedList.serializedProperty.GetArrayElementAtIndex(index);
                DrawQueuePieceDropdown(new Rect(rect.x, rect.y + 2, rect.width * 0.63f, Line), entry.FindPropertyRelative("prefab"), OrderedPieceHint, false);
                entry.isExpanded = EditorGUI.Foldout(new Rect(rect.x + rect.width * 0.67f, rect.y + 2, rect.width * 0.33f, Line), entry.isExpanded, TutorialStepsLabel, true);
                if (entry.isExpanded)
                {
                    var steps = entry.FindPropertyRelative("tutorialSteps");
                    var stepsRect = new Rect(rect.x + 12, rect.y + Line + 5, rect.width - 12, EditorGUI.GetPropertyHeight(steps, true));
                    EditorGUI.PropertyField(stepsRect, steps, TutorialStepsLabel, true);
                    DrawFieldHint(stepsRect, new GUIContent(string.Empty, TutorialStepsLabel.tooltip));
                }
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
            _weightList.drawHeaderCallback = rect => EditorGUI.LabelField(rect, WeightedQueueLabel);
            _weightList.elementHeight = Line + 5f;
            _weightList.drawElementCallback = (rect, index, active, focused) =>
            {
                var entry = _weightList.serializedProperty.GetArrayElementAtIndex(index);
                DrawQueuePieceDropdown(new Rect(rect.x, rect.y + 2, rect.width * 0.60f, Line), entry.FindPropertyRelative("prefab"), WeightedPieceHint, true);
                var weightRect = new Rect(rect.x + rect.width * 0.62f, rect.y + 2, rect.width * 0.17f, Line);
                EditorGUI.PropertyField(weightRect, entry.FindPropertyRelative("weight"), GUIContent.none);
                DrawFieldHint(weightRect, WeightHint);
                double total = 0d;
                for (int i = 0; i < _weightList.serializedProperty.arraySize; i++)
                {
                    float weight = _weightList.serializedProperty.GetArrayElementAtIndex(i).FindPropertyRelative("weight").floatValue;
                    if (!float.IsNaN(weight) && !float.IsInfinity(weight) && weight > 0f) total += weight;
                }
                float value = entry.FindPropertyRelative("weight").floatValue;
                string chance = total > 0d && value >= 0f && !float.IsNaN(value) && !float.IsInfinity(value) ? (value / total * 100d).ToString("0.#") + "%" : "Invalid";
                EditorGUI.LabelField(new Rect(rect.x + rect.width * 0.81f, rect.y + 2, rect.width * 0.19f, Line), new GUIContent(chance, "Chance per random draw: this weight divided by the sum of all positive weights."));
            };
            _weightList.onAddCallback = list =>
            {
                int index = list.serializedProperty.arraySize++;
                var entry = list.serializedProperty.GetArrayElementAtIndex(index);
                entry.FindPropertyRelative("prefab").objectReferenceValue = null;
                entry.FindPropertyRelative("weight").floatValue = 1f;
            };
            _objectiveList = new UnityEditorInternal.ReorderableList(serializedObject, serializedObject.FindProperty("objectives"), true, true, true, true);
            _objectiveList.drawHeaderCallback = rect => EditorGUI.LabelField(rect, ObjectivesLabel);
            _objectiveList.elementHeight = Line * 2f + 8f;
            _objectiveList.drawElementCallback = (rect, index, active, focused) =>
            {
                var entry = _objectiveList.serializedProperty.GetArrayElementAtIndex(index);
                var type = entry.FindPropertyRelative("type");
                var typeRect = new Rect(rect.x, rect.y + 2, rect.width, Line);
                EditorGUI.PropertyField(typeRect, type, GUIContent.none);
                DrawFieldHint(typeRect, ObjectiveTypeHint);
                var kind = (LevelObjectiveType)type.enumValueIndex;
                Rect second = new Rect(rect.x, rect.y + Line + 4, rect.width, Line);
                if (kind == LevelObjectiveType.ReachTowerLevel) DrawTowerTargetField(second, entry.FindPropertyRelative("towerPrefab"), TowerTargetHint);
                else if (kind == LevelObjectiveType.ReachScore) EditorGUI.PropertyField(second, entry.FindPropertyRelative("target"), ScoreTargetLabel);
                else
                {
                    var use = entry.FindPropertyRelative("useRemovalTarget");
                    use.boolValue = EditorGUI.ToggleLeft(new Rect(second.x, second.y, 110f, Line), RemovalTargetToggle, use.boolValue);
                    Rect target = new Rect(second.x + 115f, second.y, second.width - 115f, Line);
                    if (use.boolValue)
                    {
                        EditorGUI.PropertyField(target, entry.FindPropertyRelative("target"), GUIContent.none);
                        DrawFieldHint(target, RemovalCountHint);
                    }
                    else EditorGUI.LabelField(target, new GUIContent("All starting + ordered pieces: " + levelDef.RequiredRemovalCount(kind == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable), "Calculated count of matching pieces on the starting board and in the ordered queue."));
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

        private void DrawTowerTargetField(Rect rect, SerializedProperty property, GUIContent hint)
        {
            GameObject old = property.objectReferenceValue as GameObject;
            Color previous = GUI.backgroundColor;
            if (BoardPieceDefinition.TryGet(old, out BoardPieceDefinition existing, out _))
                GUI.backgroundColor = PieceColor(existing.Kind, previous);
            GameObject chosen = EditorGUI.ObjectField(rect, old, typeof(GameObject), false) as GameObject;
            GUI.backgroundColor = previous;
            DrawFieldHint(rect, hint);
            if (chosen == old) return;
            if (chosen != null)
            {
                if (!BoardPieceDefinition.TryGet(chosen, out BoardPieceDefinition piece, out string error)) { RejectAssignment(error); return; }
                if (piece.Kind != BoardPieceKind.Tower) { RejectAssignment("Reach Tower requires a numbered tower prefab."); return; }
            }
            property.objectReferenceValue = chosen;
            _assignmentError = null;
        }

        private void DrawQueuePieceDropdown(Rect rect, SerializedProperty property, GUIContent hint, bool weighted)
        {
            var current = property.objectReferenceValue as GameObject;
            Color background = GUI.backgroundColor;
            if (BoardPieceDefinition.TryGet(current, out BoardPieceDefinition piece, out _))
                GUI.backgroundColor = PieceColor(piece.Kind, background);
            string label = current != null ? current.name : property.objectReferenceInstanceIDValue == 0 ? "Empty" : "Missing prefab";
            bool clicked = EditorGUI.DropdownButton(rect, new GUIContent(label, hint.tooltip), FocusType.Keyboard);
            GUI.backgroundColor = background;
            if (!clicked) return;

            string path = property.propertyPath;
            var menu = new GenericMenu { allowDuplicateNames = true };
            menu.AddItem(new GUIContent("Empty"), property.objectReferenceInstanceIDValue == 0, () => SetQueuePieceFromMenu(path, null, weighted));
            menu.AddSeparator(string.Empty);
            var catalog = BoardCatalog;
            bool hasChoices = false;
            if (catalog != null && catalog.Prefabs != null)
                foreach (var prefab in catalog.Prefabs)
                {
                    if (!CanSelectQueuePiece(catalog, prefab, path, weighted)) continue;
                    hasChoices = true;
                    menu.AddItem(new GUIContent(prefab.name), prefab == current, () => SetQueuePieceFromMenu(path, prefab, weighted));
                }
            if (!hasChoices) menu.AddDisabledItem(new GUIContent("No eligible prefabs in the piece catalog"));
            menu.DropDown(rect);
        }

        private bool CanSelectQueuePiece(BoardPieceCatalog catalog, GameObject prefab, string path, bool weighted)
        {
            if (!IsStartingBoardPrefab(catalog, prefab) || !prefab.GetComponent<BoardPieceDefinition>().CanEnterQueue) return false;
            if (weighted)
                for (int index = 0; index < _weightList.serializedProperty.arraySize; index++)
                {
                    var other = _weightList.serializedProperty.GetArrayElementAtIndex(index).FindPropertyRelative("prefab");
                    if (other.propertyPath != path && other.objectReferenceValue == prefab) return false;
                }
            return true;
        }

        private void SetQueuePieceFromMenu(string path, GameObject prefab, bool weighted)
        {
            if (this == null || levelDef == null || !levelDef.UsesPrefabDefinition) return;
            serializedObject.Update();
            var property = serializedObject.FindProperty(path);
            if (property == null || (!ReferenceEquals(prefab, null) && !CanSelectQueuePiece(BoardCatalog, prefab, path, weighted))) return;
            Undo.SetCurrentGroupName("Set Queue Prefab");
            property.objectReferenceValue = prefab;
            serializedObject.ApplyModifiedProperties();
            _assignmentError = null;
            Repaint();
        }

        private void RejectAssignment(string error)
        {
            _assignmentError = error;
            Debug.LogError(error, levelDef);
        }

        private BoardPieceCatalog BoardCatalog => serializedObject.FindProperty("_pieceCatalog").objectReferenceValue as BoardPieceCatalog;

        private static bool IsStartingBoardPrefab(BoardPieceCatalog catalog, GameObject prefab)
        {
            return catalog != null && catalog.Contains(prefab) && PrefabUtility.IsPartOfPrefabAsset(prefab) &&
                BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out _) &&
                (piece.Kind == BoardPieceKind.Tower || prefab.GetComponent<BoardObstacle>() != null);
        }

        private void ShowBoardCellMenu(Rect rect, SerializedProperty cell)
        {
            string path = cell.propertyPath;
            GameObject current = cell.objectReferenceValue as GameObject;
            var menu = new GenericMenu { allowDuplicateNames = true };
            menu.AddItem(new GUIContent("Empty"), cell.objectReferenceInstanceIDValue == 0, () => SetBoardCellFromMenu(path, null));
            menu.AddSeparator(string.Empty);
            var catalog = BoardCatalog;
            bool hasChoices = false;
            if (catalog != null && catalog.Prefabs != null)
                foreach (var prefab in catalog.Prefabs)
                {
                    if (!IsStartingBoardPrefab(catalog, prefab)) continue;
                    hasChoices = true;
                    menu.AddItem(new GUIContent(prefab.name), prefab == current, () => SetBoardCellFromMenu(path, prefab));
                }
            if (!hasChoices) menu.AddDisabledItem(new GUIContent("No valid prefabs in the piece catalog"));
            menu.DropDown(rect);
        }

        private void SetBoardCellFromMenu(string path, GameObject prefab)
        {
            if (this == null || levelDef == null || !levelDef.UsesPrefabDefinition) return;
            serializedObject.Update();
            var cell = serializedObject.FindProperty(path);
            if (cell == null || (!ReferenceEquals(prefab, null) && !IsStartingBoardPrefab(BoardCatalog, prefab))) return;
            Undo.SetCurrentGroupName("Set Starting Board Cell");
            cell.objectReferenceValue = prefab;
            serializedObject.ApplyModifiedProperties();
            _assignmentError = null;
            Repaint();
        }

        private SerializedProperty GetBoardDragSource(BoardCellDrag drag, SerializedProperty destination)
        {
            if (drag.Inspector != this || drag.SourcePath == destination.propertyPath)
                return null;
            var source = serializedObject.FindProperty(drag.SourcePath);
            return source != null && source.objectReferenceValue == drag.Prefab && IsStartingBoardPrefab(BoardCatalog, drag.Prefab) ? source : null;
        }

        private Rect _boardViewport;

        private void DrawBoardCell(Rect rect, SerializedProperty cell, bool pointerOverGrid)
        {
            var evt = Event.current;
            bool pointerOverCell = pointerOverGrid && rect.Contains(evt.mousePosition);
            if (GUI.enabled && pointerOverCell && evt.type == EventType.ContextClick)
            {
                if (cell.objectReferenceInstanceIDValue != 0)
                {
                    Undo.SetCurrentGroupName("Clear Starting Board Cell");
                    cell.objectReferenceValue = null;
                    _assignmentError = null;
                }
                evt.Use();
            }

            var current = cell.objectReferenceValue as GameObject;
            bool pressedHere = GUI.enabled && evt.type == EventType.MouseDown && evt.button == 0 && pointerOverCell;
            if (evt.type == EventType.MouseDrag && _boardPressControl != 0 && GUIUtility.hotControl == _boardPressControl &&
                cell.propertyPath == _boardPressPath && (evt.mousePosition - _boardPressPosition).sqrMagnitude >= 16f && current != null)
            {
                bool copy = Application.platform == RuntimePlatform.OSXEditor ? evt.command : evt.control;
                DragAndDrop.PrepareStartDrag();
                DragAndDrop.objectReferences = Array.Empty<UnityEngine.Object>();
                DragAndDrop.SetGenericData(BoardDragKey, new BoardCellDrag { Inspector = this, SourcePath = cell.propertyPath, Prefab = current, Copy = copy });
                GUIUtility.hotControl = 0;
                _boardPressControl = 0;
                DragAndDrop.StartDrag((copy ? "Copy " : "Move ") + current.name);
                evt.Use();
            }

            if (GUI.enabled && pointerOverCell && (evt.type == EventType.DragUpdated || evt.type == EventType.DragPerform))
            {
                var drag = DragAndDrop.GetGenericData(BoardDragKey) as BoardCellDrag;
                var objects = DragAndDrop.objectReferences;
                GameObject dropped = drag == null && objects.Length == 1 ? objects[0] as GameObject : null;
                var source = drag == null ? null : GetBoardDragSource(drag, cell);
                bool accepted = source != null || (drag == null && IsStartingBoardPrefab(BoardCatalog, dropped));
                bool move = drag != null && !drag.Copy;
                DragAndDrop.visualMode = !accepted ? DragAndDropVisualMode.Rejected : move ? DragAndDropVisualMode.Move : DragAndDropVisualMode.Copy;
                if (accepted && evt.type == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    Undo.SetCurrentGroupName(drag == null ? "Set Starting Board Cell" : move ? "Move Starting Board Piece" : "Copy Starting Board Piece");
                    cell.objectReferenceValue = drag != null ? drag.Prefab : dropped;
                    if (move && source != null) source.objectReferenceValue = null;
                    _assignmentError = null;
                }
                evt.Use();
            }

            Color background = GUI.backgroundColor;
            if (BoardPieceDefinition.TryGet(current, out BoardPieceDefinition piece, out _)) GUI.backgroundColor = PieceColor(piece.Kind, background);
            string label = current != null ? current.name : cell.objectReferenceInstanceIDValue == 0 ? "Empty" : "Missing prefab";
            bool clicked = GUI.Button(rect, new GUIContent(label, BoardCellHint.tooltip), EditorStyles.miniButton);
            GUI.backgroundColor = background;
            if (pressedHere && evt.type == EventType.Used)
            {
                _boardPressControl = GUIUtility.hotControl;
                _boardPressPath = cell.propertyPath;
                _boardPressPosition = evt.mousePosition;
            }
            if (clicked) ShowBoardCellMenu(rect, cell);
        }

        private string _boardPressPath;

        private static Color PieceColor(BoardPieceKind kind, Color fallback)
        {
            switch (kind)
            {
                case BoardPieceKind.Tower: return new Color(0.6f, 0.9f, 0.65f);
                case BoardPieceKind.Breakable: return new Color(1f, 0.82f, 0.5f);
                case BoardPieceKind.FixedUnbreakable: return new Color(0.75f, 0.85f, 0.95f);
                case BoardPieceKind.FallingUnbreakable: return new Color(0.9f, 0.7f, 0.95f);
                case BoardPieceKind.Stadium: return new Color(0.55f, 0.92f, 0.91f);
                case BoardPieceKind.ParkingStructure: return new Color(1f, 0.72f, 0.66f);
                default: return fallback;
            }
        }

        private void DrawPrefabInspector()
        {
            EditorGUILayout.LabelField("Level Information", EditorStyles.boldLabel);
            int campaignPosition = LevelCatalog.GetPosition(levelDef);
            EditorGUILayout.LabelField(new GUIContent("Campaign Position", "Read-only position in the Level Catalog. Change it by reordering the catalog, not by renaming this asset."), new GUIContent(campaignPosition > 0 ? "Level " + campaignPosition : "Not in Level Catalog"));
            if (GUILayout.Button(new GUIContent("Open Level Catalog", "Select the campaign catalog to view or change level order."))) EditorTools.LevelCatalogMigration.OpenCatalog();
            EditorGUILayout.PropertyField(difficultyProp, new GUIContent("Difficulty", "Difficulty classification for this level. Also determines its first-win coin reward."));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_pieceCatalog"), new GUIContent("Piece catalog", "Catalog of board-piece prefabs this level uses."));
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Board Dimensions", EditorStyles.boldLabel);
            int newColumns = EditorGUILayout.IntSlider(new GUIContent("Columns", "Board width in cells (3–7). Shrinking removes cells from the right edge."), columnsProp.intValue, 3, 7);
            int newRows = EditorGUILayout.IntSlider(new GUIContent("Rows", "Board depth in cells (3–7). Shrinking removes rows from the entry edge."), rowsProp.intValue, 3, 7);
            if (newColumns != columnsProp.intValue || newRows != rowsProp.intValue)
            {
                serializedObject.ApplyModifiedProperties();
                Undo.RecordObject(levelDef, "Resize prefab board");
                levelDef.ResizePrefabGrid(newColumns, newRows);
                EditorUtility.SetDirty(levelDef);
                serializedObject.Update();
            }
            EditorGUILayout.HelpBox("Click a cell to choose a prefab; right-click to clear it. Drag a piece to another cell to move it and replace anything there. Use " + BoardCopyShortcut + " to replace the destination without clearing the source. You can also drag a catalog prefab in from the Project window. Row 0 is the far edge, shown at the top.", MessageType.Info);
            SerializedProperty board = serializedObject.FindProperty("_prefabGrid");
            if (board.arraySize == levelDef.rows)
            {
                Vector2 pointer = Event.current.mousePosition;
                bool pointerOverGrid = _boardViewport.Contains(pointer);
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
                        DrawBoardCell(rect, cells.GetArrayElementAtIndex(column), pointerOverGrid);
                    }
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUILayout.EndScrollView();
                if (Event.current.type == EventType.Repaint) _boardViewport = GUILayoutUtility.GetLastRect();
            }
            if (GUILayout.Button(new GUIContent("Clear board prefab references", "Remove all starting pieces without changing the board dimensions or queues. Asks for confirmation; supports Undo.")))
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
            EditorGUILayout.HelpBox("Weights are relative chances; zero excludes a piece. Fixed unbreakables and Parking Structures are board-only. Random removal-objective sources require an explicit target.", MessageType.Info);
            EditorGUILayout.PropertyField(moveLimitProp, new GUIContent("Move Limit", "Number of moves available at the start. Set to 0 for no move limit."));
            _objectiveList.DoLayoutList();
            EditorGUILayout.HelpBox("A removal target counts pieces removed even when others remain. Without a target, all starting and ordered pieces of that type must be removed. Parking Structures count as breakables and require a direct Stadium hit.", MessageType.Info);
            EditorGUILayout.PropertyField(showAdAfterWinProp, new GUIContent("Show Ad After Completion",
                "Check for an interstitial when returning to the main menu from this level, or when advancing after a win."));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(LevelDefinition.returnToMainMenuAfterCompletion)));
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("First Win Rewards", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true)) EditorGUILayout.IntField(new GUIContent("Coins (difficulty)", "Coins granted on the first win only. Set by difficulty: Normal 20, Hard 50, Very Hard 100."), (LevelDifficulty)difficultyProp.enumValueIndex == LevelDifficulty.VeryHard ? 100 : (LevelDifficulty)difficultyProp.enumValueIndex == LevelDifficulty.Hard ? 50 : 20);
            var rewards = serializedObject.FindProperty("firstWinRewards");
            EditorGUILayout.PropertyField(rewards.FindPropertyRelative("deleteUses"), new GUIContent("Delete Uses", "Number of Delete power-up uses granted on the first win. Zero grants none."));
            EditorGUILayout.PropertyField(rewards.FindPropertyRelative("levelUpUses"), new GUIContent("Level Up Uses", "Number of Level Up power-up uses granted on the first win. Zero grants none."));
            EditorGUILayout.PropertyField(rewards.FindPropertyRelative("lookAheadUses"), new GUIContent("Look Ahead Uses", "Number of Look Ahead power-up uses granted on the first win. Zero grants none."));
            EditorGUILayout.PropertyField(rewards.FindPropertyRelative("extraTurnsUses"), new GUIContent("Extra Turns Uses", "Number of Extra Turns power-up uses granted on the first win. Zero grants none."));
            EditorGUILayout.HelpBox("First-win only. Export reward configuration after changes; live deployment requires separate approval.", MessageType.Info);
            serializedObject.ApplyModifiedProperties();
            if (!string.IsNullOrEmpty(_assignmentError)) EditorGUILayout.HelpBox(_assignmentError, MessageType.Error);
            EditorGUILayout.HelpBox(levelDef.IsValid(out string error) ? "Level is valid. All " + levelDef.columns * levelDef.rows + " cells are playable when empty." : error, error == null ? MessageType.None : MessageType.Error);
        }
    }
}
