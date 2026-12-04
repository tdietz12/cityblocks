using Gameplay;
using UnityEngine;

namespace UI
{
    /// <summary>Presentation only. Does not query services, purchase, restore or grant ownership.</summary>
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

        public void Bind(StoreOfferDefinition definition, bool noAdsOwned, string formattedRewards = null)
        {
            offer = definition;
            if (offerTitle != null) offerTitle.text = offer == null ? string.Empty : offer.displayName;
            if (rewardDescription != null) rewardDescription.text = offer == null ? string.Empty : formattedRewards ?? offer.description;
            priceDisplayRequested = false;
            localizedPrice = null;
            displayedOwned = null;
            RefreshOwnership(noAdsOwned);
        }

        public void RefreshOwnership(bool noAdsOwned)
        {
            // This slice cannot enable checkout, even if future catalog gates change.
            if (offerButton != null) offerButton.interactable = false;
            bool owned = offer != null && offer.noAdsOffer && noAdsOwned;
            if (displayedOwned == owned) return;
            displayedOwned = owned;
            if (availabilityLabel != null)
                // Bundle badges keep their current narrow shape, so use a short, explicit disabled state.
                availabilityLabel.text = offer == null ? "Offer unavailable" : owned ? "Owned" :
                    offer.noAdsOffer ? "Checkout unavailable" : priceDisplayRequested ? localizedPrice ?? "N/A" : "Locked";
        }

        public void SetLocalizedPrice(string nativePrice)
        {
            if (offer == null || offer.noAdsOffer || offer.coinOnlyOffer) return;
            if (offerButton != null) offerButton.interactable = false;
            string price = string.IsNullOrWhiteSpace(nativePrice) ? null : nativePrice;
            if (priceDisplayRequested && localizedPrice == price) return;
            priceDisplayRequested = true;
            localizedPrice = price;
            if (availabilityLabel != null) availabilityLabel.text = localizedPrice ?? "N/A";
        }
    }
}
