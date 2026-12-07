using Gameplay;
using UnityEngine;

namespace UI
{
    /// <summary>Offer presentation and an injected guarded Buy callback. Never validates receipts or grants rewards.</summary>
    public sealed class StoreOfferCard : MonoBehaviour
    {
        [Header("Offer presentation")]
        [SerializeField] private UnityEngine.UI.Button offerButton;
        [SerializeField] private TMPro.TMP_Text offerTitle;
        [SerializeField] private TMPro.TMP_Text rewardDescription;
        [SerializeField] private TMPro.TMP_Text availabilityLabel;

        private StoreOfferDefinition offer;
        private bool? displayedOwned;
        private bool priceDisplayRequested;
        private string localizedPrice;
        private bool checkoutAvailable;
        private UnityEngine.Events.UnityAction buyAction;

        public void Bind(StoreOfferDefinition definition, bool noAdsOwned, string formattedRewards = null,
            UnityEngine.Events.UnityAction onBuy = null)
        {
            if (offerButton != null && buyAction != null) offerButton.onClick.RemoveListener(buyAction);
            buyAction = onBuy;
            if (offerButton != null && buyAction != null) offerButton.onClick.AddListener(buyAction);
            offer = definition;
            if (offerTitle != null) offerTitle.text = offer == null ? string.Empty : offer.displayName;
            if (rewardDescription != null) rewardDescription.text = offer == null ? string.Empty : formattedRewards ?? offer.description;
            priceDisplayRequested = false;
            localizedPrice = null;
            checkoutAvailable = false;
            displayedOwned = null;
            RefreshOwnership(noAdsOwned);
        }

        public void RefreshOwnership(bool noAdsOwned)
        {
            bool owned = offer != null && offer.noAdsOffer && noAdsOwned;
            displayedOwned = owned;
            RefreshPresentation();
        }

        /// <summary>The owning Store supplies native readiness; authored display data never enables payment.</summary>
        public void RefreshCheckout(bool noAdsOwned, bool canBuy)
        {
            checkoutAvailable = canBuy && buyAction != null && offer != null && offer.CheckoutEnabled;
            RefreshOwnership(noAdsOwned);
        }

        public void SetLocalizedPrice(string nativePrice)
        {
            if (offer == null || offer.coinOnlyOffer) return;
            string price = string.IsNullOrWhiteSpace(nativePrice) ? null : nativePrice;
            if (priceDisplayRequested && localizedPrice == price) return;
            priceDisplayRequested = true;
            localizedPrice = price;
            RefreshPresentation();
        }

        private void RefreshPresentation()
        {
            bool owned = displayedOwned == true;
            bool enabled = checkoutAvailable && !owned;
            if (offerButton != null) offerButton.interactable = enabled;
            if (availabilityLabel == null) return;
            string text = offer == null ? "Offer unavailable" : owned ? "Owned" :
                enabled ? localizedPrice ?? "BUY" : offer.noAdsOffer ? "Checkout unavailable" :
                priceDisplayRequested ? localizedPrice ?? "N/A" : "Locked";
            if (availabilityLabel.text != text) availabilityLabel.text = text;
        }

        private void OnDestroy()
        {
            if (offerButton != null && buyAction != null) offerButton.onClick.RemoveListener(buyAction);
        }
}
}
