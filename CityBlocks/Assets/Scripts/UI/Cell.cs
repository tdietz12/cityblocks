using UnityEngine;

namespace UI
{
    public class Cell : MonoBehaviour
    {
        public int col;
        public int row;

        public delegate void CellHitEvent(int col, int row);
        public event CellHitEvent onCellHitEvent;

        private BoxCollider _cellCollider;

        private void Awake() => _cellCollider = GetComponent<BoxCollider>();

        private void Update()
        {
            if (!TryGetPress(out Vector2 position) || Camera.main == null) return;
            if (!Physics.Raycast(Camera.main.ScreenPointToRay(position), out RaycastHit hit)) return;
            if (hit.collider == _cellCollider ||
                (hit.collider.TryGetComponent(out Gameplay.BoardObstacle obstacle) && obstacle.IsStadiumHit(hit.collider, col, row)))
                onCellHitEvent?.Invoke(col, row);
        }

        private static bool TryGetPress(out Vector2 position)
        {
            // Ignore the emulated mouse press on frames with a real touch.
            if (Input.touchCount > 0)
            {
                Touch touch = Input.GetTouch(0);
                position = touch.position;
                return touch.phase == TouchPhase.Began;
            }
            position = Input.mousePosition;
            return Input.GetMouseButtonDown(0);
        }
    }
}