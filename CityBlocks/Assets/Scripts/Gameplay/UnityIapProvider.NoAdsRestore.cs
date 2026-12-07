using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Gameplay
{
    public sealed partial class UnityIapProvider
    {
        private bool validatedRestoreSelected;
        private bool validatedRestoreBusy;
        private bool validatedRestoreInvalidated;
        private bool validatedRestoreAttempted;
        private bool validatedRestoreFetchRequested;
        private bool validatedRestoreConfirmStarted;
        private bool validatedRestoreCloudOnly;
        private string validatedRestoreOwner;
        private string validatedRestoreEnvironment;
        private long validatedRestoreSession;
        private long validatedRestoreRevision;
        private CloudServices.ApplePurchaseRecovery.Entry validatedRestoreProof;
        private UnityEngine.Purchasing.Order validatedRestoreOrder;
        private TaskCompletionSource<bool> validatedRestoreProducts;
        private TaskCompletionSource<bool> validatedRestoreNative;
        private TaskCompletionSource<UnityEngine.Purchasing.Order> validatedRestoreOrders;
        private TaskCompletionSource<bool> validatedRestoreConfirmation;

        private bool validatedRestoreRelease;
        internal static bool ReleaseRestoreContextAllowed(bool editor, RuntimePlatform platform, bool development, string environment) =>
            !editor && platform == RuntimePlatform.IPhonePlayer && !development && environment == "production";

        private bool ReleaseRestoreSessionReady(string owner, long session, long revision) => !storePriceSelected && !destroyed &&
            revision == storeRevision && ReleaseRestoreContextAllowed(Application.isEditor, Application.platform,
                Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
            CloudServices.ApplePurchaseRecovery.ReleaseRestoreSessionMatches(owner, session, CloudServices.CloudBootstrap.EnvironmentName);

        internal bool ValidatedRestoreSelected => validatedRestoreSelected;
        internal bool CanStartValidatedRestore => !bundleSandboxSelected && !mediumSandboxSelected && !smallSandboxSelected && !validatedRestoreSelected && !reconciliationSelected && !retainedInspectionSelected &&
            !nativePreflight && !sandboxNoAds && controller == null && offersById.Count == 0 && !purchaseBusy && !fetchBusy &&
            !restoreBusy && !receiptRefreshBusy && processing.Count == 0 && !destroyed && CloudServices.ConnectivityService.IsOnline &&
            ((PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
                NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision)) ||
                ReleaseRestoreSessionReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision));

        private bool ValidatedRestoreReady() => validatedRestoreSelected && !validatedRestoreInvalidated && !destroyed &&
            CloudServices.ConnectivityService.IsOnline && validatedRestoreEnvironment == CloudServices.CloudBootstrap.EnvironmentName &&
            (validatedRestoreRelease ? ReleaseRestoreSessionReady(validatedRestoreOwner, validatedRestoreSession, validatedRestoreRevision) :
                PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, validatedRestoreEnvironment) &&
                NativeReady(validatedRestoreOwner, validatedRestoreSession, validatedRestoreRevision));

        private bool validatedRestorePresentResult;

        /// <summary>True only while general checkout owns a connected catalog (future release path).</summary>
        private bool GeneralRestoreAvailable => !bundleSandboxSelected && !mediumSandboxSelected && !smallSandboxSelected && !storePriceSelected &&
            !validatedRestoreSelected && !reconciliationSelected && !retainedInspectionSelected && !nativePreflight && !sandboxNoAds &&
            controller != null && connected && productsReady && !restoreBusy && !fetchBusy && offersById.Values.Any(o => o != null && o.CheckoutEnabled) &&
            (!productionCheckoutSelected || (!purchaseBusy && !ordinaryPaymentPending && processing.Count == 0 && confirming.Count == 0)) &&
            NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision);

        /// <summary>Settings ▸ Restore Purchases availability. False whenever another native mode owns this launch.</summary>
        public bool CanRestoreFromSettings => CanStartValidatedRestore || GeneralRestoreAvailable;

        /// <summary>
        /// Apple-required Restore Purchases action. Routes to general native restore when checkout is live, otherwise to the
        /// existing No Ads restore (saved proof or existing cloud ownership). Never purchases, redeems a new transaction or grants.
        /// </summary>
        public async Task RestoreFromSettingsAsync()
        {
            if (GeneralRestoreAvailable) { RestorePurchases(); return; }
            if (!CanStartValidatedRestore) { Report("Restore Purchases unavailable in this launch/state. Nothing started."); return; }
            validatedRestorePresentResult = true;
            BeginRestoreFeedback(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision);
            await RestoreValidatedNoAdsAsync(true);
        }

        private void AbortValidatedRestore(string reason)
        {
            if (validatedRestorePresentResult) PublishRestoreFeedback(PurchaseFeedbackState.Failed);
            validatedRestoreInvalidated = true;
            validatedRestoreProducts?.TrySetResult(false);
            validatedRestoreNative?.TrySetResult(false);
            validatedRestoreOrders?.TrySetResult(null);
            validatedRestoreConfirmation?.TrySetResult(false);
            Report("Same-install restore stopped: " + reason + ". Original proof/orders retained; no automatic retry or redemption.");
        }

        private static bool RestoreTransactionMatches(string transaction, string original, string token,
            CloudServices.ApplePurchaseRecovery.Entry proof) => proof != null && !string.IsNullOrEmpty(transaction) &&
            !string.IsNullOrEmpty(proof.transaction) && !string.IsNullOrEmpty(token) &&
            (transaction == proof.transaction || original == proof.transaction) && token == proof.accountToken;

        private static bool ValidatedRestoreOrderMatches(UnityEngine.Purchasing.Order order, CloudServices.ApplePurchaseRecovery.Entry proof)
        {
            if (order?.Info?.Apple == null || order.Info.Apple.StoreName != "AppleAppStore" ||
                order.Info.Apple.OwnershipType != UnityEngine.Purchasing.OwnershipType.Purchased ||
                !RestoreTransactionMatches(order.Info.TransactionID, order.Info.Apple.OriginalTransactionID,
                    order.Info.Apple.AppAccountToken?.ToString(), proof)) return false;
            var items = order.CartOrdered?.Items()?.ToList();
            return items != null && items.Count == 1 && items[0].Quantity == 1 && items[0].Product?.definition != null &&
                items[0].Product.definition.id == PreflightProductId && items[0].Product.definition.storeSpecificId == PreflightProductId &&
                items[0].Product.definition.type == UnityEngine.Purchasing.ProductType.NonConsumable;
        }

        // This checks native order shape, not transaction-to-Unity-owner attribution.
        // Cloud-only recovery NEVER grants, redeems, binds a transaction, or confirms a pending order.
        private static bool CloudOwnedConfirmedOrderMatches(UnityEngine.Purchasing.Order order)
        {
            if (!(order is UnityEngine.Purchasing.ConfirmedOrder) || order.Info?.Apple == null ||
                order.Info.Apple.StoreName != "AppleAppStore" ||
                order.Info.Apple.OwnershipType != UnityEngine.Purchasing.OwnershipType.Purchased ||
                string.IsNullOrWhiteSpace(order.Info.TransactionID)) return false;
            var items = order.CartOrdered?.Items()?.ToList();
            return items != null && items.Count == 1 && items[0].Quantity == 1 && items[0].Product?.definition != null &&
                items[0].Product.definition.id == PreflightProductId && items[0].Product.definition.storeSpecificId == PreflightProductId &&
                items[0].Product.definition.type == UnityEngine.Purchasing.ProductType.NonConsumable;
        }

        private static bool CloudOwnedRecoveryEligible(bool hasLocalProof, bool hasRetainedHistory, bool nativeConfirmed) =>
            !hasLocalProof && !hasRetainedHistory && nativeConfirmed;

        private bool CurrentRestoreOrderMatches(UnityEngine.Purchasing.Order order) => validatedRestoreCloudOnly
            ? (validatedRestoreRelease ? validatedRestoreProof == null && order is UnityEngine.Purchasing.ConfirmedOrder :
                CloudOwnedRecoveryEligible(validatedRestoreProof != null, CloudServices.ApplePurchaseRecovery.HasRetainedNoAdsHistory(),
                    order is UnityEngine.Purchasing.ConfirmedOrder)) && CloudOwnedConfirmedOrderMatches(order)
            : ReferenceEquals(validatedRestoreProof, CloudServices.ApplePurchaseRecovery.ValidatedNoAdsRestoreProof(validatedRestoreOwner, validatedRestoreEnvironment)) &&
                ValidatedRestoreOrderMatches(order, validatedRestoreProof);

        private static bool MayFinishRestoredPending(bool proofConfirmed, string transaction, string proofTransaction) =>
            !proofConfirmed || (!string.IsNullOrEmpty(transaction) && transaction != proofTransaction);

        private static bool TryBeginRestoreConfirmation(bool cloudOnly, bool hasProof, bool hasPending, ref bool started)
        {
            if (cloudOnly || !hasProof || !hasPending || started) return false;
            started = true;
            return true;
        }

        internal enum ValidatedRestoreResult{ ScopeOrOrderChanged, WalletUnavailable, CloudEntitlementMissing, AlreadyConfirmed, PendingInconsistent, AwaitingConfirmation }

        // Test seam for ordering only: native restore/order matching are completed before this stage.
        private static async Task<ValidatedRestoreResult> VerifyValidatedRestoreAsync(bool nativeConfirmed, bool mayConfirm,
            Func<bool> current, Func<bool> exactOrder, Func<Task<bool>> freshWallet, Func<bool> cloudOwned, Action confirm)
        {
            if (!current() || !exactOrder()) return ValidatedRestoreResult.ScopeOrOrderChanged;
            if (!await freshWallet()) return ValidatedRestoreResult.WalletUnavailable;
            if (!current() || !exactOrder()) return ValidatedRestoreResult.ScopeOrOrderChanged;
            if (!cloudOwned()) return ValidatedRestoreResult.CloudEntitlementMissing;
            if (!current() || !exactOrder()) return ValidatedRestoreResult.ScopeOrOrderChanged;
            if (nativeConfirmed) return ValidatedRestoreResult.AlreadyConfirmed;
            if (!mayConfirm) return ValidatedRestoreResult.PendingInconsistent;
            confirm();
            return ValidatedRestoreResult.AwaitingConfirmation;
        }

        private async Task<bool> WaitValidatedRestoreStep(Task task)
        {
            if (await Task.WhenAny(task, Task.Delay(Math.Max(1, reconciliationWaitSeconds) * 1000)) != task)
            { AbortValidatedRestore("stage timed out"); return false; }
            await task;
            if (!ValidatedRestoreReady()) { AbortValidatedRestore("scope/connectivity no longer valid"); return false; }
            return true;
        }

        internal async Task RestoreValidatedNoAdsAsync(bool acknowledged)
        {
            if (!acknowledged || !CanStartValidatedRestore)
            { Report("Restore requires explicit acknowledgement, an online verified account/environment, and no selected native mode. Nothing started."); return; }
            // This launch can never be converted into checkout, reconciliation, preflight or a second restore.
            validatedRestoreRelease = ReleaseRestoreContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild,
                CloudServices.CloudBootstrap.EnvironmentName);
            validatedRestoreSelected = true;
