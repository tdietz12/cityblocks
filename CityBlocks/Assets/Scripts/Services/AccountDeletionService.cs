using System;
using System.Threading.Tasks;
using UnityEngine;

namespace CloudServices
{
    /// <summary>Live deletion is unavailable until server/provider cleanup and cross-device safety are verified.</summary>
    public static class AccountDeletionService
    {
        public const string UnavailableMessage = "Account deletion is not available yet. No data was deleted.";
        private const string JournalPrefix = "cityblocks_account_deletion_v1_";
        private static Func<string> readJournal = () => PlayerPrefs.GetString(JournalPrefix + CloudBootstrap.EnvironmentName, "");
        public static bool LiveEnabled => false;
        public static event Action Changed;

        public static bool CanMutate => !JournalBlocksMutation(readJournal());
        public static bool HasPendingDeletion => !CanMutate;
        public static Task<string> ConfirmAsync() => Task.FromResult(UnavailableMessage);
        public static Task<string> CheckStatusAsync() => Task.FromResult(UnavailableMessage);

        public static bool JournalBlocksMutation(string json)
        {
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                var checkpoint = JsonUtility.FromJson<AccountDeletionCheckpoint>(json);
                // A completed checkpoint still requires explicit removal after verified local cleanup.
                return checkpoint == null || !checkpoint.IsValid || checkpoint.stage != AccountDeletionStage.Cancelled;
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
        AuthenticationPending, AuthenticationVerified, LocalPending, Complete, Cancelled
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
        public bool IsValid => version == 1 && !string.IsNullOrEmpty(owner) &&
            !string.IsNullOrEmpty(environment) && Guid.TryParseExact(operationId, "N", out _) &&
            Enum.IsDefined(typeof(AccountDeletionStage), stage) && stage != AccountDeletionStage.None;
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
