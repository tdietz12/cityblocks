using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    [CreateAssetMenu(fileName = "BoardPieceCatalog", menuName = "City Blocks/Board Piece Catalog")]
    public sealed class BoardPieceCatalog : ScriptableObject
    {
        [SerializeField] private List<GameObject> _prefabs = new List<GameObject>();
        public IReadOnlyList<GameObject> Prefabs => _prefabs;

        public bool IsValid(out string error)
        {
            if (_prefabs == null || _prefabs.Count == 0)
            {
                error = "Piece catalog is empty.";
                return false;
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var towerLevels = new HashSet<int>();
            for (int index = 0; index < _prefabs.Count; index++)
            {
                if (!BoardPieceDefinition.TryGet(_prefabs[index], out BoardPieceDefinition piece, out error))
                {
                    error = "Catalog entry " + index + ": " + error;
                    return false;
                }
                if (!ids.Add(piece.SaveId))
                {
                    error = "Duplicate piece save ID: " + piece.SaveId;
                    return false;
                }
                if (piece.Kind == BoardPieceKind.Tower && !towerLevels.Add(piece.TowerLevel))
                {
                    error = "Duplicate numbered tower level: " + piece.TowerLevel;
                    return false;
                }
            }
            error = null;
            return true;
        }

        public GameObject Resolve(string saveId)
        {
            if (string.IsNullOrEmpty(saveId) || _prefabs == null) return null;
            foreach (GameObject prefab in _prefabs)
                if (BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out _) && piece.SaveId == saveId)
                    return prefab;
            return null;
        }

        public GameObject FindTower(int towerLevel)
        {
            if (_prefabs == null) return null;
            foreach (GameObject prefab in _prefabs)
                if (BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out _) &&
                    piece.Kind == BoardPieceKind.Tower && piece.TowerLevel == towerLevel) return prefab;
            return null;
        }

        public GameObject FindObstacle(BoardPieceKind kind, int durability = 0)
        {
            if (kind == BoardPieceKind.Tower || _prefabs == null) return null;
            foreach (GameObject prefab in _prefabs)
                if (BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out _) &&
                    piece.Kind == kind && (!BoardPieceDefinition.IsBreakableForObjectives(kind) ||
                    piece.Durability == (kind == BoardPieceKind.ParkingStructure && durability == 0 ? 1 : durability))) return prefab;
            return null;
        }

        public bool Contains(GameObject prefab)
        {
            return prefab != null && _prefabs != null && _prefabs.Contains(prefab);
        }
    }
}
