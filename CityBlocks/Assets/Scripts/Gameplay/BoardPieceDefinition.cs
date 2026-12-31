using System;
using UnityEngine;

namespace Gameplay
{
    public enum BoardPieceKind { Tower, Breakable, FixedUnbreakable, FallingUnbreakable, Stadium, ParkingStructure }

    [DisallowMultipleComponent]
    public sealed class BoardPieceDefinition : MonoBehaviour
    {
        public static bool IsBreakableForObjectives(BoardPieceKind kind) =>
            kind == BoardPieceKind.Breakable || kind == BoardPieceKind.ParkingStructure;

        public static bool IsQueueEligible(BoardPieceKind kind) =>
            kind != BoardPieceKind.FixedUnbreakable && kind != BoardPieceKind.ParkingStructure;

        [Header("Piece Identity")]
        [Tooltip("Permanent save identifier. Do not change after release, even when renaming the prefab.")]
        [SerializeField] private string _saveId;
        [SerializeField] private BoardPieceKind _kind;
        [SerializeField, Min(1)] private int _towerLevel = 1;
        [SerializeField, Range(1, 4)] private int _durability = 1;

        public string SaveId => _saveId;
        public BoardPieceKind Kind => _kind;
        public int TowerLevel => _kind == BoardPieceKind.Tower ? _towerLevel : 0;
        public int Durability => IsBreakableForObjectives(_kind) ? _durability : 0;
        public bool CanEnterQueue => IsQueueEligible(_kind);

        public bool IsValid(out string error)
        {
            if (string.IsNullOrWhiteSpace(_saveId) || _saveId != _saveId.Trim())
                error = "Piece save ID is empty or contains surrounding whitespace.";
            else if (!Enum.IsDefined(typeof(BoardPieceKind), _kind))
                error = "Piece kind is unsupported.";
            else if (_kind == BoardPieceKind.Tower && _towerLevel < 1)
                error = "Numbered tower level must be positive.";
            else if (_kind == BoardPieceKind.Breakable && (_durability < 1 || _durability > 4))
                error = "Breakable durability must be between 1 and 4.";
            else if (_kind == BoardPieceKind.ParkingStructure && (_durability < 1 || _durability > 3))
                error = "Parking Structure durability must be between 1 and 3.";
            else
                error = null;
            return error == null;
        }

        public static bool TryGet(GameObject prefab, out BoardPieceDefinition definition, out string error)
        {
            definition = prefab == null ? null : prefab.GetComponent<BoardPieceDefinition>();
            if (definition == null)
            {
                error = prefab == null ? "Missing piece prefab." : "Prefab '" + prefab.name + "' has no root BoardPieceDefinition.";
                return false;
            }
            return definition.IsValid(out error);
        }
    }
}
