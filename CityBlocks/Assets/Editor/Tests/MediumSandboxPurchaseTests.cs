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
    internal static class MediumSandboxPurchaseTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private const string ProductId = "cityblocks.bundle.medium";
        private static readonly Type Provider = typeof(Gameplay.UnityIapProvider);
        private static readonly Type Recovery = Provider.Assembly.GetType("CloudServices.ApplePurchaseRecovery");
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
        private static object Call(object target, string name, params object[] args) => Provider.GetMethod(name, Flags).Invoke(target, args);
        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Flags).SetValue(target, value);
        private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, Flags).GetValue(target);
        private static bool Property(object target, string name) => (bool)Provider.GetProperty(name, Flags).GetValue(target);

        private sealed class AppleInfo : UnityEngine.Purchasing.IAppleOrderInfo
        {
            public string AppReceipt => null;
            public string OriginalTransactionID { get; set; } = "medium-fixture";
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
            public string TransactionID { get; set; } = "medium-fixture";
        }
        private static UnityEngine.Purchasing.Product Product(string id = ProductId, string storeId = ProductId,
            UnityEngine.Purchasing.ProductType type = UnityEngine.Purchasing.ProductType.Consumable,
            decimal price = 19.99m, string currency = "USD", string text = "$19.99", bool available = true)
        {
            var constructor = typeof(UnityEngine.Purchasing.Product).GetConstructor(Flags, null,
                new[] { typeof(UnityEngine.Purchasing.ProductDefinition), typeof(UnityEngine.Purchasing.ProductMetadata), typeof(bool) }, null);
            return (UnityEngine.Purchasing.Product)constructor.Invoke(new object[] {
                new UnityEngine.Purchasing.ProductDefinition(id, storeId, type),
                new UnityEngine.Purchasing.ProductMetadata(text, "Medium", "Detached test metadata, NOT live Apple evidence", currency, price), available });
        }
        private static UnityEngine.Purchasing.PendingOrder Order(UnityEngine.Purchasing.Product product, Info info = null, int quantity = 1, bool multiple = false)
        {
            var items = new List<UnityEngine.Purchasing.CartItem> { new UnityEngine.Purchasing.CartItem(product, quantity) };
            if (multiple) items.Add(new UnityEngine.Purchasing.CartItem(Product("cityblocks.bundle.small", "cityblocks.bundle.small")));
            return new UnityEngine.Purchasing.PendingOrder(new UnityEngine.Purchasing.Cart(items), info ?? new Info());
        }
        private static IList Rewards()
        {
            var type = Recovery.GetNestedType("Reward", Flags);
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type));
            foreach (var id in new[] { "COINS", "PU_DELETE", "PU_LOOKAHEAD", "PU_LEVELUP", "PU_EXTRATURNS" })
            {
                var reward = Activator.CreateInstance(type, true);
                Set(reward, "id", id); Set(reward, "amount", id == "COINS" ? 6000 : 5); list.Add(reward);
            }
            return list;
        }
        private static bool Grant(object rewards, string economy = "RMP_MEDIUM", string product = ProductId) =>
            (bool)Call(null, "MediumSandboxGrantMatches", economy, product, rewards);
        private static bool History(IList entries) => (bool)Recovery.GetMethod("MediumSandboxHistoryRequiresReview", Flags).Invoke(null, new object[] { entries });

        [MenuItem("Tools/City Blocks/Tests/Medium Sandbox Purchase Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Run in idle Edit Mode.");
            SessionState.SetBool("MediumSandboxPurchaseTests.Passed", false); checks = 0;
            string[] keys = { "cityblocks_iap_recovery_v1", "cityblocks_wallet_cache", "cityblocks_step35_starter_probe_v1",
                "cityblocks_no_ads_cloud_v1_development", "cityblocks_no_ads_cloud_v1_production", "cityblocks_no_ads_owned" };
            var exists = keys.ToDictionary(k => k, k => PlayerPrefs.HasKey(k));
            var saved = keys.ToDictionary(k => k, k => PlayerPrefs.GetString(k, ""));
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            var originalScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene(); bool dirty = originalScene.isDirty;
            object oldInstance = Provider.GetField("instance", Flags).GetValue(null);
            var fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixture);
            Gameplay.StoreOfferDefinition offer = null;
            try
            {
                Check(Grant(Rewards()), "Exact Medium rewards rejected.");
                Check(!Grant(null), "Null reward list accepted.");
                foreach (var id in new[] { "RMP_SMALL", "RMP_STARTER", "RMP_LARGE", "RMP_NOADS" }) Check(!Grant(Rewards(), id), "Other Economy purchase accepted.");
                foreach (var product in new[] { "cityblocks.bundle.small", "cityblocks.bundle.starter", "cityblocks.bundle.large", "cityblocks.noads" }) Check(!Grant(Rewards(), product: product), "Other native product accepted.");
                var rewards = Rewards(); rewards.RemoveAt(0); Check(!Grant(rewards), "Missing reward accepted.");
                rewards = Rewards(); rewards.Add(rewards[0]); Check(!Grant(rewards), "Duplicate reward accepted.");
                rewards = Rewards(); rewards[0] = null; Check(!Grant(rewards), "Null reward accepted.");
                for (int index = 0; index < 5; index++)
                {
                    rewards = Rewards(); Set(rewards[index], "amount", index == 0 ? 6001 : 6); Check(!Grant(rewards), "Wrong reward amount accepted.");
                    Set(rewards[index], "amount", 0); Check(!Grant(rewards), "Zero reward accepted.");
                    rewards = Rewards(); Set(rewards[index], "inventory", true); Check(!Grant(rewards), "Inventory substituted for currency.");
                    rewards = Rewards(); Set(rewards[index], "id", "NO_ADS"); Check(!Grant(rewards), "No Ads reward accepted.");
                }
                Check((bool)Call(null, "MediumSandboxProductMatches", Product()), "Exact Medium native product rejected.");
                foreach (var bad in new[] { Product("cityblocks.bundle.small"), Product(storeId: "cityblocks.bundle.small"),
                    Product(type: UnityEngine.Purchasing.ProductType.NonConsumable), Product(price: 0), Product(currency: ""), Product(text: ""), Product(available: false), null })
                    Check(!(bool)Call(null, "MediumSandboxProductMatches", bad), "Invalid Medium metadata accepted.");
                Check((bool)Call(null, "MediumSandboxOrderMatches", Order(Product())), "Exact Medium order rejected.");
                Check(!(bool)Call(null, "MediumSandboxOrderMatches", Order(Product(), quantity: 2)), "Multi-quantity order accepted.");
                Check(!(bool)Call(null, "MediumSandboxOrderMatches", Order(Product(), multiple: true)), "Multi-item order accepted.");
                Check(!(bool)Call(null, "MediumSandboxOrderMatches", Order(Product(), new Info { Apple = null })), "Non-Apple order accepted.");
                Check(!(bool)Call(null, "MediumSandboxOrderMatches", Order(Product(), new Info { TransactionID = "" })), "Missing transaction accepted.");
                var info = new Info(); ((AppleInfo)info.Apple).OwnershipType = UnityEngine.Purchasing.OwnershipType.FamilyShared;
                Check(!(bool)Call(null, "MediumSandboxOrderMatches", Order(Product(), info)), "Family-shared order accepted.");
                var smallOrder = Order(Product("cityblocks.bundle.small", "cityblocks.bundle.small"));
                var noAdsOrder = Order(Product("cityblocks.noads", "cityblocks.noads", UnityEngine.Purchasing.ProductType.NonConsumable));
                Check(!(bool)Call(null, "MediumSandboxOrderReferencesProduct", smallOrder), "Small order forwarded into Medium.");
                Check(!(bool)Call(null, "MediumSandboxOrderReferencesProduct", noAdsOrder), "No Ads order forwarded into Medium.");
                Check((bool)Call(null, "MediumSandboxOrderReferencesProduct", Order(Product(type: UnityEngine.Purchasing.ProductType.NonConsumable))), "Malformed Medium order could leave new payment open.");
                offer = ScriptableObject.CreateInstance<Gameplay.StoreOfferDefinition>();
                offer.productId = offer.appleProductId = ProductId; offer.economyPurchaseId = "RMP_MEDIUM"; offer.coinReward = 6000;
                offer.includedUses.deleteUses = offer.includedUses.deleteRowUses = offer.includedUses.levelUpUses = offer.includedUses.extraTurnsUses = 5;
                Check((bool)Call(null, "MediumSandboxOfferMatches", offer) && !offer.CheckoutEnabled, "Medium exact offer/gate incorrect.");
                foreach (var flag in new[] { "starterOffer", "coinOnlyOffer", "noAdsOffer", "nonConsumable" })
                { Set(offer, flag, true); Check(!(bool)Call(null, "MediumSandboxOfferMatches", offer), "Unsupported offer flag accepted."); Set(offer, flag, false); }
                offer.coinReward = 5999; Check(!(bool)Call(null, "MediumSandboxOfferMatches", offer), "Incorrect coin display reward accepted."); offer.coinReward = 6000;
                offer.extraMovesOnPurchase = 5; Check(!(bool)Call(null, "MediumSandboxOfferMatches", offer), "Level continuation accepted."); offer.extraMovesOnPurchase = 0;
                offer.includedUses.deleteUses = 4; Check(!(bool)Call(null, "MediumSandboxOfferMatches", offer), "Wrong power-up display reward accepted.");
                var entryType = Recovery.GetNestedType("Entry", Flags);
                var entries = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(entryType));
                Check(!History(entries) && History(null), "Empty/missing history policy incorrect.");
                var entry = Activator.CreateInstance(entryType, true); Set(entry, "product", ProductId); Set(entry, "economyId", "RMP_MEDIUM"); entries.Add(entry);
                Check(History(entries), "Unvalidated Medium history ignored."); Set(entry, "redemptionStarted", true);
                Check(History(entries), "Uncertain redemption allowed payment."); Set(entry, "validated", true);
                Check(History(entries), "Unconfirmed validated order allowed payment."); Set(entry, "confirmed", true);
                Check(!History(entries), "Confirmed consumable incorrectly uncertain."); Set(entry, "economyId", "RMP_SMALL");
                Check(History(entries), "Mismatched Medium history ignored.");
                foreach (var pair in new[] { new[] { "cityblocks.bundle.small", "RMP_SMALL" }, new[] { "cityblocks.noads", "RMP_NOADS" } })
                { Set(entry, "product", pair[0]); Set(entry, "economyId", pair[1]); Set(entry, "confirmed", false); Check(!History(entries), "Unrelated history altered Medium eligibility."); }
                object[] latch = { false, false }; Check(!(bool)Call(null, "TryBeginMediumSandboxPayment", latch) && !(bool)latch[1], "Blocked payment consumed attempt.");
                latch[0] = true; Check((bool)Call(null, "TryBeginMediumSandboxPayment", latch) && (bool)latch[1], "Ready payment not latched.");
                Check(!(bool)Call(null, "TryBeginMediumSandboxPayment", latch) && (bool)latch[1], "Payment latch repeated/reset.");

                var host = new GameObject("Detached Medium provider fixture"); host.SetActive(false);
                var provider = host.AddComponent<Gameplay.UnityIapProvider>();
                foreach (bool ack in new[] { false, true })
                { var task = (Task)Call(provider, "StartMediumSandboxAsync", ack); Check(task.IsCompleted && !Get<bool>(provider, "mediumSandboxSelected") && Get<object>(provider, "controller") == null, "Editor obtained native store."); }
                foreach (var mode in new[] { "mediumSandboxSelected", "smallSandboxSelected", "storePriceSelected", "nativePreflight", "sandboxNoAds", "retainedInspectionSelected", "reconciliationSelected", "validatedRestoreSelected" })
                { Set(provider, mode, true); Check(!(bool)Call(provider, "MediumSandboxCanSelect"), "Existing mode converted: " + mode); Set(provider, mode, false); }
                Set(provider, "mediumSandboxSelected", true); Set(provider, "mediumSandboxOwner", "A");
                Set(provider, "connected", true); Set(provider, "productsReady", true); Set(provider, "mediumSandboxRecoveryChecked", true);
                Check(!(bool)Call(provider, "MediumSandboxReady") && !Property(provider, "CanBuyMediumSandbox"), "Editor bypassed native SDK routing.");
                Check(!(bool)Call(provider, "SmallSandboxCanSelect"), "Medium converted into Small selection.");
                foreach (var gate in new[] { "CanStartValidatedRestore", "CanStartReconciliation", "CanInspectRetainedPurchase" }) Check(!Property(provider, gate), "Medium joined No Ads mode.");
                var blockedBuy = (Task)Call(provider, "BuyMediumSandboxAsync", false);
                Check(blockedBuy.IsCompleted && !Get<bool>(provider, "mediumSandboxPurchaseAttempted"), "Unacknowledged buy consumed attempt.");
                provider.Purchase(ProductId); provider.Purchase("cityblocks.bundle.small"); provider.RestorePurchases(); provider.RefreshAppleReceipt(); provider.CheckPendingPurchases("resume");
                Check(!Get<bool>(provider, "purchaseBusy") && !Get<bool>(provider, "fetchBusy") && !Get<bool>(provider, "restoreBusy") && !Get<bool>(provider, "receiptRefreshBusy"), "Public route opened operation.");
                foreach (var order in new[] { smallOrder, noAdsOrder })
                {
                    Call(provider, "ProcessPendingPurchase", order); Call(provider, "ProcessOrderAsync", order, "resume"); Call(provider, "OnPurchaseConfirmed", order);
                    Check(Get<HashSet<string>>(provider, "processing").Count == 0 && !Get<bool>(provider, "mediumSandboxPurchaseAttempted"), "Unrelated order processed or altered attempt.");
                }
                Set(provider, "mediumSandboxPurchaseAttempted", true);
                Call(provider, "OnCloudSessionChanged", "B"); Call(provider, "OnCloudSessionChanged", "A"); Call(provider, "OnStoreAccountChanged");
                Check(Get<bool>(provider, "mediumSandboxInvalidated") && Get<bool>(provider, "mediumSandboxPurchaseAttempted") && Get<long>(provider, "storeRevision") == 3, "Account change revived/reset Medium.");
                Call(provider, "OnProductsFetched", new List<UnityEngine.Purchasing.Product> { Product() });
                Check(!Get<bool>(provider, "productsReady") && Get<object>(provider, "controller") == null, "Late metadata revived Medium scope.");
                var confirming = Get<HashSet<string>>(provider, "confirming"); confirming.Add("medium-fixture"); Call(provider, "OnPurchaseConfirmed", noAdsOrder);
                Check(confirming.Contains("medium-fixture"), "Unrelated callback changed confirmation tracking.");
                Provider.GetField("instance", Flags).SetValue(null, provider);
                var uiHost = new GameObject("Detached Medium UI fixture"); uiHost.SetActive(false);
                var ui = uiHost.AddComponent<CloudServices.Debugging.NoAdsNativePreflight>();
                ui.GetType().GetMethod("BuildUi", Flags).Invoke(ui, null); ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                var buttons = uiHost.GetComponentsInChildren<UnityEngine.UI.Button>(true);
                Check(buttons.Length == 19, "Unexpected development controls.");
                var buy = buttons.Single(b => b.name == "BuySandboxMedium");
                Check(buy.gameObject.activeSelf && !buy.interactable, "Invalidated Medium buy enabled.");
                foreach (var name in new[] { "StartSandboxSmall", "BuySandboxSmall", "StartSandboxNoAds", "BuySandboxNoAds", "ConnectReadOnly", "RefreshReceipt", "RestoreValidatedNoAds", "ReconcileRetainedNoAds", "InspectRetainedPurchase", "StartSandboxMedium", "StartSandboxLarge", "StartSandboxMega", "BuySandboxBundle" })
                    Check(!buttons.Single(b => b.name == name).gameObject.activeSelf, "Unrelated action exposed in Medium: " + name);
                Check(!(bool)ui.GetType().GetMethod("AcknowledgeMediumPurchase", Flags).Invoke(ui, null), "First buy acknowledgement requested payment.");
                Check(buy.GetComponentInChildren<TMPro.TMP_Text>().text == "CONFIRM BUY MEDIUM — ONE SANDBOX TEST", "Medium confirmation label missing.");
                Check(!Get<bool>(ui, "_smallPurchaseAcknowledged"), "Medium acknowledgement altered Small acknowledgement.");
                Check(uiHost.GetComponentsInChildren<TMPro.TMP_Text>(true).Any(t => t.text.Contains("Receipt freshness is managed")), "Medium receipt guidance missing.");
                Set(provider, "mediumSandboxSelected", false); Set(provider, "storePriceSelected", true); ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                Check(!buy.gameObject.activeSelf && !buttons.Single(b => b.name == "StartSandboxMedium").gameObject.activeSelf, "Price-only mode exposed Medium controls.");
                Set(provider, "storePriceSelected", false); Set(ui, "_simulationSelected", true); ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                Check(!buy.gameObject.activeSelf && !buttons.Single(b => b.name == "StartSandboxMedium").gameObject.activeSelf, "Simulation exposed Medium controls.");
                Set(ui, "_simulationSelected", false); ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                Check(buttons.Single(b => b.name == "StartSandboxMedium").gameObject.activeSelf && !buy.gameObject.activeSelf, "Idle Medium visibility incorrect.");
                ui.enabled = false; uiHost.SetActive(true);
                var dialog = Get<GameObject>(ui, "_dialog"); dialog.SetActive(true);
                Canvas.ForceUpdateCanvases(); UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)dialog.transform);
                foreach (var button in buttons.Where(b => b.gameObject.activeInHierarchy && b.name != "OpenPreflight"))
                {
                    var rect = (RectTransform)button.transform;
                    Check(rect.rect.width > 0 && rect.rect.height >= 40, "Idle control invalid touch bounds: " + button.name);
                    var corners = new Vector3[4]; rect.GetWorldCorners(corners); var parent = (RectTransform)dialog.transform;
                    Check(corners.All(c => parent.rect.Contains(parent.InverseTransformPoint(c))), "Idle control outside dialog: " + button.name);
                    Check(button.targetGraphic != null && button.targetGraphic.raycastTarget, "Missing touch graphic.");
                }
                Set(provider, "mediumSandboxSelected", true); ui.GetType().GetMethod("Update", Flags).Invoke(ui, null); dialog.SetActive(true);
                Canvas.ForceUpdateCanvases(); UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)dialog.transform);
                Check(((RectTransform)buy.transform).rect.width > 0 && ((RectTransform)buy.transform).rect.height >= 40, "Medium buy touch bounds invalid.");
                string source = File.ReadAllText("Assets/Scripts/Gameplay/UnityIapProvider.MediumSandbox.cs");
                int start = source.IndexOf("internal async Task BuyMediumSandboxAsync", StringComparison.Ordinal);
                int definition = source.IndexOf("await ValidateMediumSandboxDefinitionAsync()", start, StringComparison.Ordinal);
                int wallet = source.IndexOf("await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync", start, StringComparison.Ordinal);
                int token = source.IndexOf("SetAppAccountToken", start, StringComparison.Ordinal);
                int attempt = source.IndexOf("TryBeginMediumSandboxPayment(MediumSandboxReady()", start, StringComparison.Ordinal);
                int payment = source.IndexOf("controller.PurchaseProduct(product)", start, StringComparison.Ordinal);
                Check(definition > start && wallet > definition && token > wallet && attempt > token && payment > attempt, "Prepayment validation/wallet/token/latch ordering incorrect.");
                Check(!source.Contains("RestoreTransactions") && !source.Contains("ConfirmPurchase(") && !source.Contains("RedeemAppleAppStorePurchaseAsync"), "Medium duplicated restore/redemption/confirmation machinery.");
                source = File.ReadAllText("Assets/Scripts/Services/ApplePurchaseRecovery.cs");
                int exact = source.IndexOf("entry.product == \"cityblocks.bundle.medium\" &&", StringComparison.Ordinal);
                int redeem = source.IndexOf("entry.redemptionStarted = true", exact, StringComparison.Ordinal);
                Check(exact > 0 && redeem > exact && source.Contains("r.amount != 6000 : r.amount != 5"), "Final Medium definition guard missing before durable redemption start.");
            }
            finally
            {
                Provider.GetField("instance", Flags).SetValue(null, oldInstance);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(originalScene); EditorSceneManager.CloseScene(fixture, true);
                if (offer != null) UnityEngine.Object.DestroyImmediate(offer);
            }
            foreach (var key in keys) Check(PlayerPrefs.HasKey(key) == exists[key] && PlayerPrefs.GetString(key, "") == saved[key], "Journal/cache changed: " + key);
            Check(PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy, "Legacy No Ads changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) && Convert.ToBase64String(progress) == Convert.ToBase64String(File.ReadAllBytes(progressPath)), "Progress changed.");
            Check(originalScene.isDirty == dirty && !EditorApplication.isPlaying, "MainMenu/editor state changed.");
            SessionState.SetBool("MediumSandboxPurchaseTests.Passed", true); SessionState.SetInt("MediumSandboxPurchaseTests.Checks", checks);
            Debug.Log("[Medium Sandbox Purchase] " + checks + " detached Editor checks PASSED. No native connection, purchase, receipt refresh, redemption, account change or Play Mode performed.");
        }
    }
}
