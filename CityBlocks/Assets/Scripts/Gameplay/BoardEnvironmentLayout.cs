using UnityEngine;

namespace Gameplay
{
    [DisallowMultipleComponent]
    public sealed class BoardEnvironmentLayout : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private GridController _grid;
        [SerializeField] private QueueController _queue;
        [Header("Authored environment")]
        [Tooltip("Terrain-free rectangle in the environment's original local X/Z coordinates.")]
        [SerializeField] private Rect _clearArea = new Rect(-2.45f, -4.75f, 4.6f, 7.85f);
        [SerializeField] private float _groundHeight = -0.01f;
        [SerializeField, Min(0.1f)] private float _clearance = 0.3f;
        [SerializeField] private Transform[] _details;
        [SerializeField] private Vector3[] _detailPositions;
        [SerializeField] private Vector3[] _detailScales;
        [SerializeField] private Transform[] _landscape;
        [SerializeField] private Vector3[] _landscapePositions;
        [SerializeField] private Vector3[] _landscapeScales;
        [SerializeField] private Transform _landscapeRoot;
        [SerializeField, Min(1f)] private float _landscapeClearDepth = 6.4f;
        private Renderer[] _detailRenderers;

        private void Awake() { CacheRenderers(); }
        private void Start() { Fit(); }

        private void CacheRenderers()
        {
            if (_details == null) return;
            _detailRenderers = new Renderer[_details.Length];
            for (int i = 0; i < _details.Length; i++)
                if (_details[i] != null) _detailRenderers[i] = _details[i].GetComponent<Renderer>();
        }

        public void Fit()
        {
            if (_grid == null || _queue == null || _clearArea.width <= 0f || _clearArea.height <= 0f) return;
            Vector3 origin = _grid.WorldOffset;
            Vector3 spacing = _grid.PieceScale;
            float minX = origin.x - spacing.x * 0.45f;
            float maxX = origin.x + (_grid.totalColumns - 1 + 0.45f) * spacing.x;
            float minZ = origin.z - spacing.z * 0.45f;
            float maxZ = origin.z + (_grid.totalRows - 2 + 0.45f) * spacing.z;
            // Reserve all three preview slots, even when look-ahead is hidden.
            for (int slot = 0; slot < 3; slot++)
            {
                Vector3 position = _queue.PositionForSlot(slot);
                float halfSize = (slot == 0 ? 0.5f : 0.25f) * _queue.transform.lossyScale.x;
                minX = Mathf.Min(minX, position.x - halfSize);
                maxX = Mathf.Max(maxX, position.x + halfSize);
                minZ = Mathf.Min(minZ, position.z - halfSize);
                maxZ = Mathf.Max(maxZ, position.z + halfSize);
            }
            minX -= _clearance; maxX += _clearance;
            minZ -= _clearance; maxZ += _clearance;
            float scaleX = (maxX - minX) / _clearArea.width;
            float scaleZ = (maxZ - minZ) / _clearArea.height;
            transform.localScale = Vector3.one;
            transform.position = new Vector3(minX - _clearArea.xMin * scaleX,
                _groundHeight, minZ - _clearArea.yMin * scaleZ);
            Vector3 layoutScale = new Vector3(scaleX, 1f, scaleZ);
            if (_landscapeRoot != null)
            {
                float landscapeScaleZ = (maxZ - minZ) / _landscapeClearDepth;
                _landscapeRoot.localScale = new Vector3(scaleX, 1f, landscapeScaleZ);
                _landscapeRoot.localPosition = new Vector3(0f, 0f,
                    minZ - _clearArea.yMin * landscapeScaleZ - transform.position.z);
            }
            if (_landscape != null && _landscapePositions != null && _landscapeScales != null &&
                _landscape.Length == _landscapePositions.Length && _landscape.Length == _landscapeScales.Length)
                for (int i = 0; i < _landscape.Length; i++)
                    if (_landscape[i] != null)
                    {
                        _landscape[i].localPosition = _landscapePositions[i];
                        _landscape[i].localScale = _landscapeScales[i];
                    }

            if (_details == null || _detailPositions == null || _detailScales == null ||
                _details.Length != _detailPositions.Length || _details.Length != _detailScales.Length) return;
            if (_detailRenderers == null || _detailRenderers.Length != _details.Length) CacheRenderers();
            for (int i = 0; i < _details.Length; i++)
            {
                Transform detail = _details[i];
                if (detail == null) continue;
                detail.localPosition = Vector3.Scale(_detailPositions[i], layoutScale);
                // Move the border, but do not flatten or stretch individual trees and rocks.
                detail.localScale = _detailScales[i];
                Renderer renderer = _detailRenderers[i];
                if (renderer == null) continue;
                Bounds bounds = renderer.bounds;
                // Height clearance accounts for the camera looking across foreground scenery.
                float height = Mathf.Max(0f, bounds.max.y - origin.y);
                float sideClearance = height * 0.25f;
                if (bounds.max.x + sideClearance < minX || bounds.min.x - sideClearance > maxX ||
                    bounds.min.z > maxZ || bounds.max.z + height * 0.6f < minZ) continue;
                float left = bounds.max.x + sideClearance - minX;
                float right = maxX - bounds.min.x + sideClearance;
                float back = maxZ - bounds.min.z;
                float front = bounds.max.z + height * 0.6f - minZ;
                float shortest = Mathf.Min(Mathf.Min(left, right), Mathf.Min(back, front));
                if (shortest == left) detail.position += Vector3.left * left;
                else if (shortest == right) detail.position += Vector3.right * right;
                else if (shortest == back) detail.position += Vector3.forward * back;
                else detail.position += Vector3.back * front;
            }
        }
    }
}
