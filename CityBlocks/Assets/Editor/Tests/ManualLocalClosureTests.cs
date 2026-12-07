using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using CloudServices;

namespace CityBlocks.EditorTests
{
    internal static class ManualLocalClosureTests
    {
        private static int checks;
        private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks++; }
        private static AccountDeletionCheckpoint Receipt()
        {
            var now = DateTimeOffset.UtcNow;
            return new AccountDeletionCheckpoint
            {
                owner = "A", environment = "development", operationId = "11111111111111111111111111111111", sessionRevision = 1,
                stage = AccountDeletionStage.ManualRequestReceived, requestAcceptedAtUtc = now.ToString("o"),
                requestDueAtUtc = now.AddDays(3).ToString("o")
            };
        }
        private sealed class Store : IAccountDeletionStorage
        {
            public AccountDeletionCheckpoint Saved;
            public int Writes;
            public int FailOn;
            public AccountDeletionCheckpoint Load() => Saved?.Copy();
            public bool Save(AccountDeletionCheckpoint checkpoint)
            { Writes++; if (Writes == FailOn) return false; Saved = checkpoint.Copy(); return true; }
        }
        private sealed class Fixture : IManualLocalClosureActions, IDisposable
        {
            public readonly string Root = Path.Combine(Path.GetTempPath(), "CityBlocks_LocalClosure_" + Guid.NewGuid().ToString("N"));
            public readonly Dictionary<string, string> Preferences = new Dictionary<string, string>();
            public readonly List<string> Calls = new List<string>();
            public readonly Store Store;
            public string CurrentOwner = "A";
            public string FailAt;
            public bool MemoryReset;
            public Fixture()
            {
                var receipt = Receipt(); receipt.requestDueAtUtc = DateTimeOffset.Parse(receipt.requestAcceptedAtUtc).AddDays(3).ToString("o");
                Store = new Store { Saved = receipt };
                Directory.CreateDirectory(Root);
                File.WriteAllText(Path.Combine(Root, "level-progress.json"), "{\"highestUnlockedLevel\":8,\"completedLevels\":[1,2],\"processedPurchaseIds\":[\"tx-one\"],\"adsRemoved\":true,\"powerUps\":{\"deleteUses\":3},\"activeRun\":{\"attemptId\":\"attempt-one\",\"pendingContinueIndex\":1,\"pendingContinueOwner\":\"A\",\"pendingContinueEnvironment\":\"development\",\"board\":[{\"x\":1,\"y\":2}]}}");
                File.WriteAllText(Path.Combine(Root, "level-progress.json.tmp"), "{\"processedPurchaseIds\":[\"tx-two\"],\"powerUps\":{\"deleteUses\":4}}");
                File.WriteAllText(Path.Combine(Root, "SaveGameData"), "{\"score\":500,\"hasActiveRun\":true,\"boardState\":[{\"x\":1,\"y\":2}]}");
                File.WriteAllText(Path.Combine(Root, "ProgressionData"), "{\"recordScore\":900,\"recordLevel\":9,\"xp\":100,\"softCurrency\":10,\"hardCurrency\":3}");
                File.WriteAllText(Path.Combine(Root, "unrelated-save.json"), "keep");
                Directory.CreateDirectory(Path.Combine(Root, "other-environment"));
                File.WriteAllText(Path.Combine(Root, "other-environment/level-progress.json"), "keep-other-environment");
                Preferences["cityblocks_progress_owner_development"] = "A";
                Preferences["cityblocks_progress_journal_development"] = "{\"schemaVersion\":1,\"activeOwner\":\"A\",\"owners\":[{\"playerId\":\"A\",\"progress\":{\"highestUnlockedLevel\":8},\"pending\":true},{\"playerId\":\"B\",\"progress\":{\"highestUnlockedLevel\":12},\"pending\":true}]}";
                Preferences["cityblocks_progress_journal_production"] = "production-owner-data";
                Preferences["cityblocks_wallet_cache"] = "{\"playerId\":\"A\",\"coins\":10}"; // Unscoped legacy cache must not be guessed/erased.
                Preferences["cityblocks_no_ads_cloud_v1_development"] = "{\"playerId\":\"A\",\"environment\":\"development\",\"adsRemoved\":true}";
                Preferences["cityblocks_no_ads_cloud_v1_production"] = "production-cache";
                Preferences["cityblocks_apple_recovery_v2"] = "preserve-native-history";
                Preferences["cityblocks_powerup_pending_A"] = "preserve-use";
                Preferences["cityblocks_level_reward_queue"] = "preserve-reward-evidence";
                Preferences["cityblocks_analytics_consent"] = "preserve-consent";
                Preferences["cityblocks_no_ads_owned"] = "1";
            }
            public bool ContextMatches(AccountDeletionCheckpoint checkpoint) => CurrentOwner == checkpoint.owner ||
                CurrentOwner == null && checkpoint.stage == AccountDeletionStage.ManualLocalClosing && checkpoint.localDeviceOwned;
            public ManualLocalClosurePlan BuildPlan(AccountDeletionCheckpoint checkpoint) =>
                ManualLocalClosurePlanning.Build(checkpoint, Preferences, ManualLocalClosureFiles.Inventory(Root));
            public void HoldSync(AccountDeletionCheckpoint checkpoint)
            {
                Calls.Add("hold");
                Check(Store.Saved.stage == AccountDeletionStage.ManualLocalClosing && Store.Saved.localDeviceOwned,
                    "Local reset did not persist owned intent before actions.");
            }
            public bool PreserveEvidence(ManualLocalClosurePlan plan)
            { Calls.Add("evidence"); if (FailAt == "evidence") return false; Preferences[plan.EvidenceKey] = plan.SetPreferences[plan.EvidenceKey]; return true; }
            public bool ClearFiles(ManualLocalClosurePlan plan)
            { Calls.Add("files"); return FailAt != "files" && ManualLocalClosureFiles.Clear(Root, plan); }
            public bool SignOut(AccountDeletionCheckpoint checkpoint)
            { Calls.Add("signout"); if (FailAt == "signout") return false; CurrentOwner = null; return true; }
            public bool ClearOwnerPreferences(ManualLocalClosurePlan plan)
            {
                Calls.Add("prefs"); if (FailAt == "prefs") return false;
                foreach (var pair in plan.SetPreferences) Preferences[pair.Key] = pair.Value;
                foreach (string key in plan.DeletePreferences) Preferences.Remove(key);
                return true;
            }
            public bool ResetMemory(AccountDeletionCheckpoint checkpoint)
            { Calls.Add("memory"); if (FailAt == "memory") return false; MemoryReset = true; return true; }
            public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
        }
        [MenuItem("Tools/City Blocks/Tests/Manual Local Closure Checks")]
        public static async void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("Run closure checks in Edit Mode."); return; }
            checks = 0; SessionState.SetString("ManualLocalClosureTests.Result", "RUNNING");
            try
            {
                Check(!AccountDeletionService.LiveEnabled, "Live gate was enabled.");
                Check(await AccountDeletionService.StartFreshAsync() == AccountDeletionService.UnavailableMessage, "Disabled fresh start reached real authentication.");
                Check(AccountDeletionService.ConfirmationMessage.Contains("After receipt") && AccountDeletionService.ConfirmationMessage.Contains("signed out"), "Local timing not disclosed.");
                var uncertain = Receipt(); uncertain.stage = AccountDeletionStage.ManualRequestSubmitting;
                Check(AccountDeletionService.CanRestoreOriginalRequestSession(uncertain, "development", "A", true), "Existing original session was not eligible for explicit request recovery.");
                Check(!AccountDeletionService.CanRestoreOriginalRequestSession(uncertain, "development", "A", false) &&
                    !AccountDeletionService.CanRestoreOriginalRequestSession(uncertain, "development", "B", true) &&
                    !AccountDeletionService.CanRestoreOriginalRequestSession(uncertain, "production", "A", true), "Missing/foreign cached session permitted recovery.");
                Check(!AccountDeletionService.CanRestoreOriginalRequestSession(Receipt(), "development", "A", true), "Acknowledged device clearing unnecessarily restored an old login.");
                using (var f = new Fixture())
                {
                    var coordinator = new ManualLocalClosureCoordinator(f.Store, f);
                    string due = f.Store.Saved.requestDueAtUtc;
                    Check(coordinator.Close(), "Owned fixture did not close.");
                    Check(string.Join(",", f.Calls) == "hold,evidence,files,signout,prefs,memory", "Unsafe local action order.");
                    Check(f.CurrentOwner == null && f.MemoryReset && f.Store.Saved.stage == AccountDeletionStage.ManualLocallyClosed && f.Store.Saved.IsValid, "Local closure proof missing.");
                    Check(f.Store.Saved.requestDueAtUtc == due, "Local reset extended the backend deadline.");
                    Check(!File.Exists(Path.Combine(f.Root, "level-progress.json")) && !File.Exists(Path.Combine(f.Root, "SaveGameData")) && !File.Exists(Path.Combine(f.Root, "ProgressionData")), "Owned progress files remain active.");
                    Check(File.ReadAllText(Path.Combine(f.Root, "unrelated-save.json")) == "keep" && File.ReadAllText(Path.Combine(f.Root, "other-environment/level-progress.json")) == "keep-other-environment", "Foreign files were erased.");
                    var journal = JObject.Parse(f.Preferences["cityblocks_progress_journal_development"]);
                    var owners = (JArray)journal["owners"];
                    Check(owners.Count == 1 && (string)owners[0]["playerId"] == "B" && (int)owners[0]["progress"]["highestUnlockedLevel"] == 12, "Another progress owner was changed.");
                    Check(f.Preferences["cityblocks_progress_journal_production"] == "production-owner-data" && f.Preferences["cityblocks_no_ads_cloud_v1_production"] == "production-cache", "Another environment was changed.");
                    Check(f.Preferences["cityblocks_wallet_cache"].Contains("coins") && f.Preferences["cityblocks_apple_recovery_v2"] == "preserve-native-history" && f.Preferences["cityblocks_powerup_pending_A"] == "preserve-use", "Unscoped/pending purchase evidence was swept.");
                    Check(f.Preferences["cityblocks_level_reward_queue"] == "preserve-reward-evidence" && f.Preferences["cityblocks_analytics_consent"] == "preserve-consent" && f.Preferences["cityblocks_no_ads_owned"] == "1", "Consent or legacy evidence was erased.");
                    string evidenceKey = "cityblocks_closed_local_evidence_v1_development_A";
                    var evidence = JObject.Parse(f.Preferences[evidenceKey]);
                    Check(((JArray)evidence["processedPurchaseIds"]).Count == 2 && ((JArray)evidence["pendingContinues"]).Count == 1 && (int)evidence["legacyPowerUps"]["deleteUses"] == 4, "Purchase/continue evidence was lost.");
                    Check(!f.Preferences[evidenceKey].Contains("board") && !f.Preferences[evidenceKey].Contains("recordScore") && !f.Preferences[evidenceKey].Contains("highestUnlockedLevel"), "Full game progress was retained as evidence.");
                    int calls = f.Calls.Count; Check(coordinator.Close() && f.Calls.Count == calls, "Completed local closure ran again.");
                    var archived = f.Store.Saved.Copy(); archived.stage = AccountDeletionStage.ManualReceiptArchived;
                    var history = new ManualLocalReceiptHistory { environment = "development" };
                    Check(history.Add(archived) && history.Add(archived) && history.receipts.Count == 1, "Receipt archive duplicated a case.");
                    string json = JsonUtility.ToJson(history);
                    Check(ManualLocalReceiptHistory.BlocksOwner(json, "A", "development") && !ManualLocalReceiptHistory.BlocksOwner(json, "fresh-guest", "development"), "Closed owner history blocked the wrong account.");
                    Check(ManualLocalReceiptHistory.BlocksOwner("{bad", null, "development"), "Corrupt history allowed automatic sign-in.");
                    Check(!AccountDeletionService.JournalBlocksMutation(JsonUtility.ToJson(archived)) && AccountDeletionService.JournalBlocksMutation(JsonUtility.ToJson(f.Store.Saved)), "Fresh-start consent/local hold stages are confused.");
                }
                foreach (string failure in new[] { "evidence", "files", "signout", "prefs", "memory" })
                {
                    using (var f = new Fixture())
                    {
                        f.FailAt = failure; var coordinator = new ManualLocalClosureCoordinator(f.Store, f);
                        Check(!coordinator.Close() && f.Store.Saved.stage == AccountDeletionStage.ManualLocalClosing && f.Store.Saved.IsValid, "Failure lost reset intent: " + failure);
                        string operation = f.Store.Saved.operationId; f.FailAt = null;
                        Check(coordinator.Close() && f.Store.Saved.operationId == operation, "Same-case recovery failed: " + failure);
                        Check(((JArray)JObject.Parse(f.Preferences["cityblocks_closed_local_evidence_v1_development_A"])["processedPurchaseIds"]).Count == 2, "Recovery erased/duplicated evidence: " + failure);
                    }
                }
                using (var f = new Fixture())
                {
                    f.Store.FailOn = 1; var coordinator = new ManualLocalClosureCoordinator(f.Store, f);
                    Check(!coordinator.Close() && f.Calls.Count == 0 && File.Exists(Path.Combine(f.Root, "SaveGameData")), "Failed intent save changed local data.");
                }
                using (var f = new Fixture())
                {
                    f.Store.FailOn = 2; var coordinator = new ManualLocalClosureCoordinator(f.Store, f);
                    Check(!coordinator.Close() && f.Store.Saved.stage == AccountDeletionStage.ManualLocalClosing && f.CurrentOwner == null, "Completion-save failure claimed success.");
                    f.Store.FailOn = 0; Check(coordinator.Close(), "Signed-out recovery after completion-save failure failed.");
                }
                using (var f = new Fixture())
                {
                    f.CurrentOwner = "B"; Check(!new ManualLocalClosureCoordinator(f.Store, f).Close() && f.Calls.Count == 0, "Another signed-in owner was cleared.");
                    f.CurrentOwner = "A";
                    f.Preferences["cityblocks_progress_journal_development"] = f.Preferences["cityblocks_progress_journal_development"].Replace("\"activeOwner\":\"A\"", "\"activeOwner\":\"B\"");
                    Check(!f.BuildPlan(f.Store.Saved).Ready, "Foreign active file ownership was accepted.");
                }
                using (var f = new Fixture())
                {
                    f.Preferences.Remove("cityblocks_progress_journal_development"); f.Preferences.Remove("cityblocks_progress_owner_development");
                    Check(!f.BuildPlan(f.Store.Saved).Ready, "Unattributed progress was erased.");
                }
                using (var f = new Fixture())
                {
                    f.Store.Saved.stage = AccountDeletionStage.ManualRequestSubmitting;
                    Check(!new ManualLocalClosureCoordinator(f.Store, f).Close() && f.Calls.Count == 0, "Unacknowledged request cleared the device.");
                }
                using (var f = new Fixture())
                {
                    var plan = f.BuildPlan(f.Store.Saved);
                    File.WriteAllText(Path.Combine(f.Root, "ProgressionData.tmp"), "{\"recordScore\":999}");
                    Check(!ManualLocalClosureFiles.Clear(f.Root, plan) && File.Exists(Path.Combine(f.Root, "SaveGameData")), "Changed/new files were not preflighted before erasure.");
                }
                using (var f = new Fixture())
                {
                    File.WriteAllText(Path.Combine(f.Root, "level-progress.json"), "{\"activeRun\":{\"attemptId\":\"foreign\",\"pendingContinueIndex\":1,\"pendingContinueOwner\":\"B\",\"pendingContinueEnvironment\":\"development\"}}");
                    Check(!f.BuildPlan(f.Store.Saved).Ready, "Foreign pending debit identity was erased.");
                }
                foreach (string malformed in new[] { "{\"processedPurchaseIds\":\"invalid\"}", "{\"powerUps\":\"invalid\"}", "{\"activeRun\":[]}" })
                {
                    using (var f = new Fixture())
                    {
                        File.WriteAllText(Path.Combine(f.Root, "level-progress.json"), malformed);
                        Check(!f.BuildPlan(f.Store.Saved).Ready && File.Exists(Path.Combine(f.Root, "SaveGameData")), "Malformed recovery fields were ignored.");
                    }
                }
                using (var f = new Fixture())
                {
                    f.Preferences["cityblocks_progress_journal_development"] = "{\"schemaVersion\":1,\"activeOwner\":\"A\",\"owners\":[]}";
                    Check(!f.BuildPlan(f.Store.Saved).Ready, "Missing active-owner entry was accepted.");
                }
                CheckUiAndSyncHold();
                SessionState.SetString("ManualLocalClosureTests.Result", "PASS " + checks + " new local-closure/client/UI checks; temporary files only, no real accounts, credentials or PlayerPrefs changed.");
                Debug.Log("[Manual Local Closure] " + SessionState.GetString("ManualLocalClosureTests.Result", ""));
            }
            catch (Exception exception)
            {
                SessionState.SetString("ManualLocalClosureTests.Result", "FAIL " + exception.GetBaseException().Message);
                Debug.LogError("[Manual Local Closure] " + exception.GetBaseException().Message);
            }
        }
        private static void CheckUiAndSyncHold()
        {
            var original = EditorSceneManager.GetActiveScene(); var fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixture);
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var reader = typeof(AccountDeletionService).GetField("readJournal", BindingFlags.Static | BindingFlags.NonPublic);
            object originalReader = reader.GetValue(null);
            try
            {
                var syncObject = new GameObject("LocalClosureSyncFixture"); syncObject.SetActive(false);
                var sync = syncObject.AddComponent<CloudProgressSync>();
                var syncType = sync.GetType(); var journal = new ProgressOwnerJournal { activeOwner = "A" };
                journal.Record("A", new CloudProgressData { highestUnlockedLevel = 8 }, true);
                syncType.GetField("journal", flags).SetValue(sync, journal); syncType.GetField("owner", flags).SetValue(sync, "A");
                syncType.GetField("localClosureOwner", flags).SetValue(sync, "A");
                long generation = (long)syncType.GetField("generation", flags).GetValue(sync);
                string before = JsonUtility.ToJson(journal);
                syncType.GetMethod("OnSessionChanged", flags).Invoke(sync, new object[] { null });
                Check((long)syncType.GetField("generation", flags).GetValue(sync) == generation + 1 && JsonUtility.ToJson(journal) == before,
                    "Sign-out did not invalidate in-flight sync or rewrote the closing owner.");

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/AccountSettingsPanel.prefab");
                var root = UnityEngine.Object.Instantiate(prefab); foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true)) behaviour.enabled = false;
                var ui = root.GetComponent<global::UI.AccountSettingsPanel>(); var so = new SerializedObject(ui);
                var message = (TMPro.TMP_Text)so.FindProperty("deleteMessage").objectReferenceValue;
                var confirm = (UnityEngine.UI.Button)so.FindProperty("deleteConfirmButton").objectReferenceValue;
                var dialog = (GameObject)so.FindProperty("deleteDialog").objectReferenceValue;
                var uiType = ui.GetType(); uiType.GetField("open", flags).SetValue(ui, true);
                uiType.GetField("deleteConfirmLabel", flags).SetValue(ui, confirm.GetComponentInChildren<TMPro.TMP_Text>(true));
                foreach (string view in new[] { "new", "unknown", "closed" })
                {
                    var c = Receipt(); c.environment = CloudBootstrap.EnvironmentName;
                    c.requestDueAtUtc = DateTimeOffset.Parse(c.requestAcceptedAtUtc).AddDays(3).ToString("o");
                    c.localDeviceOwned = true; c.localClosedAtUtc = DateTimeOffset.UtcNow.ToString("o");
                    c.stage = view == "closed" ? AccountDeletionStage.ManualLocallyClosed : AccountDeletionStage.ManualRequestSubmitting;
                    reader.SetValue(null, view == "new" ? (Func<string>)(() => "") : (Func<string>)(() => JsonUtility.ToJson(c)));
                    uiType.GetMethod("OnDeleteAccountClicked", flags).Invoke(ui, null);
                    var animator = dialog.GetComponent<global::UI.UIPanelAnimator>(); animator.Advance(animator.EntranceDuration + .1f);
                    Canvas.ForceUpdateCanvases(); message.ForceMeshUpdate(true);
                    Check(message.GetPreferredValues(message.text, message.rectTransform.rect.width, float.PositiveInfinity).y <= message.rectTransform.rect.height + 2, "Request/closed-account copy clips in the existing dialog.");
                    string action = view == "closed" ? "Start fresh" : view == "unknown" ? "Retry request" : "Request deletion";
                    Check(confirm.GetComponentInChildren<TMPro.TMP_Text>(true).text == action, "Wrong explicit request/retry/fresh-start action.");
                    Check(!message.text.Contains("Account deleted"), "Local closure was described as backend deletion.");
                    uiType.GetMethod("OnConfirmDelete", flags).Invoke(ui, null);
                    var feedback = (TMPro.TMP_Text)so.FindProperty("feedbackLabel").objectReferenceValue;
                    Check(feedback.text == AccountDeletionService.UnavailableMessage, "Disabled UI reached real cleanup/authentication.");
                }
            }
            finally { reader.SetValue(null, originalReader); EditorSceneManager.SetActiveScene(original); EditorSceneManager.CloseScene(fixture, true); }
        }
    }
}
