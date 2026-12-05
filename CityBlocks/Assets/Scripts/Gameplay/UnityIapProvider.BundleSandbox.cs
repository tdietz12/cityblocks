using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Gameplay
{
    /// <summary>
    /// One-way development Sandbox mode for exactly ONE of Large or Mega per launch. Mirrors the device-verified
    /// Medium flow: exact catalog/reward checks, pending-order read-back before payment, one attempt, no retries.
    /// </summary>
    public sealed partial class UnityIapProvider
    {
        internal sealed class BundleSandboxSpec
        {
            public readonly string Label;
            public readonly string ProductId;
            public readonly string EconomyId;
            public readonly int Coins;
            public readonly int Uses;
            public BundleSandboxSpec(string label, string productId, string economyId, int coins, int uses)
            { Label = label; ProductId = productId; EconomyId = economyId; Coins = coins; Uses = uses; }
        }

        internal static readonly BundleSandboxSpec LargeSandboxSpec = new BundleSandboxSpec("Large", "cityblocks.bundle.large", "RMP_LARGE", 16000, 12);
        internal static readonly BundleSandboxSpec MegaSandboxSpec = new BundleSandboxSpec("Mega", "cityblocks.bundle.mega", "RMP_MEGA", 35000, 25);

        private BundleSandboxSpec bundleSandboxSpec;
        private bool bundleSandboxSelected;
        private bool bundleSandboxInvalidated;
        private bool bundleSandboxPurchaseAttempted;
        private bool bundleSandboxProductFetchIssued;
        private bool bundleSandboxRecoveryFetchIssued;
        private bool bundleSandboxRecoveryChecked;
        private string bundleSandboxOwner;
        private long bundleSandboxSession;
        private long bundleSandboxRevision;
        private string bundleSandboxMetadata = "Not fetched";

        internal bool BundleSandboxStarted => bundleSandboxSelected;
        internal string BundleSandboxLabel => bundleSandboxSpec?.Label ?? "";

        private bool BundleSandboxReady() => bundleSandboxSelected && bundleSandboxSpec != null && !bundleSandboxInvalidated &&
            PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
            NativeReady(bundleSandboxOwner, bundleSandboxSession, bundleSandboxRevision);

        private bool BundleSandboxCanSelect() => !bundleSandboxSelected && !mediumSandboxSelected && !smallSandboxSelected && !storePriceSelected &&
            !nativePreflight && !sandboxNoAds && !validatedRestoreSelected && !reconciliationSelected && !retainedInspectionSelected &&
            controller == null && offersById.Count == 0 && !purchaseBusy && !restoreBusy && !fetchBusy && !receiptRefreshBusy &&
            processing.Count == 0 && confirming.Count == 0;

        internal static bool BundleSandboxOfferMatches(BundleSandboxSpec spec, StoreOfferDefinition offer) => spec != null &&
            CloudServices.ApplePurchaseRecovery.SupportedOffer(offer) && offer.productId == spec.ProductId &&
            offer.appleProductId == spec.ProductId && offer.economyPurchaseId == spec.EconomyId &&
            offer.coinReward == spec.Coins && offer.includedUses != null && offer.includedUses.deleteUses == spec.Uses &&
            offer.includedUses.deleteRowUses == spec.Uses && offer.includedUses.levelUpUses == spec.Uses && offer.includedUses.extraTurnsUses == spec.Uses;

        internal static bool BundleSandboxGrantMatches(BundleSandboxSpec spec, string economyId, string product, List<CloudServices.ApplePurchaseRecovery.Reward> rewards) =>
            spec != null && economyId == spec.EconomyId && product == spec.ProductId && CloudServices.ApplePurchaseRecovery.RewardsMatch(
                new List<CloudServices.ApplePurchaseRecovery.Reward>
                {
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "COINS", amount = spec.Coins },
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "PU_DELETE", amount = spec.Uses },
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "PU_LOOKAHEAD", amount = spec.Uses },
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "PU_LEVELUP", amount = spec.Uses },
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "PU_EXTRATURNS", amount = spec.Uses }
                }, rewards);

        /// <summary>Used by presentation for either Large or Mega proofs; never a grant authority.</summary>
        private static bool AnyBundleSandboxGrantMatches(string economyId, string product, List<CloudServices.ApplePurchaseRecovery.Reward> rewards) =>
            BundleSandboxGrantMatches(LargeSandboxSpec, economyId, product, rewards) || BundleSandboxGrantMatches(MegaSandboxSpec, economyId, product, rewards);

        internal static bool BundleSandboxProductMatches(BundleSandboxSpec spec, UnityEngine.Purchasing.Product product) => spec != null &&
            product?.definition != null && product.definition.id == spec.ProductId && product.definition.storeSpecificId == spec.ProductId &&
            product.definition.type == UnityEngine.Purchasing.ProductType.Consumable && product.availableToPurchase &&
            product.metadata != null && product.metadata.localizedPrice > 0 &&
            !string.IsNullOrWhiteSpace(product.metadata.isoCurrencyCode) && !string.IsNullOrWhiteSpace(product.metadata.localizedPriceString);

        internal static bool BundleSandboxOrderReferencesProduct(BundleSandboxSpec spec, UnityEngine.Purchasing.Order order) => spec != null &&
            order?.CartOrdered?.Items()?.Any(i => i?.Product?.definition != null &&
                (i.Product.definition.id == spec.ProductId || i.Product.definition.storeSpecificId == spec.ProductId)) == true;

        internal static bool BundleSandboxOrderMatches(BundleSandboxSpec spec, UnityEngine.Purchasing.Order order)
        {
            if (spec == null || order?.Info?.Apple == null || order.Info.Apple.StoreName != "AppleAppStore" ||
                order.Info.Apple.OwnershipType != UnityEngine.Purchasing.OwnershipType.Purchased ||
                string.IsNullOrWhiteSpace(order.Info.TransactionID)) return false;
            var items = order.CartOrdered?.Items()?.ToList();
            return items != null && items.Count == 1 && items[0].Quantity == 1 && BundleSandboxProductMatches(spec, items[0].Product);
        }

        // Instance shortcuts bound to the ONE spec selected for this launch.
        private bool BundleSandboxOrderReferencesProduct(UnityEngine.Purchasing.Order order) => BundleSandboxOrderReferencesProduct(bundleSandboxSpec, order);
        private bool BundleSandboxOrderMatches(UnityEngine.Purchasing.Order order) => BundleSandboxOrderMatches(bundleSandboxSpec, order);

        private bool BundleSandboxJournalClear()
        {
            try { return bundleSandboxSpec != null && !CloudServices.ApplePurchaseRecovery.HasUnfinishedBundleSandboxOrder(bundleSandboxSpec.ProductId, bundleSandboxSpec.EconomyId); }
            catch (Exception) { return false; }
        }

        internal bool CanBuyBundleSandbox => BundleSandboxReady() && connected && productsReady && bundleSandboxRecoveryChecked &&
            !bundleSandboxPurchaseAttempted && !purchaseBusy && !restoreBusy && !fetchBusy && !receiptRefreshBusy &&
            processing.Count == 0 && confirming.Count == 0 && BundleSandboxJournalClear();

        private void AbortBundleSandbox(string reason)
        {
            bundleSandboxInvalidated = true;
            productsReady = false;
            Report(BundleSandboxLabel + " Sandbox stopped: " + reason + ". Relaunch; journals/orders preserved, no automatic retry.");
        }

        private async Task<bool> ValidateBundleSandboxDefinitionAsync()
        {
            if (!BundleSandboxReady()) return false;
            var spec = bundleSandboxSpec;
            try
            {
                await Unity.Services.Economy.EconomyService.Instance.Configuration.SyncConfigurationAsync();
                if (!BundleSandboxReady()) return false;
                var definition = Unity.Services.Economy.EconomyService.Instance.Configuration.GetRealMoneyPurchase(spec.EconomyId);
                if (definition?.Rewards == null || definition.StoreIdentifiers?.AppleAppStore != spec.ProductId) return false;
                var rewards = definition.Rewards.Select(r => new CloudServices.ApplePurchaseRecovery.Reward
                {
                    id = r.Item.GetReferencedConfigurationItem().Id, amount = r.Amount,
                    inventory = r.Item.GetReferencedConfigurationItem() is Unity.Services.Economy.Model.InventoryItemDefinition
                }).ToList();
                return BundleSandboxReady() && BundleSandboxGrantMatches(spec, definition.Id, definition.StoreIdentifiers.AppleAppStore, rewards);
            }
            catch (Exception) { return false; }
        }

        internal Task StartLargeSandboxAsync(bool testerAcknowledged) => StartBundleSandboxAsync(LargeSandboxSpec, testerAcknowledged);
        internal Task StartMegaSandboxAsync(bool testerAcknowledged) => StartBundleSandboxAsync(MegaSandboxSpec, testerAcknowledged);

        private async Task StartBundleSandboxAsync(BundleSandboxSpec spec, bool testerAcknowledged)
        {
            if (spec == null || !testerAcknowledged || !BundleSandboxCanSelect() ||
                !PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) ||
                !NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision))
            { Report("Large/Mega test requires explicit Sandbox tester acknowledgement, fresh online signed-in iPhone development launch, and no selected mode. Price-only mode requires relaunch."); return; }
            // One-way launch selection BEFORE awaits; no account/profile change or automatic payment.
            bundleSandboxSpec = spec;
            bundleSandboxSelected = true;
            bundleSandboxOwner = CloudServices.AccountService.PlayerId;
            bundleSandboxSession = CloudServices.AccountService.SessionRevision;
            bundleSandboxRevision = storeRevision;
            if (!await ValidateBundleSandboxDefinitionAsync() || !BundleSandboxReady())
            { AbortBundleSandbox("exact development " + spec.EconomyId + " rewards/routing not established"); return; }
            var candidates = Resources.LoadAll<StoreOfferDefinition>(OffersResourcesPath)
                .Where(o => o != null && (o.productId == spec.ProductId || o.appleProductId == spec.ProductId || o.economyPurchaseId == spec.EconomyId)).ToList();
            if (candidates.Count != 1 || !BundleSandboxOfferMatches(spec, candidates[0]))
            { AbortBundleSandbox(spec.Label + " offer missing/duplicated/mismatched"); return; }
            offersById.Add(spec.ProductId, candidates[0]);
            Report(spec.Label + " mapping verified: COINS " + spec.Coins + " + " + spec.Uses + " each power-up currency. Connecting " + spec.Label + " only; no purchase until separately acknowledged.");
            await InitializeStore();
        }

        private void BundleSandboxConnected()
        {
            if (!BundleSandboxReady() || bundleSandboxProductFetchIssued) return;
            bundleSandboxProductFetchIssued = true;
            try { controller.FetchProductsWithNoRetries(new List<UnityEngine.Purchasing.ProductDefinition>
                { new UnityEngine.Purchasing.ProductDefinition(bundleSandboxSpec.ProductId, UnityEngine.Purchasing.ProductType.Consumable) }); }
            catch (Exception) { AbortBundleSandbox("native metadata fetch unavailable"); }
        }

        private void BundleSandboxProductsFetched(List<UnityEngine.Purchasing.Product> products)
        {
            if (!BundleSandboxReady() || !bundleSandboxProductFetchIssued) return;
            if (products == null || products.Count != 1 || !BundleSandboxProductMatches(bundleSandboxSpec, products[0]))
            { AbortBundleSandbox("native product identity/type/price mismatch"); return; }
            productsReady = true;
            bundleSandboxMetadata = products[0].metadata.localizedPriceString + " " + products[0].metadata.isoCurrencyCode;
            if (bundleSandboxRecoveryFetchIssued) return;
            bundleSandboxRecoveryFetchIssued = true;
            fetchBusy = true;
            Report(bundleSandboxSpec.Label + " native metadata: " + bundleSandboxMetadata + ". Checking pending " + bundleSandboxSpec.Label + " orders before explicit buy. Other orders will not be processed.");
            try { controller.FetchPurchases(); }
            catch (Exception) { fetchBusy = false; AbortBundleSandbox("pending-order read-back unavailable"); }
        }

        private void BundleSandboxPurchasesFetched(UnityEngine.Purchasing.Orders orders)
        {
            fetchBusy = false;
            if (!BundleSandboxReady() || !bundleSandboxRecoveryFetchIssued) return;
            if (orders?.PendingOrders == null || orders.ConfirmedOrders == null)
            { AbortBundleSandbox("pending-order read-back incomplete"); return; }
            bundleSandboxRecoveryChecked = true;
            foreach (var order in orders.PendingOrders)
            {
                if (order == null) { AbortBundleSandbox("pending-order list contains an unusable entry"); return; }
                if (!BundleSandboxOrderReferencesProduct(order)) continue;
                bundleSandboxPurchaseAttempted = true;
                if (BundleSandboxOrderMatches(order)) _ = ProcessOrderAsync(order, "resume");
            }
            Report(bundleSandboxPurchaseAttempted || !BundleSandboxJournalClear()
                ? "Retained " + bundleSandboxSpec.Label + " order/history detected. New purchase CLOSED; no uncertain redemption retry."
                : bundleSandboxSpec.Label + " ready: " + bundleSandboxMetadata + ". Explicit BUY acknowledgement required; general checkout closed.");
        }

        private static bool TryBeginBundleSandboxPayment(bool ready, ref bool attempted)
        {
            if (!ready || attempted) return false;
            attempted = true;
            return true;
        }

        internal async Task BuyBundleSandboxAsync(bool purchaseAcknowledged)
        {
            if (!purchaseAcknowledged || !CanBuyBundleSandbox)
            { Report("Large/Mega buy blocked: explicit purchase acknowledgement, native read-back, clear journal and one-attempt guards required."); return; }
            var spec = bundleSandboxSpec;
            purchaseBusy = true;
            try
            {
                if (!await ValidateBundleSandboxDefinitionAsync() || !BundleSandboxReady() || !BundleSandboxJournalClear() ||
                    !await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(bundleSandboxOwner, bundleSandboxSession) ||
                    !BundleSandboxReady() || bundleSandboxPurchaseAttempted || !BundleSandboxJournalClear())
                { Report(spec.Label + " prepayment validation/session/wallet/history check failed. No payment sheet opened."); return; }
                var product = controller.GetProductById(spec.ProductId);
                if (!BundleSandboxProductMatches(spec, product) || !offersById.TryGetValue(spec.ProductId, out var offer) ||
                    !BundleSandboxOfferMatches(spec, offer) || controller.AppleStoreExtendedService == null || processing.Count != 0 ||
                    confirming.Count != 0 || fetchBusy || receiptRefreshBusy)
                { Report("Exact native " + spec.Label + " metadata/offer/recovery readiness unavailable. No payment sheet opened."); return; }
                string token = CloudServices.ApplePurchaseRecovery.AccountToken(bundleSandboxOwner, CloudServices.CloudBootstrap.EnvironmentName, true);
                controller.AppleStoreExtendedService.SetAppAccountToken(Guid.Parse(token));
                if (!TryBeginBundleSandboxPayment(BundleSandboxReady(), ref bundleSandboxPurchaseAttempted)) return;
                refreshedReceipt = null;
                recoveryTrigger = "purchase";
                Report("Opening ONE " + spec.Label + " Sandbox purchase: " + bundleSandboxMetadata + ". No spending or level continuation; never repeat an uncertain order.");
                BeginPurchaseFeedback(spec.ProductId, bundleSandboxOwner, bundleSandboxSession, bundleSandboxRevision);
                controller.PurchaseProduct(product);
            }
            catch (Exception) { PublishPurchaseFeedback(PurchaseFeedbackState.Uncertain); Report(spec.Label + " checkout blocked; retained history preserved. No automatic retry."); }
            finally { purchaseBusy = false; }
        }
    }
}
