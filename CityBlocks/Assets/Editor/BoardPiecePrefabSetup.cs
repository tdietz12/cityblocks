using System;
using System.Collections.Generic;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTools
{
    public static class BoardPiecePrefabSetup
    {
        public const string CatalogPath = "Assets/Resources/BoardPieceCatalog.asset";
        private const string ObstacleFolder = "Assets/Prefabs/Obstacles/";

        [MenuItem("Tools/City Blocks/Levels/Prepare Board Piece Prefabs")]
        public static void Prepare()
        {
            if (EditorApplication.isPlaying || EditorApplication.isCompiling)
                throw new InvalidOperationException("Prepare board prefabs in Edit Mode after compilation.");
            for (int level = 1; level <= 30; level++)
                RequirePrefab("Assets/Resources/" + level + ".prefab", "tower-" + level);
            RequirePrefab(ObstacleFolder + "BreakableCell.prefab", "breakable-1");
            RequirePrefab(ObstacleFolder + "FixedUnbreakableCell.prefab", "fixed-unbreakable");
            RequirePrefab(ObstacleFolder + "FallingUnbreakableCell.prefab", "falling-unbreakable");
            for (int hits = 2; hits <= 3; hits++)
            {
                string path = ObstacleFolder + "BreakableCell" + hits + ".prefab";
                GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (existing != null && (!BoardPieceDefinition.TryGet(existing, out BoardPieceDefinition piece, out _) ||
                    piece.SaveId != "breakable-" + hits))
                    throw new InvalidOperationException("Refusing to overwrite an unexpected existing prefab: " + path);
            }

            GameObject stadium = AssetDatabase.LoadAssetAtPath<GameObject>(ObstacleFolder + "StadiumCell.prefab");
            if (stadium != null && (!BoardPieceDefinition.TryGet(stadium, out BoardPieceDefinition stadiumPiece, out _) ||
                stadiumPiece.SaveId != "stadium" || stadiumPiece.Kind != BoardPieceKind.Stadium || stadium.GetComponent<BoardObstacle>() == null))
                throw new InvalidOperationException("Invalid StadiumCell prefab; refusing to rebuild the board piece catalog.");

            var prefabs = new List<GameObject>();
            if (stadium != null) prefabs.Add(stadium);
            for (int level = 1; level <= 30; level++)
                prefabs.Add(Configure("Assets/Resources/" + level + ".prefab", "tower-" + level, BoardPieceKind.Tower, level, 1));
            GameObject breakable = Configure(ObstacleFolder + "BreakableCell.prefab", "breakable-1", BoardPieceKind.Breakable, 1, 1);
            prefabs.Add(breakable);
            prefabs.Add(Configure(ObstacleFolder + "FixedUnbreakableCell.prefab", "fixed-unbreakable", BoardPieceKind.FixedUnbreakable, 1, 1));
            prefabs.Add(Configure(ObstacleFolder + "FallingUnbreakableCell.prefab", "falling-unbreakable", BoardPieceKind.FallingUnbreakable, 1, 1));
            for (int hits = 2; hits <= 3; hits++)
            {
                string path = ObstacleFolder + "BreakableCell" + hits + ".prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                {
                    GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(breakable);
                    Undo.RegisterCreatedObjectUndo(instance, "Create breakable variant");
                    try
                    {
                        instance.name = "BreakableCell" + hits;
                        SetMetadata(instance, "breakable-" + hits, BoardPieceKind.Breakable, 1, hits);
                        PrefabUtility.SaveAsPrefabAsset(instance, path);
                    }
                    finally { Undo.DestroyObjectImmediate(instance); }
                }
                prefabs.Add(Configure(path, "breakable-" + hits, BoardPieceKind.Breakable, 1, hits));
            }
            BoardPieceCatalog catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>(CatalogPath);
            if (catalog == null)
            {
                if (AssetDatabase.LoadMainAssetAtPath(CatalogPath) != null)
                    throw new InvalidOperationException("Unexpected asset at catalog path: " + CatalogPath);
                catalog = ScriptableObject.CreateInstance<BoardPieceCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
                Undo.RegisterCreatedObjectUndo(catalog, "Create board piece catalog");
            }
            Undo.RecordObject(catalog, "Configure board piece catalog");
            var serialized = new SerializedObject(catalog);
            SerializedProperty entries = serialized.FindProperty("_prefabs");
            entries.arraySize = prefabs.Count;
            for (int index = 0; index < prefabs.Count; index++) entries.GetArrayElementAtIndex(index).objectReferenceValue = prefabs[index];
            serialized.ApplyModifiedProperties();
            if (!catalog.IsValid(out string error)) throw new InvalidOperationException(error);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssetIfDirty(catalog);
            Debug.Log("[BoardPieces] Prepared " + prefabs.Count + " prefab identities and catalog. Level assets were not migrated.");
        }

        private static void RequirePrefab(string path, string expectedId)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) throw new InvalidOperationException("Missing prefab: " + path);
            foreach (Component component in prefab.GetComponentsInChildren<Component>(true))
                if (component == null) throw new InvalidOperationException("Missing script on prefab: " + path);
            BoardPieceDefinition piece = prefab.GetComponent<BoardPieceDefinition>();
            if (piece != null && piece.SaveId != expectedId)
                throw new InvalidOperationException("Refusing to change an existing save ID on " + path);
        }

        private static GameObject Configure(string path, string id, BoardPieceKind kind, int level, int durability)
        {
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                SetMetadata(contents, id, kind, level, durability);
                PrefabUtility.SaveAsPrefabAsset(contents, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        private static void SetMetadata(GameObject root, string id, BoardPieceKind kind, int level, int durability)
        {
            BoardPieceDefinition piece = root.GetComponent<BoardPieceDefinition>();
            if (piece == null) piece = Undo.AddComponent<BoardPieceDefinition>(root);
            Undo.RecordObject(piece, "Set board piece identity");
            var serialized = new SerializedObject(piece);
            serialized.FindProperty("_saveId").stringValue = id;
            serialized.FindProperty("_kind").enumValueIndex = (int)kind;
            serialized.FindProperty("_towerLevel").intValue = level;
            serialized.FindProperty("_durability").intValue = durability;
            serialized.ApplyModifiedProperties();
            BoardObstacle obstacle = root.GetComponent<BoardObstacle>();
            if (obstacle != null && kind == BoardPieceKind.Breakable)
            {
                var obstacleData = new SerializedObject(obstacle);
                var badge = obstacleData.FindProperty("_durabilityBadge").objectReferenceValue as GameObject;
                if (badge != null)
                {
                    Undo.RecordObject(badge, "Set breakable badge visibility");
                    badge.SetActive(durability > 1);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(badge);
                }

                SerializedProperty pips = obstacleData.FindProperty("durabilityPips");
                for (int index = 0; index < pips.arraySize; index++)
                {
                    GameObject pip = pips.GetArrayElementAtIndex(index).objectReferenceValue as GameObject;
                    if (pip == null) continue;
                    Undo.RecordObject(pip, "Set breakable default pips");
                    pip.SetActive(index < durability);
                }
            }
        }
    }
}
