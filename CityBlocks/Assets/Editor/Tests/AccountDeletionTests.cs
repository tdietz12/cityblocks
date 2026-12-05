using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class AccountDeletionTests
    {
        private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }

        private sealed class Store : CloudServices.IAccountDeletionStorage
        {
            public CloudServices.AccountDeletionCheckpoint Saved;
            public bool FailSave;
            public List<CloudServices.AccountDeletionStage> Stages = new List<CloudServices.AccountDeletionStage>();
            public CloudServices.AccountDeletionCheckpoint Load() => Saved?.Copy();
            public bool Save(CloudServices.AccountDeletionCheckpoint checkpoint)
            {
                if (FailSave) return false;
                Saved = checkpoint.Copy(); Stages.Add(checkpoint.stage); return true;
            }
        }
        private sealed class Transport : CloudServices.IAccountDeletionTransport
        {
            public bool Available { get; set; } = true;
            public bool HasUnresolvedOperations { get; set; }
            public bool LoseCloudResponse;
            public bool WrongProof;
            public Action DuringCloud;
            public TaskCompletionSource<CloudServices.AccountDeletionProof> DeferredProvider;
            public List<string> Calls = new List<string>();
            private CloudServices.AccountDeletionProof Proof(CloudServices.AccountDeletionCheckpoint c, CloudServices.AccountDeletionStage stage) =>
                new CloudServices.AccountDeletionProof(WrongProof ? "another-player" : c.owner, c.environment, c.operationId, stage);
            public Task<CloudServices.AccountDeletionProof> VerifyProviderCleanupAsync(CloudServices.AccountDeletionCheckpoint c)
            { Calls.Add("provider"); return DeferredProvider?.Task ?? Task.FromResult(Proof(c, CloudServices.AccountDeletionStage.ProviderVerified)); }
            public Task<CloudServices.AccountDeletionProof> DeleteCloudDataAsync(CloudServices.AccountDeletionCheckpoint c)
            {
                Calls.Add("cloud"); DuringCloud?.Invoke();
                if (LoseCloudResponse) throw new Exception("fixture lost response");
                return Task.FromResult(Proof(c, CloudServices.AccountDeletionStage.CloudVerified));
            }
            public Task<CloudServices.AccountDeletionProof> DeleteAuthenticationAsync(CloudServices.AccountDeletionCheckpoint c)
            { Calls.Add("authentication"); return Task.FromResult(Proof(c, CloudServices.AccountDeletionStage.AuthenticationVerified)); }
            public Task<CloudServices.AccountDeletionProof> CleanupLocalAsync(CloudServices.AccountDeletionCheckpoint c)
            { Calls.Add("local"); return Task.FromResult(Proof(c, CloudServices.AccountDeletionStage.Complete)); }
            public Task<CloudServices.AccountDeletionProof> ReadStatusAsync(CloudServices.AccountDeletionCheckpoint c)
            {
                Calls.Add("status");
                var stage = c.stage == CloudServices.AccountDeletionStage.CloudPending ? CloudServices.AccountDeletionStage.CloudVerified :
                    c.stage == CloudServices.AccountDeletionStage.ProviderPending ? CloudServices.AccountDeletionStage.ProviderVerified :
                    c.stage == CloudServices.AccountDeletionStage.AuthenticationPending ? CloudServices.AccountDeletionStage.AuthenticationVerified : CloudServices.AccountDeletionStage.Complete;
                return Task.FromResult(Proof(c, stage));
            }
        }

        [MenuItem("Tools/City Blocks/Tests/Account Deletion Preparation Checks")]
        public static async void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("Run deletion fixtures in Edit Mode."); return; }
            SessionState.SetString("AccountDeletionTests.Result", "RUNNING"); checks = 0;
            try
            {
                Check(!CloudServices.AccountDeletionService.LiveEnabled, "Live deletion enabled prematurely.");
                Check(await CloudServices.AccountDeletionService.ConfirmAsync() == CloudServices.AccountDeletionService.UnavailableMessage, "Live confirm did not fail closed.");
                Check(await CloudServices.AccountDeletionService.CheckStatusAsync() == CloudServices.AccountDeletionService.UnavailableMessage, "Live status did not fail closed.");
                var store = new Store(); var transport = new Transport(); long revision = 1;
                Func<CloudServices.AccountDeletionCheckpoint, bool> current = c => c.owner == "A" && c.environment == "development" && c.sessionRevision == revision;
                var coordinator = new CloudServices.AccountDeletionCoordinator(store, transport, current);
                Check(await coordinator.ConfirmAsync("A", "development", 1), "Ordered fixture deletion failed.");
                Check(string.Join(",", transport.Calls) == "provider,cloud,authentication,local", "Deletion stage order unsafe.");
                Check(store.Stages.Contains(CloudServices.AccountDeletionStage.CloudPending) && store.Stages.Contains(CloudServices.AccountDeletionStage.AuthenticationPending) &&
                    store.Stages.Contains(CloudServices.AccountDeletionStage.LocalPending), "Pending stage not saved before mutation.");
                Check(store.Saved.stage == CloudServices.AccountDeletionStage.Complete, "Complete checkpoint missing.");
                int calls = transport.Calls.Count;
                Check(!await coordinator.ConfirmAsync("A", "development", 1) && transport.Calls.Count == calls, "Duplicate confirmation re-deleted data.");
                Check(await coordinator.CheckStatusAsync("A", "development", 1) && transport.Calls.Count == calls, "Completed status mutated data.");
                Check(!await coordinator.CheckStatusAsync("B", "development", 1), "Foreign owner accepted.");
                Check(!await coordinator.CheckStatusAsync("A", "production", 1), "Foreign environment accepted.");

                store = new Store { FailSave = true }; transport = new Transport();
                coordinator = new CloudServices.AccountDeletionCoordinator(store, transport, current);
                Check(!await coordinator.ConfirmAsync("A", "development", 1) && transport.Calls.Count == 0, "Disk-save failure submitted deletion.");
                store = new Store(); transport = new Transport { Available = false };
                coordinator = new CloudServices.AccountDeletionCoordinator(store, transport, current);
                Check(!await coordinator.ConfirmAsync("A", "development", 1) && store.Saved == null && transport.Calls.Count == 0, "Unavailable transport created intent.");
                transport.Available = true; transport.HasUnresolvedOperations = true;
                Check(!await coordinator.ConfirmAsync("A", "development", 1) && store.Saved == null, "Pending purchase/debit erased or bypassed.");

                store = new Store(); transport = new Transport { LoseCloudResponse = true };
                coordinator = new CloudServices.AccountDeletionCoordinator(store, transport, current);
                Check(!await coordinator.ConfirmAsync("A", "development", 1) && store.Saved.stage == CloudServices.AccountDeletionStage.CloudPending,
                    "Lost response did not preserve pending stage.");
                Check(!transport.Calls.Contains("authentication") && !transport.Calls.Contains("local"), "Unknown cloud cleanup advanced destructive stages.");
                var reloaded = new Store { Saved = store.Saved.Copy() };
                transport.LoseCloudResponse = false;
                coordinator = new CloudServices.AccountDeletionCoordinator(reloaded, transport, current);
                Check(await coordinator.CheckStatusAsync("A", "development", 1), "Explicit status recovery failed after reload.");
                Check(transport.Calls.Count(c => c == "cloud") == 1 && transport.Calls.Count(c => c == "status") == 1, "Recovery blindly re-deleted cloud data.");

                store = new Store(); transport = new Transport { WrongProof = true };
                coordinator = new CloudServices.AccountDeletionCoordinator(store, transport, current);
                Check(!await coordinator.ConfirmAsync("A", "development", 1) && transport.Calls.SequenceEqual(new[] { "provider" }), "Foreign proof accepted.");
                store = new Store(); transport = new Transport { DuringCloud = () => revision += 2 };
                coordinator = new CloudServices.AccountDeletionCoordinator(store, transport, current);
                Check(!await coordinator.ConfirmAsync("A", "development", 1) && !transport.Calls.Contains("authentication"), "A-to-B-to-A accepted stale response.");
                revision = 1;

                store = new Store(); transport = new Transport { DeferredProvider = new TaskCompletionSource<CloudServices.AccountDeletionProof>() };
                coordinator = new CloudServices.AccountDeletionCoordinator(store, transport, current);
                Task<bool> first = coordinator.ConfirmAsync("A", "development", 1);
                Check(coordinator.Busy && !await coordinator.ConfirmAsync("A", "development", 1), "Double-click was not blocked.");
                transport.DeferredProvider.SetResult(new CloudServices.AccountDeletionProof("A", "development", store.Saved.operationId, CloudServices.AccountDeletionStage.ProviderVerified));
                Check(await first && transport.Calls.Count(c => c == "provider") == 1, "Deferred double-click duplicated deletion.");

                var checkpoint = store.Saved.Copy(); checkpoint.stage = CloudServices.AccountDeletionStage.AuthenticationVerified;
                var proof = new CloudServices.AccountDeletionProof("A", "development", checkpoint.operationId, CloudServices.AccountDeletionStage.AuthenticationVerified);
                var values = new Dictionary<string, string>
                {
                    { "cityblocks_progress_journal_development", "{\"schemaVersion\":1,\"activeOwner\":\"A\",\"owners\":[{\"playerId\":\"A\",\"progress\":{}},{\"playerId\":\"B\",\"progress\":{}}]}" },
                    { "cityblocks_wallet_cache", "{\"playerId\":\"A\",\"coins\":610}" },
                    { "cityblocks_level_reward_queue", "{\"entries\":[{\"playerId\":\"A\",\"level\":1},{\"playerId\":\"B\",\"level\":2}]}" },
                    { "cityblocks_powerups_migrated_A", "1" }, { "cityblocks_powerups_migrated_B", "1" },
                    { "cityblocks_analytics_consent_v1", "0" }, { "cityblocks_no_ads_owned", "1" },
                    { "cityblocks_iap_recovery_v1", "purchase records retained" },
                    { "cityblocks_progress_journal_production", "unrelated environment" }
                };
                var cleanup = CloudServices.AccountDeletionCleanup.Build(checkpoint, proof, values, false, false);
                Check(cleanup.Ready && cleanup.RemoveKeys.Contains("cityblocks_wallet_cache") && cleanup.RemoveKeys.Contains("cityblocks_powerups_migrated_A"), "Deleted owner cache not scoped.");
                Check(cleanup.ResetInMemoryProgress && cleanup.ResetFiles.Count == 3, "Active deleted progress not isolated for reset.");
                var journal = Newtonsoft.Json.Linq.JObject.Parse(cleanup.ReplaceValues["cityblocks_progress_journal_development"]);
                Check(((Newtonsoft.Json.Linq.JArray)journal["owners"]).Count == 1 && (string)journal["owners"][0]["playerId"] == "B", "Other-owner journal removed.");
                Check(!cleanup.RemoveKeys.Contains("cityblocks_powerups_migrated_B") && !cleanup.RemoveKeys.Contains("cityblocks_analytics_consent_v1") &&
                    !cleanup.RemoveKeys.Contains("cityblocks_no_ads_owned") && !cleanup.ReplaceValues.ContainsKey("cityblocks_progress_journal_production"), "Unrelated data swept.");
                Check(!cleanup.RemoveKeys.Contains("cityblocks_iap_recovery_v1"), "Purchase records swept.");
                Check(values["cityblocks_wallet_cache"].Contains("610") && values["cityblocks_progress_journal_development"].Contains("A"), "Pure cleanup mutated input.");
                Check(!CloudServices.AccountDeletionCleanup.Build(checkpoint, null, values, false, false).Ready, "Cleanup without proof accepted.");
                Check(!CloudServices.AccountDeletionCleanup.Build(checkpoint, proof, values, true, false).Ready, "Uncertain spend erased.");
                Check(!CloudServices.AccountDeletionCleanup.Build(checkpoint, proof, values, false, true).Ready, "Unowned legacy purchase data erased.");

                Check(!CloudServices.AccountDeletionService.JournalBlocksMutation(""), "Empty journal blocked normal gameplay.");
                Check(CloudServices.AccountDeletionService.JournalBlocksMutation("broken json"), "Corrupt deletion journal failed open.");
                Check(CloudServices.AccountDeletionService.JournalBlocksMutation(JsonUtility.ToJson(checkpoint)), "Pending checkpoint failed open.");
                var read = typeof(CloudServices.AccountDeletionService).GetField("readJournal", Flags);
                var original = read.GetValue(null);
                try
                {
                    read.SetValue(null, new Func<string>(() => JsonUtility.ToJson(checkpoint)));
                    Check(!CloudServices.AccountDeletionService.CanMutate && CloudServices.AccountDeletionService.HasPendingDeletion, "Facade did not expose pending state.");
                    Check(!await CloudServices.CloudBootstrap.EnsureSignedInAsync(), "Bootstrap bypassed deletion guard.");
                    Check(!Gameplay.PowerUpStore.CanUse && !Gameplay.PowerUpStore.CanAccessStore, "Spending/store bypassed deletion guard.");
                    Check(!await CloudServices.AccountService.SwitchToAppleAccountAsync(), "Account switch bypassed deletion guard.");
                    Check(await CloudServices.AccountService.LinkAppleAsync() == CloudServices.AccountService.LinkResult.Failed, "Apple link bypassed deletion guard.");
                }
                finally { read.SetValue(null, original); }
                SessionState.SetString("AccountDeletionTests.Result", "PASS " + checks + " fixture checks; no network calls, account deletion, credentials clearing or real data cleanup.");
                Debug.Log("[Account Deletion] " + SessionState.GetString("AccountDeletionTests.Result", ""));
            }
            catch (Exception exception)
            {
                SessionState.SetString("AccountDeletionTests.Result", "FAIL " + exception.GetBaseException().Message);
                Debug.LogError("[Account Deletion] " + exception.GetBaseException().Message);
            }
        }
    }
}
