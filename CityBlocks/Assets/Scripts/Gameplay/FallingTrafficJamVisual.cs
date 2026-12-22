using UnityEngine;

namespace Gameplay
{
    [DisallowMultipleComponent]
    public sealed class FallingTrafficJamVisual : MonoBehaviour
    {
        [System.Serializable]
        private struct VehicleOption
        {
            public GameObject Prefab;
            [Tooltip("Yaw correction for this model so its nose points toward the bottom of the board (+Z).")]
            public float Yaw;
        }

        [Header("Falling Vehicle")]
        [Tooltip("One vehicle is chosen at random per spawn. Null entries and models without usable mesh bounds are ignored.")]
        [SerializeField] private VehicleOption[] _vehicles;
        [Tooltip("Maximum footprint in cell-local units: X is width, Y is length.")]
        [SerializeField] private Vector2 _cellSize = new Vector2(0.9f, 0.9f);
        [Tooltip("Local center of the vehicle. Y is the height of the bottom of the model.")]
        [SerializeField] private Vector3 _localPosition = new Vector3(0f, 0.01f, 0f);
        [SerializeField, HideInInspector] private Transform _generatedRoot;

        [Header("Road Animation")]
        [SerializeField] private Transform[] _roadSections;
        [SerializeField, Min(0.01f)] private float _fallDuration = 0.14f;
        [SerializeField, Min(0f)] private float _roadFadeDuration = 0.033f;

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private readonly System.Collections.Generic.List<RoadVisual> _temporaryRoads = new System.Collections.Generic.List<RoadVisual>();
        private readonly System.Collections.Generic.Dictionary<Material, Material> _fadeMaterials = new System.Collections.Generic.Dictionary<Material, Material>();
        private MaterialPropertyBlock _fadeBlock;
        private RoadVisual _road;
        private Vector3 _start;
        private Vector3 _destination;
        private float _elapsed;
        private float _driveDuration;
        private float _exitFadeDuration;
        private float _tileLength;
        private bool _leavingBoard;

        internal bool IsDriving { get; private set; }

        internal Vector3 BeginDrive(Vector3 destination, bool leavingBoard)
        {
            if (_roadSections == null || _roadSections.Length == 0 || transform.position == destination)
                return destination;

            if (_road == null)
            {
                Transform roadRoot = new GameObject("Vehicle Road").transform;
                roadRoot.SetParent(transform, false);
                foreach (Transform section in _roadSections)
                    if (section != null) section.SetParent(roadRoot, false);
                _road = new RoadVisual(roadRoot);
            }

            ResetDrive();
            _start = transform.position;
            _leavingBoard = leavingBoard;
            _tileLength = Mathf.Max(0.01f, Mathf.Abs(transform.lossyScale.z));
            if (leavingBoard)
            {
                // Drive straight past the board rather than sinking into the last tile.
                destination.y = _start.y;
                destination.z = Mathf.Max(destination.z, _start.z + _tileLength);
            }
            _destination = destination;
            float distance = Vector3.Distance(_start, _destination);
            int tiles = Mathf.Max(1, Mathf.RoundToInt(distance / _tileLength));
            // Match TowerController.SlideTo's near/far timing rather than stretching long drops per tile.
            float duration = _fallDuration * Mathf.Clamp(distance, 0.8f, 1.2f);
            _exitFadeDuration = leavingBoard ? Mathf.Min(_roadFadeDuration, duration * 0.25f) : 0f;
            _driveDuration = duration - _exitFadeDuration;

            if (!leavingBoard)
            {
                for (int step = 1; step <= tiles; step++)
                {
                    Transform road = Instantiate(_road.Root, transform, false);
                    road.name = "Temporary Vehicle Road";
                    foreach (Collider collider in road.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                    var visual = new RoadVisual(road);
                    _temporaryRoads.Add(visual);
                    AnimateRoad(visual, Vector3.Lerp(_start, _destination, (float)step / tiles), 0f, growingForward: true);
                }
            }
            IsDriving = true;
            return _destination;
        }

        internal void AdvanceDrive(float deltaTime)
        {
            _elapsed += deltaTime;
            float progress = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_elapsed / _driveDuration));
            transform.position = Vector3.Lerp(_start, _destination, progress);