validatedRestoreBusy = true;
            validatedRestoreOwner = CloudServices.AccountService.PlayerId;
            validatedRestoreEnvironment = CloudServices.CloudBootstrap.EnvironmentName;
            validatedRestoreSession = CloudServices.AccountService.SessionRevision;
            validatedRestoreRevision = storeRevision;
            try
            {
                validatedRestoreProof = validatedRestoreRelease ? null :
                    CloudServices.ApplePurchaseRecovery.ValidatedNoAdsRestoreProof(validatedRestoreOwner, validatedRestoreEnvironment);
                if (validatedRestoreProof == null)
                {
                    if (!validatedRestoreRelease && CloudServices.ApplePurchaseRecovery.HasRetainedNoAdsHistory())
                    { AbortValidatedRestore("retained No Ads history lacks unique original-account proof; it will not be bypassed"); return; }
                    validatedRestoreCloudOnly = true;
Report("No local No Ads history. Checking existing cloud ownership; this cannot grant or finish pending purchases.");
                    var ownership = CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(validatedRestoreOwner, validatedRestoreSession);
                    if (!await WaitValidatedRestoreStep(ownership) || !await ownership || !CloudServices.PlayerWallet.AdsRemoved)
                    { AbortValidatedRestore("fresh signed-in cloud account does not establish existing No Ads ownership"); return; }
                }
                var offers = Resources.LoadAll<StoreOfferDefinition>(OffersResourcesPath).Where(SandboxOfferMatches).ToList();
                if (offers.Count != 1) { AbortValidatedRestore("No Ads mapping unavailable or ambiguous"); return; }
                offersById.Add(PreflightProductId, offers[0]);
                pendingCatalog = new UnityEngine.Purchasing.CatalogProvider();
                pendingCatalog.AddProduct(PreflightProductId, UnityEngine.Purchasing.ProductType.NonConsumable);
                validatedRestoreProducts = new TaskCompletionSource<bool>();
                validatedRestoreNative = new TaskCompletionSource<bool>();
                validatedRestoreOrders = new TaskCompletionSource<UnityEngine.Purchasing.Order>();
                validatedRestoreConfirmation = new TaskCompletionSource<bool>();
                Report(validatedRestoreCloudOnly
                    ? "Preparing existing cloud No Ads recovery with confirmed native orders only. No grant/redemption; Apple restore may prompt."
                    : "Preparing same-install No Ads restore using saved validation. No purchase/redemption. Apple restore may prompt.");
                if (!await WaitValidatedRestoreStep(InitializeStore()) ||
                    !await WaitValidatedRestoreStep(validatedRestoreProducts.Task) || !await validatedRestoreProducts.Task) return;
                if (!ValidatedRestoreReady() || validatedRestoreAttempted) return;
                validatedRestoreAttempted = true; // Consume BEFORE the native call; never reset in this launch.
                restoreBusy = true;
                Report(validatedRestoreCloudOnly
                    ? "Native No Ads restore requested once. Existing cloud ownership only; no pending confirmation or server redemption."
                    : "Native No Ads restore requested once. Saved proof reused; no server redemption.");
                controller.RestoreTransactions((success, error) =>
                {
                    if (!ValidatedRestoreReady() || validatedRestoreNative.Task.IsCompleted) return;
                    restoreBusy = false;
                    if (!success) { AbortValidatedRestore("native restore failed"); return; }
                    validatedRestoreNative.TrySetResult(true);
                });
                if (!await WaitValidatedRestoreStep(validatedRestoreNative.Task) || !await validatedRestoreNative.Task) return;
                validatedRestoreFetchRequested = true;
                fetchBusy = true;
                controller.FetchPurchases();
                if (!await WaitValidatedRestoreStep(validatedRestoreOrders.Task)) return;
                validatedRestoreOrder = await validatedRestoreOrders.Task;
                if (validatedRestoreOrder == null) { AbortValidatedRestore("native restored order not uniquely matched"); return; }
                Report(validatedRestoreCloudOnly
                    ? "Confirmed native No Ads order observed. Rechecking existing cloud ownership independently; no transaction-owner link is claimed."
                    : "Native restore callback succeeded; original token/order matched. Checking fresh same-account cloud No Ads separately.");
                var pending = validatedRestoreOrder as UnityEngine.Purchasing.PendingOrder;
                var verification = VerifyValidatedRestoreAsync(validatedRestoreOrder is UnityEngine.Purchasing.ConfirmedOrder,
                    !validatedRestoreCloudOnly && validatedRestoreProof != null && pending != null &&
                        MayFinishRestoredPending(validatedRestoreProof.confirmed, pending.Info.TransactionID, validatedRestoreProof.transaction),
                    ValidatedRestoreReady,
                    () => CurrentRestoreOrderMatches(validatedRestoreOrder),
                    () => CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(validatedRestoreOwner, validatedRestoreSession),
                    () => CloudServices.PlayerWallet.AdsRemoved,
                    () =>
                    {
                        if (!TryBeginRestoreConfirmation(validatedRestoreCloudOnly, validatedRestoreProof != null, pending != null,
                            ref validatedRestoreConfirmStarted)) throw new InvalidOperationException("Restore confirmation unavailable");
                        controller.ConfirmPurchase(pending); // Never confirms an already-confirmed original transaction again.
                    });
                if (!await WaitValidatedRestoreStep(verification)) return;
                var result = await verification;
                if (result == ValidatedRestoreResult.AlreadyConfirmed)
                {
                    Report(validatedRestoreCloudOnly
                        ? "CLOUD-OWNED NO ADS RECOVERY VERIFIED: existing signed-in cloud entitlement refreshed; native No Ads order already confirmed. No local proof required, grant, redemption, or confirmation. Native-to-cloud transaction ownership NOT established."
                        : "SAME-INSTALL NO ADS RESTORE VERIFIED: native existing order confirmed; fresh same-account cloud entitlement present. No purchase, redemption or repeat confirmation.");
                    if (validatedRestorePresentResult) PublishRestoreFeedback(PurchaseFeedbackState.Success);
                    return;
                }
                if (result != ValidatedRestoreResult.AwaitingConfirmation)
                { AbortValidatedRestore("fresh entitlement/order check did not complete: " + result); return; }
                if (!await WaitValidatedRestoreStep(validatedRestoreConfirmation.Task) || !await validatedRestoreConfirmation.Task) return;
                Report("SAME-INSTALL NO ADS RESTORE VERIFIED: restored pending order finished using saved validation and fresh cloud entitlement. No purchase or redemption.");
                if (validatedRestorePresentResult) PublishRestoreFeedback(PurchaseFeedbackState.Success);
            }
            catch (Exception exception) { AbortValidatedRestore("operation blocked: " + exception.GetType().Name); }
            finally
            {
                validatedRestoreBusy = false; restoreBusy = false; fetchBusy = false;
                // Any path that ended without verified success presents "nothing restored" (no-op after Success).
                if (validatedRestorePresentResult) PublishRestoreFeedback(PurchaseFeedbackState.Failed);
            }
        }

        private void ValidatedRestoreConnected()
        {
            if (!ValidatedRestoreReady()) return;
            controller.FetchProductsWithNoRetries(new List<UnityEngine.Purchasing.ProductDefinition>
            { new UnityEngine.Purchasing.ProductDefinition(PreflightProductId, UnityEngine.Purchasing.ProductType.NonConsumable) });
        }

        private void ValidatedRestoreProductsFetched(List<UnityEngine.Purchasing.Product> products)
        {
            if (!ValidatedRestoreReady() || validatedRestoreProducts == null || validatedRestoreProducts.Task.IsCompleted) return;
            preflightProductStatus = PreflightMetadataStatus(products);
            productsReady = preflightProductStatus.StartsWith("Available;", StringComparison.Ordinal);
            if (!productsReady) { AbortValidatedRestore("native No Ads metadata unavailable/mismatched"); return; }
            validatedRestoreProducts.TrySetResult(true); // No automatic purchase fetch or recovery here.
        }

        private void ValidatedRestorePurchasesFetched(UnityEngine.Purchasing.Orders orders)
        {
            if (!ValidatedRestoreReady() || !validatedRestoreFetchRequested || validatedRestoreOrders == null || validatedRestoreOrders.Task.IsCompleted) return;
            fetchBusy = false;
            if (orders == null) { AbortValidatedRestore("native order read-back missing"); return; }
            var all = new List<UnityEngine.Purchasing.Order>();
            if (orders.PendingOrders != null) all.AddRange(orders.PendingOrders);
            if (orders.ConfirmedOrders != null) all.AddRange(orders.ConfirmedOrders);
            // Any extra No Ads history remains ambiguous; pending orders require saved validated proof.
            var noAds = all.Where(o => o?.CartOrdered?.Items()?.Any(i => i.Product?.definition?.id == PreflightProductId) == true).ToList();
            if (noAds.Count != 1 || !CurrentRestoreOrderMatches(noAds[0]))
            { AbortValidatedRestore("No Ads order not unique or required proof/confirmed ownership unavailable"); return; }
            validatedRestoreOrders.TrySetResult(noAds[0]);
        }

        private void ValidatedRestoreConfirmed(UnityEngine.Purchasing.Order order)
        {
            if (validatedRestoreCloudOnly || validatedRestoreProof == null || !ValidatedRestoreReady() || !validatedRestoreConfirmStarted || validatedRestoreConfirmation == null ||
                validatedRestoreConfirmation.Task.IsCompleted || validatedRestoreOrder == null ||
                order?.Info?.TransactionID != validatedRestoreOrder.Info.TransactionID) return;
            if (!(order is UnityEngine.Purchasing.ConfirmedOrder) || !ValidatedRestoreOrderMatches(order, validatedRestoreProof))
            { AbortValidatedRestore("native confirmation failed or mismatched"); return; }
            if (!validatedRestoreProof.confirmed)
            {
                validatedRestoreProof.confirmed = true;
                CloudServices.ApplePurchaseRecovery.Save(); // Existing validated proof only; no new entry or grant.
            }
            validatedRestoreConfirmation.TrySetResult(true);
        }
    }
}
