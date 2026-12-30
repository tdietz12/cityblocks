using System;
using System.Globalization;
using Gameplay;
using UnityEngine;

namespace UI
{
    /// <summary>Store presentation and guarded Buy routing. Native provider and fulfillment gates control availability.</summary>
    public class StoreScreen : MonoBehaviour
    {
        [Header("Approved catalog, in display order")]
        [SerializeField] private StoreOfferDefinition[] offers = Array.Empty<StoreOfferDefinition>();
        [SerializeField] private UnityEngine.UI.Button[] offerButtons = Array.Empty<UnityEngine.UI.Button>();
        [SerializeField] private TMPro.TMP_Text[] offerTitles = Array.Empty<TMPro.TMP_Text>();
        [SerializeField] private TMPro.TMP_Text[] offerPrices = Array.Empty<TMPro.TMP_Text>();
        [SerializeField] private StoreOfferCard[] offerCards = Array.Empty<StoreOfferCard>();
        [SerializeField] private GameObject dailySpecialWindow;
        [SerializeField] private GameObject noAdsWindow;
        [SerializeField] private UnityEngine.UI.Button closeStoreButton;
        [SerializeField] private TMPro.TMP_Text dailySpecialTitle;
        [SerializeField] private TMPro.TMP_Text dailySpecialDescription;

        [Header("Main Menu welcome promotion (optional)")]
        [SerializeField] private WelcomeRewardUI welcomePromotion;
        [SerializeField] private UnityEngine.UI.ScrollRect welcomeScroll;
        [SerializeField] private TMPro.TMP_Text welcomeCountdown;
        private int welcomeIndex = -1;
        private int displayedWelcomeSeconds = -1;

        private TMPro.TMP_Text[] offerLabels;
        private UnityEngine.Events.UnityAction[] buyActions;
        private Action returnToContinue;
        private string continueCheckoutProduct;
        private long previousFeedbackSequence;
        private long? continueCheckoutAttempt;
        private static GameObject visiblePanel;
        public static bool IsVisible => visiblePanel != null && visiblePanel.activeInHierarchy;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetVisibility() => visiblePanel = null;

        private void Awake()
        {
            offerLabels = new TMPro.TMP_Text[offerButtons.Length];
            buyActions = new UnityEngine.Events.UnityAction[offerButtons.Length];
            for (int i = 0; i < offerButtons.Length; i++)
            {
                if (offerButtons[i] == null || HasCard(i)) continue;
                int index = i;
                offerLabels[i] = offerButtons[i].GetComponentInChildren<TMPro.TMP_Text>();
                buyActions[i] = () => BuyOffer(index);
                offerButtons[i].onClick.AddListener(buyActions[i]);
            }
            if (closeStoreButton != null)
            {
                closeStoreButton.onClick.AddListener(CloseDailySpecial);
                var closeLabel = closeStoreButton.GetComponentInChildren<TMPro.TMP_Text>();
                if (closeLabel != null) closeLabel.text = "CLOSE";
            }
            if (welcomePromotion != null && welcomeScroll != null && welcomeCountdown != null)
            {
                welcomeIndex = Array.FindIndex(offers, offer => offer != null && offer.starterOffer);
                if (welcomeIndex >= 0 && HasCard(welcomeIndex))
                    offerCards[welcomeIndex].transform.SetAsFirstSibling();
                else welcomeIndex = -1;
            }
            RefreshCatalog();
            RefreshWelcomePromotion();
            if (dailySpecialWindow != null) dailySpecialWindow.SetActive(false);
            if (noAdsWindow != null && noAdsWindow != dailySpecialWindow) noAdsWindow.SetActive(false);
        }

        private void OnEnable()
        {
            visiblePanel = dailySpecialWindow;
            CloudServices.PlayerWallet.Changed += RefreshCardOwnership;
            LevelProgressStore.Saved += RefreshCardOwnership;
            UnityIapProvider.StorePricesChanged += RefreshPriceLabels;
            UnityIapProvider.PurchaseFeedbackChanged += OnPurchaseFeedbackChanged;
            RefreshCardOwnership();
            RefreshPriceLabels();
        }

        private void OnDisable()
        {
            if (visiblePanel == dailySpecialWindow) visiblePanel = null;
            CloudServices.PlayerWallet.Changed -= RefreshCardOwnership;
            LevelProgressStore.Saved -= RefreshCardOwnership;
            UnityIapProvider.StorePricesChanged -= RefreshPriceLabels;
            UnityIapProvider.PurchaseFeedbackChanged -= OnPurchaseFeedbackChanged;
        }

        private void Update()
        {
            if (returnToContinue != null && !IsShowing)
            {
                var onClosed = returnToContinue;
                returnToContinue = null;
                onClosed();
            }
            RefreshWelcomePromotion();
            RefreshButtons();
            if (dailySpecialWindow != null && dailySpecialWindow.activeInHierarchy) RefreshPriceLabels();
        }

        private bool WelcomeAvailable => welcomeIndex >= 0 && welcomePromotion != null && welcomePromotion.OfferSecondsRemaining > 0;

