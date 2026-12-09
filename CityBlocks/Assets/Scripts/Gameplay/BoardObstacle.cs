using UnityEngine;

namespace Gameplay
{
    public class BoardObstacle : MonoBehaviour
    {
        [SerializeField] private GameObject[] durabilityPips;

        public BoardObstacleType Type { get; private set; }
        public int Column { get; private set; }
        public int Row { get; private set; }
        public int Durability { get; private set; }
        public string PrefabId { get; private set; }
        public string RequiredPieceId { get; private set; }
        public bool IsMoving => _exiting || transform.position != target;
        public bool IsExiting => _exiting;
        public event System.Action<BoardObstacle> ExitCompleted;
        [SerializeField, Min(0.01f)] private float _movementSpeed = 8f;
        private bool _exiting;

        public void BeginExit(Vector3 position)
        {
            if (_exiting || Type != BoardObstacleType.FallingUnbreakable) return;
            _exiting = true;
            target = position;
        }

        public void SetSaveIdentity(string prefabId, string requiredPieceId)
        {
            PrefabId = prefabId;
            RequiredPieceId = requiredPieceId;
        }

        private Vector3 target;

        public void Initialize(BoardObstacleType type, int column, int row, int durability, Vector3 position)
        {
            Type = type;
            Column = column;
            Row = row;
            Durability = durability;
            _exiting = false;
            target = position;
            transform.position = position;
            RefreshVisual();
        }

        public void MoveTo(int row, Vector3 position)
        {
            Row = row;
            target = position;
        }

        public bool Damage()
        {
            if (Type != BoardObstacleType.Breakable || Durability <= 0) return false;
            Durability--;
            RefreshVisual();
            return Durability <= 0;
        }

        private void RefreshVisual()
        {
            if (durabilityPips == null) return;
            for (int index = 0; index < durabilityPips.Length; index++)
                if (durabilityPips[index] != null)
                    durabilityPips[index].SetActive(Type == BoardObstacleType.Breakable &&
                                                    index < Durability);
        }

        private void Update()
        {
            if (transform.position != target)
                transform.position = Vector3.MoveTowards(transform.position, target, Time.deltaTime * _movementSpeed);
            if (_exiting && transform.position == target)
            {
                _exiting = false;
                ExitCompleted?.Invoke(this);
            }
        }
    }
}
