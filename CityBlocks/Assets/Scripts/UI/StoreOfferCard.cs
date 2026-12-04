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

        public void Bind(StoreOfferDefinition definition, bool noAdsOwned, string formattedRewards = null)
        {
            offer = definition;
            if (offerTitle != null) offerTitle.text = offer == null ? string.Empty : offer.displayName;
            if (rewardDescription != null) rewardDescription.text = offer == null ? string.Empty : formattedRewards ?? offer.description;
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
                    offer.noAdsOffer ? "Checkout unavailable" : "Locked";
        }
    }
}
