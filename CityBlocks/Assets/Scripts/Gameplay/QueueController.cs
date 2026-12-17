using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    public class QueueController : MonoBehaviour
    {
        //Creates a singleton (only one per scene), get the instace publicly, can only be set privately
        public static QueueController instance { get; private set; }

        internal List<GameObject> towerQueue = new List<GameObject>();
        private readonly Dictionary<GameObject, TowerController> _towerComponents = new Dictionary<GameObject, TowerController>();

        internal void RegisterPiece(GameObject piece, TowerController tower)
        {
            _towerComponents[piece] = tower;
        }

        internal int TowerLevelAt(int index)
        {
            if (index < 0 || index >= towerQueue.Count || towerQueue[index] == null) return 0;
            GameObject piece = towerQueue[index];
            if (!_towerComponents.TryGetValue(piece, out TowerController tower))
            {
                tower = piece.GetComponent<TowerController>();
                _towerComponents[piece] = tower;
            }
            return tower == null ? 0 : tower.level;
        }

        internal void ForgetPiece(GameObject piece) { _towerComponents.Remove(piece); }
        internal void ClearPieceCache() { _towerComponents.Clear(); }

        internal int firstInQueue;
        internal int nextInQueue;
        public int visibleCount = 2;

        [Header("Queue Layout")]
        [SerializeField] private float _depth = -1.5f;

        public Vector3 PositionForSlot(int index)
        {
            float x = index > 0 ? (index * -0.5f) + 1.75f : 2f;
            return transform.TransformPoint(new Vector3(x, 0f, _depth));
        }

        void Awake()
        {
            if (instance != null)
            {
                Debug.LogError("Found more than one GameObject with this class in the scene.");
            }
            instance = this;
        }
    }
}
