using UnityEngine;

namespace Gameplay
{
    [CreateAssetMenu(menuName = "CityBlocks/Store Offer", fileName = "StoreOffer")]
    public class StoreOfferDefinition : ScriptableObject
    {
        public string productId;
        [Tooltip("Optional store-specific product IDs. Leave blank to use Product ID on both stores.")]
        public string appleProductId;
        public string googleProductId;
        [Header("Economy catalog (display data, not a local grant)")]
        public string economyPurchaseId;
        [Min(0)] public int coinReward;
        [Tooltip("Display-only coin pack. Existing Apple quantities/prices and old-client compatibility must be verified before enabling it.")]
        public bool coinOnlyOffer;
        [Tooltip("Starter requires server-side once-per-account eligibility before checkout can be enabled.")]
        public bool starterOffer;
        // Only ordinary iOS production supports checkout here. Provider readiness additionally checks the deployed server and native store.
        public bool CheckoutEnabled => CloudServices.ServerMutationPreparation.ProductionWritesEnabled &&
            CloudServices.ApplePurchaseRecovery.ProductionNativeSessionMatches(CloudServices.AccountService.PlayerId,
                CloudServices.AccountService.SessionRevision, CloudServices.CloudBootstrap.EnvironmentName) &&
            CloudServices.ApplePurchaseRecovery.ProductionRewards(this) != null;
public string displayName;
        [TextArea] public string description;
        [Min(0)] public int priceInPowerUpUses;
        public PowerUpInventory includedUses = new PowerUpInventory();
        public bool dailySpecial;
        public bool noAdsOffer;
        [Tooltip("No-ads entitlements are non-consumable. Bundles are consumable.")]
        public bool nonConsumable;
        [Min(0)] public int extraMovesOnPurchase;
        [Min(0)] public float priceValue;
        public string currencyCode = "USD";
    }
}
