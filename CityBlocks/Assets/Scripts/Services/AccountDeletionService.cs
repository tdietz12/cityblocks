using System;
using System.Threading.Tasks;
using UnityEngine;

namespace CloudServices
{
    /// <summary>Production manual deletion requests with receipt-bound local closure; Editor/development remain unavailable.</summary>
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
        // Legacy values remain reserved so existing journals cannot be interpreted as manual receipts.
        None = 0, ProviderPending = 1, ProviderVerified = 2, CloudPending = 3, CloudVerified = 4,
        AuthenticationPending = 5, AuthenticationVerified = 6, LocalPending = 7, Complete = 8, Cancelled = 9,
        ManualRequestSubmitting = 10, ManualRequestReceived = 11, ManualLocalClosing = 12,
        ManualLocallyClosed = 13, ManualReceiptArchived = 14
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

public interface IAccountDeletionStorage
{
    AccountDeletionCheckpoint Load();
    bool Save(AccountDeletionCheckpoint checkpoint);
}
}