        internal static string FormatWelcomeCountdown(int seconds) => FormattableString.Invariant(
            $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}");

        private void RefreshWelcomePromotion() => UpdateWelcomeRow(
            welcomePromotion != null ? welcomePromotion.OfferSecondsRemaining : 0);

        private void UpdateWelcomeRow(double remaining)
        {
            if (welcomeIndex < 0) return;
            var row = offerCards[welcomeIndex].gameObject;
            bool active = remaining > 0;
            bool changed = row.activeSelf != active;
            if (changed) row.SetActive(active);
            if (!active)
            {
                displayedWelcomeSeconds = -1;
                return;
            }
            if (welcomeIndex < offerTitles.Length && offerTitles[welcomeIndex] != null &&
                offerTitles[welcomeIndex].text != "Welcome Pack") offerTitles[welcomeIndex].text = "Welcome Pack";
            int seconds = (int)Math.Ceiling(remaining);
            if (seconds != displayedWelcomeSeconds)
            {
                displayedWelcomeSeconds = seconds;
                welcomeCountdown.text = "LIMITED TIME OFFER\n<size=20>" + FormatWelcomeCountdown(seconds) + "</size>";
            }
            if (changed && IsStoreOpen()) ScrollWelcomeToTop();
        }

        private void ScrollWelcomeToTop()
        {
            welcomeScroll.StopMovement();
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(welcomeScroll.content);
            welcomeScroll.verticalNormalizedPosition = 1f;
        }

        private void OnPurchaseFeedbackChanged(PurchaseFeedback feedback)
        {
            if (returnToContinue == null || continueCheckoutProduct == null || !IsStoreOpen() ||
                feedback == null || feedback.IsRestore || feedback.ProductId != continueCheckoutProduct ||
                feedback.Sequence <= previousFeedbackSequence ||
                !ReferenceEquals(UnityIapProvider.Instance?.CurrentPurchaseFeedback, feedback)) return;

            if (feedback.State == PurchaseFeedbackState.Pending)
                continueCheckoutAttempt = feedback.Attempt;
            else if (feedback.State == PurchaseFeedbackState.Success && continueCheckoutAttempt == feedback.Attempt)
                CloseDailySpecial();
        }

        private void RefreshPriceLabels()
        {
            var provider = UnityIapProvider.Instance;
            for (int i = 0; i < offers.Length; i++)
                if (HasCard(i)) offerCards[i].SetLocalizedPrice(provider == null || offers[i] == null ? null : provider.LocalizedStorePrice(offers[i].productId));
}

        private bool HasCard(int index)=> index < offerCards.Length && offerCards[index] != null;

        private void RefreshCardOwnership()
        {
            if (dailySpecialWindow == null || !dailySpecialWindow.activeInHierarchy) return;
            bool owned = false;
            bool ownershipRead = false;
            for (int i = 0; i < offerCards.Length; i++)
            {
                if (offerCards[i] == null) continue;
                if (!ownershipRead) { owned = PowerUpStore.AdsRemoved; ownershipRead = true; }
                offerCards[i].RefreshOwnership(owned);
            }
        }

        private void OnDestroy()
        {
            if (closeStoreButton != null) closeStoreButton.onClick.RemoveListener(CloseDailySpecial);
            if (buyActions == null) return;
            for (int i = 0; i < offerButtons.Length; i++)
                if (offerButtons[i] != null && buyActions[i] != null) offerButtons[i].onClick.RemoveListener(buyActions[i]);
        }

        private bool CanBuy(StoreOfferDefinition offer) => IsStoreOpen() && offer != null &&
            (welcomeIndex < 0 || !offer.starterOffer || WelcomeAvailable) &&
            UnityIapProvider.Instance != null && UnityIapProvider.Instance.CanPurchase(offer);

        private void RefreshButtons()
        {
            bool noAdsOwned = PowerUpStore.AdsRemoved;
            for (int i = 0; i < offerButtons.Length; i++)
            {
                bool canBuy = i < offers.Length && CanBuy(offers[i]);
                if (HasCard(i)) offerCards[i].RefreshCheckout(noAdsOwned, canBuy);
                else if (offerButtons[i] != null) offerButtons[i].interactable = canBuy;
            }
        }

        private void RefreshCatalog()
        {
            if (dailySpecialTitle != null) dailySpecialTitle.text = "STORE";
            if (dailySpecialDescription != null) dailySpecialDescription.text = string.Empty;
            bool noAdsOwned = false;
            bool ownershipRead = false;
            for (int i = 0; i < offers.Length; i++)
            {
                var offer = offers[i];
                if (HasCard(i))
                {
                    if (!ownershipRead) { noAdsOwned = PowerUpStore.AdsRemoved; ownershipRead = true; }
                    int index = i;
                    offerCards[i].Bind(offer, noAdsOwned, offer != null && !offer.noAdsOffer ? FormatOffer(offer) : null,
                        () => BuyOffer(index));
                    continue;
}
                if (i < offerTitles.Length && offerTitles[i] != null) offerTitles[i].text = offer == null ? string.Empty : offer.displayName;
                if (i < offerPrices.Length && offerPrices[i] != null) offerPrices[i].text = offer == null || offer.priceValue <= 0 ? string.Empty : "$" + offer.priceValue.ToString("0.00", CultureInfo.InvariantCulture);
            }
            if (offerLabels != null)
                for (int i = 0; i < offerLabels.Length; i++)
                    if (!HasCard(i) && offerLabels[i] != null) offerLabels[i].text = i < offers.Length ? FormatOffer(offers[i]) : "Offer unavailable";
            RefreshButtons();
            RefreshPriceLabels();
        }

