using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class SmallSandboxPurchaseTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private const string ProductId = "cityblocks.bundle.small";
        private static readonly Type Provider = typeof(Gameplay.UnityIapProvider);
        private static readonly Type Recovery = Provider.Assembly.GetType("CloudServices.ApplePurchaseRecovery");
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
        private static object Call(object target, string method, params object[] args) => Provider.GetMethod(method, Flags).Invoke(target, args);
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, Flags).SetValue(target, value);
        private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, Flags).GetValue(target);
        private static bool Property(object target, string name) => (bool)Provider.GetProperty(name, Flags).GetValue(target);

        private sealed class AppleInfo : UnityEngine.Purchasing.IAppleOrderInfo
        {
            public string AppReceipt => null;
            public string OriginalTransactionID { get; set; } = "small-fixture";
            public UnityEngine.Purchasing.OwnershipType OwnershipType { get; set; } = UnityEngine.Purchasing.OwnershipType.Purchased;
            public string StoreName { get; set; } = "AppleAppStore";
            public Guid? AppAccountToken { get; set; } = new Guid("11111111-1111-1111-1111-111111111111");
            public string jwsRepresentation { get; set; }
        }
        private sealed class Info : UnityEngine.Purchasing.IOrderInfo
        {
            public UnityEngine.Purchasing.IAppleOrderInfo Apple { get; set; } = new AppleInfo();
            public UnityEngine.Purchasing.IGoogleOrderInfo Google => null;
            public UnityEngine.Purchasing.IPaymentProvidersOrderInfo PaymentProviders => null;
            public List<UnityEngine.Purchasing.IPurchasedProductInfo> PurchasedProductInfo { get; set; } = new List<UnityEngine.Purchasing.IPurchasedProductInfo>();
            public string Receipt => null;
            public string TransactionID { get; set; } = "small-fixture";
        }
        private static UnityEngine.Purchasing.Product Product(string id = ProductId, string storeId = ProductId,
            UnityEngine.Purchasing.ProductType type = UnityEngine.Purchasing.ProductType.Consumable,
            decimal price = 9.99m, string currency = "USD", string priceText = "$9.99", bool available = true)
        {
            var constructor = typeof(UnityEngine.Purchasing.Product).GetConstructor(Flags, null,
                new[] { typeof(UnityEngine.Purchasing.ProductDefinition), typeof(UnityEngine.Purchasing.ProductMetadata), typeof(bool) }, null);
            return (UnityEngine.Purchasing.Product)constructor.Invoke(new object[] {
                new UnityEngine.Purchasing.ProductDefinition(id, storeId, type),
                new UnityEngine.Purchasing.ProductMetadata(priceText, "Small", "Detached fixture, not live Apple evidence", currency, price), available });
        }
        private static UnityEngine.Purchasing.PendingOrder Order(UnityEngine.Purchasing.Product product, Info info = null, int quantity = 1, bool multiple = false)
        {
            var items = new List<UnityEngine.Purchasing.CartItem> { new UnityEngine.Purchasing.CartItem(product, quantity) };
            if (multiple) items.Add(new UnityEngine.Purchasing.CartItem(Product("cityblocks.noads", "cityblocks.noads", UnityEngine.Purchasing.ProductType.NonConsumable)));
            return new UnityEngine.Purchasing.PendingOrder(new UnityEngine.Purchasing.Cart(items), info ?? new Info());
        }
        private static IList Rewards()
        {
            var type = Recovery.GetNestedType("Reward", Flags);
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type));
            foreach (var id in new[] { "COINS", "PU_DELETE", "PU_LOOKAHEAD", "PU_LEVELUP", "PU_EXTRATURNS" })
            {
                var reward = Activator.CreateInstance(type, true);
                Set(reward, "id", id); Set(reward, "amount", id == "COINS" ? 2500 : 3);
                list.Add(reward);
            }
            return list;
        }
        private static bool Grant(object rewards, string economy = "RMP_SMALL", string product = ProductId) =>
            (bool)Call(null, "SmallSandboxGrantMatches", economy, product, rewards);
        private static bool History(IList entries) => (bool)Recovery.GetMethod("SmallSandboxHistoryRequiresReview", Flags).Invoke(null, new object[] { entries });

        [MenuItem("Tools/City Blocks/Tests/Small Sandbox Purchase Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Run in idle Edit Mode.");
            SessionState.SetBool("SmallSandboxPurchaseTests.Passed", false); checks = 0;
            string[] keys = { "cityblocks_iap_recovery_v1", "cityblocks_wallet_cache", "cityblocks_step35_starter_probe_v1",
                "cityblocks_no_ads_cloud_v1_development", "cityblocks_no_ads_cloud_v1_production", "cityblocks_no_ads_owned" };
            var existed = keys.ToDictionary(k => k, k => PlayerPrefs.HasKey(k));
            var original = keys.ToDictionary(k => k, k => PlayerPrefs.GetString(k, ""));
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene(); bool dirty = active.isDirty;
            object oldInstance = Provider.GetField("instance", Flags).GetValue(null);
            var fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixture);
            Gameplay.StoreOfferDefinition offer = null;
            try
            {
                Check(Grant(Rewards()), "Exact Small rewards rejected.");
                Check(!Grant(null) && !Grant(Rewards(), "RMP_NOADS") && !Grant(Rewards(), product: "cityblocks.bundle.starter"), "Wrong/missing mapping accepted.");
                var rewards = Rewards(); rewards.RemoveAt(0); Check(!Grant(rewards), "Missing reward accepted.");
                rewards = Rewards(); rewards.Add(rewards[0]); Check(!Grant(rewards), "Duplicate reward accepted.");
                rewards = Rewards(); rewards[0] = null; Check(!Grant(rewards), "Null reward accepted.");
                foreach (int index in Enumerable.Range(0, 5))
                {
                    rewards = Rewards(); Set(rewards[index], "amount", index == 0 ? 2501 : 4); Check(!Grant(rewards), "Wrong quantity accepted.");
                    Set(rewards[index], "amount", 0); Check(!Grant(rewards), "Zero reward accepted.");
                    rewards = Rewards(); Set(rewards[index], "inventory", true); Check(!Grant(rewards), "Inventory reward accepted for currency.");
                    rewards = Rewards(); Set(rewards[index], "id", "NO_ADS"); Check(!Grant(rewards), "No Ads reward accepted.");
                }
                Check((bool)Call(null, "SmallSandboxProductMatches", Product()), "Exact native product rejected.");
                foreach (var bad in new[] { Product("cityblocks.bundle.medium"), Product(storeId: "cityblocks.noads"),
                    Product(type: UnityEngine.Purchasing.ProductType.NonConsumable), Product(price: 0), Product(currency: ""),
                    Product(priceText: ""), Product(available: false), null })
                    Check(!(bool)Call(null, "SmallSandboxProductMatches", bad), "Invalid Small native product accepted.");
                Check((bool)Call(null, "SmallSandboxOrderMatches", Order(Product())), "Exact Small order rejected.");
                Check(!(bool)Call(null, "SmallSandboxOrderMatches", Order(Product(), quantity: 2)), "Multi-quantity order accepted.");
                Check(!(bool)Call(null, "SmallSandboxOrderMatches", Order(Product(), multiple: true)), "Multi-item order accepted.");
                var info = new Info { TransactionID = "" }; Check(!(bool)Call(null, "SmallSandboxOrderMatches", Order(Product(), info)), "Missing transaction accepted.");
                info = new Info { Apple = null }; Check(!(bool)Call(null, "SmallSandboxOrderMatches", Order(Product(), info)), "Non-Apple order accepted.");
                info = new Info(); ((AppleInfo)info.Apple).OwnershipType = UnityEngine.Purchasing.OwnershipType.FamilyShared;
                Check(!(bool)Call(null, "SmallSandboxOrderMatches", Order(Product(), info)), "Family-shared order accepted.");
                var noAds = Order(Product("cityblocks.noads", "cityblocks.noads", UnityEngine.Purchasing.ProductType.NonConsumable));
                Check(!(bool)Call(null, "SmallSandboxOrderReferencesProduct", noAds), "No Ads forwarded into Small filter.");
                Check((bool)Call(null, "SmallSandboxOrderReferencesProduct", Order(Product(type: UnityEngine.Purchasing.ProductType.NonConsumable))), "Malformed Small order would leave new buy open.");

                offer = ScriptableObject.CreateInstance<Gameplay.StoreOfferDefinition>();
                offer.productId = offer.appleProductId = ProductId; offer.economyPurchaseId = "RMP_SMALL"; offer.coinReward = 2500;
                offer.includedUses.deleteUses = offer.includedUses.deleteRowUses = offer.includedUses.levelUpUses = offer.includedUses.extraTurnsUses = 3;
                Check((bool)Call(null, "SmallSandboxOfferMatches", offer) && !offer.CheckoutEnabled, "Small exact offer/gate incorrect.");
                foreach (string flag in new[] { "starterOffer", "coinOnlyOffer", "nonConsumable", "noAdsOffer" })
                { Set(offer, flag, true); Check(!(bool)Call(null, "SmallSandboxOfferMatches", offer), "Unsupported offer flag accepted."); Set(offer, flag, false); }
                offer.extraMovesOnPurchase = 5; Check(!(bool)Call(null, "SmallSandboxOfferMatches", offer), "Level continuation accepted."); offer.extraMovesOnPurchase = 0;
                offer.coinReward = 2499; Check(!(bool)Call(null, "SmallSandboxOfferMatches", offer), "Wrong displayed reward accepted.");
                var entryType = Recovery.GetNestedType("Entry", Flags);
                var entries = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(entryType));
                Check(!History(entries) && History(null), "Empty/missing history policy incorrect.");
                var entry = Activator.CreateInstance(entryType, true); Set(entry, "product", ProductId); Set(entry, "economyId", "RMP_SMALL"); entries.Add(entry);
                Check(History(entries), "Unvalidated Small history ignored."); Set(entry, "redemptionStarted", true);
                Check(History(entries), "Uncertain redemption allowed another payment."); Set(entry, "validated", true);
                Check(History(entries), "Unconfirmed validated order allowed another payment."); Set(entry, "confirmed", true);
                Check(!History(entries), "Confirmed consumable treated as uncertain."); Set(entry, "economyId", "RMP_OTHER");
                Check(History(entries), "Mismatched retained Small mapping ignored.");
                Set(entry, "product", "cityblocks.noads"); Set(entry, "economyId", "RMP_NOADS"); Set(entry, "confirmed", false);
                Check(!History(entries), "Retained No Ads history changed Small eligibility.");
                object[] latch = { false, false }; Check(!(bool)Call(null, "TryBeginSmallSandboxPayment", latch) && !(bool)latch[1], "Blocked payment consumed latch.");
                latch[0] = true; Check((bool)Call(null, "TryBeginSmallSandboxPayment", latch) && (bool)latch[1], "Ready payment failed to latch.");
                Check(!(bool)Call(null, "TryBeginSmallSandboxPayment", latch) && (bool)latch[1], "Payment repeated/reset latch.");

                var host = new GameObject("Small Sandbox detached fixture"); host.SetActive(false);
                var provider = host.AddComponent<Gameplay.UnityIapProvider>();
                foreach (bool ack in new[] { false, true })
                { var task = (Task)Call(provider, "StartSmallSandboxAsync", ack); Check(task.IsCompleted && !Get<bool>(provider, "smallSandboxSelected") && Get<object>(provider, "controller") == null, "Editor connected native store."); }
                foreach (string mode in new[] { "storePriceSelected", "nativePreflight", "sandboxNoAds", "retainedInspectionSelected", "reconciliationSelected", "validatedRestoreSelected", "smallSandboxSelected" })
                { Set(provider, mode, true); Check(!(bool)Call(provider, "SmallSandboxCanSelect"), "Existing mode convertible: " + mode); Set(provider, mode, false); }
                Set(provider, "smallSandboxSelected", true); Set(provider, "smallSandboxOwner", "A");
                Set(provider, "connected", true); Set(provider, "productsReady", true); Set(provider, "smallSandboxRecoveryChecked", true);
                Check(!Property(provider, "CanBuySmallSandbox") && !(bool)Call(provider, "SmallSandboxReady"), "Editor bypassed SDK routing.");
                foreach (string gate in new[] { "CanStartValidatedRestore", "CanStartReconciliation", "CanInspectRetainedPurchase" }) Check(!Property(provider, gate), "Small joined No Ads mode.");
                var buy = (Task)Call(provider, "BuySmallSandboxAsync", false); Check(buy.IsCompleted && !Get<bool>(provider, "smallSandboxPurchaseAttempted"), "Unacknowledged purchase started.");
                provider.Purchase(ProductId); provider.RestorePurchases(); provider.RefreshAppleReceipt(); provider.CheckPendingPurchases("back_online");
                Check(!Get<bool>(provider, "purchaseBusy") && !Get<bool>(provider, "fetchBusy") && !Get<bool>(provider, "restoreBusy") && !Get<bool>(provider, "receiptRefreshBusy"), "Public route opened operation.");
                Call(provider, "ProcessPendingPurchase", noAds);
                var processing = Get<HashSet<string>>(provider, "processing");
                Call(provider, "ProcessOrderAsync", noAds, "resume");
                Check(processing.Count == 0 && !Get<bool>(provider, "smallSandboxPurchaseAttempted"), "No Ads order processed or altered Small attempt.");
                Set(provider, "smallSandboxPurchaseAttempted", true);
                Call(provider, "OnCloudSessionChanged", "B"); Call(provider, "OnCloudSessionChanged", "A"); Call(provider, "OnStoreAccountChanged");
                Check(Get<bool>(provider, "smallSandboxInvalidated") && Get<bool>(provider, "smallSandboxPurchaseAttempted") && Get<long>(provider, "storeRevision") == 3, "Account change revived/reset Small test.");
                Call(provider, "OnProductsFetched", new List<UnityEngine.Purchasing.Product> { Product() });
                Check(!Get<bool>(provider, "productsReady") && Get<object>(provider, "controller") == null, "Late metadata revived invalidated scope.");
                var confirming = Get<HashSet<string>>(provider, "confirming"); confirming.Add("small-fixture"); Call(provider, "OnPurchaseConfirmed", noAds);
                Check(confirming.Contains("small-fixture"), "Unrelated confirmation modified tracking.");
                Provider.GetField("instance", Flags).SetValue(null, provider);
                var uiHost = new GameObject("Small preflight UI fixture"); uiHost.SetActive(false);
                var ui = uiHost.AddComponent<CloudServices.Debugging.NoAdsNativePreflight>();
                ui.GetType().GetMethod("BuildUi", Flags).Invoke(ui, null);
                ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                var buttons = uiHost.GetComponentsInChildren<UnityEngine.UI.Button>(true);
                Check(buttons.Length == 19, "Unexpected development UI controls.");
                var smallBuy = buttons.Single(b => b.name == "BuySandboxSmall");
                Check(smallBuy.gameObject.activeSelf && !smallBuy.interactable, "Invalidated Small UI buy is not closed.");
                foreach (string name in new[] { "StartSandboxNoAds", "BuySandboxNoAds", "ConnectReadOnly", "RefreshReceipt", "RestoreValidatedNoAds", "ReconcileRetainedNoAds", "InspectRetainedPurchase", "StartSandboxSmall", "StartSandboxMedium", "BuySandboxMedium", "StartSandboxLarge", "StartSandboxMega", "BuySandboxBundle" })
                    Check(!buttons.Single(b => b.name == name).gameObject.activeSelf, "Unrelated action exposed in Small mode: " + name);
                Check(!(bool)ui.GetType().GetMethod("AcknowledgeSmallPurchase", Flags).Invoke(ui, null),"First BUY acknowledgement requested payment.");
                Check(smallBuy.GetComponentInChildren<TMPro.TMP_Text>().text.Contains("CONFIRM BUY SMALL"), "Purchase acknowledgement not visible.");
                Set(provider, "smallSandboxSelected", false); Set(provider, "storePriceSelected", true);
                ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                Check(!smallBuy.gameObject.activeSelf && !buttons.Single(b => b.name == "StartSandboxSmall").gameObject.activeSelf, "Price-only mode exposed purchase/mode conversion.");
                Check(uiHost.GetComponentsInChildren<TMPro.TMP_Text>(true).Any(t => t.text.Contains("Relaunch, then select Small Sandbox")), "Price-only relaunch instruction absent.");
                Set(provider, "storePriceSelected", false); ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                Check(buttons.Single(b => b.name == "StartSandboxSmall").gameObject.activeSelf && !smallBuy.gameObject.activeSelf, "Idle Small selection incorrect.");
                Set(ui, "_simulationSelected", true); ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                Check(!buttons.Single(b => b.name == "StartSandboxSmall").gameObject.activeSelf && !smallBuy.gameObject.activeSelf, "Simulation exposed Small actions.");
                foreach (var button in buttons)
                { Check(button.targetGraphic != null && button.targetGraphic.raycastTarget, "Missing interactive graphic."); Check(button.GetComponent<UnityEngine.UI.LayoutElement>() != null && button.GetComponent<UnityEngine.UI.LayoutElement>().preferredHeight == (button.name == "OpenPreflight" ? 52 : 52), "Control styling changed."); }
                Set(ui, "_simulationSelected", false);
                ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                ui.enabled = false;
                uiHost.SetActive(true);
                var dialog = Get<GameObject>(ui, "_dialog");
                dialog.SetActive(true);
                Canvas.ForceUpdateCanvases();
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)dialog.transform);
                foreach (var button in buttons.Where(b => b.gameObject.activeInHierarchy && b.name != "OpenPreflight"))
                {
                    var rect = (RectTransform)button.transform;
                    Check(rect.rect.width > 0 && rect.rect.height >= 40, "Idle control has invalid touch bounds: " + button.name);
                    var corners = new Vector3[4]; rect.GetWorldCorners(corners);
                    var parentRect = (RectTransform)dialog.transform;
                    Check(corners.All(c => parentRect.rect.Contains(parentRect.InverseTransformPoint(c))), "Idle control outside dialog: " + button.name);
                }
                Set(provider, "smallSandboxSelected", true);
                ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                dialog.SetActive(true);
                Canvas.ForceUpdateCanvases();
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)dialog.transform);
                Check(((RectTransform)smallBuy.transform).rect.width > 0 && ((RectTransform)smallBuy.transform).rect.height >= 40, "Selected Small buy touch bounds invalid.");
                string source = File.ReadAllText("Assets/Scripts/Gameplay/UnityIapProvider.SmallSandbox.cs");
                int start = source.IndexOf("internal async Task BuySmallSandboxAsync", StringComparison.Ordinal);
                int definition = source.IndexOf("await ValidateSmallSandboxDefinitionAsync()", start, StringComparison.Ordinal);
                int wallet = source.IndexOf("await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync", start, StringComparison.Ordinal);
                int token = source.IndexOf("SetAppAccountToken", start, StringComparison.Ordinal);
                int attempt = source.IndexOf("TryBeginSmallSandboxPayment(SmallSandboxReady()", start, StringComparison.Ordinal);
                int payment = source.IndexOf("controller.PurchaseProduct(product)", start, StringComparison.Ordinal);
                Check(definition > start && wallet > definition && token > wallet && attempt > token && payment > attempt, "Prepayment validation/token/latch ordering incorrect.");
                Check(!source.Contains("RestoreTransactions") && !source.Contains("RedeemAppleAppStorePurchaseAsync") && !source.Contains("ConfirmPurchase("), "Small created parallel restore/redemption/confirmation machinery.");
            }
            finally
            {
                Provider.GetField("instance", Flags).SetValue(null, oldInstance);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(active);
                EditorSceneManager.CloseScene(fixture, true);
                if (offer != null) UnityEngine.Object.DestroyImmediate(offer);
            }
            foreach (string key in keys) Check(PlayerPrefs.HasKey(key) == existed[key] && PlayerPrefs.GetString(key, "") == original[key], "Journal/cache changed: " + key);
            Check(PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy, "Legacy ownership changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) && Convert.ToBase64String(progress) == Convert.ToBase64String(File.ReadAllBytes(progressPath)), "Progress changed.");
            Check(active.isDirty == dirty && !EditorApplication.isPlaying, "MainMenu/editor state changed.");
            SessionState.SetBool("SmallSandboxPurchaseTests.Passed", true);
            SessionState.SetInt("SmallSandboxPurchaseTests.Checks", checks);
            Debug.Log("[Small Sandbox Purchase] " + checks + " detached Editor checks PASSED. No native store, receipt refresh, purchase, redemption, account change or Play Mode performed.");
        }
    }
}
