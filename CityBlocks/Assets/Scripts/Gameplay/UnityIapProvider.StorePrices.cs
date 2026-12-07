using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Gameplay
{
    public sealed partial class UnityIapProvider
    {
        private bool storePriceSelected;
        private bool storePriceInvalidated;
        private bool storePriceFetchIssued;
        private string storePriceOwner;
        private string storePriceEnvironment;
        private long storePriceSession;
        private long storePriceRevision;
        private List<UnityEngine.Purchasing.ProductDefinition> storePriceDefinitions;
        private readonly Dictionary<string, string> storePrices = new Dictionary<string, string>();
        public static event Action StorePricesChanged;

        private static bool StorePriceScopeMatches(string owner, long session, long revision, string environment,
            string currentOwner, long currentSession, long currentRevision, string currentEnvironment) =>
            !string.IsNullOrEmpty(owner) && !string.IsNullOrEmpty(environment) && owner == currentOwner &&
            session == currentSession && revision == currentRevision && environment == currentEnvironment;

        private bool StorePriceScopeReady() => storePriceSelected && !storePriceInvalidated && !destroyed &&
            PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) &&
            CloudServices.ApplePurchaseRecovery.NativeSessionMatches(storePriceOwner, storePriceSession, storePriceEnvironment) &&
            StorePriceScopeMatches(storePriceOwner, storePriceSession, storePriceRevision, storePriceEnvironment,
                CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision, CloudServices.CloudBootstrap.EnvironmentName);

        private static List<UnityEngine.Purchasing.ProductDefinition> StorePriceCatalog(IEnumerable<StoreOfferDefinition> offers)
        {
            string[] suffixes = { "starter", "small", "medium", "large", "mega" };
            var expected = new HashSet<string>(suffixes.Select(s => "cityblocks.bundle." + s));
            var selected = offers?.Where(o => o != null && expected.Contains(o.productId)).ToList();
            if (selected == null || selected.Count != 5 || selected.Select(o => o.productId).Distinct().Count() != 5 ||
                selected.Any(o => o.appleProductId != o.productId || o.nonConsumable || o.noAdsOffer || o.coinOnlyOffer)) return null;
            return selected.Select(o => new UnityEngine.Purchasing.ProductDefinition(o.productId, UnityEngine.Purchasing.ProductType.Consumable)).ToList();
        }

        private static Dictionary<string, string> ReadStorePriceProducts(List<UnityEngine.Purchasing.ProductDefinition> definitions,
            List<UnityEngine.Purchasing.Product> products)
        {
            var result = new Dictionary<string, string>();
            if (definitions == null || products == null) return result;
            foreach (var expected in definitions)
            {
                var matches = products.Where(p => p?.definition != null && p.definition.id == expected.id).ToList();
                if (matches.Count != 1) continue;
                var product = matches[0];
                if (product.definition.storeSpecificId != expected.storeSpecificId || product.definition.type != expected.type ||
                    !product.availableToPurchase || product.metadata == null || product.metadata.localizedPrice <= 0 ||
                    string.IsNullOrWhiteSpace(product.metadata.localizedPriceString) || string.IsNullOrWhiteSpace(product.metadata.isoCurrencyCode)) continue;
                result.Add(expected.id, product.metadata.localizedPriceString); // Exact Apple text, never reconstructed from a number.
            }
            return result;
        }

        private static bool TryBeginStorePriceFetch(bool ready, ref bool issued)
        {
            if (!ready || issued) return false;
            issued = true;
            return true;
        }

        public string LocalizedStorePrice(string productId)
        {
            if (storePriceSelected)
                return StorePriceScopeReady() && productId != null && storePrices.TryGetValue(productId, out var price) ? price : null;
            if (productId == null || controller == null || !connected || !productsReady ||
                !offersById.TryGetValue(productId, out var offer) || !CloudServices.ApplePurchaseRecovery.SupportedOffer(offer) ||
                !NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision)) return null;
            var product = controller.GetProductById(productId);
            return product?.definition != null && product.definition.storeSpecificId == offer.appleProductId &&
                product.definition.type == (offer.nonConsumable ? UnityEngine.Purchasing.ProductType.NonConsumable : UnityEngine.Purchasing.ProductType.Consumable) &&
                product.availableToPurchase && product.metadata != null && product.metadata.localizedPrice > 0 &&
                !string.IsNullOrWhiteSpace(product.metadata.isoCurrencyCode) && !string.IsNullOrWhiteSpace(product.metadata.localizedPriceString)
                ? product.metadata.localizedPriceString : null;
        }

        /// <summary>One read-only price session per development launch. Never converts another native mode.</summary>
        public async Task FetchStorePricesAsync(IEnumerable<StoreOfferDefinition> offers)
        {
            if (bundleSandboxSelected || mediumSandboxSelected || smallSandboxSelected || storePriceSelected|| destroyed || validatedRestoreSelected || reconciliationSelected || retainedInspectionSelected ||
                nativePreflight || sandboxNoAds || controller != null || offersById.Count != 0 || purchaseBusy || restoreBusy ||
                receiptRefreshBusy || fetchBusy || processing.Count != 0 || confirming.Count != 0 ||
                !PreflightContextAllowed(Application.isEditor, Application.platform, Debug.isDebugBuild, CloudServices.CloudBootstrap.EnvironmentName) ||
                !NativeReady(CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, storeRevision)) return;
            var definitions = StorePriceCatalog(offers);
            if (definitions == null) return;
            // Establish isolation BEFORE obtaining the controller, registering callbacks or connecting.
            storePriceSelected = true;
            storePriceDefinitions = definitions;
            storePriceOwner = CloudServices.AccountService.PlayerId;
            storePriceSession = CloudServices.AccountService.SessionRevision;
            storePriceRevision = storeRevision;
            storePriceEnvironment = CloudServices.CloudBootstrap.EnvironmentName;
            try
            {
                if (!StorePriceScopeReady()) { InvalidateStorePrices(); return; }
                controller = UnityEngine.Purchasing.UnityIAPServices.StoreController();
                AttachStorePriceHandlers();
                Report("Reading five Apple bundle prices only. Checkout closed; no purchase/restore/receipt or recovery operations.");
                await controller.Connect();
                if (!StorePriceScopeReady()) InvalidateStorePrices();
            }
            catch (Exception) { InvalidateStorePrices(); Report("Bundle prices unavailable. Relaunch to retry; no transaction operations performed."); }
        }

        private void AttachStorePriceHandlers()
        {
            controller.OnStoreConnected += StorePriceConnected;
            controller.OnStoreDisconnected += StorePriceDisconnected;
            controller.OnProductsFetched += StorePriceProductsFetched;
            controller.OnProductsFetchFailed += StorePriceProductsFailed;
            controller.OnAuthAccountChanged += StorePriceAccountChanged;
            controller.OnPurchasePending += IgnoreStorePricePending;
            controller.OnPurchaseConfirmed += IgnoreStorePriceConfirmed;
            controller.OnPurchaseFailed += IgnoreStorePriceFailed;
            controller.OnPurchaseDeferred += IgnoreStorePriceDeferred;
            controller.OnPurchasesFetched += IgnoreStorePriceOrders;
            controller.OnPurchasesFetchFailed += IgnoreStorePriceOrdersFailed;
        }

        private void DetachStorePriceHandlers()
        {
            if (!storePriceSelected || controller == null) return;
            controller.OnStoreConnected -= StorePriceConnected;
            controller.OnStoreDisconnected -= StorePriceDisconnected;
            controller.OnProductsFetched -= StorePriceProductsFetched;
            controller.OnProductsFetchFailed -= StorePriceProductsFailed;
            controller.OnAuthAccountChanged -= StorePriceAccountChanged;
            controller.OnPurchasePending -= IgnoreStorePricePending;
            controller.OnPurchaseConfirmed -= IgnoreStorePriceConfirmed;
            controller.OnPurchaseFailed -= IgnoreStorePriceFailed;
            controller.OnPurchaseDeferred -= IgnoreStorePriceDeferred;
            controller.OnPurchasesFetched -= IgnoreStorePriceOrders;
            controller.OnPurchasesFetchFailed -= IgnoreStorePriceOrdersFailed;
        }

        private void StorePriceConnected()
        {
            if (!TryBeginStorePriceFetch(StorePriceScopeReady(), ref storePriceFetchIssued)) return;
            // No connection retry or product retry is initiated by this mode; duplicate/reconnect callbacks cannot refetch.
            try { controller.FetchProductsWithNoRetries(storePriceDefinitions); }
            catch (Exception) { InvalidateStorePrices(); }
        }

        private void StorePriceProductsFetched(List<UnityEngine.Purchasing.Product> products)
        {
            if (!StorePriceScopeReady() || !storePriceFetchIssued) { InvalidateStorePrices(); return; }
            var accepted = ReadStorePriceProducts(storePriceDefinitions, products);
            storePrices.Clear();
            foreach (var pair in accepted) storePrices.Add(pair.Key, pair.Value);
            RaiseStorePricesChanged();
        }

        private void StorePriceProductsFailed(UnityEngine.Purchasing.ProductFetchFailed failure) => InvalidateStorePrices();
        private void StorePriceDisconnected(UnityEngine.Purchasing.StoreConnectionFailureDescription failure) => InvalidateStorePrices();
        private void StorePriceAccountChanged() { storeRevision++; InvalidateStorePrices(); }
        private void InvalidateStorePrices()
        {
            storePriceInvalidated = true;
            storePrices.Clear();
            RaiseStorePricesChanged();
        }
        private static void RaiseStorePricesChanged()
        {
            try { StorePricesChanged?.Invoke(); }
            catch (Exception) { Debug.LogWarning("[IAP] Price display observer failed; checkout remains closed."); }
        }

        // Dedicated handlers never inspect order contents, receipts or identifiers and never forward to recovery.
        private void IgnoreStorePricePending(UnityEngine.Purchasing.PendingOrder order) { }
        private void IgnoreStorePriceConfirmed(UnityEngine.Purchasing.Order order) { }
        private void IgnoreStorePriceFailed(UnityEngine.Purchasing.FailedOrder order) { }
        private void IgnoreStorePriceDeferred(UnityEngine.Purchasing.DeferredOrder order) { }
        private void IgnoreStorePriceOrders(UnityEngine.Purchasing.Orders orders) { }
        private void IgnoreStorePriceOrdersFailed(UnityEngine.Purchasing.PurchasesFetchFailureDescription failure) { }
    }
}
