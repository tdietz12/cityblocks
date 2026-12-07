using System;
using System.Threading.Tasks;
using UnityEngine;

namespace CloudServices
{
    /// <summary>Manual deletion requests are prepared locally; live submission still requires separate deployment/enablement approval.</summary>
    public static class AccountDeletionService
    {
        public const string UnavailableMessage = "Account deletion is not available yet. No data was deleted.";
        private const string JournalPrefix = "cityblocks_account_deletion_v1_";
        private static Func<string> readJournal = () => PlayerPrefs.GetString(JournalPrefix + CloudBootstrap.EnvironmentName, "");
        public static bool LiveEnabled => CloudBootstrap.EnvironmentName == "production";
        public static string ConfirmationMessage => ManualAccountDeletion.ConfirmationMessage +
            (LiveEnabled ? "" : "\n\n" + UnavailableMessage);
        public static event Action Changed;

        public static bool CanMutate
        {
            get
            {
                string json = readJournal();
                if (JournalBlocksMutation(json)) return false;
                var checkpoint = CurrentCheckpoint();
                string owner = AccountService.PlayerId;
                if (checkpoint != null && checkpoint.stage == AccountDeletionStage.ManualReceiptArchived && owner == checkpoint.owner) return false;
                return !ManualLocalReceiptHistory.BlocksOwner(PlayerPrefs.GetString(HistoryKey, ""), owner, CloudBootstrap.EnvironmentName);
            }
        }
        public static bool HasPendingDeletion => !CanMutate;
        public static bool HasUnconfirmedManualRequest => CurrentCheckpoint()?.stage == AccountDeletionStage.ManualRequestSubmitting;
        public static bool HasManualRequestReceipt => IsReceipted(CurrentCheckpoint());
        public static bool NeedsLocalClosure
        {
            get { var c = CurrentCheckpoint(); return c != null && (c.stage == AccountDeletionStage.ManualRequestReceived || c.stage == AccountDeletionStage.ManualLocalClosing); }
        }
        public static bool AwaitingFreshStart => CurrentCheckpoint()?.stage == AccountDeletionStage.ManualLocallyClosed ||
            FreshStartWasRequested && !CloudBootstrap.IsSignedIn;
        internal static bool FreshStartWasRequested => CurrentCheckpoint()?.stage == AccountDeletionStage.ManualReceiptArchived;
        internal static bool HasClosedReceiptHistory => !string.IsNullOrEmpty(PlayerPrefs.GetString(HistoryKey, ""));
        private static string HistoryKey => "cityblocks_local_deletion_receipts_v1_" + CloudBootstrap.EnvironmentName;
        private static AccountDeletionCheckpoint CurrentCheckpoint()
        {
            try
            {
                string json = readJournal();
                var c = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<AccountDeletionCheckpoint>(json);
                return c != null && c.IsValid ? c : null;
            }
            catch (Exception) { return null; }
        }
        private static bool IsReceipted(AccountDeletionCheckpoint c) => c != null &&
            (c.stage == AccountDeletionStage.ManualRequestReceived || c.stage == AccountDeletionStage.ManualLocalClosing ||
             c.stage == AccountDeletionStage.ManualLocallyClosed || c.stage == AccountDeletionStage.ManualReceiptArchived);
        internal static bool WasOwnerLocallyClosed(string owner, string environment)
        {
            if (string.IsNullOrEmpty(owner)) return false;
            var c = environment == CloudBootstrap.EnvironmentName ? CurrentCheckpoint() : null;
            if (c != null && c.owner == owner && c.environment == environment &&
                (c.stage == AccountDeletionStage.ManualLocallyClosed || c.stage == AccountDeletionStage.ManualReceiptArchived)) return true;
            return ManualLocalReceiptHistory.BlocksOwner(PlayerPrefs.GetString("cityblocks_local_deletion_receipts_v1_" + environment, ""), owner, environment);
        }
        internal static bool AuthorizeFreshStart()
        {
            if (!LiveEnabled || CloudBootstrap.IsSignedIn) return false;
            var c = CurrentCheckpoint();
            if (c == null || c.environment != CloudBootstrap.EnvironmentName) return false;
            if (c.stage == AccountDeletionStage.ManualReceiptArchived) return true; // Previous explicit start consent, not automatic creation.
            if (c.stage != AccountDeletionStage.ManualLocallyClosed) return false;
            var auth = Unity.Services.Authentication.AuthenticationService.Instance;
            if (auth.Profile != c.environment || auth.SessionTokenExists || !string.IsNullOrEmpty(auth.PlayerId)) return false;
            string key = JournalPrefix + c.environment;
            string previous = PlayerPrefs.GetString(key, "");
            try
            {
                c.stage = AccountDeletionStage.ManualReceiptArchived;
                PlayerPrefs.SetString(key, JsonUtility.ToJson(c)); PlayerPrefs.Save();
                NotifyChanged(); return true;
            }
            catch (Exception)
            {
                if (string.IsNullOrEmpty(previous)) PlayerPrefs.DeleteKey(key); else PlayerPrefs.SetString(key, previous);
                return false;
            }
        }
        internal static bool FinishFreshStart(string newOwner)
        {
            if (!LiveEnabled || string.IsNullOrEmpty(newOwner)) return false;
            var c = CurrentCheckpoint();
            if (c == null || c.stage != AccountDeletionStage.ManualReceiptArchived || c.owner == newOwner || c.environment != CloudBootstrap.EnvironmentName) return false;
            try
            {
                string json = PlayerPrefs.GetString(HistoryKey, "");
                var history = string.IsNullOrEmpty(json) ? new ManualLocalReceiptHistory { environment = c.environment } :
                    JsonUtility.FromJson<ManualLocalReceiptHistory>(json);
                if (history == null || !history.Add(c)) return false;
                PlayerPrefs.SetString(HistoryKey, JsonUtility.ToJson(history)); PlayerPrefs.Save();
                PlayerPrefs.DeleteKey(JournalPrefix + c.environment); PlayerPrefs.Save();
                NotifyChanged(); return true;
            }
            catch (Exception) { return false; }
        }
        public static string LocalReceiptMessage
        {
            get
            {
                var c = CurrentCheckpoint();
                if (c != null && c.stage == AccountDeletionStage.ManualRequestSubmitting)
                    return "Request receipt not confirmed. Local data has not been cleared. Retrying uses the same request and requires the original cached session; no new account is created.\n\nRequest reference: " + c.operationId;
                if (!IsReceipted(c)) return "No acknowledged deletion request is recorded.";
                string local = c.stage == AccountDeletionStage.ManualLocalClosing ? "Device reset needs recovery." :
                    c.stage == AccountDeletionStage.ManualRequestReceived ? "Device reset has not finished." : "This account's progress was cleared from this device and you were signed out.";
                return "Deletion requested.\n\n" + local + " Backend deletion is separate, with a 3-day target from receipt.\n\nRemoval due: " +
                    DateTimeOffset.Parse(c.requestDueAtUtc).ToString("dd MMM yyyy HH:mm 'UTC'") + "\nRequest reference: " + c.operationId;
            }
        }
        public static bool CanRestoreOriginalRequestSession(AccountDeletionCheckpoint checkpoint, string profile, string cachedOwner, bool cachedTokenExists) =>
            checkpoint != null && checkpoint.IsValid && checkpoint.stage == AccountDeletionStage.ManualRequestSubmitting &&
            checkpoint.environment == profile && !string.IsNullOrEmpty(cachedOwner) && checkpoint.owner == cachedOwner && cachedTokenExists;

