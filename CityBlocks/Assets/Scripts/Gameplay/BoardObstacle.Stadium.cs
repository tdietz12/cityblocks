using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    public enum StadiumTargetPattern { Row, Column, Neighbors }

    public partial class BoardObstacle
    {
        [Header("Stadium Visuals")]
        [Tooltip("Only the selected footprint is cleared. The badge displays this choice.")]
        [SerializeField] private StadiumTargetPattern _stadiumTargetPattern;
        [SerializeField] private Sprite _stadiumDotSprite;
        public StadiumTargetPattern TargetPattern => _stadiumTargetPattern;

        public static bool StadiumTargetsOffset(StadiumTargetPattern pattern, int x, int y) => (x != 0 || y != 0) &&
            (pattern == StadiumTargetPattern.Row ? y == 0 : pattern == StadiumTargetPattern.Column ? x == 0 :
             pattern == StadiumTargetPattern.Neighbors && Mathf.Abs(x) <= 1 && Mathf.Abs(y) <= 1);

        private Vector3 _stadiumSlideStart;
        private float _stadiumSlideDuration;
        private float _stadiumSlideElapsed;
        private RectTransform _stadiumPatternBadge;

        internal void MoveStadiumTo(int row, Vector3 position, TowerController tower)
        {
            _stadiumSlideStart = transform.position;
            _stadiumSlideElapsed = 0f;
            _stadiumSlideDuration = TowerController.SlideDurationFor(tower, Vector3.Distance(transform.position, position));
            MoveTo(row, position);
            if (_stadiumSlideDuration <= 0f) transform.position = position;
        }

        private void AdvanceStadiumSlide(float deltaTime)
        {
            _stadiumSlideElapsed += deltaTime;
            float t = _stadiumSlideDuration <= 0f ? 1f : Mathf.Clamp01(_stadiumSlideElapsed / _stadiumSlideDuration);
            transform.position = Vector3.LerpUnclamped(_stadiumSlideStart, target, TowerController.SlideEase(t));
        }

        [SerializeField] private Sprite _stadiumBadgeBackgroundSprite;
        [SerializeField] private Material _stadiumBadgeOverlayMaterial;

        internal void PlayStadiumStrike(Transform piece)
        {
            if (!Application.isPlaying || _stadiumBadgeOverlayMaterial == null) return;
            const float hitHeight = 0.2f;
            Vector3 origin = _stadiumPatternBadge != null
                ? _stadiumPatternBadge.position
                : transform.TransformPoint(Vector3.up * hitHeight);
            Vector3 destination = piece.TransformPoint(Vector3.up * hitHeight);
            StadiumPulseEffect.Spawn(origin, destination, Mathf.Abs(transform.lossyScale.x), _stadiumBadgeOverlayMaterial);
        }

        private void CreateStadiumPatternBadge(float height)
{
            if (_stadiumPatternBadge != null) return;
            var badge = new GameObject("StadiumPatternBadge", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.Image));
            _stadiumPatternBadge = (RectTransform)badge.transform;
            _stadiumPatternBadge.SetParent(_stadiumArt.transform, false);
            float artScale = _stadiumArt.transform.localScale.x;
            _stadiumPatternBadge.localPosition = _stadiumArt.transform.InverseTransformPoint(transform.TransformPoint(new Vector3(0f, height + 0.11f, 0f)));
            _stadiumPatternBadge.localRotation = Quaternion.Euler(60f, 0f, 0f);
            // The Breakable outer panel alone is scaled to 75%; its inset and bars are unscaled.
            const float canvasUnitsPerBoardUnit = 100f;
            const float breakableFrameScale = 0.75f;
            _stadiumPatternBadge.localScale = Vector3.one / (canvasUnitsPerBoardUnit * artScale);
            _stadiumPatternBadge.sizeDelta = Vector2.one * (33.5f * breakableFrameScale);
            Canvas canvas = badge.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 1;

            var punchYellow = new Color32(255, 209, 56, 255); // Breakable durability markers.
            StyleImage(badge.GetComponent<UnityEngine.UI.Image>(), punchYellow, _stadiumBadgeBackgroundSprite, sliced: true);
            StyleImage(AddImage("ColorPanel", Vector2.zero, Vector2.one * 22.4f), punchYellow, _stadiumBadgeBackgroundSprite, sliced: true);

            var ink = new Color32(15, 21, 28, 255);
            const float dotDiameter = 5.5f;
            for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    bool showDot = TargetPattern switch
                    {
                        StadiumTargetPattern.Row => y == 0,
                        StadiumTargetPattern.Column => x == 0,
                        StadiumTargetPattern.Neighbors => x != 0 || y != 0,
                        _ => false
                    };
                    if (showDot)
                        StyleImage(AddImage("PatternDot", new Vector2(x, y) * 7f, Vector2.one * dotDiameter), ink, _stadiumDotSprite);
                }

            UnityEngine.UI.Image AddImage(string name, Vector2 position, Vector2 size)
            {
                var mark = new GameObject(name, typeof(RectTransform), typeof(UnityEngine.UI.Image));
                var image = mark.GetComponent<UnityEngine.UI.Image>();
                var rect = image.rectTransform;
                rect.SetParent(_stadiumPatternBadge, false);
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = size;
                rect.anchoredPosition = position;
                return image;
            }

            void StyleImage(UnityEngine.UI.Image image, Color color, Sprite sprite, bool sliced = false)
            {
                image.sprite = sprite;
                if (sliced)
                    image.type = UnityEngine.UI.Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = 8f;
                image.material = _stadiumBadgeOverlayMaterial;
                image.raycastTarget = false;
                image.color = color;
            }
        }

        [Tooltip("Art-only prefabs. Empty entries are ignored. One model is kept from queue preview through placement.")]
        [SerializeField] private GameObject[] _stadiumPrefabs;
        [SerializeField] private GameObject _stadiumFallback;
        [SerializeField, Min(0.01f)] private float _stadiumFootprint = 0.9f;
        private GameObject _stadiumArt;
        private BoxCollider _stadiumHitbox;

        private void OnEnable() { if (_stadiumHitbox != null) _stadiumHitbox.enabled = true; }
        private void OnDisable() { if (_stadiumHitbox != null) _stadiumHitbox.enabled = false; }

        internal bool IsStadiumHit(Collider collider, int column, int row) =>
            Type == BoardObstacleType.Stadium && isActiveAndEnabled && collider == _stadiumHitbox && Column == column && Row == row;

        private void CreateStadiumArt()
        {
            if (_stadiumHitbox == null)
            {
                _stadiumHitbox = gameObject.AddComponent<BoxCollider>();
                _stadiumHitbox.size = new Vector3(0.82f, 0.4f, 0.82f);
                _stadiumHitbox.center = new Vector3(0f, 0.2f, 0f);
                _stadiumHitbox.enabled = isActiveAndEnabled;
            }
            if (_stadiumArt != null) return;
            var choices = new List<GameObject>();
            if (_stadiumPrefabs != null)
                foreach (GameObject prefab in _stadiumPrefabs)
                    if (IsStadiumArt(prefab)) choices.Add(prefab);
            GameObject selected = choices.Count > 0
                ? choices[new System.Random(Guid.NewGuid().GetHashCode()).Next(choices.Count)]
                : _stadiumFallback;
            if (!IsStadiumArt(selected)) return;

            _stadiumArt = new GameObject("StadiumArt");
            _stadiumArt.SetActive(false);
            Transform anchor = _stadiumArt.transform;
            anchor.SetParent(transform, false);
            GameObject visual = Instantiate(selected, anchor, false);
            visual.transform.localPosition = Vector3.zero;
            foreach (Collider collider in visual.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (Collider2D collider in visual.GetComponentsInChildren<Collider2D>(true)) collider.enabled = false;

            // Fit in local board units even when spawned under a scaled preview or grid piece.
            Bounds bounds = default;
            bool hasBounds = false;
            foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
            {
                Matrix4x4 toAnchor = anchor.worldToLocalMatrix * renderer.localToWorldMatrix;
                Bounds local = renderer.localBounds;
                for (int x = -1; x <= 1; x += 2)
                    for (int y = -1; y <= 1; y += 2)
                        for (int z = -1; z <= 1; z += 2)
                        {
                            Vector3 point = toAnchor.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, new Vector3(x, y, z)));
                            if (hasBounds) bounds.Encapsulate(point);
                            else { bounds = new Bounds(point, Vector3.zero); hasBounds = true; }
                        }
            }
            float width = Mathf.Max(bounds.size.x, bounds.size.z);
            if (width > Mathf.Epsilon)
            {
                float scale = _stadiumFootprint / width;
                anchor.localScale = Vector3.one * scale;
                anchor.localPosition = -new Vector3(bounds.center.x, bounds.min.y, bounds.center.z) * scale;
            }
            CreateStadiumPatternBadge(bounds.size.y * anchor.localScale.y);
            _stadiumArt.SetActive(true);
        }

        private static bool IsStadiumArt(GameObject prefab) => prefab != null &&
            prefab.GetComponentInChildren<Renderer>(true) != null &&
            prefab.GetComponentInChildren<MonoBehaviour>(true) == null &&
            prefab.GetComponentInChildren<Rigidbody>(true) == null &&
            prefab.GetComponentInChildren<Rigidbody2D>(true) == null;
    }
}
