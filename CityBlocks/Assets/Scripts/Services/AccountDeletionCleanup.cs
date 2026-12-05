using System;
using System.Collections.Generic;

namespace CloudServices
{
    /// <summary>A cleanup specification only. No live file/PlayerPrefs writer is provided in this preparation.</summary>
    public sealed class AccountDeletionCleanupPlan
    {
        public bool Ready { get; internal set; }
        public string BlockedReason { get; internal set; }
        public List<string> RemoveKeys { get; } = new List<string>();
        public Dictionary<string, string> ReplaceValues { get; } = new Dictionary<string, string>();
        public List<string> ResetFiles { get; } = new List<string>();
        public bool ResetInMemoryProgress { get; internal set; }
    }

    public static class AccountDeletionCleanup
    {
        public static AccountDeletionCleanupPlan Build(AccountDeletionCheckpoint checkpoint, AccountDeletionProof authenticationProof,
            IDictionary<string, string> values, bool unresolvedOperations, bool sharedLegacyPurchaseData)
        {
            var plan = new AccountDeletionCleanupPlan();
            if (checkpoint == null || !checkpoint.IsValid || authenticationProof == null ||
                !authenticationProof.Matches(checkpoint, AccountDeletionStage.AuthenticationVerified))
            { plan.BlockedReason = "Authentication deletion is not verified."; return plan; }
            if (unresolvedOperations || sharedLegacyPurchaseData)
            { plan.BlockedReason = "Pending operations or unattributed purchase data must be resolved before cleanup."; return plan; }
            if (values == null) { plan.BlockedReason = "Local ownership inventory is unavailable."; return plan; }
            try
            {
                string owner = checkpoint.owner;
                string environment = checkpoint.environment;
                foreach (var key in new[] { "cityblocks_powerups_migrated_" + owner, "cityblocks_powerup_test_excluded_" + owner })
                    if (values.ContainsKey(key)) plan.RemoveKeys.Add(key);
                foreach (var key in new[] { "cityblocks_powerup_legacy_owner", "cityblocks_daily_legacy_owner", "cityblocks_progress_owner_" + environment })
                    if (values.TryGetValue(key, out string boundOwner) && boundOwner == owner) plan.RemoveKeys.Add(key);
                foreach (var key in new[] { "cityblocks_wallet_cache", "cityblocks_daily_server_cache", "cityblocks_no_ads_cloud_v1_" + environment })
                {
                    if (!values.TryGetValue(key, out string json) || string.IsNullOrEmpty(json)) continue;
                    var cache = Newtonsoft.Json.Linq.JObject.Parse(json);
                    if ((string)cache["playerId"] == owner && (cache["environment"] == null || (string)cache["environment"] == environment))
                        plan.RemoveKeys.Add(key);
                }
                string journalKey = "cityblocks_progress_journal_" + environment;
                if (values.TryGetValue(journalKey, out string journalJson) && !string.IsNullOrEmpty(journalJson))
                {
                    var journal = Newtonsoft.Json.Linq.JObject.Parse(journalJson);
                    var owners = journal["owners"] as Newtonsoft.Json.Linq.JArray;
                    if ((int?)journal["schemaVersion"] != 1 || owners == null) throw new InvalidOperationException("Invalid progress journal.");
                    for (int i = owners.Count - 1; i >= 0; i--)
                    {
                        if (owners[i] is not Newtonsoft.Json.Linq.JObject entry || string.IsNullOrEmpty((string)entry["playerId"]))
                            throw new InvalidOperationException("Invalid owner entry.");
                        if ((string)entry["playerId"] == owner) owners.RemoveAt(i);
                    }
                    if ((string)journal["activeOwner"] == owner)
                    {
                        journal["activeOwner"] = null;
                        // These device-wide files are reset only when the current progress owner is the deleted player.
                        plan.ResetFiles.AddRange(new[] { "level-progress.json", "SaveGameData", "ProgressionData" });
                        plan.ResetInMemoryProgress = true;
                    }
                    plan.ReplaceValues[journalKey] = journal.ToString(Newtonsoft.Json.Formatting.None);
                }
                // Queued rewards are not purchase records. Only remove entries belonging to this deleted player.
                if (values.TryGetValue("cityblocks_level_reward_queue", out string rewards) && !string.IsNullOrEmpty(rewards))
                {
                    var queue = Newtonsoft.Json.Linq.JObject.Parse(rewards);
                    var entries = queue["entries"] as Newtonsoft.Json.Linq.JArray;
                    if (entries == null) throw new InvalidOperationException("Invalid reward queue.");
                    for (int i = entries.Count - 1; i >= 0; i--)
                        if ((string)entries[i]["playerId"] == owner) entries.RemoveAt(i);
                    plan.ReplaceValues["cityblocks_level_reward_queue"] = queue.ToString(Newtonsoft.Json.Formatting.None);
                }
                // Consent, other environments/owners, native Apple history and IAP recovery records are never swept.
                // Their erasure/retention obligations are a separate verified finalization gate, not guessed here.
                plan.Ready = true;
            }
            catch (Exception)
            {
                plan.RemoveKeys.Clear(); plan.ReplaceValues.Clear(); plan.ResetFiles.Clear(); plan.ResetInMemoryProgress = false;
                plan.BlockedReason = "Local ownership data is unreadable; all data retained.";
            }
            return plan;
        }
    }
}
