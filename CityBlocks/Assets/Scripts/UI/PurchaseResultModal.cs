using UnityEngine;

namespace UI
{
    /// <summary>Close-only purchase presentation. Never purchases, validates, grants, restores or retries.</summary>
    public sealed class PurchaseResultModal : MonoBehaviour
    {
        [Header("Presentation")]
        [SerializeField] private GameObject panel;
        [SerializeField] private RectTransform safeArea;
        [SerializeField] private TMPro.TMP_Text titleLabel;
        [SerializeField] private TMPro.TMP_Text offerLabel;
        [SerializeField] private TMPro.TMP_Text messageLabel;
        [SerializeField] private TMPro.TMP_Text rewardLabel;
        [SerializeField] private TMPro.TMP_Text footerLabel;
        [SerializeField] private UnityEngine.UI.Button closeButton;
        [Tooltip("Visual-only coin flight; plays for confirmed Success results only.")]
        [SerializeField] private PurchaseRewardFlight rewardFlight;
        private long lastSequence;
        private Rect lastSafeArea;
        private Vector2Int lastScreenSize;
        private static GameObject visiblePanel;
        public static bool IsVisible => visiblePanel != null && visiblePanel.activeInHierarchy;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetVisibility() => visiblePanel = null;

        private void Awake()
        {
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (panel != null) panel.SetActive(false);
            ApplySafeArea();
        }

        private void OnEnable()
        {
            visiblePanel = panel;
            Gameplay.UnityIapProvider.PurchaseFeedbackChanged += OnFeedbackChanged;
            CloudServices.AccountService.SessionChanged += OnAccountChanged;
            var feedback = Gameplay.UnityIapProvider.Instance == null ? null : Gameplay.UnityIapProvider.Instance.CurrentPurchaseFeedback;
            if (feedback != null && (feedback.State == Gameplay.PurchaseFeedbackState.Success ||
                feedback.State == Gameplay.PurchaseFeedbackState.Cancelled || feedback.State == Gameplay.PurchaseFeedbackState.Failed))
            {
                lastSequence = System.Math.Max(lastSequence, feedback.Sequence);
                if (panel != null) panel.SetActive(false);
                return;
            }
            OnFeedbackChanged(feedback);
        }

        private void OnDisable()
        {
            if (visiblePanel == panel) visiblePanel = null;
            Gameplay.UnityIapProvider.PurchaseFeedbackChanged -= OnFeedbackChanged;
            CloudServices.AccountService.SessionChanged -= OnAccountChanged;
            if (panel != null) panel.SetActive(false);
        }

        private void OnDestroy()
        {
            if (closeButton != null) closeButton.onClick.RemoveListener(Close);
        }

        private void OnAccountChanged(string owner)
        {
            if (rewardFlight != null) rewardFlight.Stop();
            if (panel != null) panel.SetActive(false);
        }

        private void OnFeedbackChanged(Gameplay.PurchaseFeedback feedback)
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (feedback == null || provider == null || !ReferenceEquals(provider.CurrentPurchaseFeedback, feedback))
            { if (panel != null) panel.SetActive(false); return; }
            if (feedback.Sequence <= lastSequence) return;
            lastSequence = feedback.Sequence;
            RenderFeedback(feedback);
        }

        private void RenderFeedback(Gameplay.PurchaseFeedback feedback)
        {
            if (feedback == null || panel == null) return;
            if (titleLabel != null) titleLabel.text = feedback.Title;
            if (offerLabel != null) offerLabel.text = feedback.OfferName;
            if (messageLabel != null) messageLabel.text = feedback.Message;
            if (rewardLabel != null)
            {
                rewardLabel.text = feedback.RewardSummary;
                rewardLabel.gameObject.SetActive(!string.IsNullOrEmpty(feedback.RewardSummary));
            }
            if (footerLabel != null) footerLabel.text = feedback.Footer;
            ApplySafeArea();
            UIPanelAnimator.SetAnimatedActive(panel, true);
            if (rewardFlight == null) return;
            if (feedback.State == Gameplay.PurchaseFeedbackState.Success && !feedback.IsRestore && !string.IsNullOrEmpty(feedback.RewardSummary) && rewardLabel != null)
                rewardFlight.Play(rewardLabel.rectTransform);
            else rewardFlight.Stop();
        }

        public void Close()
        {
            if (rewardFlight != null) rewardFlight.Stop();
            UIPanelAnimator.SetAnimatedActive(panel, false);
        }

        private void Update()
        {
            if (panel == null || !panel.activeSelf) return;
            if (lastSafeArea != Screen.safeArea || lastScreenSize.x != Screen.width || lastScreenSize.y != Screen.height) ApplySafeArea();
        }

        private void ApplySafeArea()
        {
            if (safeArea == null || Screen.width <= 0 || Screen.height <= 0) return;
            lastSafeArea = Screen.safeArea;
            lastScreenSize = new Vector2Int(Screen.width, Screen.height);
            safeArea.anchorMin = new Vector2(lastSafeArea.xMin / Screen.width, lastSafeArea.yMin / Screen.height);
            safeArea.anchorMax = new Vector2(lastSafeArea.xMax / Screen.width, lastSafeArea.yMax / Screen.height);
            safeArea.offsetMin = safeArea.offsetMax = Vector2.zero;
        }
    }
}
