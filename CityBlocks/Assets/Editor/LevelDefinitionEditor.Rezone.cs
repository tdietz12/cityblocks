using System.Collections.Generic;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace Editor
{
    public partial class LevelDefinitionEditor
    {
        private bool _showRezone;
        private bool _eraseRezone;
        private Color _rezoneBrush = new Color32(82, 153, 219, 255);

        private void DrawRezoneInspector()
        {
            _showRezone = EditorGUILayout.Foldout(_showRezone, "Rezone Grid & Objectives", true);
            if (!_showRezone) return;
            EditorGUILayout.HelpBox("Click cells to paint. One color shares one goal. Locked cells are solid until their level-wide goal is met; only the main goals are required to win.", MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                _rezoneBrush = EditorGUILayout.ColorField(new GUIContent("Paint color"), _rezoneBrush, true, false, false);
                _eraseRezone = GUILayout.Toggle(_eraseRezone, "Eraser", EditorStyles.miniButton, GUILayout.Width(64));
            }

            var zones = levelDef.Rezones;
            var indexes = new Dictionary<string, int>();
            var counts = new int[zones.Count];
            for (int i = 0; i < zones.Count; i++)
                if (zones[i] != null && !string.IsNullOrEmpty(zones[i].Key)) indexes[zones[i].Key] = i;

            for (int row = 0; row < levelDef.rows; row++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(row == 0 ? "0 · Far" : row == levelDef.rows - 1 ? row + " · Entry" : row.ToString(), GUILayout.Width(56));
                    for (int col = 0; col < levelDef.columns; col++)
                    {
                        string key = levelDef.RezoneKeyAt(col, row);
                        int index = -1;
                        bool painted = !string.IsNullOrEmpty(key) && indexes.TryGetValue(key, out index);
                        Color previous = GUI.backgroundColor;
                        if (painted) { counts[index]++; GUI.backgroundColor = zones[index].Color; }
                        bool clicked = GUILayout.Button(new GUIContent(painted ? (index + 1).ToString() : string.IsNullOrEmpty(key) ? "–" : "!", "Column " + col + ", row " + row), EditorStyles.miniButton, GUILayout.MinWidth(19));
                        GUI.backgroundColor = previous;
                        if (!clicked) continue;
                        serializedObject.ApplyModifiedProperties();
                        Undo.RecordObject(levelDef, "Paint Rezone cell");
                        if (levelDef.PaintRezoneCell(col, row, _eraseRezone ? (int?)null : LevelDefinition.RezoneRgb(_rezoneBrush))) EditorUtility.SetDirty(levelDef);
                        serializedObject.Update();
                        GUIUtility.ExitGUI();
                    }
                }
            }

            if (zones.Count == 0) return;
            EditorGUILayout.LabelField("Rezone Objectives", EditorStyles.boldLabel);
            SerializedProperty list = serializedObject.FindProperty("_rezones");
            for (int i = 0; i < zones.Count; i++)
            {
                RezoneDefinition zone = zones[i];
                if (zone == null) continue;
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(new GUIContent("Use", "Paint with this zone's color."), EditorStyles.miniButton, GUILayout.Width(42)))
                        {
                            _rezoneBrush = zone.Color;
                            _eraseRezone = false;
                        }
                        Color recolor = EditorGUILayout.ColorField(GUIContent.none, zone.Color, true, false, false, GUILayout.Width(55));
                        int rgb = LevelDefinition.RezoneRgb(recolor);
                        if (rgb != zone.Rgb)
                        {
                            serializedObject.ApplyModifiedProperties();
                            Undo.RecordObject(levelDef, "Recolor Rezone");
                            if (levelDef.RecolorRezone(zone.Key, rgb))
                            {
                                _assignmentError = null;
                                EditorUtility.SetDirty(levelDef);
                            }
                            else _assignmentError = "Another zone already uses that color.";
                            serializedObject.Update();
                        }
                        GUILayout.Label((i + 1) + " · #" + zone.Rgb.ToString("X6") + " · " + counts[i] + " cells", EditorStyles.miniLabel);
                    }
                    DrawPrefabObjective(EditorGUILayout.GetControlRect(false, Line * 2f + 6f), list.GetArrayElementAtIndex(i).FindPropertyRelative("_objective"));
                }
            }
            DrawRezoneWarnings();
        }

        private void DrawRezoneWarnings()
        {
            bool allEntriesLocked = true;
            for (int col = 0; col < levelDef.columns; col++)
                if (string.IsNullOrEmpty(levelDef.RezoneKeyAt(col, levelDef.rows - 1))) allEntriesLocked = false;
            if (allEntriesLocked)
                EditorGUILayout.HelpBox("Every column entry starts locked. Verify that a starting goal, automatic board effect, or accessible Stadium can open a route before a piece must be placed.", MessageType.Warning);

            foreach (RezoneDefinition zone in levelDef.Rezones)
            {
                if (zone?.Objective == null) continue;
                LevelObjective objective = zone.Objective;
                bool breakables = objective.type == LevelObjectiveType.RemoveAllBreakables;
                if (!breakables && objective.type != LevelObjectiveType.RemoveAllFallingUnbreakables) continue;
                BoardPieceKind kind = breakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable;
                int otherProtected = 0, allProtected = 0;
                for (int row = 0; row < levelDef.rows; row++)
                    for (int col = 0; col < levelDef.columns; col++)
                    {
                        string key = levelDef.RezoneKeyAt(col, row);
                        if (string.IsNullOrEmpty(key) || !BoardPieceDefinition.TryGet(levelDef.StartingPrefabAt(col, row), out BoardPieceDefinition piece, out _)) continue;
                        if (!(breakables ? BoardPieceDefinition.IsBreakableForObjectives(piece.Kind) : piece.Kind == kind)) continue;
                        allProtected++;
                        if (key != zone.Key) otherProtected++;
                    }
                if (otherProtected > 0 && (!objective.useRemovalTarget ||
                    (!levelDef.HasRandomSource(kind) && objective.target > levelDef.RequiredRemovalCount(kind) - allProtected)))
                    EditorGUILayout.HelpBox("Rezone #" + zone.Rgb.ToString("X6") + " may need removals from another locked zone. Verify that the goals can open in a reachable order.", MessageType.Warning);
            }
        }
    }
}
