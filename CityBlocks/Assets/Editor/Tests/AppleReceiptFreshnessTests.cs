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
    internal static class AppleReceiptFreshnessTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private const string Key = "cityblocks_iap_recovery_v1";
        private static readonly Type Provider = typeof(Gameplay.UnityIapProvider);
        private static readonly Type Recovery = Provider.Assembly.GetType("CloudServices.ApplePurchaseRecovery");
        private static int checks;
        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
            checks++;
        }
        private static Task<string> Request(Action<Action<string>, Action<string>> refresh, Func<bool> valid, List<string> stages) =>
            (Task<string>)Provider.GetMethod("RequestFreshReceiptAsync", Flags).Invoke(null, new object[] { refresh, valid, new Action<string>(stages.Add) });
        private static object Get(object entry, string name) => entry.GetType().GetField(name, Flags).GetValue(entry);

        [MenuItem("Tools/City Blocks/Tests/Apple Receipt Freshness Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Use Edit Mode for receipt safeguards.");
            SessionState.SetBool("AppleReceiptFreshnessTests.Passed", false);
            checks = 0;
            string fresh = Convert.ToBase64String(new byte[] { 0x30, 0x01, 0x00 });
            var stages = new List<string>();
            int requests = 0;
            var blocked = Request((success, failure) => requests++, () => false, stages);
            Check(blocked.IsCompleted && blocked.Result == null && requests == 0 && stages.Count == 0, "Invalid initial context issued a native receipt request.");
            var successTask = Request((success, failure) => { requests++; success(fresh); }, () => true, stages);
            Check(successTask.IsCompleted && successTask.Result == fresh && stages.Count == 1 && stages[0] == "receipt_refreshed",
                "Fresh receipt callback not used exclusively.");
            foreach (string invalid in new[] { "", "not-base64", "{\"Store\":\"AppleAppStore\"}", "eyJ.fake.jws", Convert.ToBase64String(new byte[] { 0x20, 0x01 }) })
            {
                stages.Clear();
                var invalidTask = Request((success, failure) => success(invalid), () => true, stages);
                Check(invalidTask.IsCompleted && invalidTask.Result == null && stages.Count == 1 && stages[0] == "receipt_format_invalid",
                    "Invalid refreshed receipt did not fail closed.");
            }
            stages.Clear();
            var errorTask = Request((success, failure) => failure("PRIVATE APPLE PAYLOAD"), () => true, stages);
            Check(errorTask.Result == null && stages.Count == 1 && stages[0] == "receipt_refresh_failed", "Native failure leaked payload or produced receipt.");
            stages.Clear();
            var thrown = Request((success, failure) => { throw new InvalidOperationException("PRIVATE ERROR"); }, () => true, stages);
            Check(thrown.Result == null && stages.Count == 1 && stages[0] == "receipt_refresh_failed", "Thrown native refresh did not fail closed.");
            Action<string> complete = null; Action<string> fail = null;
            bool current = true; stages.Clear();
            var deferred = Request((success, failure) => { complete = success; fail = failure; }, () => current, stages);
            Check(!deferred.IsCompleted && stages.Count == 0, "Refresh was treated as complete before Apple's callback.");
            current = false; complete(fresh);
            Check(deferred.Result == null && stages.Count == 1 && stages[0] == "receipt_session_changed", "Stale receipt applied after account change.");
            fail("PRIVATE LATE ERROR");
            Check(stages.Count == 1, "Duplicate callback overwrote the settled diagnostic.");
            stages.Clear(); current = true;
            var completed = Request((success, failure) => { complete = success; fail = failure; }, () => current, stages);
            complete(fresh); fail("PRIVATE LATE ERROR"); complete("invalid");
            Check(completed.Result == fresh && stages.Count == 1 && stages[0] == "receipt_refreshed", "Duplicate callback changed successful receipt/stage.");

            object oldJournal = Recovery.GetField("journal", Flags).GetValue(null);
            bool existed = PlayerPrefs.HasKey(Key); string original = PlayerPrefs.GetString(Key, "");
            string wallet = PlayerPrefs.GetString("cityblocks_wallet_cache", "");
            string developmentAds = PlayerPrefs.GetString("cityblocks_no_ads_cloud_v1_development", "");
            string productionAds = PlayerPrefs.GetString("cityblocks_no_ads_cloud_v1_production", "");
            int legacyAds = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene(); bool dirty = scene.isDirty;
            var preview = EditorSceneManager.NewPreviewScene();
            try
            {
                string token = "11111111-1111-1111-1111-111111111111";
                string json = Newtonsoft.Json.JsonConvert.SerializeObject(new
                {
                    version = 1,
                    accounts = new[] { new { owner = "fixture-owner", environment = "development", token } },
                    entries = new[]
                    {
                        new { owner = "fixture-owner", environment = "development", accountToken = token, transaction = "OLD-UNCERTAIN",
                            product = "cityblocks.noads", economyId = "RMP_NOADS", localCost = 499, currency = "USD", redemptionStarted = true,
                            validated = false, confirmed = false, rewards = new object[0] },
                        new { owner = "fixture-owner", environment = "development", accountToken = token, transaction = "FIRST-REDEMPTION",
                            product = "cityblocks.noads", economyId = "RMP_NOADS", localCost = 499, currency = "USD", redemptionStarted = false,
                            validated = false, confirmed = false, rewards = new object[0] }
                    }
                });
                var journalType = Recovery.GetNestedType("Journal", Flags);
                var journal = JsonUtility.FromJson(json, journalType);
                Recovery.GetField("journal", Flags).SetValue(null, journal);
                var entries = (IList)journalType.GetField("entries", Flags).GetValue(journal);
                object uncertain = entries[0]; object first = entries[1];
                string oldSerialized = JsonUtility.ToJson(uncertain);
                Check(Get(uncertain, "diagnosticStage") == null || (string)Get(uncertain, "diagnosticStage") == "", "Older entry got fabricated diagnostics.");
                string oldSummary = (string)Recovery.GetMethod("DiagnosticSummary", Flags).Invoke(null, new[] { uncertain });
                Check(oldSummary.Contains("older build") && oldSummary.Contains("unknown"), "Older failure represented as known.");
                var record = Recovery.GetMethod("RecordDiagnostic", Flags);
                foreach (string stage in new[] { "receipt_refresh_started", "receipt_refresh_failed", "receipt_format_invalid", "receipt_refreshed",
                    "redemption_submitted", "verification_not_valid", "transaction_identity_mismatch", "reward_mismatch", "validated",
                    "economy_rejected", "economy_error", "client_error" })
                {
                    record.Invoke(null, new object[] { first, stage, 1234, "INVALIDVERIFICATIONFAILED", "FormatException" });
                    var saved = Newtonsoft.Json.Linq.JObject.Parse(PlayerPrefs.GetString(Key));
                    Check((int)saved["version"] == 1 && (string)saved["entries"][1]["diagnosticStage"] == stage, "Diagnostic not durable or schema version changed.");
                    Check((int)saved["entries"][1]["diagnosticErrorCode"] == 1234, "Numeric Economy code not retained.");
                    Check(!(bool)Get(first, "redemptionStarted") && !(bool)Get(first, "validated") && !(bool)Get(first, "confirmed"),
                        "Diagnostic stage changed purchase authority/retry flags.");
                }
                record.Invoke(null, new object[] { first, "PRIVATE STAGE", 999, "PRIVATE STATUS", "PRIVATE TYPE" });
                string diagnostic = (string)Recovery.GetMethod("DiagnosticSummary", Flags).Invoke(null, new[] { first });
                Check(diagnostic.Contains("unknown") && diagnostic.Contains("OtherException") && !diagnostic.Contains("PRIVATE"), "Diagnostic data was not sanitized.");
                Check(JsonUtility.ToJson(uncertain) == oldSerialized, "Writing first-redemption diagnostics modified the older uncertain entry.");
                Check((string)Get(first, "owner") == "fixture-owner" && (string)Get(first, "accountToken") == token &&
                    (string)Get(first, "transaction") == "FIRST-REDEMPTION", "Diagnostic recording changed owner/transaction binding.");
                Recovery.GetField("journal", Flags).SetValue(null, null);
                var reloaded = Recovery.GetMethod("Load", Flags).Invoke(null, null);
                var reloadedEntries = (IList)journalType.GetField("entries", Flags).GetValue(reloaded);
                Check((int)Get(reloadedEntries[1], "diagnosticErrorCode") == 999 && (bool)Get(reloadedEntries[0], "redemptionStarted") &&
                    !(bool)Get(reloadedEntries[0], "validated"), "Restart lost diagnostics or reopened older uncertain order.");

                var host = new GameObject("Receipt freshness fixture (inactive)"); host.SetActive(false);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, preview);
                var provider = host.AddComponent<Gameplay.UnityIapProvider>();
                Check(host.GetComponents<Component>().Length == 2, "Unexpected receipt fixture components.");
                string beforeBlocked = PlayerPrefs.GetString(Key);
                var oldTask = (Task<string>)Provider.GetMethod("FreshReceiptForFirstRedemptionAsync", Flags).Invoke(provider,
                    new object[] { reloadedEntries[0], "fixture-owner", 0L, 0L });
                Check(oldTask.IsCompleted && oldTask.Result == null && PlayerPrefs.GetString(Key) == beforeBlocked,
                    "Older uncertain order refreshed, changed journal or became retryable.");
                string source = File.ReadAllText("Assets/Scripts/Gameplay/UnityIapProvider.cs");
                int process = source.IndexOf("private async Task ProcessOrderAsync", StringComparison.Ordinal);
                int uncertainGate = source.IndexOf("if (entry.redemptionStarted)", process, StringComparison.Ordinal);
                int refresh = source.IndexOf("await FreshReceiptForFirstRedemptionAsync", process, StringComparison.Ordinal);
                int submit = source.IndexOf("ApplePurchaseRecovery.RedeemAsync", process, StringComparison.Ordinal);
                Check(uncertainGate > process && refresh > uncertainGate && submit > refresh, "Uncertain guard/fresh receipt/submission order changed.");
                string body = source.Substring(process, source.IndexOf("private static bool TryPowerUp", process, StringComparison.Ordinal) - process);
                Check(!body.Contains("refreshedReceipt ??") && !body.Contains("order.Info.Apple.AppReceipt"), "First redemption still falls back to cached receipt.");
                string recovery = File.ReadAllText("Assets/Scripts/Services/ApplePurchaseRecovery.cs");
                int redeem = recovery.IndexOf("internal static async Task<bool> RedeemAsync", StringComparison.Ordinal);
                int oldGate = recovery.IndexOf("if (entry.redemptionStarted)", redeem, StringComparison.Ordinal);
                int started = recovery.IndexOf("entry.redemptionStarted = true", redeem, StringComparison.Ordinal);
                int durable = recovery.IndexOf("RecordDiagnostic(entry, \"redemption_submitted\")", redeem, StringComparison.Ordinal);
                int request = recovery.IndexOf("await Unity.Services.Economy.EconomyService.Instance.Purchases.RedeemAppleAppStorePurchaseAsync", redeem, StringComparison.Ordinal);
                Check(oldGate < started && started < durable && durable < request, "Durable submission guard no longer precedes server call.");
                Check(recovery.Contains("transaction_identity_mismatch") && recovery.Contains("reward_mismatch") &&
                    recovery.Contains("economy_rejected") && recovery.Contains("economy_error"), "Validation/error-stage diagnostics missing.");
                Check(!recovery.Contains("exception.Message"), "Service error messages persisted or displayed without sanitization.");
            }
            finally
            {
                Recovery.GetField("journal", Flags).SetValue(null, oldJournal);
                if (existed) PlayerPrefs.SetString(Key, original); else PlayerPrefs.DeleteKey(Key);
                PlayerPrefs.Save();
                EditorSceneManager.ClosePreviewScene(preview);
            }
            Check(PlayerPrefs.HasKey(Key) == existed && PlayerPrefs.GetString(Key, "") == original, "Real purchase journal not restored.");
            Check(PlayerPrefs.GetString("cityblocks_wallet_cache", "") == wallet &&
                PlayerPrefs.GetString("cityblocks_no_ads_cloud_v1_development", "") == developmentAds &&
                PlayerPrefs.GetString("cityblocks_no_ads_cloud_v1_production", "") == productionAds &&
                PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacyAds, "Real wallet/entitlement cache changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) &&
                Convert.ToBase64String(progress) == Convert.ToBase64String(File.ReadAllBytes(progressPath)), "Progress changed.");
            Check(!EditorApplication.isPlaying && scene.isDirty == dirty, "Editor/MainMenu state changed.");
            SessionState.SetBool("AppleReceiptFreshnessTests.Passed", true);
            Debug.Log("[Apple Receipt Freshness] " + checks + " deterministic freshness/durability/privacy safeguards PASSED. No native refresh, purchase, server redemption or Play Mode performed.");
        }
    }
}
