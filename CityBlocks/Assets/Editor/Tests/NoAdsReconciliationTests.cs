using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class NoAdsReconciliationTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static readonly Type Provider = typeof(Gameplay.UnityIapProvider);
        private static readonly Type Recovery = Provider.Assembly.GetType("CloudServices.ApplePurchaseRecovery");
        private static int checks;
        private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; }
        private static object Eligible(string owner = "fixture-owner", string environment = "development") =>
            Recovery.GetMethod("EligibleNoAdsReconciliation", Flags).Invoke(null, new object[] { owner, environment });
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, Flags).SetValue(target, value);
        private static object Get(object target, string field) => target.GetType().GetField(field, Flags).GetValue(target);
        private static UnityEngine.Purchasing.Security.AppleInAppPurchaseReceipt Item(string product = "cityblocks.noads", string transaction = "retained-transaction", int quantity = 1)
        {
            var item = new UnityEngine.Purchasing.Security.AppleInAppPurchaseReceipt();
            item.GetType().GetProperty("productID", Flags).SetValue(item, product);
            item.GetType().GetProperty("transactionID", Flags).SetValue(item, transaction);
            item.GetType().GetProperty("quantity", Flags).SetValue(item, quantity);
            return item;
        }
        private static bool Receipt(UnityEngine.Purchasing.Security.AppleReceipt receipt) =>
            (bool)Recovery.GetMethod("ParsedReceiptMatches", Flags).Invoke(null, new object[] { receipt, "cityblocks.noads", "retained-transaction" });

        [MenuItem("Tools/City Blocks/Tests/No Ads Reconciliation Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Use Edit Mode for reconciliation safeguards.");
            SessionState.SetBool("NoAdsReconciliationTests.Passed", false); checks = 0;
            const string key = "cityblocks_iap_recovery_v1";
            bool existed = PlayerPrefs.HasKey(key); string original = PlayerPrefs.GetString(key, "");
            object oldJournal = Recovery.GetField("journal", Flags).GetValue(null);
            object oldInstance = Provider.GetField("instance", Flags).GetValue(null);
            string wallet = PlayerPrefs.GetString("cityblocks_wallet_cache", "");
            string ads = PlayerPrefs.GetString("cityblocks_no_ads_cloud_v1_development", "");
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            var originalScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene(); bool dirty = originalScene.isDirty;
            var fixtureScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                string token = "11111111-1111-1111-1111-111111111111";
                string json = Newtonsoft.Json.JsonConvert.SerializeObject(new
                {
                    version = 1,
                    accounts = new[] { new { owner = "fixture-owner", environment = "development", token } },
                    entries = new[] { new { owner = "fixture-owner", environment = "development", accountToken = token,
                        transaction = "retained-transaction", product = "cityblocks.noads", economyId = "RMP_NOADS", localCost = 499,
                        currency = "USD", redemptionStarted = true, validated = false, confirmed = false, rewards = new object[0] } }
                });
                var journalType = Recovery.GetNestedType("Journal", Flags);
                var journal = JsonUtility.FromJson(json, journalType);
                Recovery.GetField("journal", Flags).SetValue(null, journal);
                var entries = (IList)journalType.GetField("entries", Flags).GetValue(journal); var entry = entries[0];
                Check(ReferenceEquals(Eligible(), entry), "Original owner single uncertain No Ads entry rejected.");
                Check(Eligible("other-owner") == null, "Another owner authorized reconciliation.");
                Check(Eligible("fixture-owner", "production") == null, "Production reconciliation authorized.");
                foreach (string flag in new[] { "validated", "confirmed", "reconciliationAttempted" })
                { Set(entry, flag, true); Check(Eligible() == null, flag + " entry authorized another reconciliation."); Set(entry, flag, false); }
                Set(entry, "redemptionStarted", false); Check(Eligible() == null, "Unsubmitted order authorized reconciliation."); Set(entry, "redemptionStarted", true);
                Set(entry, "accountToken", "22222222-2222-2222-2222-222222222222"); Check(Eligible() == null, "Wrong native account token authorized."); Set(entry, "accountToken", token);
                Set(entry, "economyId", "RMP_SMALL"); Check(Eligible() == null, "Different Economy mapping authorized."); Set(entry, "economyId", "RMP_NOADS");
                entries.Add(entry); Check(Eligible() == null, "Ambiguous multiple No Ads entries authorized."); entries.RemoveAt(1);
                var receipt = new UnityEngine.Purchasing.Security.AppleReceipt();
                receipt.GetType().GetProperty("bundleID", Flags).SetValue(receipt, "com.Unity-Technologies.com.unity.template.CityBlocks");
                receipt.inAppPurchaseReceipts = new[] { Item() };
                Check(Receipt(receipt), "Exact retained receipt inclusion rejected.");
                receipt.inAppPurchaseReceipts = new[] { Item(transaction: "other") }; Check(!Receipt(receipt), "Different transaction authorized.");
                receipt.inAppPurchaseReceipts = new[] { Item(), Item(transaction: "other") }; Check(!Receipt(receipt), "Same-product receipt history ambiguity authorized.");
                receipt.inAppPurchaseReceipts = new[] { Item(quantity: 2) }; Check(!Receipt(receipt), "Multiple quantity authorized.");
                receipt.inAppPurchaseReceipts = new[] { Item(product: "cityblocks.bundle.small") }; Check(!Receipt(receipt), "Other product authorized.");
                var canceled = Item(); canceled.GetType().GetProperty("cancellationDate", Flags).SetValue(canceled, DateTime.UtcNow);
                receipt.inAppPurchaseReceipts = new[] { canceled }; Check(!Receipt(receipt), "Canceled/refunded receipt authorized.");
                receipt.inAppPurchaseReceipts = new[] { Item() }; receipt.GetType().GetProperty("bundleID", Flags).SetValue(receipt, "other.bundle");
                Check(!Receipt(receipt), "Different bundle authorized.");
                Check(!Receipt(null), "Missing receipt authorized.");
                Check(!(bool)Recovery.GetMethod("RefreshedReceiptMatches", Flags).Invoke(null, new[] { (object)"bad-receipt", entry }), "Malformed ASN.1 accepted.");
                var rejected = (Task<bool>)Recovery.GetMethod("ReconcileNoAdsAsync", Flags).Invoke(null,
                    new object[] { entry, "bad-receipt", token, 0L, new Func<bool>(() => true), false });
                Check(rejected.IsCompleted && !rejected.Result && !(bool)Get(entry, "reconciliationAttempted"), "Unacknowledged request consumed an attempt.");
                var editorRejected = (Task<bool>)Recovery.GetMethod("ReconcileNoAdsAsync", Flags).Invoke(null,
                    new object[] { entry, "bad-receipt", token, 0L, new Func<bool>(() => true), true });
                Check(editorRejected.IsCompleted && !editorRejected.Result && !(bool)Get(entry, "reconciliationAttempted"), "Editor called native/server reconciliation.");
                Set(entry, "reconciliationAttempted", true);
                Recovery.GetMethod("RecordDiagnostic", Flags).Invoke(null, new object[] { entry, "reconciliation_submitted", 0, null, null });
                Recovery.GetField("journal", Flags).SetValue(null, null);
                var reloaded = Recovery.GetMethod("Load", Flags).Invoke(null, null);
                var reloadedEntries = (IList)journalType.GetField("entries", Flags).GetValue(reloaded);
                Check((bool)Get(reloadedEntries[0], "reconciliationAttempted") && (bool)Get(reloadedEntries[0], "redemptionStarted") &&
                    !(bool)Get(reloadedEntries[0], "validated") && Eligible() == null, "Restart reopened the reconciliation/normal redemption attempt.");

                var host = new GameObject("Reconciliation fixture (inactive)"); host.SetActive(false);
                var provider = host.AddComponent<Gameplay.UnityIapProvider>();
                Check(host.GetComponents<Component>().Length == 2, "Unexpected fixture components.");
                var noAck = (Task)Provider.GetMethod("ReconcileRetainedNoAdsAsync", Flags).Invoke(provider, new object[] { false });
                var noNative = (Task)Provider.GetMethod("ReconcileRetainedNoAdsAsync", Flags).Invoke(provider, new object[] { true });
                Check(noAck.IsCompleted && noNative.IsCompleted && Get(provider, "controller") == null && !(bool)Get(provider, "reconciliationSelected"),
                    "Unacknowledged/Editor native mode started.");
                Set(provider, "reconciliationSelected", true); Set(provider, "reconciliationEntry", reloadedEntries[0]);
                provider.Purchase("cityblocks.noads"); provider.RestorePurchases(); provider.RefreshAppleReceipt(); provider.CheckPendingPurchases("resume");
                Check(Get(provider, "controller") == null && !(bool)Get(provider, "purchaseBusy") && !(bool)Get(provider, "restoreBusy"), "Normal native actions escaped reconciliation isolation.");
                Provider.GetMethod("ProcessPendingPurchase", Flags).Invoke(provider, new object[] { null });
                var orderTask = (Task)Provider.GetMethod("ProcessOrderAsync", Flags).Invoke(provider, new object[] { null, "resume" });
                Check(orderTask.IsCompleted && ((HashSet<string>)Get(provider, "processing")).Count == 0, "Background order processing escaped explicit action.");
                Provider.GetMethod("OnCloudSessionChanged", Flags).Invoke(provider, new object[] { "B" });
                Check((bool)Get(provider, "reconciliationInvalidated"), "Account change did not invalidate reconciliation.");
                Provider.GetMethod("OnStoreAccountChanged", Flags).Invoke(provider, null);
                Check((bool)Get(provider, "reconciliationInvalidated") && Get(provider, "controller") == null, "Apple change fetched another account's order.");
                Check(!(bool)Provider.GetMethod("ReconciliationOrderMatches", Flags).Invoke(null, new object[] { null, entry }), "Missing native pending order accepted.");
                Provider.GetField("instance", Flags).SetValue(null, provider);
                var uiHost = new GameObject("Reconciliation UI fixture"); uiHost.SetActive(false);
                var ui = uiHost.AddComponent<CloudServices.Debugging.NoAdsNativePreflight>();
                ui.GetType().GetMethod("BuildUi", Flags).Invoke(ui, null);
                ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                foreach (var button in uiHost.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                {
                    if (button.name == "ReconcileRetainedNoAds") Check(button.gameObject.activeSelf && !button.interactable, "Reconciliation repeat button enabled.");
                    if (button.name != "ReconcileRetainedNoAds" && button.name != "Close" && button.name != "OpenPreflight")
                        Check(!button.gameObject.activeSelf, "Another native action exposed: " + button.name);
                }
                string recovery = File.ReadAllText("Assets/Scripts/Services/ApplePurchaseRecovery.cs");
                int recStart = recovery.IndexOf("internal static async Task<bool> ReconcileNoAdsAsync", StringComparison.Ordinal);
                int recEnd = recovery.IndexOf("internal static string InspectRetainedNoAds", recStart, StringComparison.Ordinal);
                string rec = recovery.Substring(recStart, recEnd - recStart);
                int marker = rec.IndexOf("entry.reconciliationAttempted = true", StringComparison.Ordinal);
                int save = rec.IndexOf("RecordDiagnostic(entry, \"reconciliation_submitted\")", StringComparison.Ordinal);
                int submit = rec.IndexOf("await Unity.Services.Economy.EconomyService.Instance.Purchases.RedeemAppleAppStorePurchaseAsync", StringComparison.Ordinal);
                Check(marker > 0 && marker < save && save < submit, "Reconciliation attempt not durably consumed before server request.");
                Check(rec.Contains("RefreshedReceiptMatches(receipt, entry)") && rec.Contains("nativeToken != entry.accountToken") &&
                    rec.Contains("EligibleNoAdsReconciliation") && rec.Contains("inventory.HasNext") && rec.Contains("inventory.PlayersInventoryItems.Any"),
                    "Receipt/native token/original entry/live inventory gates missing.");
                Check(rec.IndexOf("PlayerInventory.GetInventoryAsync", StringComparison.Ordinal) < marker, "Live inventory checked after grant attempt.");
                Check(rec.Contains("IdentityMatches(result.Verification.Store?.Receipt") && rec.Contains("RewardsMatch(expected, rewards)"), "Server identity/rewards checks bypassed.");
                Check(!recovery.Contains("reconciliationAttempted = false") && !recovery.Contains("redemptionStarted = false"), "Retry markers are being reset.");
                string source = File.ReadAllText("Assets/Scripts/Gameplay/UnityIapProvider.cs");
                int pipelineStart = source.IndexOf("internal async Task ReconcileRetainedNoAdsAsync", StringComparison.Ordinal);
                int pipelineEnd = source.IndexOf("public static UnityIapProvider Instance", pipelineStart, StringComparison.Ordinal);
                string pipeline = source.Substring(pipelineStart, pipelineEnd - pipelineStart);
                Check(!pipeline.Contains("PurchaseProduct(") && !pipeline.Contains("RestoreTransactions("), "Reconciliation initiates a new native purchase/restore.");
                int helper = pipeline.IndexOf("ApplePurchaseRecovery.ReconcileNoAdsAsync", StringComparison.Ordinal);
                int walletRefresh = pipeline.IndexOf("PlayerWallet.RefreshAfterPurchaseAsync", StringComparison.Ordinal);
                int cloudOwned = pipeline.IndexOf("!CloudServices.PlayerWallet.AdsRemoved", StringComparison.Ordinal);
                int nativeConfirm = pipeline.IndexOf("controller.ConfirmPurchase(pending)", StringComparison.Ordinal);
                Check(helper > 0 && walletRefresh > helper && cloudOwned > walletRefresh && nativeConfirm > cloudOwned,
                    "Native confirmation precedes exact server proof/fresh cloud entitlement.");
                string uiSource = File.ReadAllText("Assets/Scripts/Debug/NoAdsNativePreflight.cs");
                Check(uiSource.Contains("CONFIRM RECONCILE — MAY GRANT NO ADS") && uiSource.Contains("if (!_reconciliationAcknowledged)"), "Explicit two-tap grant acknowledgement missing.");
            }
            finally
            {
                Provider.GetField("instance", Flags).SetValue(null, oldInstance);
                Recovery.GetField("journal", Flags).SetValue(null, oldJournal);
                if (existed) PlayerPrefs.SetString(key, original); else PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(originalScene);
                EditorSceneManager.CloseScene(fixtureScene, true);
            }
            Check(PlayerPrefs.HasKey(key) == existed && PlayerPrefs.GetString(key, "") == original, "Real retained purchase journal not restored.");
            Check(PlayerPrefs.GetString("cityblocks_wallet_cache", "") == wallet && PlayerPrefs.GetString("cityblocks_no_ads_cloud_v1_development", "") == ads &&
                PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy, "Wallet/entitlement changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) && Convert.ToBase64String(progress) == Convert.ToBase64String(File.ReadAllBytes(progressPath)), "Progress changed.");
            Check(!EditorApplication.isPlaying && originalScene.isDirty == dirty, "User scene/editor state changed.");
            SessionState.SetBool("NoAdsReconciliationTests.Passed", true);
            Debug.Log("[No Ads Reconciliation] " + checks + " deterministic safeguards PASSED. No native purchase, receipt refresh, server reconciliation or Play Mode run.");
        }
    }
}