        public static Task<string> ConfirmAsync() => ManualAccountDeletion.ConfirmAsync();
        public static Task<string> CheckStatusAsync() => ManualAccountDeletion.CheckStatusAsync();
        public static Task<string> StartFreshAsync() => ManualAccountDeletion.StartFreshAsync();

        public static bool JournalBlocksMutation(string json)
        {
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                var checkpoint = JsonUtility.FromJson<AccountDeletionCheckpoint>(json);
                // Archived means the player explicitly chose a fresh guest start after verified device closure, not backend deletion/cancellation.
                return checkpoint == null || !checkpoint.IsValid ||
                    checkpoint.stage != AccountDeletionStage.Cancelled && checkpoint.stage != AccountDeletionStage.ManualReceiptArchived;
            }
            catch (Exception) { return true; }
        }

        internal static void NotifyChanged() => Changed?.Invoke();
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            readJournal = () => PlayerPrefs.GetString(JournalPrefix + CloudBootstrap.EnvironmentName, "");
            Changed = null;
        }
    }

    public enum AccountDeletionStage
    {
        None, ProviderPending, ProviderVerified, CloudPending, CloudVerified,
        AuthenticationPending, AuthenticationVerified, LocalPending, Complete, Cancelled,
        ManualRequestSubmitting, ManualRequestReceived, ManualLocalClosing, ManualLocallyClosed, ManualReceiptArchived
    }

    [Serializable]
    public sealed class AccountDeletionCheckpoint
    {
        public int version = 1;
        public string owner;
        public string environment;
        public string operationId;
        public long sessionRevision;
        public AccountDeletionStage stage;
        public string requestAcceptedAtUtc;
        public string requestDueAtUtc;
        public bool localDeviceOwned;
        public string localClosedAtUtc;
        public bool IsValid => version == 1 && !string.IsNullOrEmpty(owner) &&
            !string.IsNullOrEmpty(environment) && Guid.TryParseExact(operationId, "N", out _) &&
            Enum.IsDefined(typeof(AccountDeletionStage), stage) && stage != AccountDeletionStage.None &&
            (!ReceiptedStage || DateTimeOffset.TryParse(requestAcceptedAtUtc, out var requested) && requested.Offset == TimeSpan.Zero &&
                DateTimeOffset.TryParse(requestDueAtUtc, out var due) && due.Offset == TimeSpan.Zero && due == requested.AddDays(3)) &&
            (stage != AccountDeletionStage.ManualLocalClosing || localDeviceOwned) &&
            (stage != AccountDeletionStage.ManualLocallyClosed && stage != AccountDeletionStage.ManualReceiptArchived ||
                localDeviceOwned && DateTimeOffset.TryParse(localClosedAtUtc, out var closed) && closed.Offset == TimeSpan.Zero);
        private bool ReceiptedStage => stage == AccountDeletionStage.ManualRequestReceived || stage == AccountDeletionStage.ManualLocalClosing ||
            stage == AccountDeletionStage.ManualLocallyClosed || stage == AccountDeletionStage.ManualReceiptArchived;
        public AccountDeletionCheckpoint Copy() => JsonUtility.FromJson<AccountDeletionCheckpoint>(JsonUtility.ToJson(this));
    }

    public sealed class AccountDeletionProof
    {
        public string Owner { get; }
        public string Environment { get; }
        public string OperationId { get; }
        public AccountDeletionStage Stage { get; }
        public AccountDeletionProof(string owner, string environment, string operationId, AccountDeletionStage stage)
        { Owner = owner; Environment = environment; OperationId = operationId; Stage = stage; }
        public bool Matches(AccountDeletionCheckpoint checkpoint, AccountDeletionStage expected) => checkpoint != null &&
            Owner == checkpoint.owner && Environment == checkpoint.environment && OperationId == checkpoint.operationId && Stage == expected;
    }

    public interface IAccountDeletionStorage
    {
        AccountDeletionCheckpoint Load();
        bool Save(AccountDeletionCheckpoint checkpoint);
    }

    /// <summary>No live implementation is supplied. ReadStatus must never mutate any service.</summary>
    public interface IAccountDeletionTransport
    {
        bool Available { get; }
        bool HasUnresolvedOperations { get; }
        Task<AccountDeletionProof> VerifyProviderCleanupAsync(AccountDeletionCheckpoint checkpoint);
        Task<AccountDeletionProof> DeleteCloudDataAsync(AccountDeletionCheckpoint checkpoint);
        Task<AccountDeletionProof> DeleteAuthenticationAsync(AccountDeletionCheckpoint checkpoint);
        Task<AccountDeletionProof> CleanupLocalAsync(AccountDeletionCheckpoint checkpoint);
        Task<AccountDeletionProof> ReadStatusAsync(AccountDeletionCheckpoint checkpoint);
    }

    /// <summary>Pure orchestration for injected transports. Saves a pending stage before every mutation.</summary>
    public sealed class AccountDeletionCoordinator
    {
        private readonly IAccountDeletionStorage storage;
        private readonly IAccountDeletionTransport transport;
        private readonly Func<AccountDeletionCheckpoint, bool> contextMatches;
        private readonly Action changed;
        private bool busy;
        public bool Busy => busy;
        public string Feedback { get; private set; }
        public AccountDeletionCoordinator(IAccountDeletionStorage storage, IAccountDeletionTransport transport,
            Func<AccountDeletionCheckpoint, bool> contextMatches, Action changed = null)
        {
            this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
            this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
            this.contextMatches = contextMatches ?? throw new ArgumentNullException(nameof(contextMatches));
            this.changed = changed;
        }

        public async Task<bool> ConfirmAsync(string owner, string environment, long sessionRevision)
        {
            if (busy || !transport.Available || transport.HasUnresolvedOperations) return false;
            busy = true;
            try
            {
                var existing = storage.Load();
                if (existing != null) { Feedback = "A deletion checkpoint already exists. Check its status."; return false; }
                var checkpoint = new AccountDeletionCheckpoint
                {
                    owner = owner, environment = environment, sessionRevision = sessionRevision,
                    operationId = Guid.NewGuid().ToString("N"), stage = AccountDeletionStage.ProviderPending
                };
                if (!checkpoint.IsValid || !contextMatches(checkpoint) || !Persist(checkpoint)) return false;
                return await AdvanceAsync(checkpoint, true);
            }
            catch (Exception) { Feedback = "Deletion not confirmed. Keep this session to check its status."; return false; }
            finally { busy = false; }
        }

        /// <summary>Explicit recovery reads status first, and never reissues a pending destructive request.</summary>
        public async Task<bool> CheckStatusAsync(string owner, string environment, long sessionRevision)
        {
            if (busy || !transport.Available) return false;
            busy = true;
            try
            {
                var checkpoint = storage.Load();
                if (checkpoint == null || !checkpoint.IsValid || checkpoint.owner != owner || checkpoint.environment != environment) return false;
                // Rebinding is allowed only for an explicit authenticated status check, never for a stale callback.
                checkpoint.sessionRevision = sessionRevision;
                if (!contextMatches(checkpoint)) return false;
                if (checkpoint.stage == AccountDeletionStage.Complete) return true;
                if (checkpoint.stage == AccountDeletionStage.Cancelled) return false;
                if (!Persist(checkpoint)) return false;
                return await AdvanceAsync(checkpoint, false);
            }
            catch (Exception) { Feedback = "Deletion not confirmed. No destructive request was retried."; return false; }
            finally { busy = false; }
        }

        private async Task<bool> AdvanceAsync(AccountDeletionCheckpoint checkpoint, bool submitProvider)
        {
            while (checkpoint.stage != AccountDeletionStage.Complete)
            {
                if (!contextMatches(checkpoint)) { Feedback = "Account changed; deletion checkpoint retained."; return false; }
                AccountDeletionStage pending;
                AccountDeletionStage verified;
                Func<AccountDeletionCheckpoint, Task<AccountDeletionProof>> submit;
                switch (checkpoint.stage)
                {
                    case AccountDeletionStage.ProviderPending:
                        pending = AccountDeletionStage.ProviderPending; verified = AccountDeletionStage.ProviderVerified;
                        submit = submitProvider ? transport.VerifyProviderCleanupAsync : transport.ReadStatusAsync; break;
                    case AccountDeletionStage.ProviderVerified:
                        pending = AccountDeletionStage.CloudPending; verified = AccountDeletionStage.CloudVerified;
                        submit = transport.DeleteCloudDataAsync; break;
                    case AccountDeletionStage.CloudVerified:
                        pending = AccountDeletionStage.AuthenticationPending; verified = AccountDeletionStage.AuthenticationVerified;
                        submit = transport.DeleteAuthenticationAsync; break;
                    case AccountDeletionStage.AuthenticationVerified:
                        pending = AccountDeletionStage.LocalPending; verified = AccountDeletionStage.Complete;
                        submit = transport.CleanupLocalAsync; break;
                    case AccountDeletionStage.CloudPending:
                        pending = checkpoint.stage; verified = AccountDeletionStage.CloudVerified; submit = transport.ReadStatusAsync; break;
                    case AccountDeletionStage.AuthenticationPending:
                        pending = checkpoint.stage; verified = AccountDeletionStage.AuthenticationVerified; submit = transport.ReadStatusAsync; break;
                    case AccountDeletionStage.LocalPending:
                        pending = checkpoint.stage; verified = AccountDeletionStage.Complete; submit = transport.ReadStatusAsync; break;
                    default: return false;
                }
                if (transport.HasUnresolvedOperations) { Feedback = "Resolve pending purchases or spends before deletion."; return false; }
                checkpoint.stage = pending;
                if (!Persist(checkpoint)) return false;
                var proof = await submit(checkpoint.Copy());
                if (!contextMatches(checkpoint) || proof == null || !proof.Matches(checkpoint, verified))
                { Feedback = "Deletion not confirmed. Check status; do not retry deletion."; return false; }
                checkpoint.stage = verified;
                if (!Persist(checkpoint)) return false;
                submitProvider = false;
            }
            Feedback = "Deletion completed and local cleanup verified.";
            return true;
        }

        private bool Persist(AccountDeletionCheckpoint checkpoint)
        {
            if (!storage.Save(checkpoint.Copy())) { Feedback = "Could not save deletion checkpoint; no next request submitted."; return false; }
            changed?.Invoke();
            return true;
        }
    }
}
