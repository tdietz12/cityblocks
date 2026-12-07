using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CloudServices
{
    [Serializable]
    public sealed class ManualLocalReceiptHistory
    {
        public int version = 1;
        public string environment;
        public List<AccountDeletionCheckpoint> receipts = new List<AccountDeletionCheckpoint>();
        public bool IsValid
        {
            get
            {
                if (version != 1 || string.IsNullOrEmpty(environment) || receipts == null || receipts.Count > 64) return false;
                var ids = new HashSet<string>();
                foreach (var receipt in receipts)
                    if (receipt == null || !receipt.IsValid || receipt.environment != environment ||
                        receipt.stage != AccountDeletionStage.ManualReceiptArchived || !ids.Add(receipt.operationId)) return false;
                return true;
            }
        }
        public bool Add(AccountDeletionCheckpoint receipt)
        {
            if (!IsValid || receipt == null || !receipt.IsValid || receipt.environment != environment ||
                receipt.stage != AccountDeletionStage.ManualReceiptArchived) return false;
            foreach (var old in receipts) if (old.operationId == receipt.operationId) return old.owner == receipt.owner;
            if (receipts.Count >= 64) return false;
            receipts.Add(receipt.Copy()); return true;
        }
        public static bool BlocksOwner(string json, string owner, string environment)
        {
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                var history = JsonUtility.FromJson<ManualLocalReceiptHistory>(json);
                if (history == null || !history.IsValid || history.environment != environment) return true;
                if (string.IsNullOrEmpty(owner)) return false;
                foreach (var receipt in history.receipts) if (receipt.owner == owner) return true;
                return false;
            }
            catch (Exception) { return true; }
        }
    }

    public sealed class ManualLocalClosurePlan
    {
        public bool Ready { get; internal set; }
        public string BlockedReason { get; internal set; }
        public Dictionary<string, string> ExpectedFiles { get; } = new Dictionary<string, string>();
        public List<string> DeleteFiles { get; } = new List<string>();
        public Dictionary<string, string> SetPreferences { get; } = new Dictionary<string, string>();
        public List<string> DeletePreferences { get; } = new List<string>();
        public string EvidenceKey { get; internal set; }
    }
    public static class ManualLocalClosurePlanning
    {
        internal static string[] Files => new[] { "level-progress.json", "level-progress.json.tmp", "SaveGameData", "SaveGameData.tmp", "ProgressionData", "ProgressionData.tmp" };
        internal static string EvidenceKey(string owner, string environment) => "cityblocks_closed_local_evidence_v1_" + environment + "_" + owner;
        public static ManualLocalClosurePlan Build(AccountDeletionCheckpoint checkpoint, IDictionary<string, string> preferences,
            IDictionary<string, string> files)
        {
            var plan = new ManualLocalClosurePlan();
            if (checkpoint == null || !checkpoint.IsValid || preferences == null || files == null ||
                (checkpoint.stage != AccountDeletionStage.ManualRequestReceived && checkpoint.stage != AccountDeletionStage.ManualLocalClosing))
            { plan.BlockedReason = "No acknowledged owner-bound deletion request is available."; return plan; }
            try
            {
                foreach (string file in Files)
                {
                    if (!files.ContainsKey(file)) throw new InvalidOperationException("Incomplete local file inventory.");
                    plan.ExpectedFiles[file] = files[file];
                    if (files[file] != null) plan.DeleteFiles.Add(file);
                }
                string journalKey = "cityblocks_progress_journal_" + checkpoint.environment;
                preferences.TryGetValue(journalKey, out string json);
                var journal = string.IsNullOrEmpty(json) ? new JObject
                { ["schemaVersion"] = 1, ["activeOwner"] = null, ["owners"] = new JArray() } : JObject.Parse(json);
                var owners = journal["owners"] as JArray;
                if ((int?)journal["schemaVersion"] != 1 || owners == null) throw new InvalidOperationException("Invalid progress owner journal.");
                var ids = new HashSet<string>();
                foreach (var token in owners)
                    if (!(token is JObject entry) || string.IsNullOrEmpty((string)entry["playerId"]) ||
                        !(entry["progress"] is JObject) || !ids.Add((string)entry["playerId"]))
                        throw new InvalidOperationException("Invalid or duplicate progress owner.");
                string activeOwner = (string)journal["activeOwner"];
                if (!string.IsNullOrEmpty(activeOwner) && !ids.Contains(activeOwner)) throw new InvalidOperationException("The active progress owner is missing.");
                preferences.TryGetValue("cityblocks_progress_owner_" + checkpoint.environment, out string legacyOwner);
                if (!string.IsNullOrEmpty(activeOwner) && activeOwner != checkpoint.owner ||
                    !string.IsNullOrEmpty(legacyOwner) && legacyOwner != checkpoint.owner)
                    throw new InvalidOperationException("Local files belong to another owner.");
                bool owned = activeOwner == checkpoint.owner || legacyOwner == checkpoint.owner ||
                    checkpoint.stage == AccountDeletionStage.ManualLocalClosing && checkpoint.localDeviceOwned;
                if (!owned && plan.DeleteFiles.Count > 0) throw new InvalidOperationException("Local progress ownership is unavailable.");
                for (int i = owners.Count - 1; i >= 0; i--)
                    if ((string)owners[i]["playerId"] == checkpoint.owner) owners.RemoveAt(i);
                journal["activeOwner"] = null;
                plan.SetPreferences[journalKey] = journal.ToString(Newtonsoft.Json.Formatting.None);
                if (legacyOwner == checkpoint.owner) plan.DeletePreferences.Add("cityblocks_progress_owner_" + checkpoint.environment);

                plan.EvidenceKey = EvidenceKey(checkpoint.owner, checkpoint.environment);
                preferences.TryGetValue(plan.EvidenceKey, out string evidenceJson);
                var evidence = string.IsNullOrEmpty(evidenceJson) ? new JObject
                {
                    ["version"] = 1, ["owner"] = checkpoint.owner, ["environment"] = checkpoint.environment,
                    ["operationId"] = checkpoint.operationId, ["processedPurchaseIds"] = new JArray(),
                    ["legacyPowerUps"] = new JObject(), ["pendingContinues"] = new JArray()
                } : JObject.Parse(evidenceJson);
                if ((int?)evidence["version"] != 1 || (string)evidence["owner"] != checkpoint.owner ||
                    (string)evidence["environment"] != checkpoint.environment || (string)evidence["operationId"] != checkpoint.operationId ||
                    !(evidence["processedPurchaseIds"] is JArray processed) || !(evidence["legacyPowerUps"] is JObject powerUps) ||
                    !(evidence["pendingContinues"] is JArray continues)) throw new InvalidOperationException("Invalid closure evidence.");
                var purchases = new HashSet<string>();
                foreach (var id in processed)
                    if (id.Type != JTokenType.String || string.IsNullOrEmpty((string)id) || !purchases.Add((string)id))
                        throw new InvalidOperationException("Invalid preserved purchase identity.");
                foreach (string file in new[] { "level-progress.json", "level-progress.json.tmp" })
                {
                    if (files[file] == null) continue;
                    var level = JObject.Parse(files[file]);
                    if (level["processedPurchaseIds"] != null && level["processedPurchaseIds"].Type != JTokenType.Null && !(level["processedPurchaseIds"] is JArray) ||
                        level["powerUps"] != null && level["powerUps"].Type != JTokenType.Null && !(level["powerUps"] is JObject) ||
                        level["activeRun"] != null && level["activeRun"].Type != JTokenType.Null && !(level["activeRun"] is JObject))
                        throw new InvalidOperationException("Invalid purchase, inventory or run evidence in local progress.");
                    if (level["processedPurchaseIds"] is JArray purchaseIds)
                        foreach (var id in purchaseIds)
                        {
                            if (id.Type != JTokenType.String || string.IsNullOrEmpty((string)id)) throw new InvalidOperationException("Invalid legacy purchase identity.");
                            if (purchases.Add((string)id)) processed.Add((string)id);
                        }
                    if (level["powerUps"] is JObject inventory)
                        foreach (var count in inventory.Properties())
                            powerUps[count.Name] = Math.Max((int?)powerUps[count.Name] ?? 0, (int?)count.Value ?? 0);
                    evidence["legacyNoAds"] = (bool?)evidence["legacyNoAds"] == true || (bool?)level["adsRemoved"] == true;
                    if (level["activeRun"] is JObject run && ((int?)run["pendingContinueIndex"] ?? 0) > 0)
                    {
                        if ((string)run["pendingContinueOwner"] != checkpoint.owner || (string)run["pendingContinueEnvironment"] != checkpoint.environment ||
                            string.IsNullOrEmpty((string)run["attemptId"])) throw new InvalidOperationException("Pending continue has another or unknown owner.");
                        var pending = new JObject { ["attemptId"] = (string)run["attemptId"], ["index"] = (int)run["pendingContinueIndex"],
                            ["owner"] = checkpoint.owner, ["environment"] = checkpoint.environment };
                        bool found = false;
                        foreach (var old in continues) if (JToken.DeepEquals(old, pending)) found = true;
                        if (!found) continues.Add(pending);
                    }
                }
                foreach (string file in new[] { "ProgressionData", "ProgressionData.tmp" })
                {
                    if (files[file] == null) continue;
                    var progression = JObject.Parse(files[file]);
                    foreach (string currency in new[] { "softCurrency", "hardCurrency" })
                        evidence[currency] = Math.Max((int?)evidence[currency] ?? 0, (int?)progression[currency] ?? 0);
                }
                foreach (string file in new[] { "SaveGameData", "SaveGameData.tmp" }) if (files[file] != null) JObject.Parse(files[file]);
                // Evidence is not active progress, an entitlement or authority to issue any grant.
                plan.SetPreferences[plan.EvidenceKey] = evidence.ToString(Newtonsoft.Json.Formatting.None);
                foreach (string key in new[] { "cityblocks_wallet_cache", "cityblocks_daily_server_cache", "cityblocks_no_ads_cloud_v1_" + checkpoint.environment })
                {
                    if (!preferences.TryGetValue(key, out string cacheJson) || string.IsNullOrEmpty(cacheJson)) continue;
                    var cache = JObject.Parse(cacheJson);
                    // Unscoped legacy caches are preserved rather than guessing their environment.
                    if ((string)cache["playerId"] == checkpoint.owner && (string)cache["environment"] == checkpoint.environment)
                        plan.DeletePreferences.Add(key);
                }
                // Never sweep consent, other owners/environments, migration markers, native history or pending purchase/debit/reward journals.
                plan.Ready = true;
            }
            catch (Exception exception)
            {
                plan.DeleteFiles.Clear(); plan.SetPreferences.Clear(); plan.DeletePreferences.Clear();
                plan.BlockedReason = exception.Message;
            }
            return plan;
        }
    }
    public interface IManualLocalClosureActions
    {
        bool ContextMatches(AccountDeletionCheckpoint checkpoint);
        ManualLocalClosurePlan BuildPlan(AccountDeletionCheckpoint checkpoint);
        void HoldSync(AccountDeletionCheckpoint checkpoint);
        bool PreserveEvidence(ManualLocalClosurePlan plan);
        bool ClearFiles(ManualLocalClosurePlan plan);
        bool SignOut(AccountDeletionCheckpoint checkpoint);
        bool ClearOwnerPreferences(ManualLocalClosurePlan plan);
        bool ResetMemory(AccountDeletionCheckpoint checkpoint);
    }
    public sealed class ManualLocalClosureCoordinator
    {
        private readonly IAccountDeletionStorage storage;
        private readonly IManualLocalClosureActions actions;
        private readonly Action changed;
        public string Feedback { get; private set; }
        public ManualLocalClosureCoordinator(IAccountDeletionStorage storage, IManualLocalClosureActions actions, Action changed = null)
        { this.storage = storage; this.actions = actions; this.changed = changed; }
        public bool Close()
        {
            try
            {
                var checkpoint = storage.Load();
                if (checkpoint == null || !checkpoint.IsValid) return Fail("No valid request receipt is available.");
                if (checkpoint.stage == AccountDeletionStage.ManualLocallyClosed || checkpoint.stage == AccountDeletionStage.ManualReceiptArchived) return true;
                if (!actions.ContextMatches(checkpoint)) return Fail("Account or local context changed; no local reset was performed.");
                var plan = actions.BuildPlan(checkpoint.Copy());
                if (plan == null || !plan.Ready) return Fail("Request received, but local reset needs review: " + plan?.BlockedReason);
                checkpoint.localDeviceOwned = true;
                checkpoint.stage = AccountDeletionStage.ManualLocalClosing;
                if (!storage.Save(checkpoint.Copy())) return Fail("Could not save local reset intent; no local data was changed.");
                changed?.Invoke();
                actions.HoldSync(checkpoint.Copy());
                if (!actions.PreserveEvidence(plan) || !actions.ClearFiles(plan) || !actions.SignOut(checkpoint.Copy()) ||
                    !actions.ClearOwnerPreferences(plan) || !actions.ResetMemory(checkpoint.Copy()))
                    return Fail("Deletion request retained. Local reset is not confirmed; retry device reset, not account deletion.");
                checkpoint.localClosedAtUtc = DateTimeOffset.UtcNow.ToString("o");
                checkpoint.stage = AccountDeletionStage.ManualLocallyClosed;
                if (!storage.Save(checkpoint.Copy())) return Fail("Local reset receipt could not be saved. The request remains retained for recovery.");
                changed?.Invoke();
                Feedback = "Deletion requested. This account's local progress was cleared and you were signed out. Backend removal is still scheduled within 3 days of request receipt.";
                return true;
            }
            catch (Exception) { return Fail("Request retained. Local reset needs recovery; no new account was created."); }
        }
        private bool Fail(string message) { Feedback = message; return false; }
    }
}
