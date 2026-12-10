using System.Collections.Generic;
using UnityEngine;

namespace UI
{
    [DisallowMultipleComponent]
    public sealed class WinCelebrationController : MonoBehaviour
    {
        [Header("Presentation References")]
        [SerializeField] private RectTransform _viewport;
        [SerializeField] private RectTransform _vfxContainer;
        [SerializeField] private RectTransform _card;
        [SerializeField] private Texture2D _ringTexture;
        [Header("Victory Burst")]
        [SerializeField, Min(.1f)] private float _duration = .65f;
        [SerializeField, Range(4, 12)] private int _smallRingsPerEdge = 10;
        [UnityEngine.Serialization.FormerlySerializedAs("_sideRingsPerSide")]
        [SerializeField, Range(0, 24)] private int _bottomRingDensity = 12;
        [SerializeField, Range(.02f, .15f)] private float _smallSizeFraction = .075f;
        [SerializeField, Range(0f, .9f)] private float _staggerFraction = 0f;
        private const float CenterBurstDelay = .2f;
        private const int BottomBurstDensityMultiplier = 2;
        private sealed class Ring
        {
            internal RectTransform rect;
            internal UnityEngine.UI.Image image;
            internal Vector2 start, end, curve;
            internal float size, endSize, delay, spin, startRotation, travelPower, fallDistance, duration;
        }
        private readonly List<Ring> _rings = new List<Ring>();
        private readonly System.Random _motionRandom = new System.Random();
        private Sprite _sprite;
        private UIPanelAnimator _panelAnimator;
        private bool _triggered;
        private float _age;
        public bool IsCelebrating { get; private set; }
        public int PoolCount => _rings.Count;
        public int ActiveRingCount
        {
            get
            {
                int count = 0;
                foreach (Ring ring in _rings) if (ring.rect != null && ring.rect.gameObject.activeSelf) count++;
                return count;
            }
        }
        private void Awake() { _panelAnimator = GetComponent<UIPanelAnimator>(); }
        private void OnEnable() { Trigger(); }
        private void OnDisable() { Clear(); }
        private void OnDestroy()
        {
            if (_sprite == null) return;
            if (Application.isPlaying) Destroy(_sprite);
            else DestroyImmediate(_sprite);
        }
        private void Update()
        {
            if (_panelAnimator != null && _panelAnimator.IsClosing) { Clear(); return; }
            Advance(Time.unscaledDeltaTime);
        }
        public void Trigger()
        {
            if (_triggered || _viewport == null || _vfxContainer == null || _ringTexture == null) return;
            if (_sprite == null)
                _sprite = Sprite.Create(_ringTexture, new Rect(0, 0, _ringTexture.width, _ringTexture.height), new Vector2(.5f, .5f), 100f);
            int modalCount = _smallRingsPerEdge * 8;
            int bottomCount = _bottomRingDensity * BottomBurstDensityMultiplier;
            int total = modalCount + bottomCount;
            while (_rings.Count < total)
            {
                var go = new GameObject("WinRing" + _rings.Count, typeof(RectTransform), typeof(UnityEngine.UI.Image));
                go.layer = _vfxContainer.gameObject.layer;
                go.transform.SetParent(_vfxContainer, false);
                var rect = go.GetComponent<RectTransform>();
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
                var image = go.GetComponent<UnityEngine.UI.Image>();
                image.sprite = _sprite;
                image.raycastTarget = false;
                image.preserveAspect = true;
                _rings.Add(new Ring { rect = rect, image = image });
            }
            Vector2 screen = _viewport.rect.size;
            Vector2 center = _card != null ? (Vector2)_vfxContainer.InverseTransformPoint(_card.TransformPoint(_card.rect.center)) : Vector2.zero;
            float shortest = Mathf.Min(screen.x, screen.y);
            for (int i = 0; i < _rings.Count; i++)
            {
                Ring ring = _rings[i];
                ring.rect.gameObject.SetActive(false);
                if (i >= total) { ring.duration = 0f; continue; }
                ring.size = shortest * _smallSizeFraction * Mathf.Lerp(.75f, 1.3f, (float)_motionRandom.NextDouble());
                ring.endSize = ring.size * Mathf.Lerp(1.05f, 1.2f, (float)_motionRandom.NextDouble());
                ring.delay = CenterBurstDelay + (i % 5) * _staggerFraction * _duration / 4f;
                ring.duration = Mathf.Max(.1f, _duration * (1f - _staggerFraction));
                ring.spin = (_motionRandom.Next(2) == 0 ? -1f : 1f) * Mathf.Lerp(90f, 230f, (float)_motionRandom.NextDouble());
                ring.startRotation = (float)_motionRandom.NextDouble() * 360f;
                ring.travelPower = Mathf.Lerp(1.8f, 4.6f, (float)_motionRandom.NextDouble());
                ring.fallDistance = shortest * Mathf.Lerp(.03f, .15f, (float)_motionRandom.NextDouble());
                if (i < modalCount)
                {
                    float angle = (i + (float)_motionRandom.NextDouble()) / modalCount * Mathf.PI * 2f;
                    Vector2 direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    float horizontal = (screen.x * .5f - Mathf.Sign(direction.x) * center.x) / Mathf.Max(.001f, Mathf.Abs(direction.x));
                    float vertical = (screen.y * .5f - Mathf.Sign(direction.y) * center.y) / Mathf.Max(.001f, Mathf.Abs(direction.y));
                    ring.start = center;
                    float distanceVariation = Mathf.Lerp(.55f, 1.15f, (float)_motionRandom.NextDouble());
                    ring.end = center + direction * (Mathf.Min(horizontal, vertical) + ring.size * 2f) * distanceVariation;
                }
                else
                {
                    int bottomIndex = i - modalCount;
                    ring.delay = 0f;
                    ring.duration = CenterBurstDelay + _duration;
                    ring.travelPower = Mathf.Lerp(3f, 5f, (float)_motionRandom.NextDouble());
                    ring.spin *= 2f;
                    float edgeFraction = (bottomIndex + (float)_motionRandom.NextDouble()) / Mathf.Max(1, bottomCount);
                    ring.start = new Vector2(Mathf.Lerp(-screen.x * .5f, screen.x * .5f, edgeFraction), -screen.y * .5f - ring.size);
                    ring.end = new Vector2(Mathf.Clamp(ring.start.x + shortest * Mathf.Lerp(-.3f, .3f, (float)_motionRandom.NextDouble()), -screen.x * .45f, screen.x * .45f),
                        Mathf.Lerp(-screen.y * .05f, screen.y * .5f, (float)_motionRandom.NextDouble()));
                }
                Vector2 flight = (ring.end - ring.start).normalized;
                float bend = shortest * Mathf.Lerp(-.08f, .08f, (float)_motionRandom.NextDouble());
                ring.curve = new Vector2(-flight.y, flight.x) * bend;
                ring.rect.anchoredPosition = ring.start;
                ring.rect.sizeDelta = Vector2.one * ring.size;
            }
            _triggered = true;
            IsCelebrating = true;
            _age = 0f;
            Advance(0f);
        }
        public void Advance(float delta)
        {
            if (!IsCelebrating) return;
            _age += Mathf.Max(0f, delta);
            if (_age >= CenterBurstDelay + _duration) { HideRings(); IsCelebrating = false; return; }
            float sharedFade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(CenterBurstDelay + _duration * .35f, CenterBurstDelay + _duration, _age));
            foreach (Ring ring in _rings)
            {
                float t = (_age - ring.delay) / Mathf.Max(.1f, ring.duration);
                bool visible = ring.duration > 0f && t >= 0f && t < 1f;
                ring.rect.gameObject.SetActive(visible);
                if (!visible) continue;
                t = Mathf.Clamp01(t);
                float ease = 1f - Mathf.Pow(1f - t, ring.travelPower);
                ring.rect.anchoredPosition = Vector2.LerpUnclamped(ring.start, ring.end, ease)
                    + ring.curve * (4f * t * (1f - t)) - Vector2.up * (ring.fallDistance * t * t);
                ring.rect.sizeDelta = Vector2.one * Mathf.Lerp(ring.size, ring.endSize, ease);
                ring.rect.localRotation = Quaternion.Euler(0, 0, ring.startRotation + ring.spin * (_age - ring.delay));
                float alpha = Mathf.Min(1f, t * 24f) * sharedFade;
                ring.image.color = new Color(1f, 1f, 1f, alpha * .95f);
            }
        }
        private void HideRings()
        {
            foreach (Ring ring in _rings) if (ring.rect != null) ring.rect.gameObject.SetActive(false);
        }
        public void Clear()
        {
            HideRings();
            IsCelebrating = false;
            _triggered = false;
            _age = 0f;
        }
    }
}
