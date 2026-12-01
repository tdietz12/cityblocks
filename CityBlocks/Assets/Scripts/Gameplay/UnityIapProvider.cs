using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Gameplay
{
    /// <summary>Apple IAP bridge. Checkout stays closed; native validation/replay tests are still release gates.</summary>
    public sealed class UnityIapProvider : MonoBehaviour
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
        private bool destroyed;
        private long storeRevision;
        private string recoveryTrigger = "resume"; // Cold-start redelivery is part of session resume/recovery.
        private string refreshedReceipt;
        private bool receiptRefreshBusy;

        public static UnityIapProvider Instance => instance;
        public string Feedback { get; private set; } = "Checkout is not enabled.";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { instance = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void CreateProvider()
        {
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

        private bool NativeReady(string owner, long session, long revision) => !destroyed && revision == storeRevision &&
            CloudServices.ApplePurchaseRecovery.NativeSessionMatches(owner, session, CloudServices.CloudBootstrap.EnvironmentName);

        private async Task InitializeStore()
        {
            try
            {
                if (!await CloudServices.CloudBootstrap.EnsureSignedInAsync() || destroyed) return;
                string owner = CloudServices.AccountService.PlayerId;
                long session = CloudServices.AccountService.SessionRevision;
                if (!NativeReady(owner, session, storeRevision)) return;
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
            connected = true;
            productsReady = false;
            pendingCatalog.FetchProducts(products => controller.FetchProducts(products));
        }

        private void OnProductsFetched(List<UnityEngine.Purchasing.Product> products)
        {
            productsReady = true;
            CheckPendingPurchases("resume");
        }

        private void OnStoreDisconnected(UnityEngine.Purchasing.StoreConnectionFailureDescription failure)
        { connected = false; productsReady = false; fetchBusy = false; restoreBusy = false; refreshedReceipt = null; receiptRefreshBusy = false; storeRevision++; confirming.Clear(); Report("Store disconnected. Orders retained."); }
        private void OnProductsFetchFailed(UnityEngine.Purchasing.ProductFetchFailed failure)
        { productsReady = false; Report("Product fetch failed: " + failure.FailureReason); }
        private void OnPurchasesFetchFailed(UnityEngine.Purchasing.PurchasesFetchFailureDescription failure)
        { fetchBusy = false; Report("Purchase recovery fetch failed: " + failure.FailureReason); }

        public async void Purchase(string productId)
        {
            if (purchaseBusy || restoreBusy || controller == null || !connected || !productsReady ||
                !offersById.TryGetValue(productId ?? "", out var offer) || !offer.CheckoutEnabled ||
                !CloudServices.ApplePurchaseRecovery.SupportedOffer(offer)) { Report("Checkout is not enabled or the store is not ready."); return; }
            string owner = CloudServices.AccountService.PlayerId;
            long session = CloudServices.AccountService.SessionRevision;
            long revision = storeRevision;
            purchaseBusy = true;
            try
            {
                if (!NativeReady(owner, session, revision) || !await CloudServices.ConnectivityService.EnsureOnlineAsync("purchase") ||
                    !NativeReady(owner, session, revision)) { Report("Connect and sign in to purchase."); return; }
                var product = controller.GetProductById(productId);
                if (product == null || !product.availableToPurchase || product.definition.storeSpecificId != offer.appleProductId ||
                    product.metadata == null || product.metadata.localizedPrice <= 0 || string.IsNullOrWhiteSpace(product.metadata.isoCurrencyCode))
                { Report("Native product metadata is unavailable; checkout blocked."); return; }
                string token = CloudServices.ApplePurchaseRecovery.AccountToken(owner, CloudServices.CloudBootstrap.EnvironmentName, true);
                if (controller.AppleStoreExtendedService == null) { Report("Apple store unavailable."); return; }
                controller.AppleStoreExtendedService.SetAppAccountToken(Guid.Parse(token));
                refreshedReceipt = null; // A previously refreshed app receipt predates this new transaction.
                recoveryTrigger = "purchase";
                controller.PurchaseProduct(product);
            }
            catch (Exception exception) { Report("Checkout blocked: " + exception.GetType().Name + ". Journal retained."); }
            finally { purchaseBusy = false; }
        }

        /// <summary>No heartbeat. Called only after a successful connectivity/resume check or explicit restore.</summary>
        public void CheckPendingPurchases(string trigger)
        {
            if (controller == null || !connected || !productsReady || fetchBusy || restoreBusy || destroyed ||
                !NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision)) return;
            recoveryTrigger = trigger == "back_online" || trigger == "restore_button" ? trigger : "resume";
            fetchBusy = true;
            try { controller.FetchPurchases(); }
            catch (Exception exception) { fetchBusy = false; Report("Recovery fetch blocked: " + exception.GetType().Name); }
        }

        /// <summary>Native Apple restore, not a local No Ads grant. UI wiring is a later approved UI step.</summary>
        public void RestorePurchases()
        {
            if (controller == null || !connected || !productsReady || restoreBusy || fetchBusy ||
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

        private void ProcessPendingPurchase(UnityEngine.Purchasing.PendingOrder order) => _ = ProcessOrderAsync(order, recoveryTrigger);

        private void OnPurchasesFetched(UnityEngine.Purchasing.Orders orders)
        {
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
                long cost = Unity.Services.Analytics.AnalyticsService.Instance.ConvertCurrencyToMinorUnits(metadata.isoCurrencyCode, (double)metadata.localizedPrice);
                if (cost <= 0 || cost > int.MaxValue) return;
                var entry = CloudServices.ApplePurchaseRecovery.Bind(owner, CloudServices.CloudBootstrap.EnvironmentName,
                    order.Info.Apple.AppAccountToken?.ToString(), transaction, offer.appleProductId, offer.economyPurchaseId,
                    (int)cost, metadata.isoCurrencyCode, trigger);
                if (entry == null) { Report("Unowned or mismatched order retained. Return to the original account; do not erase journals."); return; }
                if (!entry.validated)
                {
                    if (entry.redemptionStarted) { Report("Server outcome uncertain. Retained for reconciliation; no automatic re-redemption."); return; }
                    string receipt = CloudServices.ApplePurchaseRecovery.AppReceipt(refreshedReceipt ?? order.Info.Apple.AppReceipt, order.Info.Receipt, transaction);
                    if (!await CloudServices.ApplePurchaseRecovery.RedeemAsync(entry, receipt, session, () => revision == storeRevision && !destroyed))
                    { Report("Server validation/identity not established. Pending order retained."); return; }
                }
                if (!NativeReady(owner, session, revision)) return;
                // Invalidate an older Bootstrap request; it must not overwrite the post-purchase wallet.
                if (!await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(owner, session) || !NativeReady(owner, session, revision))
                { Report("Validated purchase saved; wallet refresh required before confirmation."); return; }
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
                    Report("Validated server rewards saved. Waiting for native confirmation.");
                }
            }
            catch (Exception exception) { Report("Purchase retained: " + exception.GetType().Name + ". No local rewards or blind retries."); }
            finally { processing.Remove(transaction); }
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
                Report("Purchase confirmed after server validation. Wallet credited; no coins spent or board resumed.");
            }
            catch (Exception exception) { Report("Confirmation journal retained: " + exception.GetType().Name); }
        }

        private void ProcessFailedPurchase(UnityEngine.Purchasing.FailedOrder order)
        {
            if (order == null) return;
            confirming.Remove(order.Info?.TransactionID ?? "");
            foreach (var item in order.CartOrdered.Items()) LevelAnalytics.PurchaseFailed(item.Product.definition.id, order.FailureReason.ToString());
            Report("Purchase failed: " + order.FailureReason + ". Uncertain journals retained.");
        }
        private void OnPurchaseDeferred(UnityEngine.Purchasing.DeferredOrder order) => Report("Purchase awaiting Apple approval. No rewards granted.");
        private void OnCloudSessionChanged(string owner)
        { storeRevision++; refreshedReceipt = null; receiptRefreshBusy = false; confirming.Clear(); fetchBusy = false; restoreBusy = false; CheckPendingPurchases("resume"); }
        private void OnStoreAccountChanged()
        {
            storeRevision++; refreshedReceipt = null; receiptRefreshBusy = false; confirming.Clear(); productsReady = false; fetchBusy = false; restoreBusy = false;
            // IAP clears both caches BEFORE this callback. Fetch fresh products, never inspect stale cached orders.
            if (controller != null && connected) pendingCatalog.FetchProducts(products => controller.FetchProducts(products));
        }
        private void Report(string message) { Feedback = message; Debug.Log("[IAP] " + message); }

        private void OnDestroy()
        {
            if (instance != this) return;
            destroyed = true;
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
