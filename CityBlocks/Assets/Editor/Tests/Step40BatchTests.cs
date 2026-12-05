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
    /// <summary>Step 40 batch: Large/Mega catalog + Sandbox mode, Settings Restore Purchases, restore feedback, store events.</summary>
    internal static class Step40BatchTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static readonly Type Provider = typeof(Gameplay.UnityIapProvider);
        private static readonly Type Recovery = Provider.Assembly.GetType("CloudServices.ApplePurchaseRecovery");
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
        private static object Call(object target, string name, params object[] args) =>
            (target == null ? Provider : target.GetType()).GetMethods(Flags).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(target, args);
        private static object RecoveryCall(string name, params object[] args) =>
            Recovery.GetMethods(Flags).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(null, args);
        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Flags).SetValue(target, value);
        private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, Flags).GetValue(target);
        private static bool Property(object target, string name) => (bool)target.GetType().GetProperty(name, Flags).GetValue(target);
        private static object Spec(string name) => Provider.GetField(name, Flags).GetValue(null);
        private static string S(object spec, string field) => (string)spec.GetType().GetField(field, Flags).GetValue(spec);
        private static int I(object spec, string field) => (int)spec.GetType().GetField(field, Flags).GetValue(spec);
        private static bool B(string name, params object[] args) => (bool)Call(null, name, args);

        [Serializable] private class EcrReward { public string resourceId; public int amount; }
        [Serializable] private class EcrStore { public string appleAppStore; }
        [Serializable] private class Ecr { public string name; public EcrStore storeIdentifiers; public EcrReward[] rewards; }

        private sealed class AppleInfo : UnityEngine.Purchasing.IAppleOrderInfo
        {
            public string AppReceipt => null;
            public string OriginalTransactionID { get; set; } = "bundle-fixture";
            public UnityEngine.Purchasing.OwnershipType OwnershipType { get; set; } = UnityEngine.Purchasing.OwnershipType.Purchased;
            public string StoreName { get; set; } = "AppleAppStore";
            public Guid? AppAccountToken { get; set; } = new Guid("22222222-2222-2222-2222-222222222222");
            public string jwsRepresentation { get; set; }
        }
        private sealed class Info : UnityEngine.Purchasing.IOrderInfo
        {
            public UnityEngine.Purchasing.IAppleOrderInfo Apple { get; set; } = new AppleInfo();
            public UnityEngine.Purchasing.IGoogleOrderInfo Google => null;
            public UnityEngine.Purchasing.IPaymentProvidersOrderInfo PaymentProviders => null;
            public List<UnityEngine.Purchasing.IPurchasedProductInfo> PurchasedProductInfo { get; set; } = new List<UnityEngine.Purchasing.IPurchasedProductInfo>();
            public string Receipt => null;
            public string TransactionID { get; set; } = "bundle-fixture";
        }
        private static UnityEngine.Purchasing.Product Product(string id, string storeId = null,
            UnityEngine.Purchasing.ProductType type = UnityEngine.Purchasing.ProductType.Consumable, decimal price = 49.99m, string text = "$49.99", bool available = true)
        {
            var constructor = typeof(UnityEngine.Purchasing.Product).GetConstructor(Flags, null,
                new[] { typeof(UnityEngine.Purchasing.ProductDefinition), typeof(UnityEngine.Purchasing.ProductMetadata), typeof(bool) }, null);
            return (UnityEngine.Purchasing.Product)constructor.Invoke(new object[] {
                new UnityEngine.Purchasing.ProductDefinition(id, storeId ?? id, type),
                new UnityEngine.Purchasing.ProductMetadata(text, "Bundle", "Detached test metadata, NOT live Apple evidence", "USD", price), available });
        }
        private static UnityEngine.Purchasing.PendingOrder Order(UnityEngine.Purchasing.Product product, Info info = null, int quantity = 1) =>
            new UnityEngine.Purchasing.PendingOrder(new UnityEngine.Purchasing.Cart(new List<UnityEngine.Purchasing.CartItem> { new UnityEngine.Purchasing.CartItem(product, quantity) }), info ?? new Info());
        private static IList Rewards(int coins, int uses)
        {
            var type = Recovery.GetNestedType("Reward", Flags);
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type));
            foreach (var id in new[] { "COINS", "PU_DELETE", "PU_LOOKAHEAD", "PU_LEVELUP", "PU_EXTRATURNS" })
            { var reward = Activator.CreateInstance(type, true); Set(reward, "id", id); Set(reward, "amount", id == "COINS" ? coins : uses); list.Add(reward); }
            return list;
        }

        [MenuItem("Tools/City Blocks/Tests/Step 40 Batch Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Run in idle Edit Mode.");
            SessionState.SetBool("Step40BatchTests.Passed", false); checks = 0;
            string[] keys = { "cityblocks_iap_recovery_v1", "cityblocks_wallet_cache", "cityblocks_step35_starter_probe_v1",
                "cityblocks_no_ads_cloud_v1_development", "cityblocks_no_ads_cloud_v1_production", "cityblocks_no_ads_owned" };
            var exists = keys.ToDictionary(k => k, k => PlayerPrefs.HasKey(k));
            var saved = keys.ToDictionary(k => k, k => PlayerPrefs.GetString(k, ""));
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            var originalScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene(); bool dirty = originalScene.isDirty;
            object oldInstance = Provider.GetField("instance", Flags).GetValue(null);
            var pendingField = typeof(CloudServices.AnalyticsSink).GetField("Pending", Flags);
            var pendingQueue = pendingField.GetValue(null);
            var pendingSnapshot = ((IEnumerable)pendingQueue).Cast<object>().ToList();
            var fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixture);
            var recorded = new List<KeyValuePair<string, IDictionary<string, object>>>();
            Action<string, IDictionary<string, object>> recorder = (n, p) => recorded.Add(new KeyValuePair<string, IDictionary<string, object>>(n, p));
            global::UI.StoreScreen screen = null;
            try
            {
                // ---- 1. Catalog audit: offer assets ↔ authored Economy RMPs ↔ client spec ----
                var specs = new[] { Spec("LargeSandboxSpec"), Spec("MegaSandboxSpec") };
                Check(S(specs[0], "ProductId") == "cityblocks.bundle.large" && S(specs[0], "EconomyId") == "RMP_LARGE" && I(specs[0], "Coins") == 16000 && I(specs[0], "Uses") == 12 &&
                    S(specs[1], "ProductId") == "cityblocks.bundle.mega" && S(specs[1], "EconomyId") == "RMP_MEGA" && I(specs[1], "Coins") == 35000 && I(specs[1], "Uses") == 25,
                    "Client Large/Mega spec differs from approved catalog.");
                var offers = Resources.LoadAll<Gameplay.StoreOfferDefinition>("StoreOffers");
                Check(offers.Length == 10 && offers.All(o => !o.CheckoutEnabled), "All TEN checkout gates must remain closed.");
                foreach (var spec in specs)
                {
                    string label = S(spec, "Label"), productId = S(spec, "ProductId"), economyId = S(spec, "EconomyId");
                    var ecr = JsonUtility.FromJson<Ecr>(File.ReadAllText("Assets/CloudServices/Economy/" + economyId + ".ecr"));
                    Check(ecr.storeIdentifiers.appleAppStore == productId, label + " RMP Apple ID mismatch.");
                    Check(ecr.rewards.Length == 5 && ecr.rewards.Select(r => r.resourceId).Distinct().Count() == 5, label + " RMP reward set changed.");
                    foreach (var r in ecr.rewards) Check(r.amount == (r.resourceId == "COINS" ? I(spec, "Coins") : I(spec, "Uses")), label + " RMP amount mismatch: " + r.resourceId);
                    var matching = offers.Where(o => o.productId == productId || o.appleProductId == productId || o.economyPurchaseId == economyId).ToList();
                    Check(matching.Count == 1 && B("BundleSandboxOfferMatches", spec, matching[0]), label + " offer asset does not match spec.");
                    Check((bool)RecoveryCall("SupportedOffer", matching[0]), label + " not in approved redemption scope.");
                    var other = spec == specs[0] ? specs[1] : specs[0];
                    Check(!B("BundleSandboxOfferMatches", other, matching[0]), "Cross-SKU offer accepted.");
                }

                // ---- 2. Exact grant / product / order / history guards ----
                foreach (var spec in specs)
                {
                    var other = spec == specs[0] ? specs[1] : specs[0];
                    string label = S(spec, "Label"), productId = S(spec, "ProductId"), economyId = S(spec, "EconomyId");
                    int coins = I(spec, "Coins"), uses = I(spec, "Uses");
                    var good = Rewards(coins, uses);
                    bool Grant(object s, string e, string p, IList r) => B("BundleSandboxGrantMatches", s, e, p, r);
                    Check(Grant(spec, economyId, productId, good), label + " exact rewards rejected.");
                    Check(!Grant(other, economyId, productId, good) && !Grant(spec, S(other, "EconomyId"), productId, good) &&
                        !Grant(spec, economyId, S(other, "ProductId"), good) && !Grant(spec, "RMP_MEDIUM", productId, good) && !Grant(spec, economyId, productId, null),
                        label + " accepted cross-SKU/null proof.");
                    Check(!Grant(spec, economyId, productId, Rewards(I(other, "Coins"), I(other, "Uses"))), label + " accepted other bundle amounts.");
                    for (int i = 0; i < 5; i++)
                    {
                        var r = Rewards(coins, uses); Set(r[i], "amount", Get<int>(r[i], "amount") + 1);
                        Check(!Grant(spec, economyId, productId, r), "Wrong amount accepted.");
                        r = Rewards(coins, uses); Set(r[i], "inventory", true);
                        Check(!Grant(spec, economyId, productId, r), "Inventory substituted for currency.");
                    }
                    var removed = Rewards(coins, uses); removed.RemoveAt(4); Check(!Grant(spec, economyId, productId, removed), "Missing reward accepted.");
                    Check(B("BundleSandboxProductMatches", spec, Product(productId)), label + " native product rejected.");
                    foreach (var bad in new[] { Product(S(other, "ProductId")), Product(productId, S(other, "ProductId")), Product(productId, type: UnityEngine.Purchasing.ProductType.NonConsumable),
                        Product(productId, price: 0), Product(productId, text: ""), Product(productId, available: false), null })
                        Check(!B("BundleSandboxProductMatches", spec, bad), "Invalid native product accepted.");
                    Check(B("BundleSandboxOrderMatches", spec, Order(Product(productId))), label + " exact order rejected.");
                    Check(!B("BundleSandboxOrderMatches", spec, Order(Product(productId), quantity: 2)), "Multi-quantity accepted.");
                    Check(!B("BundleSandboxOrderMatches", spec, Order(Product(productId), new Info { Apple = null })), "Non-Apple accepted.");
                    var family = new Info(); ((AppleInfo)family.Apple).OwnershipType = UnityEngine.Purchasing.OwnershipType.FamilyShared;
                    Check(!B("BundleSandboxOrderMatches", spec, Order(Product(productId), family)), "Family-shared accepted.");
                    Check(!B("BundleSandboxOrderReferencesProduct", spec, Order(Product(S(other, "ProductId")))) &&
                        !B("BundleSandboxOrderReferencesProduct", spec, Order(Product("cityblocks.bundle.medium"))) &&
                        !B("BundleSandboxOrderReferencesProduct", spec, Order(Product("cityblocks.noads", type: UnityEngine.Purchasing.ProductType.NonConsumable))),
                        "Other orders forwarded into " + label + ".");

                    var entryType = Recovery.GetNestedType("Entry", Flags);
                    var entries = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(entryType));
                    bool History(IList list) => (bool)RecoveryCall("BundleSandboxHistoryRequiresReview", list, productId, economyId);
                    Check(!History(entries) && (bool)RecoveryCall("BundleSandboxHistoryRequiresReview", null, productId, economyId), "Empty/missing history policy incorrect.");
                    var entry = Activator.CreateInstance(entryType, true); Set(entry, "product", productId); Set(entry, "economyId", economyId); entries.Add(entry);
                    Check(History(entries), "Unvalidated history ignored."); Set(entry, "redemptionStarted", true);
                    Check(History(entries), "Uncertain redemption allowed payment."); Set(entry, "validated", true);
                    Check(History(entries), "Unconfirmed validated allowed payment."); Set(entry, "confirmed", true);
                    Check(!History(entries), "Confirmed consumable still blocks."); Set(entry, "economyId", S(other, "EconomyId"));
                    Check(History(entries), "Mismatched history ignored.");
                    Set(entry, "product", "cityblocks.bundle.medium"); Set(entry, "economyId", "RMP_MEDIUM"); Set(entry, "confirmed", false);
                    Check(!History(entries), "Unrelated Medium history altered " + label + " eligibility.");

                    // Final pre-redemption definition guard (durable redemption never starts on a mismatch).
                    var guardEntry = Activator.CreateInstance(entryType, true); Set(guardEntry, "product", productId); Set(guardEntry, "economyId", economyId);
                    Check(!(bool)RecoveryCall("ExactBundleDefinitionMismatch", guardEntry, Rewards(coins, uses)), label + " exact definition flagged.");
                    Check((bool)RecoveryCall("ExactBundleDefinitionMismatch", guardEntry, Rewards(coins - 1, uses)), label + " wrong definition passed.");
                    Set(guardEntry, "economyId", S(other, "EconomyId"));
                    Check((bool)RecoveryCall("ExactBundleDefinitionMismatch", guardEntry, Rewards(coins, uses)), "Cross-SKU economy ID passed.");
                }
                object[] latch = { false, false };
                Check(!(bool)Call(null, "TryBeginBundleSandboxPayment", latch) && !(bool)latch[1], "Blocked payment consumed attempt.");
                latch[0] = true; Check((bool)Call(null, "TryBeginBundleSandboxPayment", latch) && (bool)latch[1], "Ready payment not latched.");
                Check(!(bool)Call(null, "TryBeginBundleSandboxPayment", latch), "Payment latch repeated.");
                string recoverySource = File.ReadAllText("Assets/Scripts/Services/ApplePurchaseRecovery.cs");
                int guard = recoverySource.IndexOf("if (ExactBundleDefinitionMismatch(entry, expected))", StringComparison.Ordinal);
                Check(guard > 0 && recoverySource.IndexOf("entry.redemptionStarted = true", guard, StringComparison.Ordinal) > guard, "Large/Mega guard not before durable redemption start.");
                string bundleSource = File.ReadAllText("Assets/Scripts/Gameplay/UnityIapProvider.BundleSandbox.cs");
                int buyStart = bundleSource.IndexOf("internal async Task BuyBundleSandboxAsync", StringComparison.Ordinal);
                int def = bundleSource.IndexOf("await ValidateBundleSandboxDefinitionAsync()", buyStart, StringComparison.Ordinal);
                int wallet = bundleSource.IndexOf("await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync", buyStart, StringComparison.Ordinal);
                int token = bundleSource.IndexOf("SetAppAccountToken", buyStart, StringComparison.Ordinal);
                int attempt = bundleSource.IndexOf("TryBeginBundleSandboxPayment(BundleSandboxReady()", buyStart, StringComparison.Ordinal);
                int pay = bundleSource.IndexOf("controller.PurchaseProduct(product)", buyStart, StringComparison.Ordinal);
                Check(def > buyStart && wallet > def && token > wallet && attempt > token && pay > attempt, "Prepayment ordering incorrect.");
                Check(!bundleSource.Contains("RestoreTransactions") && !bundleSource.Contains("ConfirmPurchase(") && !bundleSource.Contains("RedeemAppleAppStorePurchaseAsync"),
                    "Bundle mode duplicated restore/redemption/confirmation machinery.");

                // ---- 3. Detached provider isolation ----
                var host = new GameObject("Detached bundle provider fixture"); host.SetActive(false);
                var provider = host.AddComponent<Gameplay.UnityIapProvider>();
                foreach (bool ack in new[] { false, true })
                    foreach (var start in new[] { "StartLargeSandboxAsync", "StartMegaSandboxAsync" })
                    { var task = (Task)Call(provider, start, ack); Check(task.IsCompleted && !Get<bool>(provider, "bundleSandboxSelected") && Get<object>(provider, "controller") == null, "Editor obtained native store: " + start); }
                foreach (var mode in new[] { "bundleSandboxSelected", "mediumSandboxSelected", "smallSandboxSelected", "storePriceSelected", "nativePreflight", "sandboxNoAds", "retainedInspectionSelected", "reconciliationSelected", "validatedRestoreSelected" })
                { Set(provider, mode, true); Check(!(bool)Call(provider, "BundleSandboxCanSelect"), "Existing mode converted into Large/Mega: " + mode); Set(provider, mode, false); }
                Set(provider, "bundleSandboxSelected", true); Set(provider, "bundleSandboxSpec", Spec("LargeSandboxSpec")); Set(provider, "bundleSandboxOwner", "A");
                Set(provider, "connected", true); Set(provider, "productsReady", true); Set(provider, "bundleSandboxRecoveryChecked", true);
                Check(!(bool)Call(provider, "BundleSandboxReady") && !Property(provider, "CanBuyBundleSandbox"), "Editor bypassed native SDK routing.");
                Check(!(bool)Call(provider, "SmallSandboxCanSelect") && !(bool)Call(provider, "MediumSandboxCanSelect"), "Large/Mega converted into Small/Medium.");
                foreach (var gate in new[] { "CanStartValidatedRestore", "CanStartReconciliation", "CanInspectRetainedPurchase", "CanRestoreFromSettings" })
                    Check(!Property(provider, gate), "Large/Mega joined another mode: " + gate);
                var blocked = (Task)Call(provider, "BuyBundleSandboxAsync", false);
                Check(blocked.IsCompleted && !Get<bool>(provider, "bundleSandboxPurchaseAttempted"), "Unacknowledged buy consumed attempt.");
                provider.Purchase("cityblocks.bundle.large"); provider.RestorePurchases(); provider.RefreshAppleReceipt(); provider.CheckPendingPurchases("resume");
                Check(!Get<bool>(provider, "purchaseBusy") && !Get<bool>(provider, "fetchBusy") && !Get<bool>(provider, "restoreBusy") && !Get<bool>(provider, "receiptRefreshBusy"), "Public route opened an operation.");
                var mediumOrder = Order(Product("cityblocks.bundle.medium"));
                Call(provider, "ProcessPendingPurchase", mediumOrder); Call(provider, "ProcessOrderAsync", mediumOrder, "resume"); Call(provider, "OnPurchaseConfirmed", mediumOrder);
                Check(Get<HashSet<string>>(provider, "processing").Count == 0 && !Get<bool>(provider, "bundleSandboxPurchaseAttempted"), "Unrelated order processed.");
                Set(provider, "bundleSandboxPurchaseAttempted", true);
                Call(provider, "OnCloudSessionChanged", "B"); Call(provider, "OnCloudSessionChanged", "A"); Call(provider, "OnStoreAccountChanged");
                Check(Get<bool>(provider, "bundleSandboxInvalidated") && Get<bool>(provider, "bundleSandboxPurchaseAttempted") && Get<long>(provider, "storeRevision") == 3, "Account change revived/reset Large/Mega.");
                Call(provider, "OnProductsFetched", new List<UnityEngine.Purchasing.Product> { Product("cityblocks.bundle.large") });
                Check(!Get<bool>(provider, "productsReady") && Get<object>(provider, "controller") == null, "Late metadata revived Large/Mega.");

                // ---- 4. Presentation: names, allowed products, restore feedback ----
                var ctor5 = typeof(Gameplay.PurchaseFeedback).GetConstructors(Flags).Single(c => c.GetParameters().Length == 5);
                var ctor6 = typeof(Gameplay.PurchaseFeedback).GetConstructors(Flags).Single(c => c.GetParameters().Length == 6);
                Gameplay.PurchaseFeedback Feedback(Gameplay.PurchaseFeedbackState s, string p, bool restore) => (Gameplay.PurchaseFeedback)(restore
                    ? ctor6.Invoke(new object[] { 1L, 1L, s, p, "x", true }) : ctor5.Invoke(new object[] { 1L, 1L, s, p, "x" }));
                Check(Feedback(Gameplay.PurchaseFeedbackState.Success, "cityblocks.bundle.large", false).OfferName == "Large Bundle" &&
                    Feedback(Gameplay.PurchaseFeedbackState.Success, "cityblocks.bundle.mega", false).OfferName == "Mega Bundle", "Large/Mega names wrong.");
                var allowed = typeof(Gameplay.PurchaseFeedback).GetMethod("ProductAllowed", Flags);
                foreach (var p in new[] { "cityblocks.bundle.large", "cityblocks.bundle.mega", "cityblocks.bundle.small", "cityblocks.bundle.medium", "cityblocks.noads" })
                    Check((bool)allowed.Invoke(null, new object[] { p }), "Allowed product rejected: " + p);
                Check(!(bool)allowed.Invoke(null, new object[] { "cityblocks.bundle.starter" }), "Starter presentation allowed before server eligibility.");
                var restoreOk = Feedback(Gameplay.PurchaseFeedbackState.Success, "cityblocks.noads", true);
                var restoreNo = Feedback(Gameplay.PurchaseFeedbackState.Failed, "cityblocks.noads", true);
                var restorePending = Feedback(Gameplay.PurchaseFeedbackState.Pending, "cityblocks.noads", true);
                Check(restoreOk.IsRestore && restoreOk.Title == "RESTORE COMPLETE" && restoreNo.Title == "RESTORE STOPPED" && restorePending.Title == "RESTORING", "Restore titles wrong.");
                Check(restoreOk.OfferName == "Restore Purchases" && restoreNo.Message.Contains("Nothing was charged") && restoreOk.Footer.Contains("never charges"), "Restore wording unclear.");
                Check(!Feedback(Gameplay.PurchaseFeedbackState.Success, "cityblocks.noads", false).IsRestore, "Purchase result marked as restore.");
                Check(File.ReadAllText("Assets/Scripts/UI/PurchaseResultModal.cs").Contains("!feedback.IsRestore"), "Restore result could trigger the coin flight.");
                // Restore success fails closed without fresh cloud No Ads; purchase transitions never rewrite a restore result.
                Set(provider, "bundleSandboxSelected", false); Set(provider, "bundleSandboxInvalidated", false);
                Set(provider, "purchaseFeedback", restorePending);
                Call(provider, "PublishPurchaseFeedback", Gameplay.PurchaseFeedbackState.Uncertain, null);
                Check(ReferenceEquals(Get<Gameplay.PurchaseFeedback>(provider, "purchaseFeedback"), restorePending), "Purchase transition rewrote a restore result.");
                Set(provider, "purchaseFeedback", null);

                // ---- 5. Settings Restore Purchases ----
                var restoreTask = provider.RestoreFromSettingsAsync();
                Check(restoreTask.IsCompleted && !Get<bool>(provider, "validatedRestoreSelected") && !Get<bool>(provider, "validatedRestorePresentResult") &&
                    Get<object>(provider, "controller") == null && Get<Gameplay.PurchaseFeedback>(provider, "purchaseFeedback") == null, "Editor Settings restore started a native mode.");
                var settingsPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/AccountSettingsPanel.prefab");
                var settingsSo = new SerializedObject(settingsPrefab.GetComponent<global::UI.AccountSettingsPanel>());
                var restoreButton = (UnityEngine.UI.Button)settingsSo.FindProperty("restorePurchasesButton").objectReferenceValue;
                var refreshButton = (UnityEngine.UI.Button)settingsSo.FindProperty("refreshStatusButton").objectReferenceValue;
                Check(restoreButton != null && restoreButton.name == "RestorePurchases" && restoreButton.gameObject.activeSelf, "Settings Restore Purchases not wired.");
                Check(restoreButton.onClick.GetPersistentEventCount() == 0, "Restore has an extra serialized action.");
                var restoreText = restoreButton.GetComponentInChildren<TMPro.TMP_Text>(true); var refreshText = refreshButton.GetComponentInChildren<TMPro.TMP_Text>(true);
                Check(restoreText.text == "Restore purchases", "Restore label wrong.");
                Check(((RectTransform)restoreButton.transform).sizeDelta == ((RectTransform)refreshButton.transform).sizeDelta &&
                    restoreButton.GetComponent<UnityEngine.UI.Image>().color == refreshButton.GetComponent<UnityEngine.UI.Image>().color &&
                    restoreButton.GetComponent<UnityEngine.UI.Image>().sprite == refreshButton.GetComponent<UnityEngine.UI.Image>().sprite &&
                    restoreButton.colors.Equals(refreshButton.colors) && restoreText.font == refreshText.font && restoreText.fontSize == refreshText.fontSize &&
                    restoreText.color == refreshText.color, "Restore styling differs from existing Settings button.");
                Check(restoreButton.transform.parent == refreshButton.transform.parent &&
                    restoreButton.transform.parent.Find("PurchasesSectionLabel").GetSiblingIndex() == restoreButton.transform.GetSiblingIndex() - 1, "Purchases section order wrong.");
                Check(((string)typeof(global::UI.AccountSettingsPanel).GetMethod("RestoreUnavailableMessage", Flags).Invoke(null, new object[] { false })).Contains("Connect") &&
                    ((string)typeof(global::UI.AccountSettingsPanel).GetMethod("RestoreUnavailableMessage", Flags).Invoke(null, new object[] { true })).Contains("before opening the Store"), "Unavailable restore guidance missing.");
                var settingsCanvas = settingsPrefab.GetComponent<Canvas>();
                var modalCanvas = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/PurchaseResultModal.prefab").GetComponentInChildren<Canvas>(true);
                Check(modalCanvas.sortingOrder > settingsCanvas.sortingOrder, "Result modal would render under Settings.");
                // Fit: card grows to include the new row inside the 700 limit used by existing Settings checks.
                var settings = UnityEngine.Object.Instantiate(settingsPrefab); settings.SetActive(false);
                var settingsUi = settings.GetComponent<global::UI.AccountSettingsPanel>(); settingsUi.enabled = false;
                foreach (var animator in settings.GetComponentsInChildren<global::UI.UIPanelAnimator>(true)) animator.enabled = false;
                var instSo = new SerializedObject(settingsUi);
                settings.SetActive(true); settings.transform.localScale = Vector3.one;
                ((GameObject)instSo.FindProperty("panel").objectReferenceValue).SetActive(true);
                typeof(global::UI.AccountSettingsPanel).GetMethod("FitCard", Flags).Invoke(settingsUi, null);
                var card = (RectTransform)instSo.FindProperty("card").objectReferenceValue;
                Canvas.ForceUpdateCanvases();
                var restoreRect = (RectTransform)((UnityEngine.UI.Button)instSo.FindProperty("restorePurchasesButton").objectReferenceValue).transform;
                var corners = new Vector3[4]; restoreRect.GetWorldCorners(corners);
                Check(card.sizeDelta.y > 0 && card.sizeDelta.y < 700 && corners.All(c => card.rect.Contains(card.InverseTransformPoint(c))), "Restore row outside Settings card.");
                UnityEngine.Object.DestroyImmediate(settings);

                // ---- 6. Store events: once per actual open, sanitized params ----
                var storePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/StoreOffersWindow.prefab");
                var storeHost = (GameObject)PrefabUtility.InstantiatePrefab(storePrefab, fixture);
                screen = storeHost.GetComponent<global::UI.StoreScreen>();
                foreach (var animator in storeHost.GetComponentsInChildren<global::UI.UIPanelAnimator>(true)) animator.enabled = false;
                var storeSo = new SerializedObject(screen);
                var storePanel = (GameObject)storeSo.FindProperty("dailySpecialWindow").objectReferenceValue;
                int offerCount = storeSo.FindProperty("offers").arraySize;
                Gameplay.LevelAnalytics.EventRecorded += recorder;
                screen.OpenDailySpecial(); screen.OpenNoAdsOffer(); screen.OpenDailySpecial();
                Check(storePanel.activeSelf, "Store did not open.");
                Check(recorded.Count(e => e.Key == "store_open") == 1 && recorded.Count(e => e.Key == "view_item_list") == 1, "Store open events repeated while already open.");
                Check(recorded.Count(e => e.Key == "view_item") == offerCount, "view_item count differs from displayed offers.");
                Check(!recorded.Any(e => e.Key == "begin_checkout" || e.Key == "purchase_failed" || e.Key == "purchase_restored" || e.Key == "purchase"), "Opening Store emitted checkout/purchase events.");
                foreach (var e in recorded)
                    foreach (var value in e.Value.Values)
                        Check(!(value is string s) || (s.Length < 120 && !s.Contains("receipt") && !s.Contains("{")), "Unsanitized analytics value in " + e.Key);
                Check(recorded.Where(e => e.Key == "view_item").All(e => (string)e.Value["item_category"] == "store" && !string.IsNullOrEmpty((string)e.Value["item_id"])), "view_item params wrong.");
                screen.ToggleStore(); Check(!storePanel.activeSelf, "Toggle did not close.");
                screen.ToggleStore(); Check(recorded.Count(e => e.Key == "store_open") == 2, "Reopen did not log a new store_open.");
                foreach (var button in storeHost.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                    if (button.name.Contains("Buy") || button.GetComponentInParent<global::UI.StoreOfferCard>(true) != null)
                    { button.onClick.Invoke(); }
                Check(!recorded.Any(e => e.Key == "begin_checkout"), "Disabled store emitted begin_checkout.");
                SessionState.SetBool("Step40BatchTests.Passed", true); SessionState.SetInt("Step40BatchTests.Checks", checks);
            }
            finally
            {
                Gameplay.LevelAnalytics.EventRecorded -= recorder;
                if (screen != null) typeof(global::UI.StoreScreen).GetMethod("OnDisable", Flags).Invoke(screen, null);
                Provider.GetField("instance", Flags).SetValue(null, oldInstance);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(originalScene); EditorSceneManager.CloseScene(fixture, true);
                pendingQueue.GetType().GetMethod("Clear").Invoke(pendingQueue, null);
                foreach (var item in pendingSnapshot) pendingQueue.GetType().GetMethod("Enqueue").Invoke(pendingQueue, new[] { item });
            }
            foreach (var key in keys) Check(PlayerPrefs.HasKey(key) == exists[key] && PlayerPrefs.GetString(key, "") == saved[key], "Journal/cache changed: " + key);
            Check(PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy, "Legacy No Ads changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) && Convert.ToBase64String(progress) == Convert.ToBase64String(File.ReadAllBytes(progressPath)), "Progress changed.");
            Check(originalScene.isDirty == dirty && !EditorApplication.isPlaying, "Open scene/editor state changed.");
            Debug.Log("[Step 40 Batch] " + checks + " detached Editor checks PASSED. No native connection, purchase, restore, redemption, deployment or Play Mode performed.");
        }
    }
}