        private static string FormatOffer(StoreOfferDefinition offer)
        {
            if (offer == null) return "Offer unavailable";
            string reward;
            if (offer.noAdsOffer) reward = "Removes interstitial ads permanently.\nRewarded-ad features remain available.";
            else if (offer.coinOnlyOffer) reward = offer.coinReward.ToString("N0", CultureInfo.InvariantCulture) + " coins";
            else
            {
                var uses = offer.includedUses ?? new PowerUpInventory();
                reward = offer.coinReward.ToString("N0", CultureInfo.InvariantCulture) + " coins\n" +
                    "Delete " + uses.deleteUses + " · Look Ahead " + uses.deleteRowUses + "\n" +
                    "Level Up " + uses.levelUpUses + " · Extra Turns " + uses.extraTurnsUses;
            }
            return "<size=12>" + reward + (offer.starterOffer ? "\nOne per account" : string.Empty) + "</size>";
        }

        // Preserve existing menu/button call sites while retiring the daily-special catalog entry.
        public void OpenDailySpecial() => OpenStore();
        public void OpenNoAdsOffer() => OpenStore();

        public bool IsShowing => dailySpecialWindow != null && dailySpecialWindow.activeInHierarchy;

        internal bool TryOpenForContinue(Action onClosed)
        {
            if (!isActiveAndEnabled || onClosed == null || returnToContinue != null) return false;
            OpenStore();
            if (!IsShowing || !IsStoreOpen()) return false;
            returnToContinue = onClosed;
            return true;
        }

        public bool CanOpenFromReward => isActiveAndEnabled && Gameplay.PowerUpStore.CanAccessStore &&
            dailySpecialWindow != null && offers.Length > 0;

        public bool TryOpenFromReward()
        {
            if (!CanOpenFromReward) return false;
            OpenStore();
            return IsStoreOpen();
        }

        private bool IsStoreOpen()
        {
            if (dailySpecialWindow == null || !dailySpecialWindow.activeSelf) return false;
            var animator = dailySpecialWindow.GetComponent<UIPanelAnimator>();
            return animator == null || !animator.IsClosing;
        }

        private void OpenStore()
        {
            // Already open: legacy entry points (OpenDailySpecial/OpenNoAdsOffer) must not re-send store_open/view events.
            if (offers.Length == 0 || dailySpecialWindow == null || IsStoreOpen()) return;
            if (welcomeIndex >= 0) welcomePromotion.RefreshOfferOnStoreEntry();
            RefreshCatalog();
            RefreshWelcomePromotion();
            LevelAnalytics.StoreOpened("store", CurrentLevelName());
            LevelAnalytics.ItemListViewed("store");
            for (int i = 0; i < offers.Length; i++)
                if (offers[i] != null && (i != welcomeIndex || WelcomeAvailable)) LevelAnalytics.ItemViewed(offers[i].productId, "store");
            UIPanelAnimator.SetAnimatedActive(dailySpecialWindow, true);
            if (WelcomeAvailable) ScrollWelcomeToTop();
            var provider = UnityIapProvider.Instance;
            if (provider != null) _ = provider.FetchStorePricesAsync(offers);
        }

        public void ToggleStore()
        {
            if (dailySpecialWindow == null) return;
            if (IsStoreOpen()) CloseDailySpecial();
            else OpenStore();
        }

        public void CloseDailySpecial()
        {
            continueCheckoutProduct = null;
            continueCheckoutAttempt = null;
            UIPanelAnimator.SetAnimatedActive(dailySpecialWindow, false);
            if (noAdsWindow != null && noAdsWindow != dailySpecialWindow) UIPanelAnimator.SetAnimatedActive(noAdsWindow, false);
        }

        public void CloseNoAdsOffer() => CloseDailySpecial();

        private void BuyOffer(int index)
        {
            if (index < 0 || index >= offers.Length || !CanBuy(offers[index])) return;
            var offer = offers[index];
            if (returnToContinue != null)
            {
                continueCheckoutProduct = offer.productId;
                previousFeedbackSequence = UnityIapProvider.Instance.CurrentPurchaseFeedback?.Sequence ?? 0;
                continueCheckoutAttempt = null;
            }
            LevelAnalytics.CheckoutStarted(offer.productId, offer.priceValue, offer.currencyCode);
            PowerUpStore.RequestPurchase(offer.productId);
        }

        private static string CurrentLevelName()
        {
            var session = LevelFlow.ActiveSession;
            return session == null ? string.Empty : "Level " + session.CampaignPosition;
        }
    }
}
