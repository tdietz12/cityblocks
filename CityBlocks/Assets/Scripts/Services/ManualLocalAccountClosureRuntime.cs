using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace CloudServices
{
    public static class ManualLocalClosureFiles
    {
        public static Dictionary<string, string> Inventory(string directory)
        {
            var files = new Dictionary<string, string>();
            foreach (string name in ManualLocalClosurePlanning.Files)
            {
                string path = Path.Combine(directory, name);
                files[name] = File.Exists(path) ? File.ReadAllText(path) : null;
            }
            return files;
        }
        public static bool Clear(string directory, ManualLocalClosurePlan plan)
        {
            if (plan == null || !plan.Ready) return false;
            try
            {
                var allowed = new HashSet<string>(ManualLocalClosurePlanning.Files);
                if (plan.ExpectedFiles.Count != allowed.Count) return false;
                // Check every file before deleting the first one. New/changed data requires a new owned plan.
                foreach (string name in allowed)
                {
                    if (!plan.ExpectedFiles.TryGetValue(name, out string expected)) return false;
                    string path = Path.Combine(directory, name);
                    string actual = File.Exists(path) ? File.ReadAllText(path) : null;
                    if (actual != expected) return false;
                }
                foreach (string name in plan.DeleteFiles) if (!allowed.Contains(name)) return false;
                foreach (string name in plan.DeleteFiles)
                {
                    string path = Path.Combine(directory, name);
                    if (File.Exists(path)) File.Delete(path);
                }
                return true;
            }
            catch (Exception) { return false; }
        }
    }
    internal static class ManualLocalClosureRuntime
    {
        internal static async Task<string> CloseAsync(IAccountDeletionStorage storage)
        {
            if (!AccountDeletionService.LiveEnabled) return AccountDeletionService.UnavailableMessage;
            try
            {
                var checkpoint = storage.Load();
                if (checkpoint == null || !checkpoint.IsValid) return "No verified request receipt is available. No local reset was performed.";
                if (checkpoint.stage == AccountDeletionStage.ManualLocallyClosed || checkpoint.stage == AccountDeletionStage.ManualReceiptArchived)
                    return AccountDeletionService.LocalReceiptMessage;
                if (!await CloudBootstrap.PrepareServicesForLocalClosureAsync())
                    return "Request retained. The account profile could not be verified for local sign-out.";
                var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                if (auth.Profile != checkpoint.environment || !string.IsNullOrEmpty(auth.PlayerId) && auth.PlayerId != checkpoint.owner ||
                    string.IsNullOrEmpty(auth.PlayerId) && auth.SessionTokenExists)
                    return "The current cached account does not match this request; no device reset was performed.";
                if (checkpoint.stage == AccountDeletionStage.ManualRequestReceived)
                {
                    checkpoint.sessionRevision = AccountService.SessionRevision;
                    if (!storage.Save(checkpoint.Copy())) return "Could not retain the reset receipt. No device data was changed.";
                }
                var coordinator = new ManualLocalClosureCoordinator(storage, new Actions(), AccountDeletionService.NotifyChanged);
                return coordinator.Close() ? AccountDeletionService.LocalReceiptMessage : coordinator.Feedback;
            }
            catch (Exception) { return "Request retained. Local reset needs recovery; no new account was created."; }
        }
        private sealed class Actions : IManualLocalClosureActions
        {
            public bool ContextMatches(AccountDeletionCheckpoint checkpoint)
            {
                if (!AccountDeletionService.LiveEnabled || checkpoint == null || !checkpoint.IsValid ||
                    checkpoint.environment != CloudBootstrap.EnvironmentName ||
                    UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu" ||
                    Gameplay.LevelFlow.ActiveSession != null || Data_Persistence.DataPersistenceController.instance != null) return false;
                if (checkpoint.stage != AccountDeletionStage.ManualRequestReceived && checkpoint.stage != AccountDeletionStage.ManualLocalClosing) return false;
                var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                if (auth.Profile != checkpoint.environment || !string.IsNullOrEmpty(auth.PlayerId) && auth.PlayerId != checkpoint.owner ||
                    string.IsNullOrEmpty(auth.PlayerId) && auth.SessionTokenExists) return false;
                return checkpoint.stage == AccountDeletionStage.ManualLocalClosing && checkpoint.localDeviceOwned ||
                    checkpoint.stage == AccountDeletionStage.ManualRequestReceived && checkpoint.sessionRevision == AccountService.SessionRevision;
            }
            public ManualLocalClosurePlan BuildPlan(AccountDeletionCheckpoint checkpoint)
            {
                var values = new Dictionary<string, string>();
                foreach (string key in new[] { "cityblocks_progress_journal_" + checkpoint.environment,
                    "cityblocks_progress_owner_" + checkpoint.environment,
                    "cityblocks_wallet_cache", "cityblocks_daily_server_cache", "cityblocks_no_ads_cloud_v1_" + checkpoint.environment,
                    ManualLocalClosurePlanning.EvidenceKey(checkpoint.owner, checkpoint.environment) })
                    if (PlayerPrefs.HasKey(key)) values[key] = PlayerPrefs.GetString(key, "");
                return ManualLocalClosurePlanning.Build(checkpoint, values, ManualLocalClosureFiles.Inventory(Application.persistentDataPath));
            }
            public void HoldSync(AccountDeletionCheckpoint checkpoint)
            {
                if (!CloudProgressSync.HoldForLocalClosure(checkpoint.owner)) throw new InvalidOperationException("Another progress owner is active.");
            }
            public bool PreserveEvidence(ManualLocalClosurePlan plan)
            {
                try
                {
                    PlayerPrefs.SetString(plan.EvidenceKey, plan.SetPreferences[plan.EvidenceKey]);
                    PlayerPrefs.Save(); return true;
                }
                catch (Exception) { return false; }
            }
            public bool ClearFiles(ManualLocalClosurePlan plan) => ManualLocalClosureFiles.Clear(Application.persistentDataPath, plan);
            public bool SignOut(AccountDeletionCheckpoint checkpoint) => AccountService.SignOutForManualLocalClosure(checkpoint);
            public bool ClearOwnerPreferences(ManualLocalClosurePlan plan)
            {
                try
                {
                    foreach (var pair in plan.SetPreferences) PlayerPrefs.SetString(pair.Key, pair.Value);
                    foreach (string key in plan.DeletePreferences) PlayerPrefs.DeleteKey(key);
                    PlayerPrefs.Save(); return true;
                }
                catch (Exception) { return false; }
            }
            public bool ResetMemory(AccountDeletionCheckpoint checkpoint)
            {
                Gameplay.LevelProgressStore.InvalidateAfterLocalClosure();
                return OfflineCampaignRewards.ForgetAfterLocalClosure(checkpoint.owner, checkpoint.environment) &&
                    CloudProgressSync.ResetAfterLocalClosure(checkpoint.owner) &&
                    PlayerWallet.ForgetAfterLocalClosure(checkpoint.owner, checkpoint.environment);
            }
        }
    }
}
