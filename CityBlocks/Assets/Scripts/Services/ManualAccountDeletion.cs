using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace CloudServices
{
    [Serializable] public sealed class ManualDeletionRequestReceipt
    {
        public string ProjectId;
        public string EnvironmentId;
        public string PlayerId;
        public string OperationId;
        public string RequestedAtUtc;
        public string DueAtUtc;
        public string AnalyticsUserId;
    }
    [Serializable] public sealed class ManualDeletionRequestResponse
    {
        public string Status;
        public ManualDeletionRequestReceipt Request;
    }
    public interface IManualAccountDeletionTransport
    {
        bool Available { get; }
        Task<ManualDeletionRequestResponse> SubmitAsync(AccountDeletionCheckpoint checkpoint, string analyticsUserId);
        Task<ManualDeletionRequestResponse> ReadStatusAsync(AccountDeletionCheckpoint checkpoint);
    }
    public sealed class ManualAccountDeletionCoordinator
    {
        private readonly IAccountDeletionStorage storage;
        private readonly IManualAccountDeletionTransport transport;
        private readonly Func<AccountDeletionCheckpoint, bool> current;
        private readonly string projectId;
        private readonly string environmentId;
        private readonly Action changed;
        private bool busy;
        public string Feedback { get; private set; }
        public ManualAccountDeletionCoordinator(IAccountDeletionStorage storage, IManualAccountDeletionTransport transport,
            string projectId, string environmentId, Func<AccountDeletionCheckpoint, bool> current, Action changed = null)
        { this.storage = storage; this.transport = transport; this.projectId = projectId; this.environmentId = environmentId;
            this.current = current; this.changed = changed; }
        public async Task<bool> ConfirmAsync(string owner, string environment, long session, string analyticsUserId = "")
        {
            if (busy || !transport.Available) { Feedback = AccountDeletionService.UnavailableMessage; return false; }
            busy = true;
            try
            {
                var checkpoint = storage.Load();
                if (checkpoint != null && (!IsManual(checkpoint) || checkpoint.owner != owner || checkpoint.environment != environment))
                { Feedback = "An existing deletion record needs review; it was not overwritten."; return false; }
                if (checkpoint == null) checkpoint = new AccountDeletionCheckpoint
                { owner = owner, environment = environment, sessionRevision = session, operationId = Guid.NewGuid().ToString("N"),
                    stage = AccountDeletionStage.ManualRequestSubmitting };
                checkpoint.sessionRevision = session;
                if (!checkpoint.IsValid || !current(checkpoint)) { Feedback = "Account changed. No request was submitted."; return false; }
                if (checkpoint.stage == AccountDeletionStage.ManualRequestReceived)
                { Feedback = ReceivedMessage(checkpoint); return true; }
                // Explicit retry reuses the same request ID. This endpoint only queues metadata, never erases/grants.
                if (!Persist(checkpoint)) return false;
                var response = await transport.SubmitAsync(checkpoint.Copy(), analyticsUserId);
                return ApplyReceipt(checkpoint, response, true);
            }
            catch (Exception) { Feedback = "Request receipt is not confirmed. Keep this account and check status or resend the same request."; return false; }
            finally { busy = false; }
        }
        public async Task<bool> CheckStatusAsync(string owner, string environment, long session)
        {
            if (busy || !transport.Available) { Feedback = AccountDeletionService.UnavailableMessage; return false; }
            busy = true;
            try
            {
                var checkpoint = storage.Load();
                if (!IsManual(checkpoint) || checkpoint.owner != owner || checkpoint.environment != environment)
                { Feedback = "No matching manual deletion request is recorded on this device."; return false; }
                checkpoint.sessionRevision = session;
                if (!current(checkpoint)) { Feedback = "Account changed. The request was retained."; return false; }
                // Status never writes/resubmits until an exact authenticated receipt is returned.
                var response = await transport.ReadStatusAsync(checkpoint.Copy());
                return ApplyReceipt(checkpoint, response, false);
            }
            catch (Exception) { Feedback = "Request status could not be confirmed. No deletion or new account was started."; return false; }
            finally { busy = false; }
        }
        private bool ApplyReceipt(AccountDeletionCheckpoint checkpoint, ManualDeletionRequestResponse response, bool acceptExistingCase)
        {
            var receipt = response?.Request;
            if (!current(checkpoint) || response?.Status != "received" || receipt == null || receipt.PlayerId != checkpoint.owner ||
                receipt.ProjectId != projectId || receipt.EnvironmentId != environmentId ||
                !Guid.TryParseExact(receipt.OperationId, "N", out _) || (!acceptExistingCase && receipt.OperationId != checkpoint.operationId) ||
                !DateTimeOffset.TryParse(receipt.RequestedAtUtc, out var requested) || requested.Offset != TimeSpan.Zero ||
                !DateTimeOffset.TryParse(receipt.DueAtUtc, out var due) || due.Offset != TimeSpan.Zero || due != requested.AddDays(3))
            { Feedback = "Request status is not confirmed. Keep your request reference; this does not mean the account was deleted."; return false; }
            // An authenticated existing case for the same account is canonical across devices.
            checkpoint.operationId = receipt.OperationId;
            checkpoint.requestAcceptedAtUtc = receipt.RequestedAtUtc;
            checkpoint.requestDueAtUtc = receipt.DueAtUtc;
            checkpoint.stage = AccountDeletionStage.ManualRequestReceived;
            if (!Persist(checkpoint)) return false;
            Feedback = ReceivedMessage(checkpoint);
            return true;
        }
        private bool Persist(AccountDeletionCheckpoint checkpoint)
        {
            if (!storage.Save(checkpoint.Copy())) { Feedback = "Could not save the request receipt. No further action was started."; return false; }
            changed?.Invoke(); return true;
        }
        private static bool IsManual(AccountDeletionCheckpoint checkpoint) => checkpoint != null && checkpoint.IsValid &&
            (checkpoint.stage == AccountDeletionStage.ManualRequestSubmitting || checkpoint.stage == AccountDeletionStage.ManualRequestReceived);
        private static string ReceivedMessage(AccountDeletionCheckpoint checkpoint)
        {
            DateTimeOffset due = DateTimeOffset.Parse(checkpoint.requestDueAtUtc);
            string timing = DateTimeOffset.UtcNow > due ? "Your original 3-day target was " : "Your account and game progress will be removed by ";
            return "Deletion requested.\n\n" + timing + due.ToString("dd MMM yyyy HH:mm 'UTC'") +
                ". Analytics deletion is processed separately; some purchase records are retained.\n\nRequest reference: " + checkpoint.operationId;
        }
    }
    internal static class ManualAccountDeletion
    {
        internal const string ConfirmationMessage = "Request account deletion?\n\n" +
            "After receipt, local progress is cleared and you're signed out. Backend removal is manual within 3 days.\n\n" +
            "Analytics may take 7 days after submission. Purchases are not refunded/cancelled; some records remain.";
        private const string JournalPrefix = "cityblocks_account_deletion_v1_";
        private static bool busy;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { busy = false; }
        internal static Task<string> ConfirmAsync() => RunAsync(false);
        internal static Task<string> CheckStatusAsync() => RunAsync(true);
        internal static async Task<string> StartFreshAsync()
        {
            if (!AccountDeletionService.LiveEnabled) return AccountDeletionService.UnavailableMessage;
            if (busy) return "A deletion request or device reset is already in progress.";
            busy = true;
            try
            {
                if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu" || Gameplay.LevelFlow.ActiveSession != null ||
                    Data_Persistence.DataPersistenceController.instance != null) return "Return to the main menu before starting fresh.";
                var checkpoint = new Storage(CloudBootstrap.EnvironmentName).Load();
                if (checkpoint == null || !checkpoint.IsValid ||
                    checkpoint.stage != AccountDeletionStage.ManualLocallyClosed && checkpoint.stage != AccountDeletionStage.ManualReceiptArchived)
                    return "Finish this account's device reset before starting a fresh guest game.";
                if (!await CloudBootstrap.PrepareServicesForLocalClosureAsync() || !AccountDeletionService.AuthorizeFreshStart())
                    return "Fresh start was not authorized. Your deletion request remains recorded.";
                bool signedIn = await CloudBootstrap.EnsureSignedInAsync(); // Only this explicit action authorizes creation/restoration of the new guest.
                string owner = AccountService.PlayerId;
                if (!signedIn || string.IsNullOrEmpty(owner) || owner == checkpoint.owner)
                    return "Fresh guest sign-in is not confirmed. Your deletion request remains recorded.";
                AccountDeletionService.FinishFreshStart(owner);
                return "Fresh guest game ready. The previous account's backend deletion is still handled manually. Request reference: " + checkpoint.operationId;
            }
            catch (Exception) { return "Fresh start is not confirmed. The previous deletion request was retained."; }
            finally { busy = false; }
        }
        private static async Task<string> RunAsync(bool statusOnly)
        {
            if (!AccountDeletionService.LiveEnabled) return AccountDeletionService.UnavailableMessage;
            if (busy) return "A deletion request is already being checked.";
            busy = true;
            try
            {
                string environment = CloudBootstrap.EnvironmentName;
                var storage = new Storage(environment);
                if (AccountDeletionService.NeedsLocalClosure) return await ManualLocalClosureRuntime.CloseAsync(storage);
                if (AccountDeletionService.HasManualRequestReceipt) return AccountDeletionService.LocalReceiptMessage;
                if (!CloudBootstrap.IsSignedIn && AccountDeletionService.HasUnconfirmedManualRequest && ConnectivityService.IsOnline)
                {
                    if (!await CloudBootstrap.RestoreOriginalRequestSessionAsync(storage.Load()))
                        return "The original cached session is unavailable. Keep your request reference; no new account was created.";
                }
                if (!CloudBootstrap.IsSignedIn || !ConnectivityService.IsOnline)
                    return "Connect with the original account to submit or check the request. No new account was created.";
                string owner = AccountService.PlayerId;
                long session = AccountService.SessionRevision;
                string environmentId = TokenEnvironmentId();
                if (string.IsNullOrEmpty(environmentId)) return "The account environment could not be verified. No request was submitted.";
                var coordinator = new ManualAccountDeletionCoordinator(storage, new Transport(), Application.cloudProjectId, environmentId,
                    c => c.owner == owner && c.environment == environment && c.sessionRevision == session &&
                        CloudBootstrap.IsSignedIn && AccountService.PlayerId == owner && AccountService.SessionRevision == session &&
                        CloudBootstrap.EnvironmentName == environment && TokenEnvironmentId() == environmentId,
                    AccountDeletionService.NotifyChanged);
                bool received;
                if (statusOnly) received = await coordinator.CheckStatusAsync(owner, environment, session);
                else
                {
                    string analyticsUserId = "";
                    try { analyticsUserId = Unity.Services.Analytics.AnalyticsService.Instance.GetAnalyticsUserID() ?? ""; }
                    catch (Exception) { /* Optional metadata only. Never initialize Analytics for it. */ }
                    received = await coordinator.ConfirmAsync(owner, environment, session, analyticsUserId);
                }
                return received ? await ManualLocalClosureRuntime.CloseAsync(storage) : coordinator.Feedback;
            }
            catch (Exception) { return "Request retained. No backend deletion or fresh account was started."; }
            finally { busy = false; }
        }
        private static string TokenEnvironmentId()
        {
            try
            {
                string payload = Unity.Services.Authentication.AuthenticationService.Instance.AccessToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
                payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
                var claims = Newtonsoft.Json.Linq.JObject.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
                if ((string)claims["project_id"] != Application.cloudProjectId || !(claims["aud"] is Newtonsoft.Json.Linq.JArray audiences)) return null;
                string id = null;
                foreach (var audience in audiences)
                {
                    string value = (string)audience;
                    if (value == null || !value.StartsWith("envId:", StringComparison.Ordinal)) continue;
                    if (id != null) return null;
                    id = value.Substring(6);
                }
                return id;
            }
            catch (Exception) { return null; }
        }
        private sealed class Storage : IAccountDeletionStorage
        {
            private readonly string key;
            public Storage(string environment) { key = JournalPrefix + environment; }
            public AccountDeletionCheckpoint Load()
            {
                string json = PlayerPrefs.GetString(key, "");
                if (string.IsNullOrEmpty(json)) return null;
                var checkpoint = JsonUtility.FromJson<AccountDeletionCheckpoint>(json);
                if (checkpoint == null || !checkpoint.IsValid) throw new InvalidOperationException("Invalid deletion request record.");
                return checkpoint;
            }
            public bool Save(AccountDeletionCheckpoint checkpoint)
            {
                if (checkpoint == null || !checkpoint.IsValid) return false;
                try { PlayerPrefs.SetString(key, JsonUtility.ToJson(checkpoint)); PlayerPrefs.Save(); return true; }
                catch (Exception) { return false; }
            }
        }
        private sealed class Transport : IManualAccountDeletionTransport
        {
            public bool Available => AccountDeletionService.LiveEnabled;
            public Task<ManualDeletionRequestResponse> SubmitAsync(AccountDeletionCheckpoint checkpoint, string analyticsUserId) =>
                Unity.Services.CloudCode.CloudCodeService.Instance.CallModuleEndpointAsync<ManualDeletionRequestResponse>("CityBlocksAccounts",
                    "RequestAccountDeletion", new Dictionary<string, object> { { "operationId", checkpoint.operationId }, { "analyticsUserId", analyticsUserId } });
            public Task<ManualDeletionRequestResponse> ReadStatusAsync(AccountDeletionCheckpoint checkpoint) =>
                Unity.Services.CloudCode.CloudCodeService.Instance.CallModuleEndpointAsync<ManualDeletionRequestResponse>("CityBlocksAccounts",
                    "GetAccountDeletionRequest", new Dictionary<string, object> { { "operationId", checkpoint.operationId } });
        }
    }
}
