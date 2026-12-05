using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Gameplay
{
    public sealed partial class UnityIapProvider
    {
        private const string MediumSandboxProductId = "cityblocks.bundle.medium";
        private bool mediumSandboxSelected;
        private bool mediumSandboxInvalidated;
        private bool mediumSandboxPurchaseAttempted;
        private bool mediumSandboxProductFetchIssued;
        private bool mediumSandboxRecoveryFetchIssued;
        private bool mediumSandboxRecoveryChecked;
        private string mediumSandboxOwner;
        private long mediumSandboxSession;
        private long mediumSandboxRevision;
        private string mediumSandboxMetadata = "Not fetched";

        internal bool MediumSandboxStarted => mediumSandboxSelected;
        private bool MediumSandboxReady() => mediumSandboxSelected && !mediumSandboxInvalidated &&
            PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
            NativeReady(mediumSandboxOwner, mediumSandboxSession, mediumSandboxRevision);

        private bool MediumSandboxCanSelect() => !bundleSandboxSelected && !mediumSandboxSelected && !smallSandboxSelected && !storePriceSelected && !nativePreflight && !sandboxNoAds &&
            !validatedRestoreSelected && !reconciliationSelected && !retainedInspectionSelected && controller == null && offersById.Count == 0 &&
            !purchaseBusy && !restoreBusy && !fetchBusy && !receiptRefreshBusy && processing.Count == 0 && confirming.Count == 0;

        private static bool MediumSandboxOfferMatches(StoreOfferDefinition offer) =>
            CloudServices.ApplePurchaseRecovery.SupportedOffer(offer) && offer.productId == MediumSandboxProductId &&
            offer.appleProductId == MediumSandboxProductId && offer.economyPurchaseId == "RMP_MEDIUM" &&
            offer.coinReward == 6000 && offer.includedUses != null && offer.includedUses.deleteUses == 5 &&
            offer.includedUses.deleteRowUses == 5 && offer.includedUses.levelUpUses == 5 && offer.includedUses.extraTurnsUses == 5;

        private static bool MediumSandboxGrantMatches(string economyId, string product, List<CloudServices.ApplePurchaseRecovery.Reward> rewards) =>
            economyId == "RMP_MEDIUM" && product == MediumSandboxProductId && CloudServices.ApplePurchaseRecovery.RewardsMatch(
                new List<CloudServices.ApplePurchaseRecovery.Reward>
                {
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "COINS", amount = 6000 },
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "PU_DELETE", amount = 5 },
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "PU_LOOKAHEAD", amount = 5 },
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "PU_LEVELUP", amount = 5 },
                    new CloudServices.ApplePurchaseRecovery.Reward { id = "PU_EXTRATURNS", amount = 5 }
                }, rewards);

        private static bool MediumSandboxProductMatches(UnityEngine.Purchasing.Product product) => product?.definition != null &&
            product.definition.id == MediumSandboxProductId && product.definition.storeSpecificId == MediumSandboxProductId &&
            product.definition.type == UnityEngine.Purchasing.ProductType.Consumable && product.availableToPurchase &&
            product.metadata != null && product.metadata.localizedPrice > 0 &&
            !string.IsNullOrWhiteSpace(product.metadata.isoCurrencyCode) && !string.IsNullOrWhiteSpace(product.metadata.localizedPriceString);

        private static bool MediumSandboxOrderReferencesProduct(UnityEngine.Purchasing.Order order) =>
            order?.CartOrdered?.Items()?.Any(i => i?.Product?.definition != null &&
                (i.Product.definition.id == MediumSandboxProductId || i.Product.definition.storeSpecificId == MediumSandboxProductId)) == true;

        private static bool MediumSandboxOrderMatches(UnityEngine.Purchasing.Order order)
        {
            if (order?.Info?.Apple == null || order.Info.Apple.StoreName != "AppleAppStore" ||
                order.Info.Apple.OwnershipType != UnityEngine.Purchasing.OwnershipType.Purchased ||
                string.IsNullOrWhiteSpace(order.Info.TransactionID)) return false;
            var items = order.CartOrdered?.Items()?.ToList();
            return items != null && items.Count == 1 && items[0].Quantity == 1 && MediumSandboxProductMatches(items[0].Product);
        }

        private bool MediumSandboxJournalClear()
        {
            try { return !CloudServices.ApplePurchaseRecovery.HasUnfinishedMediumSandboxOrder(); }
            catch (Exception) { return false; }
        }

        internal bool CanBuyMediumSandbox => MediumSandboxReady() && connected && productsReady && mediumSandboxRecoveryChecked &&
            !mediumSandboxPurchaseAttempted && !purchaseBusy && !restoreBusy && !fetchBusy && !receiptRefreshBusy &&
            processing.Count == 0 && confirming.Count == 0 && MediumSandboxJournalClear();

        private void AbortMediumSandbox(string reason)
        {
            mediumSandboxInvalidated = true;
            productsReady = false;
            Report("Medium Sandbox stopped: " + reason + ". Relaunch; journals/orders preserved, no automatic retry.");
        }

        private async Task<bool> ValidateMediumSandboxDefinitionAsync()
        {
            if (!MediumSandboxReady()) return false;
            try
            {
                await Unity.Services.Economy.EconomyService.Instance.Configuration.SyncConfigurationAsync();
                if (!MediumSandboxReady()) return false;
                var definition = Unity.Services.Economy.EconomyService.Instance.Configuration.GetRealMoneyPurchase("RMP_MEDIUM");
                if (definition?.Rewards == null || definition.StoreIdentifiers?.AppleAppStore != MediumSandboxProductId) return false;
                var rewards = definition.Rewards.Select(r => new CloudServices.ApplePurchaseRecovery.Reward
                {
                    id = r.Item.GetReferencedConfigurationItem().Id, amount = r.Amount,
                    inventory = r.Item.GetReferencedConfigurationItem() is Unity.Services.Economy.Model.InventoryItemDefinition
                }).ToList();
                return MediumSandboxReady() && MediumSandboxGrantMatches(definition.Id, definition.StoreIdentifiers.AppleAppStore, rewards);
            }
            catch (Exception) { return false; }
        }

        internal async Task StartMediumSandboxAsync(bool testerAcknowledged)
        {
            if (!testerAcknowledged || !MediumSandboxCanSelect() ||
                !PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) ||
                !NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision))
            { Report("Medium test requires explicit Sandbox tester acknowledgement, fresh online signed-in iPhone development launch, and no selected mode. Price-only mode requires relaunch."); return; }
            // One-way launch selection BEFORE awaits; no account/profile change or automatic payment.
            mediumSandboxSelected = true;
            mediumSandboxOwner = CloudServices.AccountService.PlayerId;
            mediumSandboxSession = CloudServices.AccountService.SessionRevision;
            mediumSandboxRevision = storeRevision;
            if (!await ValidateMediumSandboxDefinitionAsync() || !MediumSandboxReady())
            { AbortMediumSandbox("exact development RMP_MEDIUM rewards/routing not established"); return; }
            var candidates = Resources.LoadAll<StoreOfferDefinition>(OffersResourcesPath)
                .Where(o => o != null && (o.productId == MediumSandboxProductId || o.appleProductId == MediumSandboxProductId || o.economyPurchaseId == "RMP_MEDIUM")).ToList();
            if (candidates.Count != 1 || !MediumSandboxOfferMatches(candidates[0]))
            { AbortMediumSandbox("Medium offer missing/duplicated/mismatched"); return; }
            offersById.Add(MediumSandboxProductId, candidates[0]);
            Report("Medium mapping verified: COINS 6000 + 5 each power-up currency. Connecting Medium only; no purchase until separately acknowledged.");
            await InitializeStore();
        }

        private void MediumSandboxConnected()
        {
            if (!MediumSandboxReady() || mediumSandboxProductFetchIssued) return;
            mediumSandboxProductFetchIssued = true;
            try { controller.FetchProductsWithNoRetries(new List<UnityEngine.Purchasing.ProductDefinition>
                { new UnityEngine.Purchasing.ProductDefinition(MediumSandboxProductId, UnityEngine.Purchasing.ProductType.Consumable) }); }
            catch (Exception) { AbortMediumSandbox("native metadata fetch unavailable"); }
        }

        private void MediumSandboxProductsFetched(List<UnityEngine.Purchasing.Product> products)
        {
            if (!MediumSandboxReady() || !mediumSandboxProductFetchIssued) return;
            if (products == null || products.Count != 1 || !MediumSandboxProductMatches(products[0]))
            { AbortMediumSandbox("native product identity/type/price mismatch"); return; }
            productsReady = true;
            mediumSandboxMetadata = products[0].metadata.localizedPriceString + " " + products[0].metadata.isoCurrencyCode;
            if (mediumSandboxRecoveryFetchIssued) return;
            mediumSandboxRecoveryFetchIssued = true;
            fetchBusy = true;
            Report("Medium native metadata: " + mediumSandboxMetadata + ". Checking pending Medium orders before explicit buy. Small and No Ads orders will not be processed.");
            try { controller.FetchPurchases(); }
            catch (Exception) { fetchBusy = false; AbortMediumSandbox("pending-order read-back unavailable"); }
        }

        private void MediumSandboxPurchasesFetched(UnityEngine.Purchasing.Orders orders)
        {
            fetchBusy = false;
            if (!MediumSandboxReady() || !mediumSandboxRecoveryFetchIssued) return;
            if (orders?.PendingOrders == null || orders.ConfirmedOrders == null)
            { AbortMediumSandbox("pending-order read-back incomplete"); return; }
            mediumSandboxRecoveryChecked = true;
            foreach (var order in orders.PendingOrders)
            {
                if (order == null) { AbortMediumSandbox("pending-order list contains an unusable entry"); return; }
                if (!MediumSandboxOrderReferencesProduct(order)) continue;
                mediumSandboxPurchaseAttempted = true;
                if (MediumSandboxOrderMatches(order)) _ = ProcessOrderAsync(order, "resume");
            }
            Report(mediumSandboxPurchaseAttempted || !MediumSandboxJournalClear()
                ? "Retained Medium order/history detected. New purchase CLOSED; no uncertain redemption retry."
                : "Medium ready: " + mediumSandboxMetadata + ". Explicit BUY acknowledgement required; general checkout closed.");
        }

        private static bool TryBeginMediumSandboxPayment(bool ready, ref bool attempted)
        {
            if (!ready || attempted) return false;
            attempted = true;
            return true;
        }

        internal async Task BuyMediumSandboxAsync(bool purchaseAcknowledged)
        {
            if (!purchaseAcknowledged || !CanBuyMediumSandbox)
            { Report("Medium buy blocked: explicit purchase acknowledgement, native read-back, clear journal and one-attempt guards required."); return; }
            purchaseBusy = true;
            try
            {
                if (!await ValidateMediumSandboxDefinitionAsync() || !MediumSandboxReady() || !MediumSandboxJournalClear() ||
                    !await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(mediumSandboxOwner, mediumSandboxSession) ||
                    !MediumSandboxReady() || mediumSandboxPurchaseAttempted || !MediumSandboxJournalClear())
                { Report("Medium prepayment validation/session/wallet/history check failed. No payment sheet opened."); return; }
                var product = controller.GetProductById(MediumSandboxProductId);
                if (!MediumSandboxProductMatches(product) || !offersById.TryGetValue(MediumSandboxProductId, out var offer) ||
                    !MediumSandboxOfferMatches(offer) || controller.AppleStoreExtendedService == null || processing.Count != 0 ||
                    confirming.Count != 0 || fetchBusy || receiptRefreshBusy)
                { Report("Exact native Medium metadata/offer/recovery readiness unavailable. No payment sheet opened."); return; }
                string token = CloudServices.ApplePurchaseRecovery.AccountToken(mediumSandboxOwner, CloudServices.CloudBootstrap.EnvironmentName, true);
                controller.AppleStoreExtendedService.SetAppAccountToken(Guid.Parse(token));
                if (!TryBeginMediumSandboxPayment(MediumSandboxReady(), ref mediumSandboxPurchaseAttempted)) return;
                refreshedReceipt = null;
                recoveryTrigger = "purchase";
                Report("Opening ONE Medium Sandbox purchase: " + mediumSandboxMetadata + ". No spending or level continuation; never repeat an uncertain order.");
                BeginPurchaseFeedback(MediumSandboxProductId, mediumSandboxOwner, mediumSandboxSession, mediumSandboxRevision);
                controller.PurchaseProduct(product);
            }
            catch (Exception) { PublishPurchaseFeedback(PurchaseFeedbackState.Uncertain); Report("Medium checkout blocked; retained history preserved. No automatic retry."); }
            finally { purchaseBusy = false; }
        }
    }
}
