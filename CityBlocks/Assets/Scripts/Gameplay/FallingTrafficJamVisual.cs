using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    [DisallowMultipleComponent]
    public sealed class FallingTrafficJamVisual : MonoBehaviour
    {
        [Header("Traffic Jam")]
        [Tooltip("Car prefabs to choose from independently for each space. Null entries and cars without renderers are ignored.")]
        [SerializeField] private GameObject[] _carPrefabs;
        [Tooltip("Length of each car in cell-local units. Models are scaled uniformly, preserving their proportions. Their longest horizontal axis is aligned along the lane.")]
        [SerializeField, Min(0.01f)] private float _carSize = 0.26f;
        [Tooltip("Clear side-to-side gap between lanes, using the widest car in the list.")]
        [SerializeField, Min(0f)] private float _laneSpacing = 0.02f;
        [Tooltip("Clear bumper-to-bumper gap. Set to zero for touching bumpers.")]
        [SerializeField, Min(0f)] private float _carBuffer = 0.01f;
        [Tooltip("Available cell footprint: X is across lanes, Y is along lanes.")]
        [SerializeField] private Vector2 _cellSize = new Vector2(0.85f, 0.85f);
        [Tooltip("Local center of the jam. Y is the height of the bottom of the cars.")]
        [SerializeField] private Vector3 _localPosition = new Vector3(0f, 0.18f, 0f);
        [SerializeField] private GameObject _defaultVisual;
        [SerializeField, HideInInspector] private Transform _generatedRoot;

        private void Awake()
        {
            RebuildTrafficJam();
        }

        [ContextMenu("Rebuild Traffic Jam Preview")]
        public void RebuildTrafficJam()
        {
            if (_generatedRoot != null)
            {
                _generatedRoot.gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(_generatedRoot.gameObject);
                else DestroyImmediate(_generatedRoot.gameObject);
                _generatedRoot = null;
            }
            if (_defaultVisual != null) _defaultVisual.SetActive(true);
            if (_carPrefabs == null || _cellSize.x <= 0f || _cellSize.y <= 0f) return;

            var prefabs = new List<GameObject>();
            var bounds = new List<Bounds>();
            var rotations = new List<Quaternion>();
            var scales = new List<float>();
            float length = Mathf.Clamp(_carSize, 0.01f, _cellSize.y);
            float widest = 0f;
            foreach (GameObject prefab in _carPrefabs)
            {
                if (prefab == null || !TryGetBounds(prefab.transform, out Bounds source)) continue;
                float sourceLength = Mathf.Max(source.size.x, source.size.z);
                float sourceWidth = Mathf.Min(source.size.x, source.size.z);
                if (sourceLength <= 0.0001f || sourceWidth <= 0.0001f) continue;
                float scale = length / sourceLength;
                if (sourceWidth * scale > _cellSize.x) continue;
                prefabs.Add(prefab);
                bounds.Add(source);
                rotations.Add(source.size.x > source.size.z ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity);
                scales.Add(scale);
                widest = Mathf.Max(widest, sourceWidth * scale);
            }
            if (prefabs.Count == 0) return;

            float laneGap = Mathf.Max(0f, _laneSpacing);
            float bumperGap = Mathf.Max(0f, _carBuffer);
            const int lanes = 4;
            float availableLaneWidth = (_cellSize.x - (lanes - 1) * laneGap) / lanes;
            if (availableLaneWidth <= 0f)
            {
                Debug.LogWarning("Traffic jam lane spacing leaves no room for four lanes. Reduce lane spacing.", this);
                return;
            }
            if (widest > availableLaneWidth)
            {
                float fitScale = availableLaneWidth / widest;
                for (int index = 0; index < scales.Count; index++) scales[index] *= fitScale;
                length *= fitScale;
                widest = availableLaneWidth;
            }
            int rows = Mathf.Max(1, Mathf.FloorToInt((_cellSize.y + bumperGap + 0.00001f) / (length + bumperGap)));
            if ((long)lanes * rows > 512)
            {
                Debug.LogWarning("Traffic jam exceeds 512 cars. Increase car size or spacing.", this);
                return;
            }

            _generatedRoot = new GameObject("Traffic Jam Cars").transform;
            _generatedRoot.SetParent(transform, false);
            _generatedRoot.localPosition = _localPosition;
            // Visual randomness must not consume the gameplay random sequence.
            var random = new System.Random();
            for (int lane = 0; lane < lanes; lane++)
            {
                // From the player's view: left two lanes approach, right two lanes recede.
                Quaternion direction = lane < lanes / 2 ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
                for (int row = 0; row < rows; row++)
                {
                    int choice = random.Next(prefabs.Count);
                    GameObject car = Instantiate(prefabs[choice], _generatedRoot, false);
                    car.name = "Lane " + (lane + 1) + " Car " + (row + 1) + " - " + prefabs[choice].name;
                    car.transform.localRotation = direction * rotations[choice];
                    car.transform.localScale = Vector3.one * scales[choice];
                    Bounds source = bounds[choice];
                    Vector3 bottomCenter = new Vector3(source.center.x, source.min.y, source.center.z);
                    Vector3 position = new Vector3(
                        (lane - (lanes - 1) * 0.5f) * (widest + laneGap), 0f,
                        (row - (rows - 1) * 0.5f) * (length + bumperGap));
                    car.transform.localPosition = position - car.transform.localRotation * (bottomCenter * scales[choice]);
                    // These are decorative cars; the board owns movement and collision.
                    foreach (Collider collider in car.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                    foreach (Rigidbody body in car.GetComponentsInChildren<Rigidbody>(true))
                    {
                        body.isKinematic = true;
                        body.detectCollisions = false;
                    }
                }
            }
            if (_defaultVisual != null) _defaultVisual.SetActive(false);
        }

        private static bool TryGetBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            bool found = false;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                Bounds local = renderer.localBounds;
                Matrix4x4 matrix = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 point = matrix.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents,
                        new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f)));
                    if (!found) { bounds = new Bounds(point, Vector3.zero); found = true; }
                    else bounds.Encapsulate(point);
                }
            }
            return found;
        }
    }
}