            if (_leavingBoard)
            {
                if (progress < 1f)
                {
                    _road.Root.position = _start;
                    return;
                }
                if (_generatedRoot != null) _generatedRoot.gameObject.SetActive(false);
                float fade = _exitFadeDuration > 0f ? Mathf.Clamp01((_elapsed - _driveDuration) / _exitFadeDuration) : 1f;
                AnimateRoad(_road, _start, 1f - fade, growingForward: false);
                if (fade < 1f) return;
                _road.Root.gameObject.SetActive(false);
            }
            else
            {
                int tiles = _temporaryRoads.Count;
                float vehicleTile = progress * tiles;
                // Reveal from a tile's near edge as the vehicle approaches, then retract into its far edge as it leaves.
                AnimateRoad(_road, _start, 1f - Mathf.InverseLerp(0.45f, 1f, vehicleTile), growingForward: false);
                for (int i = 0; i < tiles; i++)
                {
                    int tile = i + 1;
                    float ahead = Mathf.InverseLerp(tile - 1f, tile - 0.45f, vehicleTile);
                    float behind = tile == tiles ? 0f : Mathf.InverseLerp(tile + 0.45f, tile + 1f, vehicleTile);
                    AnimateRoad(_temporaryRoads[i], Vector3.Lerp(_start, _destination, (float)tile / tiles),
                        ahead * (1f - behind), growingForward: behind == 0f);
                }
                if (progress < 1f) return;
                AnimateRoad(_road, _destination, 1f, growingForward: true);
            }

            ClearTemporaryRoads();
            IsDriving = false;
        }

        private void AnimateRoad(RoadVisual road, Vector3 center, float amount, bool growingForward)
        {
            float eased = Mathf.SmoothStep(0f, 1f, amount);
            float span = Mathf.Max(0.001f, eased);
            // Keep the edge that touches the neighboring tile fixed as the road extends or retracts.
            float offset = _tileLength * 0.5f * (1f - span) * (growingForward ? -1f : 1f);
            road.Root.SetPositionAndRotation(center + Vector3.forward * offset, transform.rotation);
            road.Root.localScale = new Vector3(1f, 1f, span);
            SetRoadOpacity(road, eased);
        }

        internal void ResetDrive()
        {
            IsDriving = false;
            _elapsed = 0f;
            ClearTemporaryRoads();
            if (_road != null)
            {
                _road.Root.localPosition = Vector3.zero;
                _road.Root.localScale = Vector3.one;
                _road.Root.gameObject.SetActive(true);
                SetRoadOpacity(_road, 1f);
            }
            if (_generatedRoot != null) _generatedRoot.gameObject.SetActive(true);
        }

        private void SetRoadOpacity(RoadVisual road, float opacity)
        {
            if (road.Opacity == opacity) return;
            bool wasFading = road.Opacity < 1f;
            road.Opacity = opacity;
            for (int i = 0; i < road.Renderers.Length; i++)
            {
                Renderer renderer = road.Renderers[i];
                Material[] originals = road.Materials[i];
                if (opacity >= 1f)
                {
                    renderer.sharedMaterials = originals;
                    for (int slot = 0; slot < originals.Length; slot++) renderer.SetPropertyBlock(null, slot);
                    continue;
                }
                if (!wasFading)
                {
                    var transparent = new Material[originals.Length];
                    for (int slot = 0; slot < originals.Length; slot++) transparent[slot] = GetFadeMaterial(originals[slot]);
                    renderer.sharedMaterials = transparent;
                }
                for (int slot = 0; slot < originals.Length; slot++)
                {
                    Material original = originals[slot];
                    if (original == null || !original.HasProperty(BaseColor)) continue;
                    Color color = original.GetColor(BaseColor);
                    color.a *= opacity;
                    if (_fadeBlock == null) _fadeBlock = new MaterialPropertyBlock();
                    _fadeBlock.SetColor(BaseColor, color);
                    renderer.SetPropertyBlock(_fadeBlock, slot);
                }
            }
        }

