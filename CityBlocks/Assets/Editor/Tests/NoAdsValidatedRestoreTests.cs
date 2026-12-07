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
    internal static class NoAdsValidatedRestoreTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private const string Token = "11111111-1111-1111-1111-111111111111";
        private static readonly Type Provider = typeof(Gameplay.UnityIapProvider);
        private static readonly Type Recovery = Provider.Assembly.GetType("CloudServices.ApplePurchaseRecovery");
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, Flags).SetValue(target, value);
        private static object Get(object target, string field) => target.GetType().GetField(field, Flags).GetValue(target);
        private static object Call(object target, string method, params object[] args) => Provider.GetMethod(method, Flags).Invoke(target, args);
        private static object Eligible(string owner = "fixture-owner", string environment = "development") =>
            Recovery.GetMethod("ValidatedNoAdsRestoreProof", Flags).Invoke(null, new object[] { owner, environment });

        private sealed class AppleInfo : UnityEngine.Purchasing.IAppleOrderInfo
        {
            public string AppReceipt => null;
            public string OriginalTransactionID { get; set; } = "proof-transaction";
            public UnityEngine.Purchasing.OwnershipType OwnershipType { get; set; } = UnityEngine.Purchasing.OwnershipType.Purchased;
            public string StoreName { get; set; } = "AppleAppStore";
            public Guid? AppAccountToken { get; set; } = new Guid(Token);
            public string jwsRepresentation { get; set; }
        }
        private sealed class Info : UnityEngine.Purchasing.IOrderInfo
        {
            public UnityEngine.Purchasing.IAppleOrderInfo Apple { get; set; } = new AppleInfo();
            public UnityEngine.Purchasing.IGoogleOrderInfo Google => null;
            public UnityEngine.Purchasing.IPaymentProvidersOrderInfo PaymentProviders => null;
            public List<UnityEngine.Purchasing.IPurchasedProductInfo> PurchasedProductInfo { get; set; } = new List<UnityEngine.Purchasing.IPurchasedProductInfo>();
            public string Receipt => null;
            public string TransactionID { get; set; } = "proof-transaction";
        }
        private static UnityEngine.Purchasing.Cart Cart(string product = "cityblocks.noads", string storeId = "cityblocks.noads", int quantity = 1,
            UnityEngine.Purchasing.ProductType type = UnityEngine.Purchasing.ProductType.NonConsumable, bool multiple = false)
        {
            var constructor = typeof(UnityEngine.Purchasing.Product).GetConstructor(Flags, null,
                new[] { typeof(UnityEngine.Purchasing.ProductDefinition), typeof(UnityEngine.Purchasing.ProductMetadata), typeof(bool) }, null);
            var item = (UnityEngine.Purchasing.Product)constructor.Invoke(new object[] {
                new UnityEngine.Purchasing.ProductDefinition(product, storeId, type),
                new UnityEngine.Purchasing.ProductMetadata("$4.99", "No Ads", "Fixture", "USD", 4.99m), true });
            var items = new List<UnityEngine.Purchasing.CartItem> { new UnityEngine.Purchasing.CartItem(item, quantity) };
            if (multiple)
            {
                var other = (UnityEngine.Purchasing.Product)constructor.Invoke(new object[] {
                    new UnityEngine.Purchasing.ProductDefinition("cityblocks.bundle.small", UnityEngine.Purchasing.ProductType.Consumable),
                    new UnityEngine.Purchasing.ProductMetadata("$4.99", "Other product", "Fixture", "USD", 4.99m), true });
                items.Add(new UnityEngine.Purchasing.CartItem(other));
            }
            return new UnityEngine.Purchasing.Cart(items);
        }
        private static bool Matches(UnityEngine.Purchasing.Order order, object proof) =>
            (bool)Call(null, "ValidatedRestoreOrderMatches", order, proof);

        private static string Pipeline(bool nativeConfirmed, bool mayConfirm, bool scope, bool exact, bool wallet, bool cloud,
            bool invalidateDuringWallet, out int walletCalls, out int confirmations)
        {
            int reads = 0, confirms = 0;
            bool current = scope;
            var task = (Task)Call(null, "VerifyValidatedRestoreAsync", nativeConfirmed, mayConfirm,
                new Func<bool>(() => current), new Func<bool>(() => exact), new Func<Task<bool>>(() =>
                { reads++; if (invalidateDuringWallet) current = false; return Task.FromResult(wallet); }),
                new Func<bool>(() => cloud), new Action(() => confirms++));
            Check(task.IsCompleted, "Synthetic pipeline unexpectedly awaits native/runtime work.");
            walletCalls = reads; confirmations = confirms;
            return task.GetType().GetProperty("Result").GetValue(task).ToString();
        }

        [MenuItem("Tools/City Blocks/Tests/No Ads Validated Restore Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Run in idle Edit Mode.");
            SessionState.SetBool("NoAdsValidatedRestoreTests.Passed", false); checks = 0;
            string[] keys = { "cityblocks_iap_recovery_v1", "cityblocks_wallet_cache", "cityblocks_no_ads_cloud_v1_development",
                "cityblocks_no_ads_cloud_v1_production", "cityblocks_step35_starter_probe_v1" };
            var existed = keys.ToDictionary(k => k, k => PlayerPrefs.HasKey(k));
            var originals = keys.ToDictionary(k => k, k => PlayerPrefs.GetString(k, ""));
            bool legacyExists = PlayerPrefs.HasKey("cityblocks_no_ads_owned"); int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            object oldJournal = Recovery.GetField("journal", Flags).GetValue(null), oldInstance = Provider.GetField("instance", Flags).GetValue(null);
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene(); bool dirty = scene.isDirty;
            var preview = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(preview);
            try
            {
                var journalType = Recovery.GetNestedType("Journal", Flags);
                string json = Newtonsoft.Json.JsonConvert.SerializeObject(new {
                    version = 1, accounts = new[] { new { owner = "fixture-owner", environment = "development", token = Token } },
                    entries = new[] { new { owner = "fixture-owner", environment = "development", accountToken = Token,
                        transaction = "proof-transaction", product = "cityblocks.noads", economyId = "RMP_NOADS", localCost = 499, currency = "USD",
                        redemptionStarted = true, validated = true, confirmed = true, reconciliationAttempted = true,
                        rewards = new[] { new { id = "NO_ADS", amount = 1, inventory = true } } } } });
                var journal = JsonUtility.FromJson(json, journalType);
                Recovery.GetField("journal", Flags).SetValue(null, journal);
                var entries = (IList)Get(journal, "entries"); var proof = entries[0];
                for (int mask = 0; mask < 16; mask++)
                {
                    bool editor = (mask & 1) != 0, ios = (mask & 2) != 0, development = (mask & 4) != 0,
                        production = (mask & 8) != 0;
                    bool allowed = (bool)Call(null, "ReleaseRestoreContextAllowed", editor,
                        ios ? RuntimePlatform.IPhonePlayer : RuntimePlatform.Android, development,
                        production ? "production" : "development");
                    Check(allowed == (!editor && ios && !development && production), "Release Restore context gate mismatch: " + mask);
                }
                bool Routing(string environment, string profile, string project, string[] audiences) =>
                    (bool)Recovery.GetMethod("ReleaseRestoreRoutingMatches", Flags).Invoke(null, new object[] { environment, profile, project, audiences });
                const string projectId = "59df1639-a463-491f-8463-f5c8050ff1a0";
                const string productionAudience = "envId:1d180f4b-47aa-4b56-b5ce-92ac83466f57";
                Check(Routing("production", "production", projectId, new[] { "other-audience", productionAudience }), "Exact release routing rejected.");
                Check(!Routing("development", "production", projectId, new[] { productionAudience }) &&
                    !Routing("production", "development", projectId, new[] { productionAudience }) &&
                    !Routing("production", "production", "other-project", new[] { productionAudience }), "Foreign desired/profile/project routing accepted.");
                Check(!Routing("production", "production", projectId, null) &&
                    !Routing("production", "production", projectId, new string[0]) &&
                    !Routing("production", "production", projectId, new[] { "envId:other" }) &&
                    !Routing("production", "production", projectId, new[] { productionAudience, "envId:other" }) &&
                    !Routing("production", "production", projectId, new[] { productionAudience, productionAudience }), "Missing/foreign/ambiguous production audience accepted.");
                Check(!(bool)Recovery.GetMethod("ReleaseRestoreSessionMatches", Flags).Invoke(null,
                    new object[] { "fixture-owner", 1L, "production" }), "Editor authorized a native release Restore session.");
                Check(ReferenceEquals(Eligible(), proof), "Existing reconciled/confirmed validated No Ads proof rejected.");
Check(Eligible("other-owner") == null && Eligible("fixture-owner", "production") == null, "Other owner/environment authorized.");
                foreach (string flag in new[] { "validated", "redemptionStarted" })
                { Set(proof, flag, false); Check(Eligible() == null, "Missing " + flag + " proof authorized."); Set(proof, flag, true); }
                Set(proof, "confirmed", false); Check(Eligible() != null, "Validated interrupted confirmation cannot recover."); Set(proof, "confirmed", true);
                foreach (string field in new[] { "owner", "environment", "accountToken", "product", "economyId", "transaction", "currency" })
                { var saved = Get(proof, field); Set(proof, field, ""); Check(Eligible() == null, "Missing " + field + " authorized restore."); Set(proof, field, saved); }
                Set(proof, "localCost", 0); Check(Eligible() == null, "Invalid proof cost authorized."); Set(proof, "localCost", 499);
                var rewards = (IList)Get(proof, "rewards"); var reward = rewards[0];
                Set(reward, "amount", 2); Check(Eligible() == null, "Wrong saved grant quantity authorized."); Set(reward, "amount", 1);
                Set(reward, "inventory", false); Check(Eligible() == null, "Currency reward treated as No Ads inventory."); Set(reward, "inventory", true);
                Set(reward, "id", "COINS"); Check(Eligible() == null, "Wrong saved reward authorized."); Set(reward, "id", "NO_ADS");
                rewards.Add(reward); Check(Eligible() == null, "Multiple rewards accepted."); rewards.RemoveAt(1);
                entries.Add(proof); Check(Eligible() == null, "Multiple No Ads histories accepted."); entries.RemoveAt(1);
                var accounts = (IList)Get(journal, "accounts"); var account = accounts[0]; accounts.Clear();
                Check(Eligible() == null, "Absent original token mapping accepted (reinstall fallback)."); accounts.Add(account);

                var info = new Info(); var pending = new UnityEngine.Purchasing.PendingOrder(Cart(), info);
                Check(Matches(pending, proof) && Matches(new UnityEngine.Purchasing.ConfirmedOrder(Cart(), info), proof), "Exact original native order rejected.");
                Check(!Matches(null, proof) && !Matches(pending, null), "Missing order/proof accepted.");
                info.TransactionID = "restored-transaction"; Check(Matches(pending, proof), "Restored ID linked to original proof rejected.");
                ((AppleInfo)info.Apple).OriginalTransactionID = "other-original"; Check(!Matches(pending, proof), "Unrelated restored history accepted.");
                info.TransactionID = "proof-transaction"; ((AppleInfo)info.Apple).OriginalTransactionID = "proof-transaction";
                ((AppleInfo)info.Apple).AppAccountToken = Guid.NewGuid(); Check(!Matches(pending, proof), "Wrong native token accepted.");
                ((AppleInfo)info.Apple).AppAccountToken = null; Check(!Matches(pending, proof), "Missing native token accepted.");
                ((AppleInfo)info.Apple).AppAccountToken = new Guid(Token);
                ((AppleInfo)info.Apple).OwnershipType = UnityEngine.Purchasing.OwnershipType.FamilyShared; Check(!Matches(pending, proof), "Family-shared order accepted.");
                ((AppleInfo)info.Apple).OwnershipType = UnityEngine.Purchasing.OwnershipType.Purchased;
                ((AppleInfo)info.Apple).StoreName = "OtherStore"; Check(!Matches(pending, proof), "Unknown store accepted.");
                ((AppleInfo)info.Apple).StoreName = "AppleAppStore";
                int cartCase = 0;
                foreach (var cart in new[] { Cart(product: "cityblocks.bundle.small"), Cart(storeId: "other.store.id"), Cart(quantity: 2),
                    Cart(type: UnityEngine.Purchasing.ProductType.Consumable), Cart(multiple: true) })
                {
                    Check(!Matches(new UnityEngine.Purchasing.PendingOrder(cart, info), proof), "Wrong product/type/quantity/cart accepted: fixture " + cartCase);
                    cartCase++;
                }
                info.Apple = null; Check(!Matches(pending, proof), "Non-Apple order accepted."); info.Apple = new AppleInfo();
                Check(!(bool)Call(null, "MayFinishRestoredPending", true, "proof-transaction", "proof-transaction"), "Already-confirmed original may be confirmed again.");
                Check((bool)Call(null, "MayFinishRestoredPending", true, "restored-transaction", "proof-transaction"), "New restored pending transaction cannot finish.");
                Check((bool)Call(null, "MayFinishRestoredPending", false, "proof-transaction", "proof-transaction"), "Interrupted validated pending confirmation blocked.");

                // Cloud-only recovery is independent native/cloud entitlement evidence, not owner binding.
                var confirmed = new UnityEngine.Purchasing.ConfirmedOrder(Cart(), info);
                Check((bool)Call(null, "CloudOwnedConfirmedOrderMatches", confirmed), "Exact confirmed No Ads order rejected.");
                Check(!(bool)Call(null, "CloudOwnedConfirmedOrderMatches", pending) &&
                    !(bool)Call(null, "CloudOwnedConfirmedOrderMatches", new object[] { null }), "Cloud-only recovery accepted pending/missing native order.");
                ((AppleInfo)info.Apple).AppAccountToken = null;
                Check((bool)Call(null, "CloudOwnedConfirmedOrderMatches", confirmed),
                    "Existing cloud entitlement recovery incorrectly requires a local token binding.");
                ((AppleInfo)info.Apple).AppAccountToken = new Guid(Token);
                info.TransactionID = ""; Check(!(bool)Call(null, "CloudOwnedConfirmedOrderMatches", confirmed), "Empty transaction accepted.");
                info.TransactionID = "proof-transaction";
                ((AppleInfo)info.Apple).OwnershipType = UnityEngine.Purchasing.OwnershipType.FamilyShared;
                Check(!(bool)Call(null, "CloudOwnedConfirmedOrderMatches", confirmed), "Family-shared cloud recovery order accepted.");
                ((AppleInfo)info.Apple).OwnershipType = UnityEngine.Purchasing.OwnershipType.Purchased;
                ((AppleInfo)info.Apple).StoreName = "OtherStore";
                Check(!(bool)Call(null, "CloudOwnedConfirmedOrderMatches", confirmed), "Non-Apple cloud recovery order accepted.");
                ((AppleInfo)info.Apple).StoreName = "AppleAppStore";
                foreach (var cart in new[] { Cart(product: "cityblocks.bundle.small"), Cart(storeId: "other.store.id"), Cart(quantity: 2),
                    Cart(type: UnityEngine.Purchasing.ProductType.Consumable), Cart(multiple: true) })
                    Check(!(bool)Call(null, "CloudOwnedConfirmedOrderMatches", new UnityEngine.Purchasing.ConfirmedOrder(cart, info)),
                        "Cloud-only recovery accepted wrong product/store ID/quantity/type/cart.");
                info.Apple = null; Check(!(bool)Call(null, "CloudOwnedConfirmedOrderMatches", confirmed), "Missing Apple info accepted.");
                info.Apple = new AppleInfo();
                Check((bool)Recovery.GetMethod("HasRetainedNoAdsHistory", Flags).Invoke(null, null), "Existing proof history not detected.");
                Set(proof, "owner", "other-owner");
                Check((bool)Recovery.GetMethod("HasRetainedNoAdsHistory", Flags).Invoke(null, null), "Other-owner history not detected.");
                Set(proof, "owner", "fixture-owner");

                for (int mask = 0; mask < 64; mask++)
                {
                    bool native = (mask & 1) != 0, may = (mask & 2) != 0, scope = (mask & 4) != 0,
                        exact = (mask & 8) != 0, wallet = (mask & 16) != 0, cloud = (mask & 32) != 0;
                    string result = Pipeline(native, may, scope, exact, wallet, cloud, false, out int reads, out int confirmations);
                    string expected = !scope || !exact ? "ScopeOrOrderChanged" : !wallet ? "WalletUnavailable" : !cloud ? "CloudEntitlementMissing" :
                        native ? "AlreadyConfirmed" : !may ? "PendingInconsistent" : "AwaitingConfirmation";
                    Check(result == expected, "Restore verification stage diverged: " + mask);
                    Check(reads == (scope && exact ? 1 : 0) && confirmations == (scope && exact && wallet && cloud && !native && may ? 1 : 0),
                        "Wallet/confirmation ordering or at-most-once failed: " + mask);
                }
                Check(Pipeline(false, true, true, true, true, true, true, out int staleReads, out int staleConfirm) == "ScopeOrOrderChanged" &&
                    staleReads == 1 && staleConfirm == 0, "Stale wallet reply confirmed native transaction.");

                var host = new GameObject("Validated restore fixture"); host.SetActive(false);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, preview);
                var provider = host.AddComponent<Gameplay.UnityIapProvider>();
                Set(provider, "validatedRestoreCloudOnly", true);
                Set(provider, "validatedRestoreProof", null);
                Check(!(bool)Call(provider, "CurrentRestoreOrderMatches", confirmed), "Retained proof bypassed by cloud-only mode.");
                var emptyJournal = JsonUtility.FromJson("{\"version\":1,\"accounts\":[],\"entries\":[]}", journalType);
                Recovery.GetField("journal", Flags).SetValue(null, emptyJournal);
                Check(!(bool)Recovery.GetMethod("HasRetainedNoAdsHistory", Flags).Invoke(null, null), "Empty fixture incorrectly has history.");
                Check((bool)Call(provider, "CurrentRestoreOrderMatches", confirmed), "No-history confirmed order recovery blocked.");
                Check(!(bool)Call(provider, "CurrentRestoreOrderMatches", pending), "No-proof pending order accepted for recovery.");
                Set(provider, "validatedRestoreProof", proof);
                Check(!(bool)Call(provider, "CurrentRestoreOrderMatches", confirmed), "Cloud-only mode improperly mixed with saved proof.");
                Set(provider, "validatedRestoreProof", null);
                Recovery.GetField("journal", Flags).SetValue(null, journal);
                Check(!(bool)Call(provider, "CurrentRestoreOrderMatches", confirmed), "History arriving during recovery did not invalidate cloud-only matching.");
                Set(provider, "validatedRestoreRelease", true);
                Check((bool)Call(provider, "CurrentRestoreOrderMatches", confirmed), "Release existing-cloud recovery incorrectly used development history as its authority.");
                Check(!(bool)Call(provider, "CurrentRestoreOrderMatches", pending), "Release recovery accepted an unproven pending order.");
                Set(provider, "validatedRestoreProof", proof);
                Check(!(bool)Call(provider, "CurrentRestoreOrderMatches", confirmed), "Release recovery adopted development saved proof.");
                Set(provider, "validatedRestoreProof", null);
                object[] confirmationArgs = { true, false, true, false };
                Check(!(bool)Call(null, "TryBeginRestoreConfirmation", confirmationArgs) && !(bool)confirmationArgs[3],
                    "Cloud-only release recovery started pending confirmation.");
                Check(!(bool)Provider.GetProperty("CanStartValidatedRestore", Flags).GetValue(provider), "Editor release flag bypassed native context checks.");
                Set(provider, "validatedRestoreRelease", false);
                Set(provider, "validatedRestoreCloudOnly", false);
var rejected = (Task)Call(provider, "RestoreValidatedNoAdsAsync", true);
                Check(rejected.IsCompleted && !(bool)Get(provider, "validatedRestoreSelected") && Get(provider, "controller") == null, "Editor started native restore.");
                Check(((Task)Call(provider, "RestoreValidatedNoAdsAsync", false)).IsCompleted, "Unacknowledged restore started.");
                Set(provider, "validatedRestoreSelected", true); Set(provider, "validatedRestoreAttempted", true);
                provider.Purchase("cityblocks.noads"); provider.RestorePurchases(); provider.RefreshAppleReceipt(); provider.CheckPendingPurchases("resume");
                Call(provider, "ProcessPendingPurchase", pending); Call(provider, "OnPurchasesFetched", new object[] { null });
                Check(((Task)Call(provider, "ProcessOrderAsync", pending, "resume")).IsCompleted &&
                    Get(provider, "controller") == null && ((HashSet<string>)Get(provider, "processing")).Count == 0, "Background order pipeline entered restore mode.");
                foreach (string method in new[] { "StartNoAdsPreflightAsync", "InspectRetainedPurchaseAsync" })
                    Check(((Task)Call(provider, method)).IsCompleted, "Other mode entered during restore: " + method);
                Check(((Task)Call(provider, "StartNoAdsSandboxAsync", true)).IsCompleted && ((Task)Call(provider, "ReconcileRetainedNoAdsAsync", true)).IsCompleted,
                    "Purchase/reconciliation mode entered restore.");
                Check((bool)Get(provider, "validatedRestoreAttempted") && Get(provider, "controller") == null &&
                    !(bool)Get(provider, "sandboxNoAds") && !(bool)Get(provider, "reconciliationSelected"), "Isolation or one-attempt marker lost.");
                Call(provider, "OnCloudSessionChanged", "other-owner");
                Check((bool)Get(provider, "validatedRestoreInvalidated"), "Cloud session change did not abort restore.");
                Call(provider, "OnStoreAccountChanged");
                Check(Get(provider, "controller") == null && (bool)Get(provider, "validatedRestoreAttempted"), "Apple change reset attempts or reconnected.");
                Call(provider, "OnPurchaseConfirmed", new UnityEngine.Purchasing.ConfirmedOrder(Cart(), info));
                Check((bool)Get(proof, "confirmed"), "Late callback changed original proof.");

                Provider.GetField("instance", Flags).SetValue(null, provider);
                var uiHost = new GameObject("Restore UI fixture"); uiHost.SetActive(false);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(uiHost, preview);
                var ui = uiHost.AddComponent<CloudServices.Debugging.NoAdsNativePreflight>();
                ui.GetType().GetMethod("BuildUi", Flags).Invoke(ui, null);
                uiHost.SetActive(true);
                ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                foreach (var button in uiHost.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                {
                    if (button.name == "RestoreValidatedNoAds") Check(button.gameObject.activeSelf && !button.interactable, "Restore repeat control enabled/hidden.");
                    else if (button.name != "Close" && button.name != "OpenPreflight") Check(!button.gameObject.activeSelf, "Other native action exposed during restore: " + button.name);
                }
                Check(!(bool)ui.GetType().GetMethod("AcknowledgeValidatedRestore", Flags).Invoke(ui, null) &&
                    (bool)ui.GetType().GetMethod("AcknowledgeValidatedRestore", Flags).Invoke(ui, null), "Two-tap restore acknowledgement missing.");
                var restoreButton = uiHost.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(b => b.name == "RestoreValidatedNoAds");
                Check(restoreButton.GetComponentInChildren<TMPro.TMP_Text>().text == "CONFIRM RESTORE — NO NEW PURCHASE", "Restore acknowledgement label ambiguous.");
                Set(ui, "_sandboxAcknowledged", false); Check((bool)Get(ui, "_restoreAcknowledged"), "Restore depends on purchase acknowledgement.");
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)uiHost.GetComponentInChildren<Canvas>().transform);
                var dialog = (GameObject)Get(ui, "_dialog"); dialog.SetActive(true);
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)dialog.transform);
                var close = dialog.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(b => b.name == "Close");
                Check(((RectTransform)restoreButton.transform).rect.height >= 42 && ((RectTransform)close.transform).rect.height >= 42,
                    "Restore/close touch geometry too small.");
                var restoreCorners = new Vector3[4]; var closeCorners = new Vector3[4];
                ((RectTransform)restoreButton.transform).GetWorldCorners(restoreCorners); ((RectTransform)close.transform).GetWorldCorners(closeCorners);
                Check(restoreCorners[0].y > closeCorners[1].y, "Restore control overlaps close.");
                Check((bool)Get(proof, "redemptionStarted") && (bool)Get(proof, "validated") && (bool)Get(proof, "reconciliationAttempted"), "Existing recovery flags changed.");

                string source = File.ReadAllText("Assets/Scripts/Gameplay/UnityIapProvider.NoAdsRestore.cs");
                foreach (string forbidden in new[] { "PurchaseProduct(", "RedeemAsync(", "ReconcileNoAdsAsync(", "RefreshAppReceipt(", "SetAppAccountToken(",
                    "PowerUpStore.Fulfill", "AccountToken(", "Bind(", "PlayerPrefs.Delete", "redemptionStarted =", "reconciliationAttempted =", "validatedRestoreAttempted = false" })
                    Check(!source.Contains(forbidden), "Restore has forbidden operation: " + forbidden);
                Check(source.Split(new[] { "controller.RestoreTransactions(" }, StringSplitOptions.None).Length == 2 &&
                    source.IndexOf("validatedRestoreAttempted = true", StringComparison.Ordinal) < source.IndexOf("controller.RestoreTransactions(", StringComparison.Ordinal),
                    "Native restore is not one-attempt-before-call.");
                Check(source.Contains("ValidatedNoAdsRestoreProof") && source.Contains("ReferenceEquals(validatedRestoreProof") &&
                    source.Contains("PlayerWallet.RefreshAfterPurchaseAsync") && source.Contains("PlayerWallet.AdsRemoved"), "Saved proof/fresh cloud checks absent.");
                Check(source.Contains("HasRetainedNoAdsHistory()") && source.Contains("!validatedRestoreCloudOnly && validatedRestoreProof != null && pending != null"),
                    "Retained history or pending confirmation protection absent.");
                Check(source.IndexOf("var ownership = CloudServices.PlayerWallet.RefreshAfterPurchaseAsync", StringComparison.Ordinal) <
                    source.IndexOf("controller.RestoreTransactions(", StringComparison.Ordinal), "Proof-free recovery checks native restore before cloud ownership.");
                Check(Pipeline(true, false, true, true, true, true, false, out int cloudReads, out int cloudConfirmations) == "AlreadyConfirmed" &&
                    cloudReads == 1 && cloudConfirmations == 0, "Cloud-owned confirmed recovery unexpectedly confirms.");
                Check(Pipeline(true, false, true, true, false, true, false, out _, out int failedReadConfirmations) == "WalletUnavailable" &&
                    failedReadConfirmations == 0, "Cached entitlement bypassed failed fresh cloud read.");
                Check(Pipeline(true, false, true, true, true, false, false, out _, out int absentCloudConfirmations) == "CloudEntitlementMissing" &&
                    absentCloudConfirmations == 0, "Native entitlement alone authorized cloud recovery.");
                Check(Pipeline(true, false, true, true, true, true, true, out _, out int staleCloudConfirmations) == "ScopeOrOrderChanged" &&
                    staleCloudConfirmations == 0, "Account/environment/connectivity scope change authorized cloud recovery.");
            }
            finally
            {
                Provider.GetField("instance", Flags).SetValue(null, oldInstance);
                Recovery.GetField("journal", Flags).SetValue(null, oldJournal);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
                EditorSceneManager.CloseScene(preview, true);
            }
            foreach (string key in keys) Check(PlayerPrefs.HasKey(key) == existed[key] && PlayerPrefs.GetString(key, "") == originals[key], "Persisted cache/journal changed: " + key);
            Check(PlayerPrefs.HasKey("cityblocks_no_ads_owned") == legacyExists && PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy, "Legacy entitlement changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) && progress.SequenceEqual(File.ReadAllBytes(progressPath)), "Progress changed.");
            Check(scene.isDirty == dirty && !EditorApplication.isPlaying, "User scene/editor state changed.");
            SessionState.SetBool("NoAdsValidatedRestoreTests.Passed", true);
            Debug.Log("[No Ads Validated Restore] " + checks + " isolated EditMode checks PASSED. No native restore, purchase, redemption, cloud refresh or persistent write performed by tests. Device restore remains unverified.");
        }
    }
}
