using System.Reflection;
using System.Text.Json;
using CityBlocks.CloudCode;

namespace CityBlocks.Tests;

public class RetainedAccountLifecycleTests
{
    private const string BootstrapId = "11111111111111111111111111111111";
    private const string DeletionId = "22222222222222222222222222222222";
    private static AccountOwner Owner() => new() { ProjectId = "project", EnvironmentId = "development", PlayerId = "owner" };
    private static DeletionIdentity Deletion() => new() { ProjectId = "project", EnvironmentId = "development", PlayerId = "owner", OperationId = DeletionId };
    private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
    private sealed class Store : IAccountLifecycleStore
    {
        public string? Payload = JsonSerializer.Serialize(new AccountLifecycleRecord { Owner = Owner() });
        public int Version = 1, Writes, Reads;
        public bool LoseReservation, LoseCommit, SyncReads, Conflict;
        public bool PlayerMarkerExists, AuthenticationExists = true;
        private readonly TaskCompletionSource<bool> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public AccountLifecycleRecord Record => JsonSerializer.Deserialize<AccountLifecycleRecord>(Payload!)!;
        public async Task<AccountLifecycleRead?> ReadAsync()
        {
            if (Payload == null) return null;
            var read = new AccountLifecycleRead { Record = Record, WriteLock = Version.ToString() };
            int reads = Interlocked.Increment(ref Reads);
            if (SyncReads && reads <= 2) { if (reads == 2) gate.TrySetResult(true); await gate.Task; }
            return read;
        }
        public Task<string> WriteAsync(AccountLifecycleRecord record, string writeLock)
        {
            lock (gate)
            {
                Writes++;
                if (Conflict || writeLock != Version.ToString()) throw new InvalidOperationException("CAS conflict");
                Assert.That(record.Valid, Is.True, "stored lifecycle must remain structurally valid");
                Payload = JsonSerializer.Serialize(record); Version++;
                if (LoseReservation && Writes == 1 || LoseCommit && Writes == 2) throw new IOException("saved, response lost");
                return Task.FromResult(Version.ToString());
            }
        }
        public Store Reload() => new() { Payload = Payload, Version = Version,
            PlayerMarkerExists = PlayerMarkerExists, AuthenticationExists = AuthenticationExists };
    }
    private sealed class Finalizer : IDeletionFinalizer
    {
        public DeletionCapabilities Capabilities { get; } = new() { CrossDeviceFence = true, ProviderCleanup = true,
            AssociatedDataErasure = true, PurchaseRetentionFinalization = true, AuthenticationErasure = true, PostAuthenticationRecovery = true };
        public Store Store = null!;
        public Dictionary<DeletionPhase, DeletionEvidence> Evidence = new();
        public int Submits;
        private static DeletionPhase Verified(DeletionPhase phase) => phase switch
        {
            DeletionPhase.FencePending => DeletionPhase.FenceVerified,
            DeletionPhase.ProviderPending => DeletionPhase.ProviderVerified,
            DeletionPhase.DataPending => DeletionPhase.DataVerified,
            _ => DeletionPhase.Complete
        };
        public Task<bool> HasUnresolvedOperationsAsync(DeletionIdentity identity) => Task.FromResult(false);
        public Task<DeletionEvidence?> ReadEvidenceAsync(DeletionRecord pending) =>
            Task.FromResult(Evidence.TryGetValue(pending.Phase, out var proof) ? Copy(proof) : null);
        public Task<DeletionEvidence?> SubmitAsync(DeletionRecord pending)
        {
            Submits++;
            Assert.That(Store.Record.Deletion!.Phase, Is.EqualTo(pending.Phase));
            if (pending.Phase == DeletionPhase.DataPending) Store.PlayerMarkerExists = false;
            if (pending.Phase == DeletionPhase.AuthenticationPending) Store.AuthenticationExists = false;
            var proof = new DeletionEvidence { Identity = Copy(pending.Identity), Phase = Verified(pending.Phase), Completed = true };
            Evidence[pending.Phase] = Copy(proof);
            return Task.FromResult<DeletionEvidence?>(proof);
        }
    }
    public class ContextProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch
        {
            "get_ProjectId" => "project", "get_EnvironmentId" => "development", "get_PlayerId" => "owner",
            "get_ServiceToken" => "fixture-only-not-a-credential",
            _ => method.ReturnType.IsValueType ? Activator.CreateInstance(method.ReturnType) : null
        };
    }

    [Test] public void RetainedLifecycleAndDeletionLiveGatesRemainClosed()
    { Assert.That(RetainedAccountLifecycle.LiveEnabled, Is.False); Assert.That(AccountDeletion.LiveEnabled, Is.False); }
    [Test] public async Task LifecycleCasDenialCannotIssueGrantsOrPrepareDeletion()
    {
        var store = new Store { Conflict = true }; int grants = 0;
        var result = await RetainedAccountLifecycle.BootstrapAsync(store, Owner(), BootstrapId, initialized =>
        { grants++; return Task.FromResult(500); });
        Assert.That(result.Status, Is.EqualTo("pending")); Assert.That(grants, Is.Zero);
        Assert.That(await RetainedAccountLifecycle.PrepareDeletionAsync(store, Deletion(), true), Is.EqualTo("unknown"));
        Assert.That(store.Record.State, Is.EqualTo(AccountLifecycleState.Active)); Assert.That(store.Record.Deletion, Is.Null);
    }
    [Test] public async Task MissingAnchorIsNotInventedAndCannotIssueWelcomeGrants()
    {
        var store = new Store { Payload = null }; int grants = 0;
        var result = await RetainedAccountLifecycle.BootstrapAsync(store, Owner(), BootstrapId, initialized =>
        { grants++; return Task.FromResult(1); });
        Assert.That(result.Status, Is.EqualTo("not_initialized")); Assert.That(grants + store.Writes, Is.Zero);
        Assert.That(await RetainedAccountLifecycle.CanStartMutationAsync(store, Owner()), Is.False);
    }
    [TestCase("ProjectId")][TestCase("EnvironmentId")][TestCase("PlayerId")]
    public async Task WrongOwnerScopeCannotBootstrapPrepareOrReadDeletion(string field)
    {
        var store = new Store(); var owner = Owner(); typeof(AccountOwner).GetProperty(field)!.SetValue(owner, "other");
        int calls = 0;
        Assert.That((await RetainedAccountLifecycle.BootstrapAsync(store, owner, BootstrapId, initialized =>
        { calls++; return Task.FromResult(1); })).Status, Is.EqualTo("not_initialized"));
        var identity = Deletion(); typeof(DeletionIdentity).GetProperty(field)!.SetValue(identity, "other");
        Assert.That(await RetainedAccountLifecycle.PrepareDeletionAsync(store, identity, true), Is.EqualTo("not_initialized"));
        Assert.That(await new RetainedDeletionCheckpointStore(store).ReadAsync(identity), Is.Null);
        Assert.That(calls + store.Writes, Is.Zero);
    }
    [Test] public async Task InitialBootstrapIntentIsDurableBeforeMarkerCreationAndGrant()
    {
        var store = new Store(); int grants = 0;
        var result = await RetainedAccountLifecycle.BootstrapAsync(store, Owner(), BootstrapId, initialized =>
        {
            Assert.That(initialized, Is.False); Assert.That(store.Record.BootstrapPendingOperationId, Is.EqualTo(BootstrapId));
            Assert.That(store.PlayerMarkerExists, Is.False);
            store.PlayerMarkerExists = true; grants++; return Task.FromResult(500);
        });
        Assert.That(result.Status, Is.EqualTo("applied")); Assert.That(result.Value, Is.EqualTo(500));
        Assert.That(grants, Is.EqualTo(1)); Assert.That(store.Record.BootstrapInitialized, Is.True);
        Assert.That(store.Record.BootstrapPendingOperationId, Is.Empty);
        Assert.That(await RetainedAccountLifecycle.BootstrapStatusAsync(store.Reload(), Owner(), BootstrapId), Is.EqualTo("applied"));
    }
    [Test] public async Task DuplicateBootstrapOperationIsNotReissued()
    {
        var store = new Store(); int grants = 0;
        Func<bool, Task<int>> callback = initialized => { grants++; return Task.FromResult(500); };
        await RetainedAccountLifecycle.BootstrapAsync(store, Owner(), BootstrapId, callback);
        int writes = store.Writes;
        Assert.That((await RetainedAccountLifecycle.BootstrapAsync(store.Reload(), Owner(), BootstrapId, callback)).Status, Is.EqualTo("already_applied"));
        Assert.That(grants, Is.EqualTo(1)); Assert.That(store.Writes, Is.EqualTo(writes));
    }
    [Test] public async Task SubsequentBootstrapReceivesInitializedProofNotPermissionToRecreate()
    {
        var store = new Store();
        await RetainedAccountLifecycle.BootstrapAsync(store, Owner(), BootstrapId, initialized => Task.FromResult(1));
        var result = await RetainedAccountLifecycle.BootstrapAsync(store, Owner(), DeletionId, initialized =>
        { Assert.That(initialized, Is.True); return Task.FromResult(2); });
        Assert.That(result.Status, Is.EqualTo("applied")); Assert.That(store.Record.LastBootstrapOperationId, Is.EqualTo(DeletionId));
    }
    [Test] public async Task MissingPlayerMarkerAfterInitializationNeverPermitsWelcomeRegrant()
    {
        var store = new Store();
        await RetainedAccountLifecycle.BootstrapAsync(store, Owner(), BootstrapId, initialized =>
        { store.PlayerMarkerExists = true; return Task.FromResult(1); });
        store.PlayerMarkerExists = false; int grants = 0;
        var result = await RetainedAccountLifecycle.BootstrapAsync<int>(store, Owner(), DeletionId, initialized =>
        {
            if (initialized && !store.PlayerMarkerExists) throw new InvalidOperationException("marker gone; require recovery");
            grants++; return Task.FromResult(500);
        });
        Assert.That(result.Status, Is.EqualTo("pending")); Assert.That(grants, Is.Zero); Assert.That(store.PlayerMarkerExists, Is.False);
    }
    [Test] public async Task LostReservationPersistsAcrossRestartAndNeverSubmitsGrant()
    {
        var store = new Store { LoseReservation = true }; int grants = 0;
        Func<bool, Task<int>> callback = initialized => { grants++; return Task.FromResult(500); };
        await RetainedAccountLifecycle.BootstrapAsync(store, Owner(), BootstrapId, callback);
        var restarted = store.Reload(); int writes = restarted.Writes;
        Assert.That(await RetainedAccountLifecycle.BootstrapStatusAsync(restarted, Owner(), BootstrapId), Is.EqualTo("pending"));
        Assert.That((await RetainedAccountLifecycle.BootstrapAsync(restarted, Owner(), DeletionId, callback)).Status, Is.EqualTo("pending"));
        Assert.That(grants, Is.Zero); Assert.That(restarted.Writes, Is.EqualTo(writes));
    }
    [Test] public async Task LostGrantOutcomeCannotBeRetriedAfterRestartOrPlayerDataLoss()
    {
        var store = new Store(); int grants = 0;
        await RetainedAccountLifecycle.BootstrapAsync<int>(store, Owner(), BootstrapId, initialized =>
        { grants++; store.PlayerMarkerExists = true; throw new IOException("grant return lost"); });
        var restarted = store.Reload(); restarted.PlayerMarkerExists = false;
        await RetainedAccountLifecycle.BootstrapAsync(restarted, Owner(), DeletionId, initialized =>
        { grants++; return Task.FromResult(500); });
        Assert.That(grants, Is.EqualTo(1)); Assert.That(restarted.Record.BootstrapPendingOperationId, Is.EqualTo(BootstrapId));
        Assert.That(await RetainedAccountLifecycle.PrepareDeletionAsync(restarted, Deletion(), true), Is.EqualTo("unresolved_bootstrap"));
    }
    [Test] public async Task LostCompletionResponseRecoversReadOnlyWithoutGrantReplay()
    {
        var store = new Store { LoseCommit = true }; int grants = 0;
        await RetainedAccountLifecycle.BootstrapAsync(store, Owner(), BootstrapId, initialized =>
        { grants++; return Task.FromResult(500); });
        var restarted = store.Reload();
        Assert.That(await RetainedAccountLifecycle.BootstrapStatusAsync(restarted, Owner(), BootstrapId), Is.EqualTo("applied"));
        await RetainedAccountLifecycle.BootstrapAsync(restarted, Owner(), BootstrapId, initialized =>
        { grants++; return Task.FromResult(500); });
        Assert.That(grants, Is.EqualTo(1)); Assert.That(restarted.Writes, Is.Zero);
    }
    [Test] public async Task BootstrapVsDeletionCasRaceHasOnlyOneWinner()
    {
        var store = new Store { SyncReads = true }; int grants = 0;
        await Task.WhenAll(RetainedAccountLifecycle.BootstrapAsync(store, Owner(), BootstrapId, initialized =>
        { Interlocked.Increment(ref grants); return Task.FromResult(500); }),
            RetainedAccountLifecycle.PrepareDeletionAsync(store, Deletion(), true));
        Assert.That(store.Record.State == AccountLifecycleState.Deleting ? grants == 0 : grants == 1, Is.True);
        Assert.That(store.Record.Valid, Is.True);
    }
    [Test] public async Task ConcurrentInitialBootstrapsOnlyOneIssuesGrants()
    {
        var store = new Store { SyncReads = true }; int grants = 0;
        Func<bool, Task<int>> callback = initialized => { Interlocked.Increment(ref grants); return Task.FromResult(500); };
        await Task.WhenAll(RetainedAccountLifecycle.BootstrapAsync(store, Owner(), BootstrapId, callback),
            RetainedAccountLifecycle.BootstrapAsync(store, Owner(), DeletionId, callback));
        Assert.That(grants, Is.EqualTo(1));
    }
    [Test] public async Task UnverifiedMutationClosureCannotPrepareDeletion()
    {
        var store = new Store();
        Assert.That(await RetainedAccountLifecycle.PrepareDeletionAsync(store, Deletion(), false), Is.EqualTo("unavailable"));
        Assert.That(store.Writes, Is.Zero);
    }
    [Test] public async Task PreparedDeletionBlocksBootstrapBeforeAnyPlayerDataAccess()
    {
        var store = new Store();
        Assert.That(await RetainedAccountLifecycle.PrepareDeletionAsync(store, Deletion(), true), Is.EqualTo("prepared"));
        store.PlayerMarkerExists = false; int callbacks = 0;
        var result = await RetainedAccountLifecycle.BootstrapAsync(store.Reload(), Owner(), BootstrapId, initialized =>
        { callbacks++; return Task.FromResult(500); });
        Assert.That(result.Status, Is.EqualTo("deletion_pending")); Assert.That(callbacks, Is.Zero);
        Assert.That(await RetainedAccountLifecycle.CanStartMutationAsync(store, Owner()), Is.False);
    }
    [Test] public async Task DuplicatePrepareDoesNotOverwriteEvidenceOrChooseANewOperation()
    {
        var store = new Store(); await RetainedAccountLifecycle.PrepareDeletionAsync(store, Deletion(), true);
        int writes = store.Writes;
        Assert.That(await RetainedAccountLifecycle.PrepareDeletionAsync(store, Deletion(), true), Is.EqualTo("check_status"));
        var other = Deletion(); other.OperationId = BootstrapId;
        Assert.That(await RetainedAccountLifecycle.PrepareDeletionAsync(store, other, true), Is.EqualTo("different_operation"));
        Assert.That(store.Writes, Is.EqualTo(writes));
    }
    [Test] public async Task CheckpointAdapterRejectsStaleLocksRollbackAndSkippedCompletion()
    {
        var store = new Store(); await RetainedAccountLifecycle.PrepareDeletionAsync(store, Deletion(), true);
        var adapter = new RetainedDeletionCheckpointStore(store); var read = (await adapter.ReadAsync(Deletion()))!;
        var next = Copy(read.Record); next.Phase = DeletionPhase.FenceVerified;
        Assert.That(await adapter.WriteAsync(next, "stale"), Is.Empty);
        Assert.That(await adapter.WriteAsync(next, read.WriteLock), Is.Not.Empty);
        var latest = (await adapter.ReadAsync(Deletion()))!;
        Assert.That(await adapter.WriteAsync(read.Record, latest.WriteLock), Is.Empty);
        var skipped = Copy(latest.Record); skipped.Phase = DeletionPhase.Complete;
        Assert.That(await adapter.WriteAsync(skipped, latest.WriteLock), Is.Empty);
    }
    [Test] public async Task RetainedDeletionStatusSurvivesSimulatedPlayerAndAuthenticationErasure()
    {
        var store = new Store { PlayerMarkerExists = true };
        await RetainedAccountLifecycle.PrepareDeletionAsync(store, Deletion(), true);
        var adapter = new RetainedDeletionCheckpointStore(store); var finalizer = new Finalizer { Store = store };
        finalizer.Evidence[DeletionPhase.FencePending] = new DeletionEvidence
        { Identity = Deletion(), Phase = DeletionPhase.FenceVerified, Completed = true };
        for (int i = 0; i < 4; i++) await AccountDeletion.FinalizeAsync(adapter, finalizer, Deletion());
        Assert.That(store.Record.State, Is.EqualTo(AccountLifecycleState.Deleted));
        Assert.That(store.PlayerMarkerExists || store.AuthenticationExists, Is.False);
        var restarted = store.Reload(); var retained = new RetainedDeletionCheckpointStore(restarted);
        int submits = finalizer.Submits;
        Assert.That((await AccountDeletion.StatusAsync(retained, finalizer, Deletion())).Status, Is.EqualTo("complete"));
        Assert.That(finalizer.Submits, Is.EqualTo(submits)); Assert.That(restarted.Writes, Is.Zero);
        int grants = 0;
        Assert.That((await RetainedAccountLifecycle.BootstrapAsync(restarted, Owner(), BootstrapId, initialized =>
        { grants++; return Task.FromResult(500); })).Status, Is.EqualTo("deletion_pending"));
        Assert.That(grants, Is.Zero);
    }
    [TestCase(0)][TestCase(99)] public async Task WrongLifecycleSchemaVersionFailsClosed(int version)
    {
        var store = new Store(); var record = store.Record; record.Version = version; store.Payload = JsonSerializer.Serialize(record);
        Assert.That(await RetainedAccountLifecycle.CanStartMutationAsync(store, Owner()), Is.False);
        Assert.That(await RetainedAccountLifecycle.PrepareDeletionAsync(store, Deletion(), true), Is.EqualTo("not_initialized"));
        Assert.That(store.Writes, Is.Zero);
    }
    [Test] public async Task PendingStateWithoutValidDeletionProofIsNotInterpretedAsActive()
    {
        var store = new Store(); var record = store.Record; record.State = AccountLifecycleState.Deleted; store.Payload = JsonSerializer.Serialize(record);
        Assert.That(record.Valid, Is.False); Assert.That(await RetainedAccountLifecycle.CanStartMutationAsync(store, Owner()), Is.False);
    }
    [Test] public async Task ActiveMutationEligibilityIsReadOnlyAndRejectsPendingBootstrap()
    {
        var store = new Store(); Assert.That(await RetainedAccountLifecycle.CanStartMutationAsync(store, Owner()), Is.True);
        var record = store.Record; record.BootstrapPendingOperationId = BootstrapId; store.Payload = JsonSerializer.Serialize(record);
        Assert.That(await RetainedAccountLifecycle.CanStartMutationAsync(store, Owner()), Is.False); Assert.That(store.Writes, Is.Zero);
    }
    [Test] public void PrivateCustomNamespaceSeparatesOwnerProjectEnvironmentAndFitsServiceLimits()
    {
        var type = typeof(PlayerModule).Assembly.GetType("CityBlocks.CloudCode.PrivateLifecycleStore", true)!;
        var method = type.GetMethod("NamespaceFor", BindingFlags.Static | BindingFlags.NonPublic)!;
        string baseline = (string)method.Invoke(null, new object[] { Owner() })!;
        Assert.That(baseline.Length, Is.LessThanOrEqualTo(50)); Assert.That(baseline, Does.StartWith("cb_lifecycle_"));
        foreach (string field in new[] { "ProjectId", "EnvironmentId", "PlayerId" })
        { var owner = Owner(); typeof(AccountOwner).GetProperty(field)!.SetValue(owner, "other");
          Assert.That((string)method.Invoke(null, new object[] { owner })!, Is.Not.EqualTo(baseline)); }
    }
    [Test] public async Task ActualReadOnlyStoresRejectEveryWriteAndGrantBeforeAnyApiCall()
    {
        var assembly = typeof(PlayerModule).Assembly;
        var context = DispatchProxy.Create<Unity.Services.CloudCode.Core.IExecutionContext, ContextProxy>();
        var powerType = assembly.GetType("CityBlocks.CloudCode.PowerUpModule+Store", true)!;
        var power = (ICoinContinueStore)Activator.CreateInstance(powerType, new object?[] { null, context, "", true })!;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await power.WriteAsync(new PowerUpJournal(), "lock"));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await power.DecrementAsync("PU_DELETE"));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await power.DecrementCoinsAsync(500));
        var rewardType = assembly.GetType("CityBlocks.CloudCode.LevelRewardsModule+Store", true)!;
        var rewards = (ILevelRewardStore)Activator.CreateInstance(rewardType, new object?[] { null, context, true })!;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await rewards.WriteAsync(new PowerUpJournal(), "lock"));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await rewards.IncrementAsync("COINS", 500));
        await Task.CompletedTask;
    }
    [Test] public void PrivateStoreOwnerMetadataCannotRetargetTheNamespace()
    {
        var type = typeof(PlayerModule).Assembly.GetType("CityBlocks.CloudCode.PrivateLifecycleStore", true)!;
        var context = DispatchProxy.Create<Unity.Services.CloudCode.Core.IExecutionContext, ContextProxy>();
        var store = Activator.CreateInstance(type, new object?[] { null, context })!;
        var metadata = (AccountOwner)type.GetProperty("Owner")!.GetValue(store)!;
        metadata.PlayerId = "other";
        Assert.That(((AccountOwner)type.GetProperty("Owner")!.GetValue(store)!).PlayerId, Is.EqualTo("owner"));
    }
    [Test] public void BootstrapAndRecoveryCurrentSourceUsesTheRetainedGateWithoutChangingCurrentLanes()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "CityBlocksCCM"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null);
        string root = Path.Combine(dir!.FullName, "CityBlocksCCM/CityBlocks");
        string source = File.ReadAllText(Path.Combine(root, "PlayerModule.cs"));
        Assert.That(source, Does.Contain("if (!RetainedAccountLifecycle.LiveEnabled)"));
        Assert.That(source, Does.Contain("initialized => BootstrapJournalAsync(context, legacyPowerUps, !initialized, operationId)"));
        Assert.That(source, Does.Contain("if (!allowInitialization) throw new InvalidOperationException"));
        Assert.That(source, Does.Contain("CoinContinue.StatusAsync(new PowerUpModule.Store(gameApiClient, context, readOnly: true)"));
        string adapter = File.ReadAllText(Path.Combine(root, "PrivateLifecycleStore.cs"));
        Assert.That(adapter, Does.Contain("GetPrivateCustomItemsAsync")); Assert.That(adapter, Does.Contain("SetPrivateCustomItemAsync"));
        Assert.That(adapter, Does.Not.Contain("Delete"));
    }
}
