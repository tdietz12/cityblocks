using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Gameplay
{
    public sealed partial class UnityIapProvider
    {
        private const string SmallSandboxProductId = "cityblocks.bundle.small";
        private bool smallSandboxSelected;
        private bool smallSandboxInvalidated;
        private bool smallSandboxPurchaseAttempted;
        private bool smallSandboxProductFetchIssued;
        private bool smallSandboxRecoveryFetchIssued;
        private bool smallSandboxRecoveryChecked;
        private string smallSandboxOwner;
        private long smallSandboxSession;
        private long smallSandboxRevision;
        private string smallSandboxMetadata = "Not fetched";

        internal bool SmallSandboxStarted => smallSandboxSelected;
        internal bool StorePriceModeSelected => storePriceSelected;
        private bool SmallSandboxReady() => smallSandboxSelected && !smallSandboxInvalidated &&
            PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
            NativeReady(smallSandboxOwner, smallSandboxSession, smallSandboxRevision);

        private bool SmallSandboxCanSelect() => !bundleSandboxSelected && !mediumSandboxSelected && !smallSandboxSelected && !storePriceSelected && !nativePreflight && !sandboxNoAds &&
            !validatedRestoreSelected && !reconciliationSelected && !retainedInspectionSelected && controller == null && offersById.Count == 0 &&
            !purchaseBusy && !restoreBusy && !fetchBusy && !receiptRefreshBusy && processing.Count == 0 && confirming.Count == 0;

        private static bool SmallSandboxOfferMatches(StoreOfferDefinition offer) =>
            CloudServices.ApplePurchaseRecovery.SupportedOffer(offer) && offer.productId == SmallSandboxProductId &&
            offer.appleProductId == SmallSandboxProductId && offer.economyPurchaseId == "RMP_SMALL" &&
            offer.coinReward == 2500 && offer.includedUses != null && offer.includedUses.deleteUses == 3 &&
            offer.includedUses.deleteRowUses == 3 && offer.includedUses.levelUpUses == 3 && offer.includedUses.extraTurnsUses == 3;

        private static bool SmallSandboxGrantMatches(string economyId, string product, List<CloudServices.ApplePurchaseRecovery.Reward> rewards) =>
            economyId == "RMP_SMALL" && product == SmallSandboxProductId && CloudServices.ApplePurchaseRecovery.RewardsMatch(
                new List<CloudServices.ApplePurchaseRecovery.Reward>
                {
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "COINS", amount = 2500 },
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "PU_DELETE", amount = 3 },
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "PU_LOOKAHEAD", amount = 3 },
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "PU_LEVELUP", amount = 3 },
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "PU_EXTRATURNS", amount = 3 }
                }, rewards);

        private static bool SmallSandboxProductMatches(UnityEngine.Purchasing.Product product) => product?.definition != null &&
            product.definition.id == SmallSandboxProductId && product.definition.storeSpecificId == SmallSandboxProductId &&
            product.definition.type == UnityEngine.Purchasing.ProductType.Consumable && product.availableToPurchase &&
            product.metadata != null && product.metadata.localizedPrice > 0 &&
            !string.IsNullOrWhiteSpace(product.metadata.isoCurrencyCode) && !string.IsNullOrWhiteSpace(product.metadata.localizedPriceString);

        private static bool SmallSandboxOrderReferencesProduct(UnityEngine.Purchasing.Order order) =>
            order?.CartOrdered?.Items()?.Any(i => i?.Product?.definition != null &&
                (i.Product.definition.id == SmallSandboxProductId || i.Product.definition.storeSpecificId == SmallSandboxProductId)) == true;

        private static bool SmallSandboxOrderMatches(UnityEngine.Purchasing.Order order)
        {
            if (order?.Info?.Apple == null|| order.Info.Apple.StoreName != "AppleAppStore" ||
                order.Info.Apple.OwnershipType != UnityEngine.Purchasing.OwnershipType.Purchased ||
                string.IsNullOrWhiteSpace(order.Info.TransactionID)) return false;
            var items = order.CartOrdered?.Items()?.ToList();
            return items != null && items.Count == 1 && items[0].Quantity == 1 && SmallSandboxProductMatches(items[0].Product);
        }

        private bool SmallSandboxJournalClear()
        {
            try { return !CloudServices.ApplePurchaseRecovery.HasUnfinishedSmallSandboxOrder(); }
            catch (Exception) { return false; } // Unreadable history is never bypassed or reset.
        }

        internal bool CanBuySmallSandbox => SmallSandboxReady() && connected && productsReady && smallSandboxRecoveryChecked &&
            !smallSandboxPurchaseAttempted && !purchaseBusy && !restoreBusy && !fetchBusy && !receiptRefreshBusy &&
            processing.Count == 0 && confirming.Count == 0 && SmallSandboxJournalClear();

        private void AbortSmallSandbox(string reason)
        {
            smallSandboxInvalidated = true;
            productsReady = false;
            Report("Small Sandbox stopped: " + reason + ". Relaunch; journals/orders preserved, no automatic retry.");
        }

        private async Task<bool> ValidateSmallSandboxDefinitionAsync()
        {
            if (!SmallSandboxReady()) return false;
            try
            {
                await Unity.Services.Economy.EconomyService.Instance.Configuration.SyncConfigurationAsync();
                if (!SmallSandboxReady()) return false;
                var definition = Unity.Services.Economy.EconomyService.Instance.Configuration.GetRealMoneyPurchase("RMP_SMALL");
                if (definition?.Rewards == null || definition.StoreIdentifiers?.AppleAppStore != SmallSandboxProductId) return false;
                var rewards = definition.Rewards.Select(r => new CloudServices.ApplePurchaseRecovery.Reward
                {
                    id = r.Item.GetReferencedConfigurationItem().Id, amount = r.Amount,
                    inventory = r.Item.GetReferencedConfigurationItem() is Unity.Services.Economy.Model.InventoryItemDefinition
                }).ToList();
                return SmallSandboxReady() && SmallSandboxGrantMatches(definition.Id, definition.StoreIdentifiers.AppleAppStore, rewards);
            }
            catch (Exception) { return false; }
        }

        internal async Task StartSmallSandboxAsync(bool testerAcknowledged)
        {
            if (!testerAcknowledged || !SmallSandboxCanSelect() ||
                !PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) ||
                !NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision))
            { Report("Small test requires explicit Sandbox tester acknowledgement, fresh online signed-in iPhone development launch, and no selected mode. Price-only mode requires relaunch."); return; }
            // Select BEFORE any await. No sign-in/profile change, mode conversion, or automatic purchase.
            smallSandboxSelected = true;
            smallSandboxOwner = CloudServices.AccountService.PlayerId;
            smallSandboxSession = CloudServices.AccountService.SessionRevision;
            smallSandboxRevision = storeRevision;
            if (!await ValidateSmallSandboxDefinitionAsync() || !SmallSandboxReady())
            { AbortSmallSandbox("exact development RMP_SMALL rewards/routing not established"); return; }
            var candidates = Resources.LoadAll<StoreOfferDefinition>(OffersResourcesPath)
                .Where(o => o != null && (o.productId == SmallSandboxProductId || o.appleProductId == SmallSandboxProductId || o.economyPurchaseId == "RMP_SMALL")).ToList();
            if (candidates.Count != 1 || !SmallSandboxOfferMatches(candidates[0]))
            { AbortSmallSandbox("Small offer missing/duplicated/mismatched"); return; }
            offersById.Add(SmallSandboxProductId, candidates[0]);
            Report("Small mapping verified: COINS 2500 + 3 each power-up currency. Connecting Small only; no purchase until separately acknowledged.");
            await InitializeStore();
        }

        private void SmallSandboxConnected()
        {
            if (!SmallSandboxReady() || smallSandboxProductFetchIssued) return;
            smallSandboxProductFetchIssued = true;
            try { controller.FetchProductsWithNoRetries(new List<UnityEngine.Purchasing.ProductDefinition>
                { new UnityEngine.Purchasing.ProductDefinition(SmallSandboxProductId, UnityEngine.Purchasing.ProductType.Consumable) }); }
            catch (Exception) { AbortSmallSandbox("native metadata fetch unavailable"); }
        }

        private void SmallSandboxProductsFetched(List<UnityEngine.Purchasing.Product> products)
        {
            if (!SmallSandboxReady() || !smallSandboxProductFetchIssued) return;
            if (products == null || products.Count != 1 || !SmallSandboxProductMatches(products[0]))
            { AbortSmallSandbox("native product identity/type/price mismatch"); return; }
            productsReady = true;
            smallSandboxMetadata = products[0].metadata.localizedPriceString + " " + products[0].metadata.isoCurrencyCode;
            if (smallSandboxRecoveryFetchIssued) return;
            smallSandboxRecoveryFetchIssued = true;
            fetchBusy = true;
            Report("Small native metadata: " + smallSandboxMetadata + ". Checking pending Small orders before enabling explicit buy. No Ads orders will not be processed.");
            try { controller.FetchPurchases(); }
            catch (Exception) { fetchBusy = false; AbortSmallSandbox("pending-order read-back unavailable"); }
        }

        private void SmallSandboxPurchasesFetched(UnityEngine.Purchasing.Orders orders)
        {
            fetchBusy = false;
            if (!SmallSandboxReady() || !smallSandboxRecoveryFetchIssued) return;
            if (orders?.PendingOrders == null || orders.ConfirmedOrders == null)
            { AbortSmallSandbox("pending-order read-back incomplete"); return; }
            smallSandboxRecoveryChecked = true;
            // No Ads and all unrelated orders are ignored, never sent to Bind/redeem/confirm.
            foreach (var order in orders.PendingOrders)
            {
                if (order == null) { AbortSmallSandbox("pending-order list contains an unusable entry"); return; }
                if (!SmallSandboxOrderReferencesProduct(order)) continue;
                smallSandboxPurchaseAttempted = true; // Never pay again over a malformed/uncertain Small order.
                if (SmallSandboxOrderMatches(order)) _ = ProcessOrderAsync(order, "resume");
            }
            Report(smallSandboxPurchaseAttempted || !SmallSandboxJournalClear()
                ? "Retained Small order/history detected. New purchase CLOSED; no uncertain redemption retry."
                : "Small ready: " + smallSandboxMetadata + ". Explicit BUY acknowledgement required; general checkout closed.");
        }

        private static bool TryBeginSmallSandboxPayment(bool ready, ref bool attempted)
        {
            if (!ready || attempted) return false;
            attempted = true;
            return true;
        }

        internal async Task BuySmallSandboxAsync(bool purchaseAcknowledged)
        {
            if (!purchaseAcknowledged || !CanBuySmallSandbox)
            { Report("Small buy blocked: explicit purchase acknowledgement, native read-back, clear journal and one-attempt guards required."); return; }
            purchaseBusy = true;
            try
            {
                if (!await ValidateSmallSandboxDefinitionAsync() || !SmallSandboxReady() || !SmallSandboxJournalClear() ||
                    !await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(smallSandboxOwner, smallSandboxSession) ||
                    !SmallSandboxReady() || smallSandboxPurchaseAttempted || !SmallSandboxJournalClear())
                { Report("Small prepayment validation/session/wallet/history check failed. No payment sheet opened."); return; }
                var product = controller.GetProductById(SmallSandboxProductId);
                if (!SmallSandboxProductMatches(product) || !offersById.TryGetValue(SmallSandboxProductId, out var offer) ||
                    !SmallSandboxOfferMatches(offer) || controller.AppleStoreExtendedService == null || processing.Count != 0 ||
                    confirming.Count != 0 || fetchBusy || receiptRefreshBusy)
                { Report("Exact native Small metadata/offer/recovery readiness unavailable. No payment sheet opened."); return; }
                string token = CloudServices.ApplePurchaseRecovery.AccountToken(smallSandboxOwner, CloudServices.CloudBootstrap.EnvironmentName, true);
                controller.AppleStoreExtendedService.SetAppAccountToken(Guid.Parse(token));
                if (!TryBeginSmallSandboxPayment(SmallSandboxReady(), ref smallSandboxPurchaseAttempted)) return;
                refreshedReceipt = null;
                recoveryTrigger = "purchase";
                // Attempt remains consumed on cancellation, failure, deferred approval or an exception.
                Report("Opening ONE Small Sandbox purchase: " + smallSandboxMetadata+ ". No spending or level continuation; never repeat an uncertain order.");
                BeginPurchaseFeedback(SmallSandboxProductId, smallSandboxOwner, smallSandboxSession, smallSandboxRevision);
                controller.PurchaseProduct(product);
            }
            catch (Exception) { PublishPurchaseFeedback(PurchaseFeedbackState.Uncertain); Report("Small checkout blocked; retained history preserved. No automatic retry."); }
            finally { purchaseBusy = false; }
        }
    }
}
