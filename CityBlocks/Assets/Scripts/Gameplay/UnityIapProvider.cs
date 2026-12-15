using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Gameplay
{
    /// <summary>Apple IAP bridge. Ordinary checkout requires exact production scope, StoreKit 2, native metadata and the signed-purchase backend.</summary>
    public sealed partial class UnityIapProvider : MonoBehaviour
{
        private const string OffersResourcesPath = "StoreOffers";
        private static UnityIapProvider instance;
        private readonly Dictionary<string, StoreOfferDefinition> offersById = new Dictionary<string, StoreOfferDefinition>();
        private readonly HashSet<string> processing = new HashSet<string>();
        private readonly HashSet<string> confirming = new HashSet<string>();
        private UnityEngine.Purchasing.StoreController controller;
        private UnityEngine.Purchasing.CatalogProvider pendingCatalog;
        private bool connected;
        private bool productsReady;
        private bool fetchBusy;
        private bool restoreBusy;
        private bool purchaseBusy;
        private bool ordinaryPaymentPending;
        private bool destroyed;
private long storeRevision;
        private string recoveryTrigger = "resume"; // Cold-start redelivery is part of session resume/recovery.
        private string refreshedReceipt;
        private bool receiptRefreshBusy;
        private Task<string> firstRedemptionReceiptTask;

        private static Task<string> RequestFreshReceiptAsync(Action<Action<string>, Action<string>> refresh,
            Func<bool> sessionMatches, Action<string> recordStage)
        {
            var completion = new TaskCompletionSource<string>();
            if (!sessionMatches()) { completion.SetResult(null); return completion.Task; }
            try
            {
                refresh(receipt =>
                {
                    if (completion.Task.IsCompleted) return;
                    try
                    {
                        if (!sessionMatches())
                        { recordStage("receipt_session_changed"); completion.TrySetResult(null); return; }
                        string fresh;
                        try { fresh = CloudServices.ApplePurchaseRecovery.AppReceipt(receipt, null, null); }
                        catch { recordStage("receipt_format_invalid"); completion.TrySetResult(null); return; }
                        recordStage("receipt_refreshed");
                        completion.TrySetResult(fresh);
                    }
                    catch (Exception exception) { completion.TrySetException(exception); }
                }, error =>
                {
                    if (completion.Task.IsCompleted) return;
                    try
                    {
                        recordStage(sessionMatches() ? "receipt_refresh_failed" : "receipt_session_changed");
                        completion.TrySetResult(null); // Never store or display Apple's error payload.
                    }
                    catch (Exception exception) { completion.TrySetException(exception); }
                });
            }
            catch (Exception)
            {
                if (!completion.Task.IsCompleted)
                {
                    try { recordStage("receipt_refresh_failed"); completion.TrySetResult(null); }
                    catch (Exception exception) { completion.TrySetException(exception); }
                }
            }
            return completion.Task;
        }

        private async Task<string> FreshReceiptForFirstRedemptionAsync(CloudServices.ApplePurchaseRecovery.Entry entry,
            string owner, long session, long revision)
        {
            if (entry == null || entry.validated || entry.redemptionStarted || nativePreflight || retainedInspectionSelected ||
                receiptRefreshBusy || firstRedemptionReceiptTask != null || controller?.AppleStoreExtendedPurchaseService == null ||
                !connected || !NativeReady(owner, session, revision)) return null;
            receiptRefreshBusy = true;
            try
            {
                CloudServices.ApplePurchaseRecovery.RecordDiagnostic(entry, "receipt_refresh_started");
                Report("Refreshing Apple's app receipt before FIRST server redemption; Apple may prompt. No cached receipt fallback.");
                firstRedemptionReceiptTask = RequestFreshReceiptAsync(
                    (success, failure) => controller.AppleStoreExtendedPurchaseService.RefreshAppReceipt(success, failure),
                    () => NativeReady(owner, session, revision),
                    stage => CloudServices.ApplePurchaseRecovery.RecordDiagnostic(entry, stage));
                return await firstRedemptionReceiptTask;
            }
            finally { firstRedemptionReceiptTask = null; receiptRefreshBusy = false; }
        }

        private const string PreflightProductId = "cityblocks.noads";
        private bool nativePreflight;
        private bool preflightInvalidated;
        private string preflightOwner;
        private long preflightSession;
        private long preflightRevision;
        private string preflightProductStatus = "Not fetched";
        private string preflightReceiptStatus = "Not inspected — use explicit Refresh Receipt";
        private string nativePreflightStatus = "READ-ONLY — checkout remains closed\nNot started. Connect manually, then explicitly refresh the receipt.";
        private bool sandboxNoAds;
        private bool sandboxInvalidated;
        private bool sandboxAcknowledged;
        private bool sandboxPurchaseAttempted;
        private string sandboxOwner;
        private long sandboxSession;
        private long sandboxRevision;
        private bool retainedInspectionSelected;
        private bool retainedInspectionBusy;
        private string retainedInspectionStatus = "READ-ONLY PURCHASE DIAGNOSTICS — no transactions changed.";
        private bool reconciliationSelected;
        private bool reconciliationBusy;
        private bool reconciliationInvalidated;
        private string reconciliationOwner;
        private long reconciliationSession;
        private long reconciliationRevision;
        private CloudServices.ApplePurchaseRecovery.Entry reconciliationEntry;
        private TaskCompletionSource<UnityEngine.Purchasing.PendingOrder> reconciliationOrderReady;
        [SerializeField, Min(1)] private int reconciliationWaitSeconds = 60;

        internal bool ReconciliationSelected => reconciliationSelected;
        internal bool CanStartReconciliation => !bundleSandboxSelected && !mediumSandboxSelected && !smallSandboxSelected && !validatedRestoreSelected && !reconciliationBusy && !reconciliationSelected && !retainedInspectionSelected && !nativePreflight && !sandboxNoAds &&
            controller == null && !purchaseBusy && !receiptRefreshBusy && !fetchBusy && processing.Count == 0 &&
            PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
            NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision);

        private bool ReconciliationReady() => reconciliationSelected && !reconciliationInvalidated && !destroyed &&
            PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
            NativeReady(reconciliationOwner, reconciliationSession, reconciliationRevision);

        private static bool ReconciliationOrderMatches(UnityEngine.Purchasing.Order order, CloudServices.ApplePurchaseRecovery.Entry entry)
        {
            if (entry == null || order?.Info?.Apple == null || order.Info.TransactionID != entry.transaction ||
                order.Info.Apple.AppAccountToken?.ToString() != entry.accountToken) return false;
            var items = order.CartOrdered?.Items()?.ToList();
            return items != null && items.Count == 1 && items[0].Quantity == 1 && items[0].Product?.definition != null &&
                items[0].Product.definition.id == "cityblocks.noads" && items[0].Product.definition.storeSpecificId == "cityblocks.noads" &&
                items[0].Product.definition.type == UnityEngine.Purchasing.ProductType.NonConsumable;
        }

        private void AbortReconciliationPreparation(string reason)
        {
            reconciliationInvalidated = true;
            reconciliationOrderReady?.TrySetResult(null);
            Report(reason + " Retained order/journal preserved. No automatic retry.");
        }

        internal async Task ReconcileRetainedNoAdsAsync(bool acknowledged)
        {
            if (!acknowledged || !CanStartReconciliation)
            { Report("Reconciliation requires explicit MAY GRANT acknowledgement and a fresh iPhone development session. Relaunch first."); return; }
            reconciliationSelected = true;
            reconciliationBusy = true;
            reconciliationOwner = CloudServices.AccountService.PlayerId;
            reconciliationSession = CloudServices.AccountService.SessionRevision;
            reconciliationRevision = storeRevision;
            try
            {
                reconciliationEntry = CloudServices.ApplePurchaseRecovery.EligibleNoAdsReconciliation(reconciliationOwner, CloudServices.CloudBootstrap.EnvironmentName);
                if (reconciliationEntry == null)
                { Report("No single eligible original-account uncertain No Ads order, or reconciliation already attempted. Nothing submitted."); return; }
                var offers = Resources.LoadAll<StoreOfferDefinition>(OffersResourcesPath).Where(SandboxOfferMatches).ToList();
                if (offers.Count != 1) { Report("Exact No Ads offer unavailable. Nothing submitted."); return; }
                offersById.Add(PreflightProductId, offers[0]);
                pendingCatalog = new UnityEngine.Purchasing.CatalogProvider();
                pendingCatalog.AddProduct(PreflightProductId, UnityEngine.Purchasing.ProductType.NonConsumable);
                reconciliationOrderReady = new TaskCompletionSource<UnityEngine.Purchasing.PendingOrder>();
                Report("Preparing original No Ads order only. No new purchase; native receipt refresh may prompt.");
                var preparation = InitializeStore();
                if (await Task.WhenAny(preparation, Task.Delay(Math.Max(1, reconciliationWaitSeconds) * 1000)) != preparation)
                { AbortReconciliationPreparation("Native connection timed out; no reconciliation submitted."); return; }
                await preparation;
                var pendingTask = reconciliationOrderReady.Task;
                if (await Task.WhenAny(pendingTask, Task.Delay(Math.Max(1, reconciliationWaitSeconds) * 1000)) != pendingTask)
                { AbortReconciliationPreparation("Native order read-back timed out; no reconciliation submitted."); return; }
                var pending = await pendingTask;
                if (pending == null || !ReconciliationReady() || !ReconciliationOrderMatches(pending, reconciliationEntry))
                { Report("Original native pending transaction/token not established. Nothing submitted."); return; }
                receiptRefreshBusy = true;
                var receiptTask = RequestFreshReceiptAsync(
                    (success, failure) => controller.AppleStoreExtendedPurchaseService.RefreshAppReceipt(success, failure),
                    ReconciliationReady, stage => Report("Reconciliation preparation: " + stage + ". No server submission yet."));
                if (await Task.WhenAny(receiptTask, Task.Delay(Math.Max(1, reconciliationWaitSeconds) * 1000)) != receiptTask)
                { AbortReconciliationPreparation("Receipt refresh timed out; no reconciliation submitted."); return; }
                string receipt = await receiptTask;
                receiptRefreshBusy = false;
                if (receipt == null || !ReconciliationReady() || !CloudServices.ApplePurchaseRecovery.RefreshedReceiptMatches(receipt, reconciliationEntry))
                { Report("Fresh receipt does not uniquely match the retained No Ads transaction, or session changed. Nothing submitted."); return; }
                preflightReceiptStatus = "Fresh receipt matches the unique retained No Ads transaction (inclusion only; Economy must validate).";
                bool verified = await CloudServices.ApplePurchaseRecovery.ReconcileNoAdsAsync(reconciliationEntry, receipt,
                    pending.Info.Apple.AppAccountToken?.ToString(), reconciliationSession, ReconciliationReady, acknowledged);
                if (!ReconciliationReady()) { Report("Reconciliation session changed. Original-owner journal retained; no confirmation."); return; }
                if (!verified)
                { Report("Reconciliation not proven; retained without confirmation. " + CloudServices.ApplePurchaseRecovery.DiagnosticSummary(reconciliationEntry)); return; }
                if (!await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(reconciliationOwner, reconciliationSession) ||
                    !ReconciliationReady() || !CloudServices.PlayerWallet.AdsRemoved || !ReconciliationOrderMatches(pending, reconciliationEntry))
                { Report("Server proof saved; fresh same-account cloud No Ads required before native confirmation. Order retained."); return; }
                confirming.Add(reconciliationEntry.transaction);
                controller.ConfirmPurchase(pending);
                if (!reconciliationEntry.confirmed) Report("Reconciliation validated; fresh cloud No Ads present. Waiting for original native confirmation.");
            }
            catch (Exception exception)
            { Report("Reconciliation retained: " + exception.GetType().Name + ". No local grants or automatic retries."); }
            finally { reconciliationBusy = false; receiptRefreshBusy = false; }
        }

        public static UnityIapProvider Instance => instance;
        public string Feedback { get; private set; } = "Checkout is not enabled.";
        internal string NativePreflightStatus => retainedInspectionSelected ? retainedInspectionStatus : nativePreflightStatus;
        internal bool RetainedInspectionSelected => retainedInspectionSelected;
        internal bool CanInspectRetainedPurchase => !bundleSandboxSelected && !mediumSandboxSelected && !smallSandboxSelected && !validatedRestoreSelected && !reconciliationSelected && !retainedInspectionBusy && !nativePreflight && !sandboxNoAds && controller == null &&
            !purchaseBusy && !fetchBusy && !receiptRefreshBusy && processing.Count == 0 && !destroyed &&
            PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
            NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision);

        private bool InspectionSessionMatches(string owner, long session, long revision, string environment) =>
            retainedInspectionSelected && !nativePreflight && !sandboxNoAds && controller == null &&
            environment == CloudServices.CloudBootstrap.EnvironmentName &&
            PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, environment) &&
            NativeReady(owner, session, revision);

        private static string InventoryInspectionSummary(int count, bool hasMore) =>
            "Economy development inventory NO_ADS: " + (hasMore ? "at least " : "") + count +
            (hasMore ? " (additional pages; count incomplete)" : " (filtered read completed)") +
            "\nInventory presence alone does NOT prove which transaction was fulfilled.\nNo redemption, confirmation, grant or cache update performed.";

        internal async Task InspectRetainedPurchaseAsync()
        {
            if (!CanInspectRetainedPurchase)
            {
                // This does not join a purchase/recovery session or connect to Apple. Relaunch first.
                Report("Inspection requires a fresh iPhone Development launch, online sign-in, and no selected native test mode.");
                return;
            }
            retainedInspectionSelected = true;
            retainedInspectionBusy = true;
            string owner = CloudServices.AccountService.PlayerId;
            long session = CloudServices.AccountService.SessionRevision;
            long revision = storeRevision;
            string environment = CloudServices.CloudBootstrap.EnvironmentName;
            string journalSummary = CloudServices.ApplePurchaseRecovery.InspectRetainedNoAds(owner, environment);
            retainedInspectionStatus = "READ-ONLY PURCHASE DIAGNOSTICS\n" + journalSummary + "\nReading current development NO_ADS inventory...";
            try
            {
                var result = await Unity.Services.Economy.EconomyService.Instance.PlayerInventory.GetInventoryAsync(
                    new Unity.Services.Economy.GetInventoryOptions
                    {
                        InventoryItemIds = new List<string> { "NO_ADS" }, ItemsPerFetch = 100
                    });
                if (!InspectionSessionMatches(owner, session, revision, environment))
                { retainedInspectionStatus = "READ-ONLY DIAGNOSTICS INVALIDATED: account/session/environment changed. No inventory result applied."; return; }
                if (result?.PlayersInventoryItems == null)
                { retainedInspectionStatus = "READ-ONLY PURCHASE DIAGNOSTICS\n" + journalSummary + "\nInventory response unavailable; ownership NOT inferred."; return; }
                int count = result.PlayersInventoryItems.Count(item => item != null && item.InventoryItemId == "NO_ADS");
                retainedInspectionStatus = "READ-ONLY PURCHASE DIAGNOSTICS\n" + journalSummary + "\n" + InventoryInspectionSummary(count, result.HasNext);
            }
            catch (Unity.Services.Economy.EconomyException exception)
            {
                retainedInspectionStatus = InspectionSessionMatches(owner, session, revision, environment) ?
                    "READ-ONLY PURCHASE DIAGNOSTICS\n" + journalSummary + "\nInventory read failed: code=" + exception.ErrorCode +
                    ". Original purchase outcome is still unknown; nothing modified." : "READ-ONLY DIAGNOSTICS INVALIDATED: session changed.";
            }
            catch (Exception exception)
            {
                retainedInspectionStatus = InspectionSessionMatches(owner, session, revision, environment) ?
                    "READ-ONLY PURCHASE DIAGNOSTICS\n" + journalSummary + "\nInventory read blocked: " + exception.GetType().Name +
                    ". No service payload or credentials displayed." : "READ-ONLY DIAGNOSTICS INVALIDATED: session changed.";
            }
            finally { retainedInspectionBusy = false; }
        }

        internal bool NativePreflightStarted => nativePreflight;
        internal bool CanRefreshPreflightReceipt => nativePreflight && !receiptRefreshBusy && connected && PreflightReady();
        internal bool SandboxNoAdsStarted => sandboxNoAds;
        internal bool CanBuySandboxNoAds => sandboxNoAds && !sandboxPurchaseAttempted && !purchaseBusy && !fetchBusy &&
            !receiptRefreshBusy && processing.Count == 0 && connected && productsReady && SandboxReady();
        internal bool CanRefreshSandboxReceipt => sandboxNoAds && !receiptRefreshBusy && connected && SandboxReady();

        private bool SandboxReady() => sandboxAcknowledged && !nativePreflight && !sandboxInvalidated &&
            PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
            NativeReady(sandboxOwner, sandboxSession, sandboxRevision);

        private static bool SandboxOfferMatches(StoreOfferDefinition offer) => offer != null &&
            CloudServices.ApplePurchaseRecovery.SupportedOffer(offer) && offer.productId == PreflightProductId &&
            offer.appleProductId == PreflightProductId && offer.economyPurchaseId == "RMP_NOADS" && offer.noAdsOffer && offer.nonConsumable;

        private static bool SandboxGrantMatches(string economyId, string product, List<CloudServices.ApplePurchaseRecovery.Reward> rewards) =>
            economyId == "RMP_NOADS" && product == PreflightProductId && rewards != null && rewards.Count == 1 &&
            rewards[0] != null && rewards[0].id == "NO_ADS" && rewards[0].amount == 1 && rewards[0].inventory;

        private async Task<bool> ValidateSandboxDefinitionAsync()
        {
            if (!SandboxReady()) return false;
            try
            {
                await Unity.Services.Economy.EconomyService.Instance.Configuration.SyncConfigurationAsync();
                if (!SandboxReady()) return false;
                var definition = Unity.Services.Economy.EconomyService.Instance.Configuration.GetRealMoneyPurchase("RMP_NOADS");
                if (definition?.StoreIdentifiers?.AppleAppStore != PreflightProductId || definition.Rewards == null) return false;
                var rewards = definition.Rewards.Select(r => new CloudServices.ApplePurchaseRecovery.Reward
                {
                    id = r.Item.GetReferencedConfigurationItem().Id, amount = r.Amount,
                    inventory = r.Item.GetReferencedConfigurationItem() is Unity.Services.Economy.Model.InventoryItemDefinition
                }).ToList();
                return SandboxGrantMatches(definition.Id, definition.StoreIdentifiers.AppleAppStore, rewards);
            }
            catch (Exception exception) { Report("Sandbox catalog check blocked: " + exception.GetType().Name + ". No purchase started."); return false; }
        }

        internal async Task StartNoAdsSandboxAsync(bool acknowledged)
        {
            if (bundleSandboxSelected) { Report("Large/Mega Sandbox owns this launch. Relaunch; no mode conversion."); return; }
            if (mediumSandboxSelected) { Report("Medium Sandbox owns this launch. Relaunch; no mode conversion."); return; }
            if (smallSandboxSelected || storePriceSelected){ Report("Another native mode owns this launch. Relaunch; no mode conversion."); return; }
            if (validatedRestoreSelected){ Report("Same-install restore owns this launch; no Sandbox purchase mode. Relaunch to change modes."); return; }
            if (!acknowledged || !PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName))
            { Report("Sandbox test blocked. Acknowledge your Apple Sandbox tester on an iPhone Development Build."); return; }
            if (reconciliationSelected || retainedInspectionSelected || nativePreflight || sandboxNoAds || controller != null || offersById.Count != 0)
            { Report("A test mode/catalog is already active. Relaunch to select Sandbox; read-only mode cannot be converted."); return; }
            sandboxNoAds = true;
            sandboxAcknowledged = true;
            if (!await CloudServices.CloudBootstrap.EnsureSignedInAsync() || destroyed)
            { Report("Sandbox test needs online sign-in. Relaunch to retry."); return; }
            sandboxOwner = CloudServices.AccountService.PlayerId;
            sandboxSession = CloudServices.AccountService.SessionRevision;
            sandboxRevision = storeRevision;
            if (!SandboxReady() || !await ValidateSandboxDefinitionAsync() || !SandboxReady())
            { Report("Sandbox blocked: project/session/routing or exact RMP_NOADS → NO_ADS x1 inventory mapping failed."); return; }
            var offers = Resources.LoadAll<StoreOfferDefinition>(OffersResourcesPath).Where(SandboxOfferMatches).ToList();
            if (offers.Count != 1) { Report("Sandbox No Ads offer missing/duplicated. No store connection."); return; }
            offersById.Add(PreflightProductId, offers[0]);
            pendingCatalog = new UnityEngine.Purchasing.CatalogProvider();
            pendingCatalog.AddProduct(PreflightProductId, UnityEngine.Purchasing.ProductType.NonConsumable);
            Report("Sandbox mapping verified: NO_ADS inventory x1. Connecting only No Ads; general checkout stays closed.");
            await InitializeStore();
        }

        internal async Task BuySandboxNoAdsAsync(bool acknowledged)
        {
            if (!acknowledged || !CanBuySandboxNoAds)
            { Report("Sandbox buy blocked: acknowledge tester, await native readiness, and use only one attempt per launch."); return; }
            await PurchaseAsync(PreflightProductId, true);
        }

        private static bool PreflightContextAllowed(bool editor, RuntimePlatform platform, bool development, string environment) =>
            !editor && platform == RuntimePlatform.IPhonePlayer && development && environment == "development";

        private bool PreflightReady() => nativePreflight && !preflightInvalidated &&
            PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
            NativeReady(preflightOwner, preflightSession, preflightRevision);

        internal async Task StartNoAdsPreflightAsync()
        {
            if (bundleSandboxSelected) { Report("Large/Mega Sandbox owns this launch. Relaunch to change modes."); return; }
            if (mediumSandboxSelected) { Report("Medium Sandbox owns this launch. Relaunch to change modes."); return; }
            if (smallSandboxSelected){ Report("Small Sandbox owns this launch. Relaunch to change modes."); return; }
            if (validatedRestoreSelected){ Report("Same-install restore owns this launch; relaunch before selecting preflight."); return; }
            if (!PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName))
            { Report("Preflight blocked: requires an iPhone Development Build using development."); return; }
            if (storePriceSelected || reconciliationSelected || retainedInspectionSelected || nativePreflight || sandboxNoAds || controller != null || offersById.Count != 0)
            { Report("Preflight already started or another catalog is active. Relaunch; no second store handler created."); return; }
            // One-way read-only mode for this launch, established BEFORE any connection or callback.
            nativePreflight = true;
            if (!await CloudServices.CloudBootstrap.EnsureSignedInAsync() || destroyed)
            { Report("Preflight requires online sign-in. Relaunch to retry."); return; }
            preflightOwner = CloudServices.AccountService.PlayerId;
            preflightSession = CloudServices.AccountService.SessionRevision;
            preflightRevision = storeRevision;
            if (!PreflightReady())
            { Report("Preflight blocked by project/account/development routing checks. Relaunch to retry."); return; }
            Report("Connecting read-only to Apple for No Ads. No purchase, redemption or confirmation.");
            await InitializeStore();
        }

        private static string ReceiptFormatStatus(string receipt)
        {
            if (string.IsNullOrWhiteSpace(receipt)) return "Missing";
            try
            {
                CloudServices.ApplePurchaseRecovery.AppReceipt(receipt, null, null);
                return "Base64 ASN.1 format available (NOT server validation)";
            }
            catch { return "Wrong/unsupported format (NOT server validation)"; }
        }

        private void InspectPreflightOrder(UnityEngine.Purchasing.Order order)
        {
            if (!PreflightReady()) return;
            preflightReceiptStatus = ReceiptFormatStatus(order?.Info?.Apple?.AppReceipt);
            Report("Native order observed read-only; retained without redemption, grants or confirmation.");
        }

        internal void RefreshPreflightReceipt()
        {
            if (!CanRefreshPreflightReceipt || controller?.AppleStoreExtendedPurchaseService == null)
            { Report("Preflight receipt refresh unavailable. Connect first; changed sessions require relaunch."); return; }
            receiptRefreshBusy = true;
            Report("Refreshing app receipt explicitly; Apple may show a sign-in prompt.");
            try
            {
                controller.AppleStoreExtendedPurchaseService.RefreshAppReceipt(receipt =>
                {
                    receiptRefreshBusy = false;
                    if (!PreflightReady()) return;
                    preflightReceiptStatus = ReceiptFormatStatus(receipt);
                    Report("Read-only receipt refresh finished. No purchase fetch, redemption or confirmation.");
                }, error =>
                {
                    receiptRefreshBusy = false;
                    if (PreflightReady()) Report("Native receipt refresh failed. No receipt, credentials or service payload logged.");
                });
            }
            catch (Exception exception)
            { receiptRefreshBusy = false; Report("Preflight receipt refresh blocked: " + exception.GetType().Name); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { instance = null; StorePricesChanged = null; PurchaseFeedbackChanged = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void CreateProvider()
        {
#if UNITY_EDITOR
            if (CityBlocks.Testing.SyntheticLevelTestIsolation.IsActive) return;
#endif
            if (instance != null) return;
            var providerObject = new GameObject("Unity IAP Provider");
            DontDestroyOnLoad(providerObject);
            instance = providerObject.AddComponent<UnityIapProvider>();
        }

        private async void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
            DontDestroyOnLoad(gameObject);
            PowerUpStore.PurchaseRequested += Purchase;
            CloudServices.ConnectivityService.PurchaseRecoveryRequested += CheckPendingPurchases;
            CloudServices.AccountService.SessionChanged += OnCloudSessionChanged;
            if (!Application.isEditor && !Debug.isDebugBuild && Application.platform == RuntimePlatform.IPhonePlayer)
            {
                if (await CloudServices.CloudBootstrap.Ready && !destroyed) await TryInitializeProductionCheckoutAsync();
                return;
            }
            LoadCatalog();
if (offersById.Count == 0)
            {
                Debug.Log("[IAP] Checkout is disabled. No native store connection or automatic redemption.");
                return;
            }
            await InitializeStore();
        }

        private void LoadCatalog()
        {
            var offers = Resources.LoadAll<StoreOfferDefinition>(OffersResourcesPath);
            var catalog = new UnityEngine.Purchasing.CatalogProvider();
            foreach (var offer in offers)
            {
                // Starter eligibility, legacy coin packs and the global checkout gate all fail closed.
                if (!CloudServices.ApplePurchaseRecovery.SupportedOffer(offer) || !offer.CheckoutEnabled) continue;
                if (offersById.ContainsKey(offer.productId)) throw new InvalidOperationException("Duplicate IAP product ID.");
                offersById.Add(offer.productId, offer);
                var type = offer.nonConsumable ? UnityEngine.Purchasing.ProductType.NonConsumable : UnityEngine.Purchasing.ProductType.Consumable;
                catalog.AddProduct(offer.productId, type);
            }
            pendingCatalog = catalog;
        }

        private bool NativeReady(string owner, long session, long revision)
        {
            if (productionCheckoutSelected) return ProductionReady(owner, session, revision);
            return !storePriceSelected && !destroyed && revision == storeRevision &&
            (!bundleSandboxSelected || (!bundleSandboxInvalidated && !mediumSandboxSelected && !smallSandboxSelected && !nativePreflight && !sandboxNoAds &&
                PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
                !string.IsNullOrEmpty(bundleSandboxOwner) && owner == bundleSandboxOwner && session == bundleSandboxSession && revision == bundleSandboxRevision)) &&
            (!mediumSandboxSelected|| (!mediumSandboxInvalidated && !smallSandboxSelected && !nativePreflight && !sandboxNoAds &&
                PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
                !string.IsNullOrEmpty(mediumSandboxOwner) && owner == mediumSandboxOwner && session == mediumSandboxSession && revision == mediumSandboxRevision)) &&
            (!smallSandboxSelected || (!smallSandboxInvalidated && !nativePreflight && !sandboxNoAds &&
                PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
                !string.IsNullOrEmpty(smallSandboxOwner) && owner == smallSandboxOwner && session == smallSandboxSession && revision == smallSandboxRevision)) &&
            (!sandboxNoAds || (sandboxAcknowledged && !nativePreflight && !sandboxInvalidated &&
                PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
                !string.IsNullOrEmpty(sandboxOwner) && owner == sandboxOwner && session == sandboxSession && revision == sandboxRevision)) &&
            CloudServices.ApplePurchaseRecovery.NativeSessionMatches(owner, session, CloudServices.CloudBootstrap.EnvironmentName);
        }

        private async Task InitializeStore()
        {
            try
            {
                if (!await CloudServices.CloudBootstrap.EnsureSignedInAsync() || destroyed) return;
                string owner = CloudServices.AccountService.PlayerId;
                long session = CloudServices.AccountService.SessionRevision;
                if (validatedRestoreSelected && !ValidatedRestoreReady()) return;
                if (validatedRestoreSelected ? !ValidatedRestoreReady() : !NativeReady(owner, session, storeRevision)) return;
                if (nativePreflight && !PreflightReady()) return;
                controller = UnityEngine.Purchasing.UnityIAPServices.StoreController();
controller.OnStoreConnected += OnStoreConnected;
                controller.OnStoreDisconnected += OnStoreDisconnected;
                controller.OnProductsFetched += OnProductsFetched;
                controller.OnProductsFetchFailed += OnProductsFetchFailed;
                controller.OnPurchasesFetched += OnPurchasesFetched;
                controller.OnPurchasesFetchFailed += OnPurchasesFetchFailed;
                controller.OnPurchasePending += ProcessPendingPurchase;
                controller.OnPurchaseConfirmed += OnPurchaseConfirmed;
                controller.OnPurchaseFailed += ProcessFailedPurchase;
                controller.OnPurchaseDeferred += OnPurchaseDeferred;
                controller.OnAuthAccountChanged += OnStoreAccountChanged;
                await controller.Connect();
            }
            catch (Exception exception) { Report("Store initialization blocked: " + exception.GetType().Name + ". Pending orders retained."); }
        }

        private void OnStoreConnected()
        {
            if (storePriceSelected) return;
            connected = true;
            productsReady = false;
            if (bundleSandboxSelected) { BundleSandboxConnected(); return; }
            if (mediumSandboxSelected) { MediumSandboxConnected(); return; }
            if (smallSandboxSelected) { SmallSandboxConnected(); return; }
            if (validatedRestoreSelected) { ValidatedRestoreConnected(); return; }
            if (reconciliationSelected)
            {
                if (!ReconciliationReady()) return;
                controller.FetchProductsWithNoRetries(new List<UnityEngine.Purchasing.ProductDefinition>
                { new UnityEngine.Purchasing.ProductDefinition(PreflightProductId, UnityEngine.Purchasing.ProductType.NonConsumable) });
                return;
            }
            if (nativePreflight)
            {
                if (!PreflightReady()) return;
                controller.FetchProductsWithNoRetries(new List<UnityEngine.Purchasing.ProductDefinition>
                {
                    new UnityEngine.Purchasing.ProductDefinition(PreflightProductId, UnityEngine.Purchasing.ProductType.NonConsumable)
                });
                Report("Apple connected read-only. Fetching only cityblocks.noads metadata.");
                return;
            }
            if (sandboxNoAds && !SandboxReady()) return;
            pendingCatalog.FetchProducts(products => controller.FetchProducts(products));
        }

        private static string PreflightMetadataStatus(List<UnityEngine.Purchasing.Product> products)
        {
            if (products == null || products.Count != 1) return "Missing/unexpected product list";
            var product = products[0];
            if (product?.definition == null || product.definition.id != PreflightProductId ||
                product.definition.storeSpecificId != PreflightProductId || product.definition.type != UnityEngine.Purchasing.ProductType.NonConsumable)
                return "Unexpected product identity/type";
            if (!product.availableToPurchase) return "Apple reports unavailable";
            if (product.metadata == null || product.metadata.localizedPrice <= 0 || string.IsNullOrWhiteSpace(product.metadata.isoCurrencyCode) ||
                string.IsNullOrWhiteSpace(product.metadata.localizedPriceString)) return "Native price/currency unavailable";
            return "Available; " + product.metadata.localizedPriceString + " " + product.metadata.isoCurrencyCode +
                " (native price " + product.metadata.localizedPrice.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
        }

        private void OnProductsFetched(List<UnityEngine.Purchasing.Product> products)
        {
            if (storePriceSelected) return;
            if (bundleSandboxSelected) { BundleSandboxProductsFetched(products); return; }
            if (mediumSandboxSelected) { MediumSandboxProductsFetched(products); return; }
            if (smallSandboxSelected){ SmallSandboxProductsFetched(products); return; }
            if (validatedRestoreSelected){ ValidatedRestoreProductsFetched(products); return; }
            if (reconciliationSelected)
            {
                if (!ReconciliationReady() || reconciliationOrderReady == null || reconciliationOrderReady.Task.IsCompleted) return;
                preflightProductStatus = PreflightMetadataStatus(products);
                productsReady = preflightProductStatus.StartsWith("Available;", StringComparison.Ordinal);
                if (!productsReady) { AbortReconciliationPreparation("No Ads native metadata mismatched/unavailable."); return; }
                if (!fetchBusy)
                {
                    fetchBusy = true;
                    try { controller.FetchPurchases(); }
                    catch { fetchBusy = false; AbortReconciliationPreparation("Native order read-back failed."); }
                }
                return;
            }
            if (nativePreflight)
            {
                if (!PreflightReady()) return;
                preflightProductStatus = PreflightMetadataStatus(products);
                Report("Read-only native metadata fetch finished. No checkout or purchase recovery started.");
                return;
            }
            if (sandboxNoAds)
            {
                if (!SandboxReady()) return;
                preflightProductStatus = PreflightMetadataStatus(products);
                productsReady = preflightProductStatus.StartsWith("Available;", StringComparison.Ordinal);
                Report(productsReady ? "Sandbox No Ads native metadata ready. Await recovery, then use the explicit BUY button once." :
                    "Sandbox No Ads metadata unavailable/mismatched. Purchase remains blocked.");
                if (productsReady) CheckPendingPurchases("resume");
                return;
            }
            productsReady = true;
            CheckPendingPurchases("resume");
        }

        private void OnStoreDisconnected(UnityEngine.Purchasing.StoreConnectionFailureDescription failure)
        {
            ClearPurchaseFeedback();
            if (storePriceSelected){ InvalidateStorePrices(); return; }
            connected = false; productsReady = false; fetchBusy = false; restoreBusy = false; refreshedReceipt = null;
            receiptRefreshBusy = false; storeRevision++; confirming.Clear();
            if (productionCheckoutSelected) { ProductionDisconnected(); Report("Store disconnected. Purchase records retained for same-account recovery."); return; }
            if (bundleSandboxSelected) { AbortBundleSandbox("store disconnected"); return; }
if (mediumSandboxSelected) { AbortMediumSandbox("store disconnected"); return; }
            if (smallSandboxSelected) { AbortSmallSandbox("store disconnected"); return; }
            if (validatedRestoreSelected) { AbortValidatedRestore("store disconnected"); return; }
            if (nativePreflight) preflightInvalidated = true;
            if (sandboxNoAds) sandboxInvalidated = true;
            if (reconciliationSelected) { AbortReconciliationPreparation("Reconciliation store disconnected."); return; }
            Report("Store disconnected. Orders retained; device tests require relaunch.");
        }
        private void OnProductsFetchFailed(UnityEngine.Purchasing.ProductFetchFailed failure)
        {
            productsReady = false;
            if (bundleSandboxSelected) { AbortBundleSandbox("native product fetch failed"); return; }
            if (mediumSandboxSelected) { AbortMediumSandbox("native product fetch failed"); return; }
            if (smallSandboxSelected){ AbortSmallSandbox("native product fetch failed"); return; }
            if (validatedRestoreSelected){ AbortValidatedRestore("native metadata fetch failed"); return; }
            if (reconciliationSelected) { AbortReconciliationPreparation("Reconciliation product fetch failed."); return; }
            Report("Product fetch failed: " + failure.FailureReason);
        }
        private void OnPurchasesFetchFailed(UnityEngine.Purchasing.PurchasesFetchFailureDescription failure)
        {
            fetchBusy = false;
            if (productionCheckoutSelected && productionRestoreRequested) { productionRestoreOrders?.TrySetResult(null); return; }
if (bundleSandboxSelected) { AbortBundleSandbox("native order read-back failed"); return; }
            if (mediumSandboxSelected) { AbortMediumSandbox("native order read-back failed"); return; }
            if (smallSandboxSelected){ AbortSmallSandbox("native order read-back failed"); return; }
            if (validatedRestoreSelected){ AbortValidatedRestore("native order read-back failed"); return; }
            if (reconciliationSelected) { AbortReconciliationPreparation("Reconciliation native order read-back failed."); return; }
            Report("Purchase recovery fetch failed: " + failure.FailureReason);
        }

        /// <summary>UI readiness only; native and fulfillment gates are checked again when Buy is clicked.</summary>
        public bool CanPurchase(StoreOfferDefinition offer)
        {
            if (offer == null || !offer.CheckoutEnabled || !CloudServices.ApplePurchaseRecovery.SupportedOffer(offer) ||
                bundleSandboxSelected || mediumSandboxSelected || smallSandboxSelected || validatedRestoreSelected ||
                sandboxNoAds || reconciliationSelected || retainedInspectionSelected || nativePreflight || storePriceSelected ||
                purchaseBusy || restoreBusy || receiptRefreshBusy || fetchBusy || processing.Count != 0 || confirming.Count != 0 ||
                controller == null || !connected || !productsReady || !PowerUpStore.CanAccessStore ||
                !offersById.TryGetValue(offer.productId, out var configured) || configured != offer ||
                controller.AppleStoreExtendedService == null || !controller.AppleStoreExtendedService.canMakePayments ||
                !NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision) ||
(offer.noAdsOffer && PowerUpStore.AdsRemoved)) return false;
            // Payment/recovery state, not modal presentation, is the authority for another Buy tap.
            if (ordinaryPaymentPending) return false;
            try
            {
                if (CloudServices.ApplePurchaseRecovery.HasUnfinishedOrder(CloudServices.AccountService.PlayerId,
                    CloudServices.CloudBootstrap.EnvironmentName)) return false;
            }
            catch (Exception) { return false; } // An unreadable journal is preserved and fails closed.
            var product = controller.GetProductById(offer.productId);
return product?.definition != null && product.definition.storeSpecificId == offer.appleProductId &&
                product.definition.type == (offer.nonConsumable ? UnityEngine.Purchasing.ProductType.NonConsumable : UnityEngine.Purchasing.ProductType.Consumable) &&
                product.availableToPurchase && product.metadata != null && product.metadata.localizedPrice > 0 &&
                !string.IsNullOrWhiteSpace(product.metadata.isoCurrencyCode) && !string.IsNullOrWhiteSpace(product.metadata.localizedPriceString);
        }

        public async void Purchase(string productId)
        {
            if (bundleSandboxSelected) { Report("Large/Mega permits only the separately acknowledged development BUY action. General checkout closed."); return; }
if (mediumSandboxSelected) { Report("Medium permits only the separately acknowledged development BUY action. General checkout closed."); return; }
            if (smallSandboxSelected){ Report("Small Sandbox permits only the separately acknowledged development BUY action. General checkout closed."); return; }
            if (validatedRestoreSelected){ Report("No purchase is permitted in same-install restore mode."); return; }
            if (sandboxNoAds || reconciliationSelected) { Report("General checkout remains closed. Use only the explicitly selected development action."); return; }
            await PurchaseAsync(productId, false);
        }

        private async Task PurchaseAsync(string productId, bool sandboxAction)
        {
            if (bundleSandboxSelected) { Report("Large/Mega mode has a separate exact-product purchase guard; no general checkout."); return; }
            if (mediumSandboxSelected) { Report("Medium mode has a separate exact-product purchase guard; no general checkout."); return; }
            if (smallSandboxSelected){ Report("Small mode has a separate exact-product purchase guard; no general checkout."); return; }
            if (validatedRestoreSelected){ Report("Same-install restore cannot start a purchase."); return; }
            if (reconciliationSelected || nativePreflight || purchaseBusy || restoreBusy || controller == null || !connected || !productsReady ||
                !offersById.TryGetValue(productId ?? "", out var offer) ||
                (!offer.CheckoutEnabled && !(sandboxAction && sandboxNoAds && SandboxOfferMatches(offer) && CanBuySandboxNoAds)) ||
                (sandboxNoAds && !sandboxAction) ||
                !CloudServices.ApplePurchaseRecovery.SupportedOffer(offer)) { Report("Checkout is not enabled or the store is not ready."); return; }
            if (!sandboxAction && !CanPurchase(offer)) { Report("Store is busy, unavailable, or a purchase needs recovery. Nothing started."); return; }
            string owner = CloudServices.AccountService.PlayerId;
            long session = CloudServices.AccountService.SessionRevision;
            long revision = storeRevision;
            purchaseBusy = true;
            try
            {
                if (!NativeReady(owner, session, revision) || !await CloudServices.ConnectivityService.EnsureOnlineAsync("purchase") ||
                    !NativeReady(owner, session, revision)) { Report("Connect and sign in to purchase."); return; }
                if (sandboxAction)
                {
                    if (sandboxPurchaseAttempted || !await ValidateSandboxDefinitionAsync() || !NativeReady(owner, session, revision))
                    { Report("Sandbox purchase blocked by catalog/session checks. No payment sheet opened."); return; }
                    if (!await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(owner, session) || !NativeReady(owner, session, revision))
                    { Report("Fresh server wallet required before Sandbox purchase. No payment sheet opened."); return; }
                    if (CloudServices.PlayerWallet.AdsRemoved)
                    { Report("This cloud account already owns No Ads. Do not repurchase; restore/reinstall testing is a later step."); return; }
                }
                if (productionCheckoutSelected && (!await PrepareProductionBuyAsync(offer, owner, session, revision) || !NativeReady(owner, session, revision)))
                { Report("Production purchase preparation unavailable. No Apple payment started."); return; }
                var product = controller.GetProductById(productId);
                if (product == null || !product.availableToPurchase || product.definition.storeSpecificId != offer.appleProductId ||
product.metadata == null || product.metadata.localizedPrice <= 0 || string.IsNullOrWhiteSpace(product.metadata.isoCurrencyCode))
                { Report("Native product metadata is unavailable; checkout blocked."); return; }
                string token = CloudServices.ApplePurchaseRecovery.AccountToken(owner, CloudServices.CloudBootstrap.EnvironmentName, !productionCheckoutSelected);
                if (controller.AppleStoreExtendedService == null || (productionCheckoutSelected && string.IsNullOrEmpty(token)))
                { Report("Apple store or server-issued token unavailable."); return; }
                controller.AppleStoreExtendedService.SetAppAccountToken(Guid.Parse(token));
refreshedReceipt = null; // A previously refreshed app receipt predates this new transaction.
                recoveryTrigger = "purchase";
                if (sandboxAction)
                {
                    sandboxPurchaseAttempted = true;
                    Report("Opening one No Ads Sandbox purchase. General checkout remains closed; do not repeat an uncertain order.");
                }
                if (!sandboxAction) ordinaryPaymentPending = true;
                BeginPurchaseFeedback(productId, owner, session, revision);
                controller.PurchaseProduct(product);
}
            catch (Exception exception) { PublishPurchaseFeedback(PurchaseFeedbackState.Uncertain); Report("Checkout blocked: " + exception.GetType().Name + ". Journal retained."); }
            finally { purchaseBusy = false; }
        }

        /// <summary>No heartbeat. Called only after a successful connectivity/resume check or explicit restore.</summary>
        public void CheckPendingPurchases(string trigger)
        {
            if (!productionCheckoutSelected && controller == null && !destroyed &&
                CloudServices.ApplePurchaseRecovery.ProductionNativeSessionMatches(CloudServices.AccountService.PlayerId,
                    CloudServices.AccountService.SessionRevision, "production"))
            { _ = TryInitializeProductionCheckoutAsync(); return; }
            if (bundleSandboxSelected) return; // Initial Large/Mega read-back only; no automatic fetch/retry.
if (mediumSandboxSelected) return; // Initial Medium read-back only; no automatic fetch/retry.
            if (smallSandboxSelected) return; // Initial Small read-back only; no automatic fetch/retry.
            if (validatedRestoreSelected) return;
            if (reconciliationSelected || nativePreflight || controller == null || !connected || !productsReady || fetchBusy || restoreBusy || destroyed ||
                !NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision)) return;
            recoveryTrigger = trigger == "back_online" || trigger == "restore_button" ? trigger : "resume";
            fetchBusy = true;
            try { controller.FetchPurchases(); }
            catch (Exception exception) { fetchBusy = false; Report("Recovery fetch blocked: " + exception.GetType().Name); }
        }

        /// <summary>Native Apple restore, not a local No Ads grant. UI wiring is a later approved UI step.</summary>
        public void RestorePurchases()
        {
            if (productionCheckoutSelected) { _ = RestoreProductionNoAdsAsync(); return; }
            if (bundleSandboxSelected) { Report("Large/Mega Sandbox cannot restore other orders."); return; }
if (mediumSandboxSelected) { Report("Medium Sandbox cannot restore Small, No Ads or unrelated orders."); return; }
            if (smallSandboxSelected){ Report("Small Sandbox cannot restore No Ads or unrelated orders."); return; }
            if (validatedRestoreSelected){ Report("Same-install restore uses its one explicit attempt; no second restore."); return; }
            if (reconciliationSelected || nativePreflight || sandboxNoAds || controller == null || !connected || !productsReady || restoreBusy || fetchBusy ||
                !NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision))
            { Report("Connect and sign in; restore is unavailable while checkout is gated."); return; }
            string owner = CloudServices.AccountService.PlayerId;
            long session = CloudServices.AccountService.SessionRevision;
            long revision = storeRevision;
            recoveryTrigger = "restore_button";
            restoreBusy = true;
            try
            {
                controller.RestoreTransactions((success, error) =>
                {
                    restoreBusy = false;
                    if (!NativeReady(owner, session, revision)) return;
                    if (!success) { Report("Native restore failed. Orders retained."); return; }
                    CheckPendingPurchases("restore_button");
                });
            }
            catch (Exception exception) { restoreBusy = false; Report("Restore blocked: " + exception.GetType().Name); }
        }

        /// <summary>Explicit recovery action; may show Apple's sign-in prompt. Never retries an uncertain redemption.</summary>
        public void RefreshAppleReceipt()
        {
            if (productionCheckoutSelected) { CheckPendingPurchases("resume"); return; }
            if (bundleSandboxSelected) { Report("Large/Mega receipt refresh is managed only by first-redemption validation; no manual refresh/retry."); return; }
if (mediumSandboxSelected) { Report("Medium receipt refresh is managed only by first-redemption validation; no manual refresh/retry."); return; }
            if (smallSandboxSelected){ Report("Small receipt refresh is managed only by existing first-redemption validation; no manual refresh/retry."); return; }
            if (validatedRestoreSelected){ Report("Same-install restore reuses validated proof; no receipt refresh or redemption."); return; }
            if (reconciliationSelected) { Report("Receipt refresh is managed by the selected reconciliation action only."); return; }
            if (nativePreflight) { RefreshPreflightReceipt(); return; }
            string owner = CloudServices.AccountService.PlayerId;
            long session = CloudServices.AccountService.SessionRevision;
            long revision = storeRevision;
            if (receiptRefreshBusy || controller?.AppleStoreExtendedPurchaseService == null || !connected ||
                !NativeReady(owner, session, revision)) { Report("Native receipt refresh is unavailable while checkout is gated/offline."); return; }
            receiptRefreshBusy = true;
            try
            {
                controller.AppleStoreExtendedPurchaseService.RefreshAppReceipt(receipt =>
                {
                    receiptRefreshBusy = false;
                    if (!NativeReady(owner, session, revision)) return;
                    try { refreshedReceipt = CloudServices.ApplePurchaseRecovery.AppReceipt(receipt, null, null); }
                    catch { Report("Apple app receipt unavailable or wrong format. Orders retained."); return; }
                    CheckPendingPurchases("resume");
                }, error => { receiptRefreshBusy = false; Report("Native receipt refresh failed. No receipt or credentials logged."); });
            }
            catch (Exception exception) { receiptRefreshBusy = false; Report("Receipt refresh blocked: " + exception.GetType().Name); }
        }

        private void ProcessPendingPurchase(UnityEngine.Purchasing.PendingOrder order)
        {
            if (storePriceSelected) return;
            if (bundleSandboxSelected)
            {
                if (!BundleSandboxReady() || !BundleSandboxOrderReferencesProduct(order)) return;
                bundleSandboxPurchaseAttempted = true;
                if (!BundleSandboxOrderMatches(order)) { Report("Unusable " + BundleSandboxLabel + " pending order retained. New purchase closed."); return; }
            }
            if (mediumSandboxSelected)
            {
                if (!MediumSandboxReady() || !MediumSandboxOrderReferencesProduct(order)) return;
                mediumSandboxPurchaseAttempted = true;
                if (!MediumSandboxOrderMatches(order)) { Report("Unusable Medium pending order retained. New purchase closed."); return; }
            }
            if (smallSandboxSelected)
            {
                if (!SmallSandboxReady() || !SmallSandboxOrderReferencesProduct(order)) return;
                smallSandboxPurchaseAttempted = true;
                if (!SmallSandboxOrderMatches(order)) { Report("Unusable Small pending order retained. New purchase closed."); return; }
            }
            if (validatedRestoreSelected) return;
            if (reconciliationSelected) return;
            if (nativePreflight) { InspectPreflightOrder(order); return; }
            _ = ProcessOrderAsync(order, recoveryTrigger);
        }

        private void OnPurchasesFetched(UnityEngine.Purchasing.Orders orders)
        {
            if (storePriceSelected) return;
            if (productionCheckoutSelected) { ProductionPurchasesFetched(orders); return; }
if (bundleSandboxSelected) { BundleSandboxPurchasesFetched(orders); return; }
            if (mediumSandboxSelected) { MediumSandboxPurchasesFetched(orders); return; }
            if (smallSandboxSelected){ SmallSandboxPurchasesFetched(orders); return; }
            if (validatedRestoreSelected){ ValidatedRestorePurchasesFetched(orders); return; }
            if (reconciliationSelected)
            {
                fetchBusy = false;
                if (!ReconciliationReady() || !productsReady || reconciliationOrderReady == null || reconciliationOrderReady.Task.IsCompleted) return;
                var matches = orders?.PendingOrders?.Where(o => ReconciliationOrderMatches(o, reconciliationEntry)).ToList();
                if (matches == null || matches.Count != 1 || orders.ConfirmedOrders?.Any(o => ReconciliationOrderMatches(o, reconciliationEntry)) == true)
                { AbortReconciliationPreparation("Original token-matched pending order not uniquely available."); return; }
                reconciliationOrderReady.TrySetResult(matches[0]);
                return;
            }
            if (nativePreflight) { Report("Purchase callback ignored read-only. All orders retained without processing."); return; }
            string trigger = recoveryTrigger == "purchase" ? "resume" : recoveryTrigger;
            fetchBusy = false;
            if (orders == null) return;
            // v5 also redelivers PendingOrders. The per-transaction lock makes both callbacks safe.
            foreach (var order in orders.PendingOrders) _ = ProcessOrderAsync(order, trigger);
            foreach (var order in orders.ConfirmedOrders)
                if (order.CartOrdered.Items().All(i => i.Product.definition.type == UnityEngine.Purchasing.ProductType.NonConsumable))
                    _ = ProcessOrderAsync(order, trigger);
        }

        private async Task ProcessOrderAsync(UnityEngine.Purchasing.Order order, string trigger)
        {
            if (storePriceSelected) return;
            if (productionCheckoutSelected) { await ProcessProductionOrderAsync(order, trigger); return; }
if (bundleSandboxSelected && (!BundleSandboxReady() || !BundleSandboxOrderMatches(order))) return;
            if (mediumSandboxSelected && (!MediumSandboxReady() || !MediumSandboxOrderMatches(order))) return;
            if (smallSandboxSelected &&(!SmallSandboxReady() || !SmallSandboxOrderMatches(order))) return;
            if (validatedRestoreSelected) return;
            if (nativePreflight || reconciliationSelected) return;
            string transaction = order?.Info?.TransactionID;
            if (string.IsNullOrWhiteSpace(transaction) || !processing.Add(transaction)) return;
            string owner = CloudServices.AccountService.PlayerId;
            long session = CloudServices.AccountService.SessionRevision;
            long revision = storeRevision;
            try
            {
                if (!NativeReady(owner, session, revision) || order.Info.Apple == null) return;
                var items = order.CartOrdered?.Items()?.ToList();
                if (items == null || items.Count != 1 || items[0].Quantity != 1 || items[0].Product?.definition == null ||
                    !offersById.TryGetValue(items[0].Product.definition.id, out var offer) ||
                    !CloudServices.ApplePurchaseRecovery.SupportedOffer(offer) || items[0].Product.definition.storeSpecificId != offer.appleProductId)
                { Report("Unknown, legacy, Starter or multi-item order retained without confirmation."); return; }
                var metadata = items[0].Product.metadata;
                if (metadata == null || metadata.localizedPrice <= 0 || string.IsNullOrWhiteSpace(metadata.isoCurrencyCode)) return;
                if (bundleSandboxSelected && (!BundleSandboxOfferMatches(bundleSandboxSpec, offer) || !await ValidateBundleSandboxDefinitionAsync() || !NativeReady(owner, session, revision)))
                { Report(BundleSandboxLabel + " order retained: exact development rewards/session not established."); return; }
                if (mediumSandboxSelected && (!MediumSandboxOfferMatches(offer) || !await ValidateMediumSandboxDefinitionAsync() || !NativeReady(owner, session, revision)))
                { Report("Medium order retained: exact development rewards/session not established."); return; }
                if (smallSandboxSelected && (!SmallSandboxOfferMatches(offer)|| !await ValidateSmallSandboxDefinitionAsync() || !NativeReady(owner, session, revision)))
                { Report("Small order retained: exact development rewards/session not established."); return; }
                if (sandboxNoAds && (!SandboxOfferMatches(offer)|| !await ValidateSandboxDefinitionAsync() || !NativeReady(owner, session, revision)))
                { Report("Sandbox order retained: exact No Ads mapping/session not established."); return; }
                long cost = Unity.Services.Analytics.AnalyticsService.Instance.ConvertCurrencyToMinorUnits(metadata.isoCurrencyCode, (double)metadata.localizedPrice);
                if (cost <= 0 || cost > int.MaxValue) return;
                var entry = CloudServices.ApplePurchaseRecovery.Bind(owner, CloudServices.CloudBootstrap.EnvironmentName,
                    order.Info.Apple.AppAccountToken?.ToString(), transaction, offer.appleProductId, offer.economyPurchaseId,
                    (int)cost, metadata.isoCurrencyCode, trigger);
                if (entry == null) { Report("Unowned or mismatched order retained. Return to the original account; do not erase journals."); return; }
                ObserveFeedbackEntry(entry);
                if (!entry.validated)
                {
                    if (entry.redemptionStarted)
                    { Report("Server outcome uncertain. Retained for reconciliation; no automatic re-redemption. " + CloudServices.ApplePurchaseRecovery.DiagnosticSummary(entry)); return; }
                    string receipt = await FreshReceiptForFirstRedemptionAsync(entry, owner, session, revision);
                    if (receipt == null || !NativeReady(owner, session, revision))
                    { Report("First redemption blocked: fresh receipt unavailable or session changed. " + CloudServices.ApplePurchaseRecovery.DiagnosticSummary(entry)); return; }
                    if (!await CloudServices.ApplePurchaseRecovery.RedeemAsync(entry, receipt, session, () => revision == storeRevision && !destroyed))
                    { Report("Server validation/identity not established. Pending order retained. " + CloudServices.ApplePurchaseRecovery.DiagnosticSummary(entry)); return; }
                }
                if (!NativeReady(owner, session, revision)) return;
                if (bundleSandboxSelected && (!BundleSandboxGrantMatches(bundleSandboxSpec, entry.economyId, entry.product, entry.rewards) || !BundleSandboxOrderMatches(order)))
                { Report(BundleSandboxLabel + " validated reward proof/order mismatched. Retained without native confirmation."); return; }
                if (mediumSandboxSelected && (!MediumSandboxGrantMatches(entry.economyId, entry.product, entry.rewards) || !MediumSandboxOrderMatches(order)))
                { Report("Medium validated reward proof/order mismatched. Retained without native confirmation."); return; }
                if (smallSandboxSelected && (!SmallSandboxGrantMatches(entry.economyId, entry.product, entry.rewards)|| !SmallSandboxOrderMatches(order)))
                { Report("Small validated reward proof/order mismatched. Retained without native confirmation."); return; }
                // Invalidate an older Bootstrap request; it must not overwrite the post-purchase wallet.
                if (!await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(owner, session) || !NativeReady(owner, session, revision))
                { Report("Validated purchase saved; wallet refresh required before confirmation."); return; }
                if (offer.noAdsOffer && !CloudServices.PlayerWallet.AdsRemoved)
                { Report("Validated order retained: fresh cloud wallet lacks No Ads. No native confirmation or local grant."); return; }
                if (!entry.analyticsRecorded)
                {
                    entry.analyticsRecorded = true;
                    CloudServices.ApplePurchaseRecovery.Save(); // At-most-once analytics, never a grant authority.
                    foreach (var reward in entry.rewards)
                    {
                        if (reward.inventory) continue;
                        if (reward.id == "COINS") LevelAnalytics.CoinsEarned(reward.amount, "purchase", (int)Math.Min(int.MaxValue, CloudServices.PlayerWallet.Coins));
                        else if (TryPowerUp(reward.id, out var type)) LevelAnalytics.PowerUpGranted(type, reward.amount, "purchase", PowerUpStore.Uses(type));
                    }
                    // Unity IAP emits the built-in transaction at native confirmation. Do not send a second purchase/transaction here.
                }
                if (trigger != "purchase" && !entry.restoreRecorded)
                {
                    entry.restoreRecorded = true;
                    CloudServices.ApplePurchaseRecovery.Save();
                    LevelAnalytics.PurchaseRestored(entry.product, trigger);
                }
                if (order is UnityEngine.Purchasing.PendingOrder pending && !entry.confirmed && confirming.Add(transaction))
                {
                    try { controller.ConfirmPurchase(pending); }
                    catch { confirming.Remove(transaction); throw; }
                    Report(sandboxNoAds ? "Sandbox server validation passed; fresh same-account cloud No Ads is present. Waiting for native confirmation." :
                        "Validated server rewards saved. Waiting for native confirmation.");
                }
            }
            catch (Exception exception) { Report("Purchase retained: " + exception.GetType().Name + ". No local rewards or blind retries."); }
            finally { processing.Remove(transaction); FinishPurchaseFeedbackProcessing(order); }
        }

        private static bool TryPowerUp(string id, out GameController.PowerUpType type)
        {
            switch (id)
            {
                case "PU_DELETE": type = GameController.PowerUpType.delete; return true;
                case "PU_LOOKAHEAD": type = GameController.PowerUpType.lookAhead; return true;
                case "PU_LEVELUP": type = GameController.PowerUpType.levelUp; return true;
                case "PU_EXTRATURNS": type = GameController.PowerUpType.extraTurns; return true;
                default: type = default; return false;
            }
        }

        private void OnPurchaseConfirmed(UnityEngine.Purchasing.Order order)
        {
            if (storePriceSelected) return;
            if (productionCheckoutSelected) { ProductionConfirmation(order); return; }
if (bundleSandboxSelected && order is UnityEngine.Purchasing.FailedOrder bundleFailed) { ProcessFailedPurchase(bundleFailed); return; }
            if (bundleSandboxSelected && (!BundleSandboxReady() || !BundleSandboxOrderMatches(order))) return;
            if (mediumSandboxSelected && order is UnityEngine.Purchasing.FailedOrder mediumFailed) { ProcessFailedPurchase(mediumFailed); return; }
            if (mediumSandboxSelected && (!MediumSandboxReady() || !MediumSandboxOrderMatches(order))) return;
            if (smallSandboxSelected &&order is UnityEngine.Purchasing.FailedOrder smallFailed) { ProcessFailedPurchase(smallFailed); return; }
            if (smallSandboxSelected && (!SmallSandboxReady() || !SmallSandboxOrderMatches(order))) return;
            if (validatedRestoreSelected){ ValidatedRestoreConfirmed(order); return; }
            if (reconciliationSelected)
            {
                if (!ReconciliationReady() || reconciliationEntry == null || !reconciliationEntry.validated ||
                    !ReconciliationOrderMatches(order, reconciliationEntry)) return;
                if (!(order is UnityEngine.Purchasing.ConfirmedOrder))
                { confirming.Remove(reconciliationEntry.transaction); Report("Server proof retained; original native confirmation failed. No resubmission."); return; }
                if (!confirming.Remove(reconciliationEntry.transaction)) return;
                reconciliationEntry.confirmed = true;
                CloudServices.ApplePurchaseRecovery.Save();
                Report("Retained No Ads order RECONCILED AND CONFIRMED after exact server validation and fresh same-account cloud entitlement. No new purchase.");
                return;
            }
            if (nativePreflight) { Report("Confirmation callback ignored read-only; no journal or entitlement changes."); return; }
            if (sandboxNoAds && !SandboxReady()) return;
            string transaction = order?.Info?.TransactionID;
            if (string.IsNullOrEmpty(transaction) || !confirming.Remove(transaction)) return;
            if (order is UnityEngine.Purchasing.FailedOrder failed) { ProcessFailedPurchase(failed); return; }
            if (!(order is UnityEngine.Purchasing.ConfirmedOrder) || order.Info.Apple == null) return;
            var item = order.CartOrdered.Items().SingleOrDefault();
            if (item?.Product?.definition == null || !offersById.TryGetValue(item.Product.definition.id, out var offer)) return;
            try
            {
                var entry = CloudServices.ApplePurchaseRecovery.Bind(CloudServices.AccountService.PlayerId, CloudServices.CloudBootstrap.EnvironmentName,
                    order.Info.Apple.AppAccountToken?.ToString(), transaction, offer.appleProductId, offer.economyPurchaseId, 1, "unused", "resume");
                if (entry == null || !entry.validated) return;
                entry.confirmed = true;
                CloudServices.ApplePurchaseRecovery.Save();
                ordinaryPaymentPending = false;
                PublishConfirmedFeedback(entry);
Report(bundleSandboxSelected ? BundleSandboxLabel + " Sandbox CONFIRMED after exact server validation and fresh same-account wallet. General checkout stays closed; no rewards spent or level resumed." :
                    mediumSandboxSelected ?"Medium Sandbox CONFIRMEDafter exact server validation and fresh same-account wallet. General checkout stays closed; no rewards spent or level resumed." :
                    smallSandboxSelected ? "Small Sandbox CONFIRMED after exact server validation and fresh same-account wallet. General checkout stays closed; no rewards spent or level resumed." :
                    sandboxNoAds ? "Sandbox No Ads purchase CONFIRMED after server validation and fresh cloud entitlement. General checkout stays closed." :
                    "Purchase confirmed after server validation. Wallet credited; no coins spent or board resumed.");
            }
            catch (Exception exception) { Report("Confirmation journal retained: " + exception.GetType().Name); }
        }

        private void ProcessFailedPurchase(UnityEngine.Purchasing.FailedOrder order)
        {
            if (storePriceSelected) return;
            PublishFailedFeedback(order);
            if (bundleSandboxSelected)
            {
                if (!BundleSandboxReady() || !BundleSandboxOrderReferencesProduct(order)) return;
                bundleSandboxPurchaseAttempted = true;
                confirming.Remove(order.Info?.TransactionID ?? "");
                Report(BundleSandboxLabel + " Sandbox purchase failed: " + order.FailureReason + ". Attempt CLOSED; uncertain journals preserved. No automatic retry.");
                return;
            }
            if (mediumSandboxSelected)
            {
                if (!MediumSandboxReady() || !MediumSandboxOrderReferencesProduct(order)) return;
                mediumSandboxPurchaseAttempted = true;
                confirming.Remove(order.Info?.TransactionID ?? "");
                Report("Medium Sandbox purchase failed: " + order.FailureReason + ". Attempt CLOSED; uncertain journals preserved. No automatic retry.");
                return;
            }
            if (smallSandboxSelected)
            {
                if (!SmallSandboxReady() || !SmallSandboxOrderReferencesProduct(order)) return;
                smallSandboxPurchaseAttempted = true;
                confirming.Remove(order.Info?.TransactionID ?? "");
                Report("Small Sandbox purchase failed: " + order.FailureReason + ". Attempt CLOSED; uncertain journals preserved. No automatic retry.");
                return;
            }
            if (validatedRestoreSelected){ AbortValidatedRestore("native order failed"); return; }
            if (nativePreflight) { Report("Purchase failure callback observed read-only; no purchase initiated or grant attempted."); return; }
            if (order == null) return;
            ordinaryPaymentPending = false; // Retained unconfirmed entries independently keep ordinary checkout locked.
            confirming.Remove(order.Info?.TransactionID ?? "");
            foreach (var item in order.CartOrdered.Items()) LevelAnalytics.PurchaseFailed(item.Product.definition.id, order.FailureReason.ToString());
Report("Purchase failed: " + order.FailureReason + ". Uncertain journals retained.");
        }
        private void OnPurchaseDeferred(UnityEngine.Purchasing.DeferredOrder order)
        {
            PublishDeferredFeedback(order);
            if (bundleSandboxSelected)
            {
                if (!BundleSandboxReady() || !BundleSandboxOrderReferencesProduct(order)) return;
                bundleSandboxPurchaseAttempted = true;
                Report(BundleSandboxLabel + " purchase awaiting Apple approval. No rewards granted; new purchase CLOSED.");
                return;
            }
            if (mediumSandboxSelected)
            {
                if (!MediumSandboxReady() || !MediumSandboxOrderReferencesProduct(order)) return;
                mediumSandboxPurchaseAttempted = true;
                Report("Medium purchase awaiting Apple approval. No rewards granted; new purchase CLOSED.");
                return;
            }
            if (smallSandboxSelected)
            {
                if (!SmallSandboxReady() || !SmallSandboxOrderReferencesProduct(order)) return;
                smallSandboxPurchaseAttempted = true;
                Report("Small purchase awaiting Apple approval. No rewards granted; new purchase CLOSED.");
                return;
            }
            Report("Purchase awaiting Apple approval. No rewards granted.");
        }
        private void OnCloudSessionChanged(string owner)
        {
            ClearPurchaseFeedback();
            if (storePriceSelected){ storeRevision++; InvalidateStorePrices(); return; }
            storeRevision++; refreshedReceipt = null; receiptRefreshBusy = false; confirming.Clear(); fetchBusy = false; restoreBusy = false;
            if (productionCheckoutSelected) { InvalidateProduction("cloud account/session changed"); return; }
            if (bundleSandboxSelected) { AbortBundleSandbox("cloud account/session changed"); return; }
if (mediumSandboxSelected) { AbortMediumSandbox("cloud account/session changed"); return; }
            if (smallSandboxSelected) { AbortSmallSandbox("cloud account/session changed"); return; }
            if (validatedRestoreSelected) { AbortValidatedRestore("cloud account/session changed"); return; }
            if (reconciliationSelected) { AbortReconciliationPreparation("Reconciliation cloud account/session changed."); return; }
            if (retainedInspectionSelected)
            {
                retainedInspectionStatus = "READ-ONLY DIAGNOSTICS INVALIDATED: account/session changed. Inspect again for the current account; nothing modified.";
                return;
            }
            if (nativePreflight)
            {
                if (preflightOwner != null)
                {
                    preflightInvalidated = true;
                    preflightProductStatus = "Invalidated by account/session change";
                    preflightReceiptStatus = "Invalidated by account/session change";
                    Report("Preflight account/session changed. Relaunch and explicitly start again; orders retained.");
                }
                return;
            }
            if (sandboxNoAds)
            {
                if (sandboxOwner != null)
                {
                    sandboxInvalidated = true;
                    preflightProductStatus = "Invalidated by cloud session change";
                    Report("Sandbox account/session changed. Relaunch; pending orders and journals retained.");
                }
                return;
            }
            CheckPendingPurchases("resume");
        }
        private void OnStoreAccountChanged()
        {
            ClearPurchaseFeedback();
            if (storePriceSelected){ StorePriceAccountChanged(); return; }
            storeRevision++; refreshedReceipt = null; receiptRefreshBusy = false; confirming.Clear(); productsReady = false; fetchBusy = false; restoreBusy = false;
            if (productionCheckoutSelected) { InvalidateProduction("Apple account changed"); return; }
            if (bundleSandboxSelected) { AbortBundleSandbox("Apple account changed"); return; }
if (mediumSandboxSelected) { AbortMediumSandbox("Apple account changed"); return; }
            if (smallSandboxSelected) { AbortSmallSandbox("Apple account changed"); return; }
            if (validatedRestoreSelected) { AbortValidatedRestore("Apple account changed"); return; }
            if (reconciliationSelected) { AbortReconciliationPreparation("Reconciliation Apple account changed."); return; }
            if (nativePreflight)
            {
                preflightInvalidated = true;
                preflightProductStatus = "Invalidated by Apple account change";
                preflightReceiptStatus = "Invalidated by Apple account change";
                Report("Apple account changed; native caches cleared. Relaunch preflight; no automatic fetch or processing.");
                return;
            }
            if (sandboxNoAds)
            {
                sandboxInvalidated = true;
                preflightProductStatus = "Invalidated by Apple account change";
                Report("Sandbox Apple account changed. Relaunch explicitly; no automatic re-fetch or account reassignment.");
                return;
            }
            // IAP clears both caches BEFORE this callback. Fetch fresh products, never inspect stale cached orders.
            if (controller != null && connected) pendingCatalog.FetchProducts(products => controller.FetchProducts(products));
        }
        private void Report(string message)
        {
            Feedback = message;
            nativePreflightStatus = (validatedRestoreSelected ? (validatedRestoreCloudOnly
                ? "EXISTING CLOUD NO ADS RECOVERY — no grant or pending confirmation\n"
                : "SAME-INSTALL NO ADS RESTORE — no new purchase/redemption\n") :
                reconciliationSelected ? "RECONCILE RETAINED NO ADS — general checkout closed\n" :
                bundleSandboxSelected ? "SANDBOX " + BundleSandboxLabel.ToUpperInvariant() + " ONLY — general checkout closed\n" :
                mediumSandboxSelected ? "SANDBOX MEDIUM ONLY — general checkout closed\n" :
                smallSandboxSelected ? "SANDBOX SMALL ONLY — general checkout closed\n" :
                sandboxNoAds ? "SANDBOX NO ADS ONLY — general checkout closed\n" : "READ-ONLY — checkout remains closed\n") + message +
                (bundleSandboxSelected ? "\n" + BundleSandboxLabel + " native metadata: " + bundleSandboxMetadata + "\nReceipt freshness is managed by first-redemption validation; no manual refresh." :
                mediumSandboxSelected ? "\nMedium native metadata: " + mediumSandboxMetadata + "\nReceipt freshness is managed by first-redemption validation; no manual refresh." :
                    (smallSandboxSelected ? "\nSmall native metadata: " + smallSandboxMetadata : "\nNo Ads metadata: " + preflightProductStatus) + "\nApp receipt: " + preflightReceiptStatus);
            Debug.Log("[IAP] " + message);
        }

        private void OnDestroy()
        {
            if (instance != this) return;
            ClearPurchaseFeedback();
            destroyed = true;
            if (storePriceSelected) { DetachStorePriceHandlers(); InvalidateStorePrices(); }
            if (validatedRestoreSelected) AbortValidatedRestore("provider destroyed");
            reconciliationInvalidated = true;
            reconciliationOrderReady?.TrySetResult(null);
            storeRevision++;
            PowerUpStore.PurchaseRequested -= Purchase;
            CloudServices.ConnectivityService.PurchaseRecoveryRequested -= CheckPendingPurchases;
            CloudServices.AccountService.SessionChanged -= OnCloudSessionChanged;
            if (controller != null)
            {
                controller.OnStoreConnected -= OnStoreConnected;
                controller.OnStoreDisconnected -= OnStoreDisconnected;
                controller.OnProductsFetched -= OnProductsFetched;
                controller.OnProductsFetchFailed -= OnProductsFetchFailed;
                controller.OnPurchasesFetched -= OnPurchasesFetched;
                controller.OnPurchasesFetchFailed -= OnPurchasesFetchFailed;
                controller.OnPurchasePending -= ProcessPendingPurchase;
                controller.OnPurchaseConfirmed -= OnPurchaseConfirmed;
                controller.OnPurchaseFailed -= ProcessFailedPurchase;
                controller.OnPurchaseDeferred -= OnPurchaseDeferred;
                controller.OnAuthAccountChanged -= OnStoreAccountChanged;
            }
            instance = null;
        }
    }
}
