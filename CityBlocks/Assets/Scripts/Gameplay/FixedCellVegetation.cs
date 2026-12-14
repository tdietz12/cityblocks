using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    [DisallowMultipleComponent]
    public sealed class FixedCellVegetation : MonoBehaviour
    {
        [Header("Vegetation")]
        [SerializeField] private List<GameObject> _vegetationPrefabs = new List<GameObject>();
        [Tooltip("Inclusive minimum and maximum number spawned per cell.")]
        [SerializeField] private Vector2Int _countRange = new Vector2Int(1, 3);
        [Tooltip("Uniform scale multiplier applied to each prefab's original scale.")]
        [SerializeField] private Vector2 _scaleRange = new Vector2(0.5f, 0.9f);
        [Header("Placement")]
        [Tooltip("The mesh defining the cell's top surface.")]
        [SerializeField] private MeshFilter _surface;
        [Tooltip("Inset from the surface edges, in cell-local units.")]
        [SerializeField, Min(0f)] private float _edgeInset = 0.08f;
        [Tooltip("Minimum horizontal distance between vegetation origins, in cell-local units.")]
        [SerializeField, Min(0f)] private float _vegetationBuffer = 0.15f;
        [Tooltip("Maximum random placement attempts per plant. Plants are skipped if no spaced position fits.")]
        [SerializeField, Min(1)] private int _placementAttempts = 100;

        private void Start()
        {
            if (_surface == null || _surface.sharedMesh == null || _vegetationPrefabs == null) return;

            var prefabs = new List<GameObject>(_vegetationPrefabs.Count);
            foreach (var prefab in _vegetationPrefabs)
                if (prefab != null) prefabs.Add(prefab);
            if (prefabs.Count == 0) return;

            // Keep cosmetic randomness separate from gameplay's Unity random state.
            var random = new System.Random(System.Guid.NewGuid().GetHashCode());
            int minimumCount = Mathf.Max(0, Mathf.Min(_countRange.x, _countRange.y));
            int maximumCount = Mathf.Max(minimumCount, Mathf.Max(_countRange.x, _countRange.y));
            int count = (int)(minimumCount + System.Math.Floor(random.NextDouble() *
                ((double)maximumCount - minimumCount + 1d)));
            float minimumScale = Mathf.Max(0.01f, Mathf.Min(_scaleRange.x, _scaleRange.y));
            float maximumScale = Mathf.Max(minimumScale, Mathf.Max(_scaleRange.x, _scaleRange.y));

            Bounds meshBounds = _surface.sharedMesh.bounds;
            Matrix4x4 toCell = transform.worldToLocalMatrix * _surface.transform.localToWorldMatrix;
            var bounds = new Bounds(toCell.MultiplyPoint3x4(meshBounds.min), Vector3.zero);
            for (int corner = 0; corner < 8; corner++)
            {
                var point = new Vector3(
                    (corner & 1) == 0 ? meshBounds.min.x : meshBounds.max.x,
                    (corner & 2) == 0 ? meshBounds.min.y : meshBounds.max.y,
                    (corner & 4) == 0 ? meshBounds.min.z : meshBounds.max.z);
                bounds.Encapsulate(toCell.MultiplyPoint3x4(point));
            }
            float insetX = Mathf.Clamp(_edgeInset, 0f, bounds.extents.x);
            float insetZ = Mathf.Clamp(_edgeInset, 0f, bounds.extents.z);
            var positions = new List<Vector2>(count);
            float bufferSquared = _vegetationBuffer * _vegetationBuffer;
            for (int index = 0; index < count; index++)
            {
                Vector2 position = Vector2.zero;
                bool foundPosition = false;
                for (int attempt = 0; attempt < Mathf.Max(1, _placementAttempts); attempt++)
                {
                    position = new Vector2(
                        Mathf.Lerp(bounds.min.x + insetX, bounds.max.x - insetX, (float)random.NextDouble()),
                        Mathf.Lerp(bounds.min.z + insetZ, bounds.max.z - insetZ, (float)random.NextDouble()));
                    bool tooClose = false;
                    foreach (Vector2 placed in positions)
                    {
                        if ((position - placed).sqrMagnitude >= bufferSquared) continue;
                        tooClose = true;
                        break;
                    }
                    if (tooClose) continue;
                    foundPosition = true;
                    break;
                }
                if (!foundPosition) continue;
                positions.Add(position);
                GameObject prefab = prefabs[random.Next(prefabs.Count)];
                GameObject vegetation = Instantiate(prefab, transform, false);
                vegetation.transform.localPosition = new Vector3(position.x, bounds.max.y, position.y);
                vegetation.transform.localRotation = prefab.transform.localRotation;
                vegetation.transform.localScale = prefab.transform.localScale *
                    Mathf.Lerp(minimumScale, maximumScale, (float)random.NextDouble());
            }
        }

        private void OnValidate()
        {
            _countRange.x = Mathf.Max(0, _countRange.x);
            _countRange.y = Mathf.Max(_countRange.x, _countRange.y);
            _scaleRange.x = Mathf.Max(0.01f, _scaleRange.x);
            _scaleRange.y = Mathf.Max(_scaleRange.x, _scaleRange.y);
        }
    }
}