        private Material GetFadeMaterial(Material original)
        {
            if (original == null || !original.HasProperty("_Surface")) return original;
            if (_fadeMaterials.TryGetValue(original, out Material material)) return material;
            material = new Material(original);
            material.SetFloat("_Surface", 1f);
            material.SetOverrideTag("RenderType", "Transparent");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            material.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.SetShaderPassEnabled("ShadowCaster", false);
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            _fadeMaterials.Add(original, material);
            return material;
        }

        private void ClearTemporaryRoads()
        {
            foreach (RoadVisual road in _temporaryRoads)
            {
                road.Root.gameObject.SetActive(false);
                if (Application.IsPlaying(gameObject)) Destroy(road.Root.gameObject);
                else DestroyImmediate(road.Root.gameObject);
            }
            _temporaryRoads.Clear();
        }

        private void OnDestroy()
        {
            foreach (Material material in _fadeMaterials.Values)
                if (Application.IsPlaying(gameObject)) Destroy(material);
                else DestroyImmediate(material);
        }

        private sealed class RoadVisual
        {
            public readonly Transform Root;
            public readonly Renderer[] Renderers;
            public readonly Material[][] Materials;
            public float Opacity = 1f;

            public RoadVisual(Transform root)
            {
                Root = root;
                Renderers = root.GetComponentsInChildren<Renderer>(true);
                Materials = new Material[Renderers.Length][];
                for (int i = 0; i < Renderers.Length; i++) Materials[i] = Renderers[i].sharedMaterials;
            }
        }

private void Awake()
        {
            RebuildVehicle();
        }

        [ContextMenu("Rebuild Falling Vehicle Preview")]
        public void RebuildVehicle()
        {
            if (_generatedRoot != null)
            {
                _generatedRoot.gameObject.SetActive(false);
                if (Application.IsPlaying(gameObject)) Destroy(_generatedRoot.gameObject);
                else DestroyImmediate(_generatedRoot.gameObject);
                _generatedRoot = null;
            }
            if (_vehicles == null || _cellSize.x <= 0f || _cellSize.y <= 0f) return;

            // Visual randomness must not consume the gameplay random sequence.
            var random = new System.Random();
            GameObject selected = null;
            Quaternion rotation = Quaternion.identity;
            Bounds bounds = default;
            int validCount = 0;
            foreach (VehicleOption option in _vehicles)
            {
                if (option.Prefab == null) continue;
                Quaternion yaw = Quaternion.Euler(0f, option.Yaw, 0f);
                if (!TryGetBounds(option.Prefab.transform, yaw, out Bounds candidate) ||
                    candidate.size.x <= 0.0001f || candidate.size.z <= 0.0001f) continue;
                if (random.Next(++validCount) != 0) continue;
                selected = option.Prefab;
                rotation = yaw;
                bounds = candidate;
            }
            if (selected == null) return;

            float scale = Mathf.Min(_cellSize.x / bounds.size.x, _cellSize.y / bounds.size.z);
            Vector3 bottomCenter = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            GameObject vehicle = Instantiate(selected, transform, false);
            vehicle.name = "Falling Vehicle - " + selected.name;
            _generatedRoot = vehicle.transform;
            _generatedRoot.SetLocalPositionAndRotation(_localPosition - bottomCenter * scale, rotation);
            _generatedRoot.localScale = Vector3.one * scale;

            // The model is decorative; the board owns movement and collision.
            foreach (Collider collider in vehicle.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (Rigidbody body in vehicle.GetComponentsInChildren<Rigidbody>(true))
            {
                body.isKinematic = true;
                body.detectCollisions = false;
            }
        }

        private static bool TryGetBounds(Transform root, Quaternion rotation, out Bounds bounds)
        {
            bounds = default;
            bool found = false;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                Bounds local = renderer.localBounds;
                Matrix4x4 matrix = Matrix4x4.Rotate(rotation) * root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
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
