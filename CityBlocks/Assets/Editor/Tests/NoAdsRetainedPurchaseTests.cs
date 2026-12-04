using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class NoAdsRetainedPurchaseTests
    {
        private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Type Provider = typeof(Gameplay.UnityIapProvider);
        private static readonly Type Recovery = Provider.Assembly.GetType("CloudServices.ApplePurchaseRecovery");
        private static int checks;
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            checks++;
        }
        private static string Summary(string json, string owner = "private-owner-A", string environment = "development") =>
            (string)Recovery.GetMethod("RetainedNoAdsSummary", Flags).Invoke(null, new object[] { json, owner, environment });
        private static string Journal(string owner = "private-owner-A", string environment = "development", bool started = true,
            bool validated = false, bool confirmed = false, string product = "cityblocks.noads", string economyId = "RMP_NOADS")
        {
            return Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                version = 1,
                accounts = new[] { new { owner, environment, token = "11111111-1111-1111-1111-111111111111" } },
                entries = new[] { new { owner, environment, accountToken = "11111111-1111-1111-1111-111111111111",
                    transaction = "private-transaction", product, economyId, redemptionStarted = started, validated, confirmed,
                    rewards = validated ? new[] { new { id = "NO_ADS", amount = 1, inventory = true } } : new object[0] } }
            });
        }

        [MenuItem("Tools/City Blocks/Tests/No Ads Retained Purchase Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Use Edit Mode for retained-purchase safeguards.");
            SessionState.SetBool("NoAdsRetainedPurchaseTests.Passed", false);
            checks = 0;
            string[] keys = { "cityblocks_iap_recovery_v1", "cityblocks_step35_starter_probe_v1", "cityblocks_wallet_cache",
                "cityblocks_no_ads_cloud_v1_development", "cityblocks_no_ads_cloud_v1_production", "cityblocks_no_ads_owned" };
            var saved = new Dictionary<string, string>(); var exists = new Dictionary<string, bool>();
            foreach (string key in keys) { exists[key] = PlayerPrefs.HasKey(key); saved[key] = PlayerPrefs.GetString(key, ""); }
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            object oldJournal = Recovery.GetField("journal", Flags).GetValue(null);
            object oldInstance = Provider.GetField("instance", Flags).GetValue(null);
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool dirty = scene.isDirty;
            var preview = EditorSceneManager.NewPreviewScene();
            try
            {
                string summary = Summary(Journal());
                Check(summary.Contains("Matching No Ads orders: 1"), "Matching journal entry missing.");
                Check(summary.Contains("Redemption started: 1") && summary.Contains("Validation saved: 0") && summary.Contains("Confirmation saved: 0"),
                    "Uncertain outcome stages misreported.");
                Check(summary.Contains("matches retained record") && summary.Contains("NOT new server proof"), "Local token linkage represented as server proof.");
                foreach (string secret in new[] { "private-owner-A", "private-transaction", "11111111-1111-1111-1111-111111111111", "accountToken" })
                    Check(!summary.Contains(secret), "Sensitive journal content exposed: " + secret);
                Check(Summary("").Contains("no saved purchase journal"), "Missing journal was not handled read-only.");
                Check(Summary("bad json").Contains("unreadable"), "Malformed journal was accepted.");
                Check(Summary("{\"version\":99,\"accounts\":[],\"entries\":[]}").Contains("schema"), "Unsupported schema accepted.");
                Check(Summary("{}").Contains("schema"), "Incomplete schema accepted.");
                Check(Summary(Journal(), "").Contains("blocked"), "Unknown owner allowed.");
                Check(Summary(Journal(), "private-owner-A", "production").Contains("blocked"), "Production diagnostic accepted.");
                Check(Summary(Journal(), "other-owner").Contains("no No Ads orders matching"), "Another owner's journal was exposed.");
                Check(Summary(Journal(environment: "production")).Contains("no No Ads orders matching"), "Cross-environment journal exposed.");
                Check(Summary(Journal(product: "cityblocks.bundle.small", economyId: "RMP_SMALL")).Contains("no No Ads orders matching"), "Other product stages included.");
                Check(Summary(Journal(started: false)).Contains("Redemption started: 0"), "Not-started entry misreported.");
                Check(Summary(Journal(validated: true)).Contains("Validation saved: 1"), "Saved validation misreported.");
                Check(Summary(Journal(validated: true, confirmed: true)).Contains("Confirmation saved: 1"), "Saved confirmation misreported.");
                Check(Summary(Journal(confirmed: true)).Contains("inconsistent"), "Impossible confirmed/unvalidated entry accepted.");
                Check(Summary(Journal(started: false, validated: true)).Contains("inconsistent"), "Impossible validation stage accepted.");
                var mismatched = Newtonsoft.Json.Linq.JObject.Parse(Journal());
                mismatched["accounts"][0]["token"] = "22222222-2222-2222-2222-222222222222";
                Check(Summary(mismatched.ToString()).Contains("NOT established"), "Mismatched retained account link accepted.");
                Recovery.GetMethod("InspectRetainedNoAds", Flags).Invoke(null, new object[] { "private-owner-A", "development" });
                Check(ReferenceEquals(oldJournal, Recovery.GetField("journal", Flags).GetValue(null)), "Inspection loaded/mutated shared journal state.");

                foreach (int count in new[] { 0, 1, 100 })
                {
                    string inventory = (string)Provider.GetMethod("InventoryInspectionSummary", Flags).Invoke(null, new object[] { count, false });
                    Check(inventory.Contains("NO_ADS: " + count) && inventory.Contains("does NOT prove"), "Inventory count inferred transaction ownership.");
                }
                string more = (string)Provider.GetMethod("InventoryInspectionSummary", Flags).Invoke(null, new object[] { 100, true });
                Check(more.Contains("at least 100") && more.Contains("count incomplete"), "Partial inventory page represented as complete count.");
                var host = new GameObject("Retained purchase diagnostic fixture (inactive)"); host.SetActive(false);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, preview);
                var provider = host.AddComponent<Gameplay.UnityIapProvider>();
                Check(host.GetComponents<Component>().Length == 2, "Unexpected provider fixture components.");
                var task = (System.Threading.Tasks.Task)Provider.GetMethod("InspectRetainedPurchaseAsync", Flags).Invoke(provider, null);
                Check(task.IsCompleted && Provider.GetField("controller", Flags).GetValue(provider) == null, "Editor diagnostic touched native controller.");
                Check(!(bool)Provider.GetField("retainedInspectionSelected", Flags).GetValue(provider), "Editor selected native diagnostic mode.");
                Provider.GetField("retainedInspectionSelected", Flags).SetValue(provider, true);
                Provider.GetField("retainedInspectionBusy", Flags).SetValue(provider, true);
                Check(!(bool)Provider.GetProperty("CanInspectRetainedPurchase", Flags).GetValue(provider), "Duplicate diagnostic read allowed.");
                Provider.GetField("retainedInspectionBusy", Flags).SetValue(provider, false);
                Check(!(bool)Provider.GetMethod("InspectionSessionMatches", Flags).Invoke(provider, new object[] { "A", 1L, 0L, "production" }),
                    "Cross-environment inspection result accepted.");
                Provider.GetField("retainedInspectionStatus", Flags).SetValue(provider, "fixture read-only result");
                Provider.GetMethod("OnCloudSessionChanged", Flags).Invoke(provider, new object[] { "B" });
                Check(((string)Provider.GetProperty("NativePreflightStatus", Flags).GetValue(provider)).Contains("INVALIDATED"), "Completed result survived account change.");
                Check(Provider.GetField("controller", Flags).GetValue(provider) == null, "Session change connected/fetched a native store.");

                Provider.GetField("instance", Flags).SetValue(null, provider);
                var uiHost = new GameObject("Inspection UI fixture"); uiHost.SetActive(false);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(uiHost, preview);
                var ui = uiHost.AddComponent<CloudServices.Debugging.NoAdsNativePreflight>();
                ui.GetType().GetMethod("BuildUi", Flags).Invoke(ui, null);
                ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                int activeButtons = 0;
                foreach (var button in uiHost.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                {
                    if (button.gameObject.activeSelf) activeButtons++;
                    if (button.name == "InspectRetainedPurchase") Check(button.gameObject.activeSelf, "Inspection action missing.");
                    if (button.name != "InspectRetainedPurchase" && button.name != "Close" && button.name != "OpenPreflight")
                        Check(!button.gameObject.activeSelf, "Native/purchase control exposed in diagnostic mode: " + button.name);
                }
                Check(activeButtons == 3, "Inspection must expose only its read action, close and launcher.");
                string source = File.ReadAllText("Assets/Scripts/Gameplay/UnityIapProvider.cs");
                int start = source.IndexOf("internal async Task InspectRetainedPurchaseAsync()", StringComparison.Ordinal);
                int end = source.IndexOf("internal bool NativePreflightStarted", start, StringComparison.Ordinal);
                string method = source.Substring(start, end - start);
                Check(method.Contains("PlayerInventory.GetInventoryAsync(") && method.Contains("InventoryItemIds = new List<string> { \"NO_ADS\" }"),
                    "Diagnostic is not a filtered inventory read.");
                foreach (string forbidden in new[] { "RedeemAsync(", "PurchaseProduct(", "ConfirmPurchase(", "FetchPurchases(", "RestoreTransactions(",
                    "RefreshAfterPurchaseAsync(", "PlayerPrefs.Set", "Save(", "AccountToken(", "EnsureSignedInAsync(" })
                    Check(!method.Contains(forbidden), "Read-only diagnostic contains forbidden action: " + forbidden);
                Check(method.IndexOf("InspectionSessionMatches(owner, session, revision, environment)", StringComparison.Ordinal) >
                    method.IndexOf("await Unity.Services.Economy", StringComparison.Ordinal), "Inventory response lacks post-await session guard.");
                string recovery = File.ReadAllText("Assets/Scripts/Services/ApplePurchaseRecovery.cs");
                int summaryStart = recovery.IndexOf("private static string RetainedNoAdsSummary", StringComparison.Ordinal);
                int summaryEnd = recovery.IndexOf("private static string SafeDiagnosticStage", summaryStart, StringComparison.Ordinal);
                string pureSummary = recovery.Substring(summaryStart, summaryEnd - summaryStart);
                Check(!pureSummary.Contains("Load()") && !pureSummary.Contains("PlayerPrefs.Set") && !pureSummary.Contains("Save()"), "Summary mutates the purchase journal.");
            }
            finally
            {
                Provider.GetField("instance", Flags).SetValue(null, oldInstance);
                EditorSceneManager.ClosePreviewScene(preview);
            }
            foreach (string key in keys)
                Check(PlayerPrefs.HasKey(key) == exists[key] && PlayerPrefs.GetString(key, "") == saved[key], "Journal/cache changed: " + key);
            Check(PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy, "Legacy entitlement changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) &&
                Convert.ToBase64String(progress) == Convert.ToBase64String(File.ReadAllBytes(progressPath)), "Progress changed.");
            Check(ReferenceEquals(oldJournal, Recovery.GetField("journal", Flags).GetValue(null)), "Journal cache reference changed.");
            Check(scene.isDirty == dirty && !EditorApplication.isPlaying, "MainMenu/editor state changed.");
            SessionState.SetBool("NoAdsRetainedPurchaseTests.Passed", true);
            Debug.Log("[No Ads Retained Purchase] " + checks + " deterministic read-only/privacy safeguards PASSED. No native store, Economy request or Play Mode run.");
        }
    }
}
