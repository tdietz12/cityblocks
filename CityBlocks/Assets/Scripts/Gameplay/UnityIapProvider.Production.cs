using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Gameplay
{
    public sealed partial class UnityIapProvider
    {
        private bool productionCheckoutSelected;
        private bool productionPreparing;
        private bool productionInvalidated;
        private bool productionServerReady;
        private string productionOwner;
        private long productionSession;
        private long productionRevision;
        private string productionAccountToken;
        private Task<string> productionAccountTask;
        private bool productionRestoreRequested;
        private TaskCompletionSource<UnityEngine.Purchasing.Orders> productionRestoreOrders;

        private bool ProductionReady(string owner, long session, long revision) => productionCheckoutSelected &&
            productionServerReady && !productionInvalidated && !destroyed && revision == storeRevision && revision == productionRevision &&
            owner == productionOwner && session == productionSession && !storePriceSelected && !validatedRestoreSelected &&
            !sandboxNoAds && !smallSandboxSelected && !mediumSandboxSelected && !bundleSandboxSelected && !nativePreflight &&
            !retainedInspectionSelected && !reconciliationSelected &&
            CloudServices.ApplePurchaseRecovery.ProductionNativeSessionMatches(owner, session, "production");

        private async Task TryInitializeProductionCheckoutAsync()
        {
            if (productionPreparing || productionCheckoutSelected || destroyed || controller != null || offersById.Count != 0 ||
                validatedRestoreSelected || storePriceSelected || nativePreflight || retainedInspectionSelected || reconciliationSelected ||
                sandboxNoAds || smallSandboxSelected || mediumSandboxSelected || bundleSandboxSelected ||
                !CloudServices.ServerMutationPreparation.ProductionWritesEnabled) return;
            string owner = CloudServices.AccountService.PlayerId;
            long session = CloudServices.AccountService.SessionRevision;
            long revision = storeRevision;
            if (!CloudServices.ApplePurchaseRecovery.ProductionNativeSessionMatches(owner, session, "production")) return;
            if (global::Purchasing.Utilities.StoreKitSelector.UseStoreKit1())
            { Report("Signed production checkout requires StoreKit 2 (iOS 15 or newer). No payment started; existing Restore remains available."); return; }
            productionPreparing = true;
try
            {
                // No token registration, payment or grant during startup. The old unavailable endpoint leaves checkout closed.
                if (!await CloudServices.ServerMutationPreparation.ProductionServerAvailableAsync(owner, session))
                { Report("Production purchase backend is not ready. Checkout closed; Settings Restore remains available."); return; }
                if (destroyed || revision != storeRevision || controller != null || offersById.Count != 0 || validatedRestoreSelected ||
                    storePriceSelected || !CloudServices.ApplePurchaseRecovery.ProductionNativeSessionMatches(owner, session, "production")) return;
                var offers = Resources.LoadAll<StoreOfferDefinition>(OffersResourcesPath)
                    .Where(o => CloudServices.ApplePurchaseRecovery.ProductionRewards(o) != null).ToList();
                string[] products = { "cityblocks.noads", "cityblocks.bundle.small", "cityblocks.bundle.medium", "cityblocks.bundle.large", "cityblocks.bundle.mega" };
                if (offers.Count != 5 || !offers.Select(o => o.productId).OrderBy(p => p).SequenceEqual(products.OrderBy(p => p)))
                { Report("Exact five-offer production catalog unavailable. No native payment started."); return; }
                productionOwner = owner; productionSession = session; productionRevision = revision;
                productionServerReady = true; productionCheckoutSelected = true;
                pendingCatalog = new UnityEngine.Purchasing.CatalogProvider();
                foreach (var offer in offers)
                {
                    offersById.Add(offer.productId, offer);
                    pendingCatalog.AddProduct(offer.productId, offer.nonConsumable
                        ? UnityEngine.Purchasing.ProductType.NonConsumable : UnityEngine.Purchasing.ProductType.Consumable);
                }
                await InitializeStore();
            }
            catch (Exception exception) { Report("Production checkout unavailable: " + exception.GetType().Name + ". No payment started."); }
            finally { productionPreparing = false; }
        }

        private async Task<string> PrepareProductionTokenAsync(string owner, long session, long revision)
        {
            if (!ProductionReady(owner, session, revision)) return null;
            if (!string.IsNullOrEmpty(productionAccountToken)) return productionAccountToken;
            var task = productionAccountTask ?? (productionAccountTask = CloudServices.ServerMutationPreparation.PrepareProductionAccountAsync(owner, session));
            try
            {
                string token = await task;
                if (string.IsNullOrEmpty(token) || !ProductionReady(owner, session, revision) ||
                    !CloudServices.ApplePurchaseRecovery.StoreServerAccountToken(owner, session, "production", token)) return null;
                productionAccountToken = token;
                return token;
            }
            finally { if (ReferenceEquals(productionAccountTask, task) && task.IsCompleted) productionAccountTask = null; }
        }

        private async Task<bool> PrepareProductionBuyAsync(StoreOfferDefinition offer, string owner, long session, long revision)
        {
            var expected = CloudServices.ApplePurchaseRecovery.ProductionRewards(offer);
            if (expected == null || !ProductionReady(owner, session, revision)) return false;
            await Unity.Services.Economy.EconomyService.Instance.Configuration.SyncConfigurationAsync();
            if (!ProductionReady(owner, session, revision)) return false;
            var definition = Unity.Services.Economy.EconomyService.Instance.Configuration.GetRealMoneyPurchase(offer.economyPurchaseId);
            if (definition?.StoreIdentifiers?.AppleAppStore != offer.appleProductId || definition.Rewards == null) return false;
            var rewards = definition.Rewards.Select(r => new CloudServices.ApplePurchaseRecovery.Reward {
                id = r.Item.GetReferencedConfigurationItem().Id, amount = r.Amount,
                inventory = r.Item.GetReferencedConfigurationItem() is Unity.Services.Economy.Model.InventoryItemDefinition }).ToList();
            if (!CloudServices.ApplePurchaseRecovery.RewardsMatch(expected, rewards) ||
                !await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(owner, session) || !ProductionReady(owner, session, revision) ||
                (offer.noAdsOffer && PowerUpStore.AdsRemoved)) return false;
            // Token identity may be cached for recovery, but payment readiness must be freshly established per Buy.
            string token = await CloudServices.ServerMutationPreparation.PrepareProductionAccountAsync(owner, session, forPurchase: true);
            if (string.IsNullOrEmpty(token) || !ProductionReady(owner, session, revision) ||
                !CloudServices.ApplePurchaseRecovery.StoreServerAccountToken(owner, session, "production", token)) return false;
            productionAccountToken = token;
            return true;
}

        private bool ProductionOrderOffer(UnityEngine.Purchasing.Order order, out StoreOfferDefinition offer)
        {
            offer = null;
            var apple = order?.Info?.Apple;
            if (apple == null || apple.StoreName != "AppleAppStore" || apple.OwnershipType != UnityEngine.Purchasing.OwnershipType.Purchased ||
                string.IsNullOrWhiteSpace(order.Info.TransactionID)) return false;
            var items = order.CartOrdered?.Items()?.ToList();
            if (items == null || items.Count != 1 || items[0].Quantity != 1 || items[0].Product?.definition == null ||
                !offersById.TryGetValue(items[0].Product.definition.id, out offer) ||
                CloudServices.ApplePurchaseRecovery.ProductionRewards(offer) == null || items[0].Product.definition.storeSpecificId != offer.appleProductId ||
                items[0].Product.definition.type != (offer.nonConsumable ? UnityEngine.Purchasing.ProductType.NonConsumable : UnityEngine.Purchasing.ProductType.Consumable)) return false;
            return true;
        }

        private async Task ProcessProductionOrderAsync(UnityEngine.Purchasing.Order order, string trigger)
        {
            // Settings Restore remains read-only, including pending callbacks delivered by Apple's restore operation.
            if (productionRestoreRequested || trigger == "restore_button") return;
            string transaction = order?.Info?.TransactionID;
            if (string.IsNullOrEmpty(transaction) || !processing.Add(transaction)) return;
            string owner = CloudServices.AccountService.PlayerId;
            long session = CloudServices.AccountService.SessionRevision;
            long revision = storeRevision;
            try
            {
                if (!ProductionReady(owner, session, revision) || !ProductionOrderOffer(order, out var offer)) return;
                bool pending = order is UnityEngine.Purchasing.PendingOrder;
                if (!pending && !(order is UnityEngine.Purchasing.ConfirmedOrder)) return;
                if (pending) ordinaryPaymentPending = true;
                string token = await PrepareProductionTokenAsync(owner, session, revision);
                if (string.IsNullOrEmpty(token) || !ProductionReady(owner, session, revision) || order.Info.Apple.AppAccountToken?.ToString() != token)
                { Report("Pending order is not bound to this server account. Retained without grant or confirmation."); return; }
                var metadata = order.CartOrdered.Items().Single().Product.metadata;
                if (metadata == null || metadata.localizedPrice <= 0 || string.IsNullOrWhiteSpace(metadata.isoCurrencyCode)) return;
                long cost = Unity.Services.Analytics.AnalyticsService.Instance.ConvertCurrencyToMinorUnits(metadata.isoCurrencyCode, (double)metadata.localizedPrice);
                if (cost <= 0 || cost > int.MaxValue) return;
                var entry = CloudServices.ApplePurchaseRecovery.Bind(owner, "production", token, transaction, offer.productId,
                    offer.economyPurchaseId, (int)cost, metadata.isoCurrencyCode, trigger);
                if (entry == null) { Report("Order/history ownership mismatch. Nothing confirmed; preserve purchase records."); return; }
                if (!pending && entry.confirmed) return; // Completed history performs no grants or repeated native confirmation.
                ObserveFeedbackEntry(entry);
                var expected = CloudServices.ApplePurchaseRecovery.ProductionRewards(offer);
                if (!await CloudServices.ApplePurchaseRecovery.RedeemSignedProductionAsync(entry, order.Info.Apple.jwsRepresentation,
                    expected, session, () => ProductionReady(owner, session, revision), pending))
                { Report("Purchase remains pending. Server proof is required; no direct Economy redemption or local fallback."); return; }
                if (!ProductionReady(owner, session, revision) || !await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(owner, session) ||
                    !ProductionReady(owner, session, revision) || (offer.noAdsOffer && !CloudServices.PlayerWallet.AdsRemoved)) return;
                if (!entry.analyticsRecorded)
                {
                    entry.analyticsRecorded = true; CloudServices.ApplePurchaseRecovery.Save();
                    foreach (var reward in entry.rewards)
                    {
                        if (reward.inventory) continue;
                        if (reward.id == "COINS") LevelAnalytics.CoinsEarned(reward.amount, "purchase", (int)Math.Min(int.MaxValue, CloudServices.PlayerWallet.Coins));
                        else if (TryPowerUp(reward.id, out var type)) LevelAnalytics.PowerUpGranted(type, reward.amount, "purchase", PowerUpStore.Uses(type));
                    }
                }
                if (trigger != "purchase" && !entry.restoreRecorded)
                {
                    entry.restoreRecorded = true; CloudServices.ApplePurchaseRecovery.Save();
                    LevelAnalytics.PurchaseRestored(entry.product, trigger);
                }
                if (!pending) { FinishProductionRecord(entry); return; }
                if (entry.confirmed) { ordinaryPaymentPending = false; return; }
                if (confirming.Add(transaction))
                {
                    try { controller.ConfirmPurchase((UnityEngine.Purchasing.PendingOrder)order); }
                    catch { confirming.Remove(transaction); throw; }
                }
            }
            catch (Exception exception) { Report("Signed order retained: " + exception.GetType().Name + ". Do not buy again."); }
            finally
            {
                processing.Remove(transaction);
                FinishPurchaseFeedbackProcessing(order);
                // A same-account network reconnect may have occurred while this operation was awaiting its reply.
                if (revision != storeRevision && ProductionReady(owner, session, storeRevision) && connected && productsReady)
                    CheckPendingPurchases("resume");
            }
        }

        private void FinishProductionRecord(CloudServices.ApplePurchaseRecovery.Entry entry)
        {
            entry.confirmed = true;
            CloudServices.ApplePurchaseRecovery.Save();
            ordinaryPaymentPending = false;
            PublishConfirmedFeedback(entry);
            Report("Purchase confirmed from server proof and fresh cloud wallet. No coins spent or level resumed.");
        }

        private void ProductionConfirmation(UnityEngine.Purchasing.Order order)
        {
            if (!ProductionReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision)) return;
            string transaction = order?.Info?.TransactionID;
            if (string.IsNullOrEmpty(transaction) || !confirming.Remove(transaction)) return;
            if (order is UnityEngine.Purchasing.FailedOrder failed) { ProcessFailedPurchase(failed); return; }
            if (!(order is UnityEngine.Purchasing.ConfirmedOrder) || !ProductionOrderOffer(order, out var offer)) return;
            var entry = CloudServices.ApplePurchaseRecovery.Bind(productionOwner, "production", order.Info.Apple.AppAccountToken?.ToString(),
                transaction, offer.productId, offer.economyPurchaseId, 1, "unused", "resume");
            if (entry != null && entry.validated && Guid.TryParseExact(entry.serverOperationId, "N", out _)) FinishProductionRecord(entry);
        }

        private void ProductionPurchasesFetched(UnityEngine.Purchasing.Orders orders)
        {
            fetchBusy = false;
            if (productionRestoreRequested) { productionRestoreOrders?.TrySetResult(orders); return; }
            if (orders == null || !ProductionReady(productionOwner, productionSession, storeRevision)) return;
            string trigger = recoveryTrigger == "purchase" ? "resume" : recoveryTrigger;
            foreach (var pending in orders.PendingOrders) _ = ProcessProductionOrderAsync(pending, trigger);
            // Includes consumables: recover a lost native-confirmation callback from saved server proof, never grant confirmed history.
            foreach (var confirmed in orders.ConfirmedOrders) _ = ProcessProductionOrderAsync(confirmed, trigger);
        }

        private void InvalidateProduction(string reason)
        {
            productionInvalidated = true;
            productionServerReady = false;
            productionAccountToken = null;
            productionRestoreOrders?.TrySetResult(null);
            Report("Production purchase scope changed: " + reason + ". Relaunch for the current account; orders retained.");
        }

        private void ProductionDisconnected()
        {
            productionRestoreOrders?.TrySetResult(null);
            if (!productionInvalidated && CloudServices.ApplePurchaseRecovery.SessionMatches(productionOwner, productionSession, "production"))
                productionRevision = storeRevision; // Reconnect keeps owner/profile; old awaited callbacks still fail their captured revision.
        }

        private async Task RestoreProductionNoAdsAsync()
        {
            if (!GeneralRestoreAvailable || purchaseBusy || ordinaryPaymentPending || processing.Count != 0 || confirming.Count != 0) return;
            string owner = productionOwner; long session = productionSession; long revision = storeRevision;
            restoreBusy = true; productionRestoreRequested = true; recoveryTrigger = "restore_button";
            BeginRestoreFeedback(owner, session, revision);
            try
            {
                if (!await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(owner, session) || !ProductionReady(owner, session, revision) ||
                    !CloudServices.PlayerWallet.AdsRemoved) throw new InvalidOperationException("Existing same-account cloud No Ads required.");
                var completion = new TaskCompletionSource<UnityEngine.Purchasing.Orders>();
                productionRestoreOrders = completion;
                controller.RestoreTransactions((success, error) =>
                {
                    if (!productionRestoreRequested || !ReferenceEquals(productionRestoreOrders, completion)) return;
                    if (!success || !ProductionReady(owner, session, revision)) { completion.TrySetResult(null); return; }
                    try { fetchBusy = true; controller.FetchPurchases(); }
                    catch { fetchBusy = false; completion.TrySetResult(null); }
                });
                var task = completion.Task;
if (await Task.WhenAny(task, Task.Delay(60000)) != task) throw new InvalidOperationException("Native restore response unavailable.");
                var orders = await task;
                if (orders == null || !ProductionReady(owner, session, revision) ||
                    orders.ConfirmedOrders.Count(CloudOwnedConfirmedOrderMatches) != 1 ||
                    !await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(owner, session) || !ProductionReady(owner, session, revision) ||
                    !CloudServices.PlayerWallet.AdsRemoved) throw new InvalidOperationException("Native/cloud No Ads restore not established.");
                PublishRestoreFeedback(PurchaseFeedbackState.Success);
                Report("No Ads restored from confirmed Apple history and existing same-account cloud ownership. No grants or confirmations.");
            }
            catch (Exception) { PublishRestoreFeedback(PurchaseFeedbackState.Failed); Report("Restore not completed; existing ownership and pending orders preserved. Nothing charged."); }
            finally { productionRestoreRequested = false; productionRestoreOrders = null; restoreBusy = false; fetchBusy = false; }
        }
    }
}
