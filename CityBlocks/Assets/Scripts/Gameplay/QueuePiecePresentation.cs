using UnityEngine;

namespace Gameplay
{
    [DisallowMultipleComponent]
    public sealed class QueuePiecePresentation : MonoBehaviour
    {
        private QueueController _queue;
        private bool _queued;
        private bool _growOnEntry;
        private int _slot = -1;
        private float _duration;
        private float _elapsed;
        private Vector3 _fromPosition;
        private Vector3 _fromScale;
        private QueuePieceSaveData _record;

        public QueuePieceSaveData Record => _record;
        public bool IsQueued => _queued;

        public void Initialize(QueueController queue, QueuePieceSaveData record, float duration)
        {
            _queue = queue;
            _record = new QueuePieceSaveData { prefabId = record.prefabId, orderedEntryIndex = record.orderedEntryIndex };
            _duration = duration;
            _queued = true;
            _slot = -1;
        }

        public void LeaveQueue()
        {
            _queued = false;
            transform.localScale = _queue.transform.lossyScale;
        }

        public void GrowOnEntry() { _growOnEntry = true; }

        private void Update()
        {
            if (!_queued || _queue == null) return;
            int index = _queue.towerQueue.IndexOf(gameObject);
            if (index < 0) return;
            Vector3 scale = _queue.transform.lossyScale * (index > 0 ? 0.5f : 1f);
            if (index >= _queue.visibleCount)
            {
                _slot = -1;
                transform.localScale = scale;
                transform.position = new Vector3(0f, -1000f, 0f);
                return;
            }
            Vector3 position = _queue.PositionForSlot(index);
            if (_slot != index)
            {
                bool visible = _slot >= 0;
                bool grow = !visible && _growOnEntry;
                _growOnEntry = false;
                _slot = index;
                if (visible)
                {
                    _fromPosition = transform.position;
                    _fromScale = transform.localScale;
                    _elapsed = 0f;
                }
                else if (grow)
                {
                    _fromPosition = position;
                    _fromScale = new Vector3(scale.x, 0f, scale.z);
                    _elapsed = 0f;
                }
                else _elapsed = _duration;
            }
            if (_elapsed < _duration)
            {
                _elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(_elapsed / _duration);
                float eased = t * t * (3f - 2f * t);
                transform.position = Vector3.LerpUnclamped(_fromPosition, position, eased);
                transform.localScale = Vector3.LerpUnclamped(_fromScale, scale, eased);
            }
            else
            {
                transform.position = position;
                transform.localScale = scale;
            }
        }
    }
}
