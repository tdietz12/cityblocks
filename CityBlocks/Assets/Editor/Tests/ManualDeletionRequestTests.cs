using System;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class ManualDeletionRequestTests
    {
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
        private sealed class Store : CloudServices.IAccountDeletionStorage
        {
            public CloudServices.AccountDeletionCheckpoint Saved;
            public bool FailSave;
            public int Writes;
            public CloudServices.AccountDeletionCheckpoint Load() => Saved?.Copy();
            public bool Save(CloudServices.AccountDeletionCheckpoint checkpoint)
            { Writes++; if (FailSave) return false; Saved = checkpoint.Copy(); return true; }
        }
        private sealed class Transport : CloudServices.IManualAccountDeletionTransport
        {
            public bool Available { get; set; } = true;
            public Store Store;
            public int Submits, Reads;
            public bool LoseSubmit, WrongOwner, WrongScope, WrongDeadline, Missing;
            public string CanonicalOperation;
            public Action DuringSubmit;
            public TaskCompletionSource<CloudServices.ManualDeletionRequestResponse> Deferred;
            public CloudServices.ManualDeletionRequestResponse Response(CloudServices.AccountDeletionCheckpoint checkpoint)
            {
                var now = DateTimeOffset.UtcNow;
                return new CloudServices.ManualDeletionRequestResponse { Status = Missing ? "not_found" : "received",
                    Request = Missing ? null : new CloudServices.ManualDeletionRequestReceipt
                    {
                        ProjectId = WrongScope ? "other-project" : "project", EnvironmentId = "env-id",
                        PlayerId = WrongOwner ? "other-owner" : checkpoint.owner,
                        OperationId = CanonicalOperation ?? checkpoint.operationId,
                        RequestedAtUtc = now.ToString("o"), DueAtUtc = now.AddDays(WrongDeadline ? 4 : 3).ToString("o")
                    } };
            }
            public Task<CloudServices.ManualDeletionRequestResponse> SubmitAsync(CloudServices.AccountDeletionCheckpoint checkpoint, string analyticsUserId)
            {
                Submits++;
                Check(Store.Saved != null && Store.Saved.stage == CloudServices.AccountDeletionStage.ManualRequestSubmitting,
                    "Request was submitted before durable intent.");
                DuringSubmit?.Invoke();
                if (LoseSubmit) throw new Exception("fixture reply lost");
                return Deferred?.Task ?? Task.FromResult(Response(checkpoint));
            }
            public Task<CloudServices.ManualDeletionRequestResponse> ReadStatusAsync(CloudServices.AccountDeletionCheckpoint checkpoint)
            { Reads++; return Task.FromResult(Response(checkpoint)); }
        }
        private static CloudServices.ManualAccountDeletionCoordinator Coordinator(Store store, Transport transport,
            Func<CloudServices.AccountDeletionCheckpoint, bool> current = null) => new CloudServices.ManualAccountDeletionCoordinator(
                store, transport, "project", "env-id", current ?? (c => c.owner == "owner" && c.environment == "development" && c.sessionRevision == 1));

        [MenuItem("Tools/City Blocks/Tests/Manual Deletion Request Checks")]
        public static async void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("Run manual-request fixtures in Edit Mode."); return; }
            SessionState.SetString("ManualDeletionRequestTests.Result", "RUNNING"); checks = 0;
            try
            {
                Check(!CloudServices.AccountDeletionService.LiveEnabled, "Live submission opened prematurely.");
                Check(await CloudServices.AccountDeletionService.ConfirmAsync() == CloudServices.AccountDeletionService.UnavailableMessage,
                    "Disabled facade submitted a request.");
                Check(CloudServices.AccountDeletionService.ConfirmationMessage.Contains("3 days") &&
                    CloudServices.AccountDeletionService.ConfirmationMessage.Contains("manual") &&
                    CloudServices.AccountDeletionService.ConfirmationMessage.Contains("signed out") &&
                    !CloudServices.AccountDeletionService.ConfirmationMessage.Contains("pending"), "Manual three-day wording missing.");
                var store = new Store(); var transport = new Transport { Store = store }; var coordinator = Coordinator(store, transport);
                Check(await coordinator.ConfirmAsync("owner", "development", 1), "Fixture request not acknowledged.");
                Check(store.Saved.stage == CloudServices.AccountDeletionStage.ManualRequestReceived &&
                    DateTimeOffset.Parse(store.Saved.requestDueAtUtc) == DateTimeOffset.Parse(store.Saved.requestAcceptedAtUtc).AddDays(3),
                    "Three-day receipt not saved.");
                Check(coordinator.Feedback.StartsWith("Deletion requested.", StringComparison.Ordinal) &&
                    !coordinator.Feedback.Contains("Account deleted"), "Receipt falsely claimed deletion.");
                Check(CloudServices.AccountDeletionService.JournalBlocksMutation(JsonUtility.ToJson(store.Saved)), "Request did not hold local new writes.");
                int submits = transport.Submits;
                Check(await coordinator.ConfirmAsync("owner", "development", 1) && transport.Submits == submits, "Received request submitted twice.");
                Check(await coordinator.CheckStatusAsync("owner", "development", 1) && transport.Submits == submits && transport.Reads == 1,
                    "Status check resubmitted a request.");
                Check(!await coordinator.CheckStatusAsync("other", "development", 1), "Another owner read a request.");
                Check(!await coordinator.CheckStatusAsync("owner", "production", 1), "Another environment read a request.");

                store = new Store { FailSave = true }; transport = new Transport { Store = store }; coordinator = Coordinator(store, transport);
                Check(!await coordinator.ConfirmAsync("owner", "development", 1) && transport.Submits == 0, "Save failure still submitted a request.");
                store = new Store(); transport = new Transport { Store = store, Available = false }; coordinator = Coordinator(store, transport);
                Check(!await coordinator.ConfirmAsync("owner", "development", 1) && store.Writes == 0, "Unavailable transport changed intent.");

                store = new Store(); transport = new Transport { Store = store, LoseSubmit = true }; coordinator = Coordinator(store, transport);
                Check(!await coordinator.ConfirmAsync("owner", "development", 1), "Lost response claimed receipt.");
                string operation = store.Saved.operationId;
                Check(store.Saved.stage == CloudServices.AccountDeletionStage.ManualRequestSubmitting, "Uncertain request was forgotten.");
                transport.LoseSubmit = false;
                Check(await coordinator.ConfirmAsync("owner", "development", 1) && store.Saved.operationId == operation && transport.Submits == 2,
                    "Explicit safe queue retry chose a new operation.");
                var reloaded = new Store { Saved = store.Saved.Copy() }; transport.Store = reloaded;
                coordinator = Coordinator(reloaded, transport);
                Check(await coordinator.CheckStatusAsync("owner", "development", 1), "Receipt did not survive reload.");
                transport.Missing = true; int writes = reloaded.Writes;
                Check(!await coordinator.CheckStatusAsync("owner", "development", 1) && reloaded.Writes == writes &&
                    reloaded.Saved.stage == CloudServices.AccountDeletionStage.ManualRequestReceived, "Missing queue row implied deletion or cleared receipt.");

                foreach (string failure in new[] { "owner", "scope", "deadline" })
                {
                    store = new Store(); transport = new Transport { Store = store, WrongOwner = failure == "owner",
                        WrongScope = failure == "scope", WrongDeadline = failure == "deadline" }; coordinator = Coordinator(store, transport);
                    Check(!await coordinator.ConfirmAsync("owner", "development", 1) && store.Saved.stage == CloudServices.AccountDeletionStage.ManualRequestSubmitting,
                        "Mismatched " + failure + " receipt accepted.");
                }
                store = new Store(); transport = new Transport { Store = store, CanonicalOperation = "22222222222222222222222222222222" };
                coordinator = Coordinator(store, transport);
                Check(await coordinator.ConfirmAsync("owner", "development", 1) && store.Saved.operationId == transport.CanonicalOperation,
                    "Authenticated existing same-owner case not adopted.");
                transport.CanonicalOperation = "33333333333333333333333333333333";
                Check(!await coordinator.CheckStatusAsync("owner", "development", 1), "Status accepted a different operation.");

                bool currentSession = true;
                store = new Store(); transport = new Transport { Store = store, DuringSubmit = () => currentSession = false };
                coordinator = Coordinator(store, transport, c => currentSession);
                Check(!await coordinator.ConfirmAsync("owner", "development", 1) && store.Saved.stage == CloudServices.AccountDeletionStage.ManualRequestSubmitting,
                    "Stale callback advanced receipt.");
                store = new Store(); transport = new Transport { Store = store,
                    Deferred = new TaskCompletionSource<CloudServices.ManualDeletionRequestResponse>() }; coordinator = Coordinator(store, transport);
                var first = coordinator.ConfirmAsync("owner", "development", 1);
                Check(!await coordinator.ConfirmAsync("owner", "development", 1) && transport.Submits == 1, "Busy request created a duplicate.");
                transport.Deferred.SetResult(transport.Response(store.Saved)); Check(await first, "Deferred request not accepted.");

                CheckDialogLayout();
                SessionState.SetString("ManualDeletionRequestTests.Result", "PASS " + checks + " client/UI checks; no real service, account or PlayerPrefs mutation.");
                Debug.Log("[Manual Deletion Request] " + SessionState.GetString("ManualDeletionRequestTests.Result", ""));
            }
            catch (Exception exception)
            {
                SessionState.SetString("ManualDeletionRequestTests.Result", "FAIL " + exception.GetBaseException().Message);
                Debug.LogError("[Manual Deletion Request] " + exception.GetBaseException().Message);
            }
        }
        private static void CheckDialogLayout()
        {
            var original = EditorSceneManager.GetActiveScene();
            var fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixture);
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/AccountSettingsPanel.prefab");
                var root = UnityEngine.Object.Instantiate(prefab);
                foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true)) behaviour.enabled = false;
                var ui = root.GetComponent<global::UI.AccountSettingsPanel>(); var so = new SerializedObject(ui);
                var dialog = (GameObject)so.FindProperty("deleteDialog").objectReferenceValue;
                var message = (TMPro.TMP_Text)so.FindProperty("deleteMessage").objectReferenceValue;
                var confirm = (UnityEngine.UI.Button)so.FindProperty("deleteConfirmButton").objectReferenceValue;
                var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                var type = ui.GetType(); type.GetField("open", flags).SetValue(ui, true);
                type.GetField("deleteConfirmLabel", flags).SetValue(ui, confirm.GetComponentInChildren<TMPro.TMP_Text>(true));
                type.GetMethod("OnDeleteAccountClicked", flags).Invoke(ui, null);
                Check(dialog.activeSelf && message.text.Contains("3 days") && message.text.Contains("not refunded"), "Manual confirmation was not opened.");
                var animator = dialog.GetComponent<global::UI.UIPanelAnimator>(); animator.Advance(animator.EntranceDuration + .1f);
                Canvas.ForceUpdateCanvases(); message.ForceMeshUpdate(true);
                Check(message.GetPreferredValues(message.text, message.rectTransform.rect.width, float.PositiveInfinity).y <= message.rectTransform.rect.height + 2,
                    "Three-day confirmation text clips in the existing dialog.");
                Check(confirm.GetComponentInChildren<TMPro.TMP_Text>(true).text == "Request deletion", "Request button claims immediate deletion.");
                bool couldMutate = CloudServices.AccountDeletionService.CanMutate;
                type.GetMethod("OnConfirmDelete", flags).Invoke(ui, null);
                var feedback = (TMPro.TMP_Text)so.FindProperty("feedbackLabel").objectReferenceValue;
                Check(feedback.text == CloudServices.AccountDeletionService.UnavailableMessage &&
                    CloudServices.AccountDeletionService.CanMutate == couldMutate, "Disabled UI created a real request.");
            }
            finally { EditorSceneManager.SetActiveScene(original); EditorSceneManager.CloseScene(fixture, true); }
        }
    }
}
