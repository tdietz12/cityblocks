using System;
using System.Text.Json;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    public sealed class AccountOwner
    {
        public string ProjectId { get; set; } = "";
        public string EnvironmentId { get; set; } = "";
        public string PlayerId { get; set; } = "";
        public bool Valid => !string.IsNullOrWhiteSpace(ProjectId) && !string.IsNullOrWhiteSpace(EnvironmentId) && !string.IsNullOrWhiteSpace(PlayerId);
        public bool Matches(AccountOwner? other) => Valid && other != null && other.Valid &&
            ProjectId == other.ProjectId && EnvironmentId == other.EnvironmentId && PlayerId == other.PlayerId;
        public bool Matches(DeletionIdentity? other) => other != null && other.Valid && ProjectId == other.ProjectId &&
            EnvironmentId == other.EnvironmentId && PlayerId == other.PlayerId;
    }
    public enum AccountLifecycleState { Active, Deleting, Deleted }
    public sealed class AccountLifecycleRecord
    {
        public int Version { get; set; } = 1;
        public AccountOwner Owner { get; set; } = new AccountOwner();
        public AccountLifecycleState State { get; set; }
        public bool BootstrapInitialized { get; set; }
        public string BootstrapPendingOperationId { get; set; } = "";
        public string LastBootstrapOperationId { get; set; } = "";
        public DeletionRecord? Deletion { get; set; }
        public bool Valid => Version == 1 && Owner != null && Owner.Valid && Enum.IsDefined(typeof(AccountLifecycleState), State) &&
            (string.IsNullOrEmpty(BootstrapPendingOperationId) || Guid.TryParseExact(BootstrapPendingOperationId, "N", out _)) &&
            (string.IsNullOrEmpty(LastBootstrapOperationId) || Guid.TryParseExact(LastBootstrapOperationId, "N", out _)) &&
            (State == AccountLifecycleState.Active ? Deletion == null : Deletion != null && Deletion.Valid &&
                Owner.Matches(Deletion.Identity) && string.IsNullOrEmpty(BootstrapPendingOperationId) &&
                (State == AccountLifecycleState.Deleted ? Deletion.Phase == DeletionPhase.Complete : Deletion.Phase != DeletionPhase.Complete));
    }
    public sealed class AccountLifecycleRead
    {
        public AccountLifecycleRecord Record { get; set; } = new AccountLifecycleRecord();
        public string WriteLock { get; set; } = "";
    }
    public interface IAccountLifecycleStore
    {
        // Bound to trusted project/environment/player context, outside player data being erased.
        Task<AccountLifecycleRead?> ReadAsync();
        // Existing non-empty CAS anchor required. Never unsafe create-if-absent or force overwrite.
        Task<string> WriteAsync(AccountLifecycleRecord record, string expectedWriteLock);
    }
    public sealed class RetainedBootstrapResult<T>
    {
        public string Status { get; set; } = "pending";
        public T? Value { get; set; }
    }
    public static class RetainedAccountLifecycle
    {
        // Missing-anchor provisioning, permissions, retention and client-writer closure remain release gates.
        public static bool LiveEnabled => false;
        internal static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
        internal static bool Matches(AccountLifecycleRead? read, AccountOwner owner) => owner != null && owner.Valid && read != null &&
            read.Record != null && read.Record.Valid && read.Record.Owner.Matches(owner) && !string.IsNullOrEmpty(read.WriteLock);

        public static async Task<bool> CanStartMutationAsync(IAccountLifecycleStore store, AccountOwner owner)
        {
            try
            {
                var read = await store.ReadAsync();
                return Matches(read, owner) && read!.Record.State == AccountLifecycleState.Active &&
                    string.IsNullOrEmpty(read.Record.BootstrapPendingOperationId);
            }
            catch (Exception) { return false; }
        }

        // Status-only recovery. Never creates player markers, clears a pending request or retries a grant.
        public static async Task<string> BootstrapStatusAsync(IAccountLifecycleStore store, AccountOwner owner, string operationId)
        {
            if (!Guid.TryParseExact(operationId, "N", out _)) return "invalid";
            try
            {
                var read = await store.ReadAsync();
                if (!Matches(read, owner)) return "not_initialized";
                var record = read!.Record;
                if (record.State != AccountLifecycleState.Active) return "deletion_pending";
                if (record.BootstrapPendingOperationId == operationId) return "pending";
                return record.LastBootstrapOperationId == operationId ? "applied" : "not_found";
            }
            catch (Exception) { return "unknown"; }
        }

        // CAS reservation is retained independently of player markers BEFORE any initial grants/creation.
        // Callback receives whether initialization was already proven; true must forbid marker recreation.
        public static async Task<RetainedBootstrapResult<T>> BootstrapAsync<T>(IAccountLifecycleStore store,
            AccountOwner owner, string operationId, Func<bool, Task<T>> bootstrap)
        {
            if (owner == null || !owner.Valid || !Guid.TryParseExact(operationId, "N", out _)) return Result<T>("invalid");
            var bound = Copy(owner);
            try
            {
                var read = await store.ReadAsync();
                if (!Matches(read, bound)) return Result<T>("not_initialized");
                var record = Copy(read!.Record);
                if (record.State != AccountLifecycleState.Active) return Result<T>("deletion_pending");
                if (!string.IsNullOrEmpty(record.BootstrapPendingOperationId)) return Result<T>("pending");
                if (record.LastBootstrapOperationId == operationId) return Result<T>("already_applied");
                bool initialized = record.BootstrapInitialized;
                record.BootstrapPendingOperationId = operationId;
                string reserved = await store.WriteAsync(Copy(record), read.WriteLock);
                if (string.IsNullOrEmpty(reserved)) return Result<T>("conflict");
                T result = await bootstrap(initialized);
                record.BootstrapInitialized = true;
                record.BootstrapPendingOperationId = "";
                record.LastBootstrapOperationId = operationId;
                if (string.IsNullOrEmpty(await store.WriteAsync(Copy(record), reserved))) return Result<T>("pending");
                return new RetainedBootstrapResult<T> { Status = "applied", Value = result };
            }
            catch (Exception) { return Result<T>("pending"); }
        }

        // Preparation only, no endpoint invokes this. Does not submit deletion or revoke providers.
        // Once persisted, Deleting/Deleted are never reset to Active by startup or ordinary recovery.
        public static async Task<string> PrepareDeletionAsync(IAccountLifecycleStore store, DeletionIdentity identity,
            bool mutationRoutesVerifiedClosed)
        {
            if (identity == null || !identity.Valid) return "invalid";
            if (!mutationRoutesVerifiedClosed) return "unavailable";
            var bound = Copy(identity);
            var owner = new AccountOwner { ProjectId = bound.ProjectId, EnvironmentId = bound.EnvironmentId, PlayerId = bound.PlayerId };
            try
            {
                var read = await store.ReadAsync();
                if (!Matches(read, owner)) return "not_initialized";
                var record = Copy(read!.Record);
                if (record.Deletion != null)
                    return record.Deletion.Identity.Matches(bound) ? "check_status" : "different_operation";
                if (!string.IsNullOrEmpty(record.BootstrapPendingOperationId)) return "unresolved_bootstrap";
                record.State = AccountLifecycleState.Deleting;
                record.Deletion = new DeletionRecord { Identity = bound, Phase = DeletionPhase.FencePending };
                return string.IsNullOrEmpty(await store.WriteAsync(record, read.WriteLock)) ? "conflict" : "prepared";
            }
            catch (Exception) { return "unknown"; }
        }
        private static RetainedBootstrapResult<T> Result<T>(string status) => new RetainedBootstrapResult<T> { Status = status };
    }

    // Adapts the existing finalization protocol to storage that survives player-data erasure.
    public sealed class RetainedDeletionCheckpointStore : IDeletionCheckpointStore
    {
        private readonly IAccountLifecycleStore store;
        public RetainedDeletionCheckpointStore(IAccountLifecycleStore store) { this.store = store; }
        public async Task<DeletionRead?> ReadAsync(DeletionIdentity identity)
        {
            if (identity == null || !identity.Valid) return null;
            var owner = new AccountOwner { ProjectId = identity.ProjectId, EnvironmentId = identity.EnvironmentId, PlayerId = identity.PlayerId };
            var read = await store.ReadAsync();
            if (!RetainedAccountLifecycle.Matches(read, owner) || read!.Record.Deletion == null ||
                !read.Record.Deletion.Identity.Matches(identity)) return null;
            return new DeletionRead { Record = RetainedAccountLifecycle.Copy(read.Record.Deletion), WriteLock = read.WriteLock };
        }
        public async Task<string> WriteAsync(DeletionRecord deletion, string expectedWriteLock)
        {
            if (deletion == null || !deletion.Valid || string.IsNullOrEmpty(expectedWriteLock)) return "";
            var read = await store.ReadAsync();
            var owner = new AccountOwner { ProjectId = deletion.Identity.ProjectId, EnvironmentId = deletion.Identity.EnvironmentId,
                PlayerId = deletion.Identity.PlayerId };
            if (!RetainedAccountLifecycle.Matches(read, owner) || read!.WriteLock != expectedWriteLock || read.Record.Deletion == null ||
                !read.Record.Deletion.Identity.Matches(deletion.Identity) || deletion.Phase < read.Record.Deletion.Phase ||
                (int)deletion.Phase > (int)read.Record.Deletion.Phase + 1) return "";
            var record = RetainedAccountLifecycle.Copy(read.Record);
            record.Deletion = RetainedAccountLifecycle.Copy(deletion);
            record.State = deletion.Phase == DeletionPhase.Complete ? AccountLifecycleState.Deleted : AccountLifecycleState.Deleting;
            return await store.WriteAsync(record, expectedWriteLock);
        }
    }
}
