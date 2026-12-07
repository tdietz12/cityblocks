using System;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    // Local preparation only: no CloudCodeFunction, API adapter, or registration is supplied.
    public enum DeletionPhase { FencePending, FenceVerified, ProviderPending, ProviderVerified,
        DataPending, DataVerified, AuthenticationPending, Complete }

    public sealed class DeletionIdentity
    {
        public string ProjectId { get; set; } = "";
        public string EnvironmentId { get; set; } = "";
        public string PlayerId { get; set; } = "";
        public string OperationId { get; set; } = "";
        public bool Valid => !string.IsNullOrWhiteSpace(ProjectId) && !string.IsNullOrWhiteSpace(EnvironmentId) &&
            !string.IsNullOrWhiteSpace(PlayerId) && Guid.TryParseExact(OperationId, "N", out _);
        public bool Matches(DeletionIdentity other) => other != null && Valid && other.Valid &&
            ProjectId == other.ProjectId && EnvironmentId == other.EnvironmentId &&
            PlayerId == other.PlayerId && OperationId == other.OperationId;
    }

    public sealed class DeletionRecord
    {
        public int Version { get; set; } = 1;
        public DeletionIdentity Identity { get; set; } = new DeletionIdentity();
        public DeletionPhase Phase { get; set; }
        public bool Valid => Version == 1 && Identity != null && Identity.Valid && Enum.IsDefined(typeof(DeletionPhase), Phase);
    }

    public sealed class DeletionRead
    {
        public DeletionRecord Record { get; set; } = new DeletionRecord();
        public string WriteLock { get; set; } = "";
    }

    public sealed class DeletionCapabilities
    {
        // All false by default. Each represents verified capability, not client consent.
        public bool CrossDeviceFence { get; set; }
        public bool ProviderCleanup { get; set; }
        public bool AssociatedDataErasure { get; set; }
        public bool PurchaseRetentionFinalization { get; set; }
        public bool AuthenticationErasure { get; set; }
        public bool PostAuthenticationRecovery { get; set; }
        public bool Ready => CrossDeviceFence && ProviderCleanup && AssociatedDataErasure &&
            PurchaseRetentionFinalization && AuthenticationErasure && PostAuthenticationRecovery;
    }

    public sealed class DeletionEvidence
    {
        public DeletionIdentity Identity { get; set; } = new DeletionIdentity();
        public DeletionPhase Phase { get; set; }
        // Request accepted (e.g. asynchronous Analytics deletion) is not completed erasure.
        public bool Completed { get; set; }
        public bool Matches(DeletionRecord record, DeletionPhase expected) => Completed &&
            Identity != null && Identity.Matches(record.Identity) && Phase == expected;
    }

    public sealed class DeletionResult
    {
        public string Status { get; set; } = "unavailable";
        public DeletionPhase? Phase { get; set; }
    }

    public interface IDeletionCheckpointStore
    {
        // Must survive service/player-data erasure. Never share a bucket scheduled for deletion.
        Task<DeletionRead?> ReadAsync(DeletionIdentity identity);
        // Requires an existing CAS anchor. No force overwrite or unsafe create-if-absent.
        Task<string> WriteAsync(DeletionRecord record, string expectedWriteLock);
    }

    public interface IDeletionFinalizer
    {
        DeletionCapabilities Capabilities { get; }
        // Must inspect trusted server operations, including pending/unattributed purchases.
        // Runs only after the durable cross-device fence has drained pre-existing writes.
        Task<bool> HasUnresolvedOperationsAsync(DeletionIdentity identity);
        // Fence must cover all mutation routes and drain in-flight writes before Completed evidence.
        Task<DeletionEvidence?> SubmitAsync(DeletionRecord pending);
        // Strictly reads retained evidence, including after Authentication no longer exists.
        Task<DeletionEvidence?> ReadEvidenceAsync(DeletionRecord pending);
    }

    public static class AccountDeletion
    {
        public static bool LiveEnabled => false;

        // No live caller exists. A future adapter must derive player/project/environment from trusted
        // context, not a client-supplied owner, and authenticate post-deletion status independently.
        public static async Task<DeletionResult> BeginAsync(IDeletionCheckpointStore store,
            IDeletionFinalizer finalizer, DeletionIdentity identity)
        {
            if (identity == null || !identity.Valid) return Result("invalid");
            if (!finalizer.Capabilities.Ready) return Result("unavailable");
            try
            {
                var read = await store.ReadAsync(identity);
                if (!Valid(read, identity)) return Result("not_initialized");
                // FencePending is an existing, trusted reservation for exactly this operation.
                // A duplicate begin is status-only; never resubmit a pending destructive request.
                return Result("check_status", read!.Record.Phase);
            }
            catch (Exception) { return Result("unknown"); }
        }

        // Explicit status recovery never submits or writes, even if evidence is completed.
        public static async Task<DeletionResult> StatusAsync(IDeletionCheckpointStore store,
            IDeletionFinalizer finalizer, DeletionIdentity identity)
        {
            if (identity == null || !identity.Valid) return Result("invalid");
            try
            {
                var read = await store.ReadAsync(identity);
                if (!Valid(read, identity)) return Result("not_found");
                var record = read!.Record;
                if (!IsPending(record.Phase)) return Result(record.Phase == DeletionPhase.Complete ? "complete" : "verified", record.Phase);
                var evidence = await finalizer.ReadEvidenceAsync(Copy(record));
                return evidence != null && evidence.Matches(record, Verified(record.Phase))
                    ? Result("evidence_available", record.Phase) : Result("pending", record.Phase);
            }
            catch (Exception) { return Result("unknown"); }
        }

        // Explicit finalization advances one stage per call. Pending stages only read evidence.
        // Initial fence submission/reservation is deliberately absent until race-free integration is proven.
        public static async Task<DeletionResult> FinalizeAsync(IDeletionCheckpointStore store,
            IDeletionFinalizer finalizer, DeletionIdentity identity)
        {
            if (identity == null || !identity.Valid) return Result("invalid");
            if (!finalizer.Capabilities.Ready) return Result("unavailable");
            try
            {
                var read = await store.ReadAsync(identity);
                if (!Valid(read, identity)) return Result("not_initialized");
                var record = Copy(read!.Record);
                if (record.Phase == DeletionPhase.Complete) return Result("complete", record.Phase);
                DeletionEvidence? evidence;
                DeletionPhase expected;
                string writeLock = read.WriteLock;
                if (IsPending(record.Phase))
                {
                    expected = Verified(record.Phase);
                    evidence = await finalizer.ReadEvidenceAsync(Copy(record));
                }
                else
                {
                    if (await finalizer.HasUnresolvedOperationsAsync(record.Identity)) return Result("unresolved_operations", record.Phase);
                    record.Phase = Pending(record.Phase);
                    expected = Verified(record.Phase);
                    // Persist intent before transport. CAS conflict/unknown outcome prevents submission.
                    writeLock = await store.WriteAsync(Copy(record), writeLock);
                    if (string.IsNullOrEmpty(writeLock)) return Result("conflict", record.Phase);
                    evidence = await finalizer.SubmitAsync(Copy(record));
                }
                if (evidence == null || !evidence.Matches(record, expected)) return Result("pending", record.Phase);
                record.Phase = expected;
                if (string.IsNullOrEmpty(await store.WriteAsync(Copy(record), writeLock))) return Result("conflict", record.Phase);
                return Result(expected == DeletionPhase.Complete ? "complete" : "verified", expected);
            }
            catch (Exception) { return Result("unknown"); }
        }

        private static bool Valid(DeletionRead? read, DeletionIdentity identity) => read != null &&
            read.Record != null && read.Record.Valid && read.Record.Identity.Matches(identity) && !string.IsNullOrEmpty(read.WriteLock);
        private static bool IsPending(DeletionPhase phase) => phase == DeletionPhase.FencePending ||
            phase == DeletionPhase.ProviderPending || phase == DeletionPhase.DataPending || phase == DeletionPhase.AuthenticationPending;
        private static DeletionPhase Pending(DeletionPhase phase) => phase switch
        {
            DeletionPhase.FenceVerified => DeletionPhase.ProviderPending,
            DeletionPhase.ProviderVerified => DeletionPhase.DataPending,
            DeletionPhase.DataVerified => DeletionPhase.AuthenticationPending,
            _ => throw new InvalidOperationException("No next deletion phase.")
        };
        private static DeletionPhase Verified(DeletionPhase phase) => phase switch
        {
            DeletionPhase.FencePending => DeletionPhase.FenceVerified,
            DeletionPhase.ProviderPending => DeletionPhase.ProviderVerified,
            DeletionPhase.DataPending => DeletionPhase.DataVerified,
            DeletionPhase.AuthenticationPending => DeletionPhase.Complete,
            _ => throw new InvalidOperationException("Not a pending deletion phase.")
        };
        private static DeletionRecord Copy(DeletionRecord record) => new DeletionRecord
        {
            Version = record.Version, Phase = record.Phase,
            Identity = new DeletionIdentity { ProjectId = record.Identity.ProjectId, EnvironmentId = record.Identity.EnvironmentId,
                PlayerId = record.Identity.PlayerId, OperationId = record.Identity.OperationId }
        };
        private static DeletionResult Result(string status, DeletionPhase? phase = null) => new DeletionResult { Status = status, Phase = phase };
    }
}
