using UnityEngine;

namespace UI
{
    /// <summary>
    /// Visual-only reward flight. Never reads, writes, counts up or grants wallet values;
    /// the coin chip already shows the validated server balance.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PurchaseRewardFlight : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Full-screen, non-raycasting layer the coins animate in.")]
        [SerializeField] private RectTransform flightLayer;
        [Tooltip("Coin chip icon to fly toward (scene reference).")]
        [SerializeField] private RectTransform target;
        [SerializeField] private Sprite coinSprite;

        [Header("Motion")]
        [SerializeField, Range(1, 16)] private int coinCount = 8;
        [SerializeField, Min(4f)] private float coinSize = 18f;
        [SerializeField, Min(0f)] private float startDelay = 0.3f;
        [SerializeField, Min(0f)] private float stagger = 0.05f;
        [SerializeField, Min(0.1f)] private float flightDuration = 0.6f;
        [SerializeField, Min(0f)] private float arcHeight = 60f;
        [SerializeField, Min(0f)] private float spread = 36f;

        private UnityEngine.UI.Image[] coins;
        private Vector2[] origins;
        private Vector2 destination;
        private float elapsed;
        private bool playing;

        public bool IsPlaying => playing;
        public int ActiveCoinCount
        {
            get
            {
                int count = 0;
                if (coins != null) foreach (var coin in coins) if (coin != null && coin.gameObject.activeSelf) count++;
                return count;
            }
        }
        public float TotalDuration => startDelay + stagger * Mathf.Max(0, coinCount - 1) + flightDuration;

        private void EnsurePool()
        {
            if (coins != null || flightLayer == null) return;
            coins = new UnityEngine.UI.Image[coinCount];
            origins = new Vector2[coinCount];
            for (int i = 0; i < coinCount; i++)
            {
                var host = new GameObject("FlyingCoin" + i, typeof(RectTransform), typeof(UnityEngine.UI.Image));
                host.transform.SetParent(flightLayer, false);
                var rect = (RectTransform)host.transform;
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = new Vector2(coinSize, coinSize);
                var image = host.GetComponent<UnityEngine.UI.Image>();
                image.pixelsPerUnitMultiplier = 8f;
                image.sprite = coinSprite;
                image.preserveAspect = true;
                image.raycastTarget = false;
                host.SetActive(false);
                coins[i] = image;
            }
        }

        /// <summary>Starts once per call. Returns false (and shows nothing) when the target is unavailable.</summary>
        public bool Play(RectTransform source)
        {
            Stop();
            if (flightLayer == null || source == null || coinSprite == null || !TryLocal(target, out destination) ||
                !TryLocal(source, out var start) || !TargetOnScreen()) return false;
            EnsurePool();
            for (int i = 0; i < coins.Length; i++)
            {
                float angle = i * Mathf.PI * 2f / coins.Length;
                origins[i] = start + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * spread * 0.5f;
            }
            elapsed = 0f;
            playing = true;
            Evaluate();
            return true;
        }

        public void Stop()
        {
            playing = false;
            if (coins == null) return;
            foreach (var coin in coins) if (coin != null) coin.gameObject.SetActive(false);
        }

        private void OnDisable() => Stop();

        private void Update()
        {
            if (playing) Advance(Time.unscaledDeltaTime);
        }

        public void Advance(float delta)
        {
            if (!playing) return;
            if (target == null || !target.gameObject.activeInHierarchy) { Stop(); return; }
            elapsed += Mathf.Max(0f, delta);
            if (elapsed >= TotalDuration) { Stop(); return; }
            Evaluate();
        }

        private void Evaluate()
        {
            for (int i = 0; i < coins.Length; i++)
            {
                float t = (elapsed - startDelay - i * stagger) / flightDuration;
                bool visible = t > 0f && t < 1f;
                if (coins[i].gameObject.activeSelf != visible) coins[i].gameObject.SetActive(visible);
                if (!visible) continue;
                float eased = 1f - (1f - t) * (1f - t);
                var position = Vector2.Lerp(origins[i], destination, eased);
                position.y += Mathf.Sin(t * Mathf.PI) * arcHeight;
                var rect = coins[i].rectTransform;
                rect.anchoredPosition = position;
                rect.localScale = Vector3.one * Mathf.Lerp(1.15f, 0.7f, eased);
            }
        }

        private bool TryLocal(RectTransform rect, out Vector2 local)
        {
            local = default;
            if (rect == null || !rect.gameObject.activeInHierarchy) return false;
            var canvas = rect.GetComponentInParent<Canvas>();
            Camera camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
            var layerCanvas = flightLayer.GetComponentInParent<Canvas>();
            Camera layerCamera = layerCanvas == null || layerCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : layerCanvas.worldCamera;
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(flightLayer, screen, layerCamera, out local);
        }

        private bool TargetOnScreen()
        {
            var rect = flightLayer.rect;
            return rect.width > 0f && rect.height > 0f && rect.Contains(destination);
        }
    }
}
