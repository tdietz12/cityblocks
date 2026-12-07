using System.Text.Json;
using CityBlocks.CloudCode;

namespace CityBlocks.Tests;

public class AccountDeletionTests
{
    private static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
    private static DeletionIdentity Identity() => new() { ProjectId = "project", EnvironmentId = "development",
        PlayerId = "owner", OperationId = "0123456789abcdef0123456789abcdef" };

    private sealed class Store : IDeletionCheckpointStore
    {
        public DeletionRecord Record = new() { Identity = Identity(), Phase = DeletionPhase.FencePending };
        public int Reads, Writes, Revision = 1;
        public bool Conflict, ThrowBeforeWrite, ThrowAfterWrite, Missing;
        public Task<DeletionRead?> ReadAsync(DeletionIdentity identity)
        {
            Reads++;
            return Task.FromResult(Missing ? null : new DeletionRead { Record = Clone(Record), WriteLock = Revision.ToString() });
        }
        public Task<string> WriteAsync(DeletionRecord record, string expectedWriteLock)
        {
            Writes++;
            if (ThrowBeforeWrite) throw new IOException("not saved");
            if (Conflict || expectedWriteLock != Revision.ToString()) return Task.FromResult("");
            Record = Clone(record); Revision++;
            if (ThrowAfterWrite) throw new IOException("saved, return lost");
            return Task.FromResult(Revision.ToString());
        }
    }
    private sealed class Finalizer : IDeletionFinalizer
    {
        public DeletionCapabilities Capabilities { get; } = new() { CrossDeviceFence = true, ProviderCleanup = true,
            AssociatedDataErasure = true, PurchaseRetentionFinalization = true, AuthenticationErasure = true,
            PostAuthenticationRecovery = true };
        public int Submits, EvidenceReads, OperationReads;
        public bool Unresolved, ThrowSubmit, AcceptedOnly, NoEvidence, MutateOwner;
        public Store Store = null!;
        public DeletionPhase? WrongPhase;
        private DeletionEvidence? Evidence(DeletionRecord pending)
        {
            if (NoEvidence) return null;
            var identity = Clone(pending.Identity);
            if (MutateOwner) identity.PlayerId = "other";
            return new DeletionEvidence { Identity = identity, Completed = !AcceptedOnly, Phase = WrongPhase ?? pending.Phase switch
            {
                DeletionPhase.FencePending => DeletionPhase.FenceVerified,
                DeletionPhase.ProviderPending => DeletionPhase.ProviderVerified,
                DeletionPhase.DataPending => DeletionPhase.DataVerified,
                _ => DeletionPhase.Complete
            } };
        }
        public Task<bool> HasUnresolvedOperationsAsync(DeletionIdentity identity)
        { OperationReads++; return Task.FromResult(Unresolved); }
        public Task<DeletionEvidence?> SubmitAsync(DeletionRecord pending)
        {
            Submits++;
            Assert.That(Store.Record.Phase, Is.EqualTo(pending.Phase), "intent must be durable before submission");
            if (ThrowSubmit) throw new IOException("response lost");
            return Task.FromResult(Evidence(pending));
        }
        public Task<DeletionEvidence?> ReadEvidenceAsync(DeletionRecord pending)
        { EvidenceReads++; return Task.FromResult(Evidence(pending)); }
    }
    private Store store = null!;
    private Finalizer finalizer = null!;
    [SetUp] public void Setup() { store = new Store(); finalizer = new Finalizer { Store = store }; }

    [Test] public void BothLiveGatesRemainClosed()
    { Assert.That(AccountDeletion.LiveEnabled, Is.False); Assert.That(new DeletionCapabilities().Ready, Is.False); }

    [TestCase("CrossDeviceFence")][TestCase("ProviderCleanup")][TestCase("AssociatedDataErasure")]
    [TestCase("PurchaseRetentionFinalization")][TestCase("AuthenticationErasure")][TestCase("PostAuthenticationRecovery")]
    public async Task EveryCapabilityIsRequired(string capability)
    {
        typeof(DeletionCapabilities).GetProperty(capability)!.SetValue(finalizer.Capabilities, false);
        Assert.That((await AccountDeletion.FinalizeAsync(store, finalizer, Identity())).Status, Is.EqualTo("unavailable"));
        Assert.That(store.Reads + store.Writes + finalizer.Submits, Is.Zero);
    }

    [TestCase("ProjectId")][TestCase("EnvironmentId")][TestCase("PlayerId")][TestCase("OperationId")]
    public async Task DifferentIdentityCannotReadOrAdvanceAnOperation(string field)
    {
        var identity = Identity();
        typeof(DeletionIdentity).GetProperty(field)!.SetValue(identity, field == "OperationId" ? Guid.NewGuid().ToString("N") : "other");
        Assert.That((await AccountDeletion.FinalizeAsync(store, finalizer, identity)).Status, Is.EqualTo("not_initialized"));
        Assert.That((await AccountDeletion.StatusAsync(store, finalizer, identity)).Status, Is.EqualTo("not_found"));
        Assert.That(store.Writes + finalizer.Submits + finalizer.EvidenceReads, Is.Zero);
    }

    [TestCase(DeletionPhase.FencePending)][TestCase(DeletionPhase.ProviderPending)]
    [TestCase(DeletionPhase.DataPending)][TestCase(DeletionPhase.AuthenticationPending)]
    public async Task PendingRecoveryNeverResubmits(DeletionPhase phase)
    {
        store.Record.Phase = phase;
        Assert.That((await AccountDeletion.FinalizeAsync(store, finalizer, Identity())).Status, Is.AnyOf("verified", "complete"));
        Assert.That(finalizer.Submits, Is.Zero); Assert.That(finalizer.EvidenceReads, Is.EqualTo(1));
    }

    [TestCase(DeletionPhase.FencePending)][TestCase(DeletionPhase.FenceVerified)]
    [TestCase(DeletionPhase.ProviderPending)][TestCase(DeletionPhase.ProviderVerified)]
    [TestCase(DeletionPhase.DataPending)][TestCase(DeletionPhase.DataVerified)]
    [TestCase(DeletionPhase.AuthenticationPending)][TestCase(DeletionPhase.Complete)]
    public async Task StatusIsStrictlyReadOnly(DeletionPhase phase)
    {
        store.Record.Phase = phase;
        await AccountDeletion.StatusAsync(store, finalizer, Identity());
        Assert.That(store.Writes + finalizer.Submits + finalizer.OperationReads, Is.Zero);
        Assert.That(store.Record.Phase, Is.EqualTo(phase));
    }

    [Test] public async Task CompleteFixtureSequenceAndReplay()
    {
        for (int i = 0; i < 4; i++) await AccountDeletion.FinalizeAsync(store, finalizer, Identity());
        Assert.That(store.Record.Phase, Is.EqualTo(DeletionPhase.Complete));
        Assert.That(finalizer.Submits, Is.EqualTo(3)); // fence is pre-established, not guessed here
        int writes = store.Writes;
        Assert.That((await AccountDeletion.FinalizeAsync(store, finalizer, Identity())).Status, Is.EqualTo("complete"));
        Assert.That(store.Writes, Is.EqualTo(writes));
    }
    [Test] public async Task DuplicateBeginOnlyOffersStatus()
    {
        Assert.That((await AccountDeletion.BeginAsync(store, finalizer, Identity())).Status, Is.EqualTo("check_status"));
        Assert.That(store.Writes + finalizer.Submits, Is.Zero);
    }
    [Test] public async Task UnknownOrMissingAnchorIsNotCreated()
    {
        store.Missing = true;
        Assert.That((await AccountDeletion.FinalizeAsync(store, finalizer, Identity())).Status, Is.EqualTo("not_initialized"));
        Assert.That(store.Writes + finalizer.Submits, Is.Zero);
    }
    [Test] public async Task UnresolvedPurchasesOrDebitsBlockNextStage()
    {
        store.Record.Phase = DeletionPhase.FenceVerified; finalizer.Unresolved = true;
        Assert.That((await AccountDeletion.FinalizeAsync(store, finalizer, Identity())).Status, Is.EqualTo("unresolved_operations"));
        Assert.That(store.Writes + finalizer.Submits, Is.Zero);
    }
    [Test] public async Task CasConflictPreventsSubmission()
    {
        store.Record.Phase = DeletionPhase.ProviderVerified; store.Conflict = true;
        Assert.That((await AccountDeletion.FinalizeAsync(store, finalizer, Identity())).Status, Is.EqualTo("conflict"));
        Assert.That(finalizer.Submits, Is.Zero);
    }
    [TestCase(false)][TestCase(true)] public async Task UnknownCheckpointWriteNeverSubmits(bool saved)
    {
        store.Record.Phase = DeletionPhase.ProviderVerified;
        store.ThrowBeforeWrite = !saved; store.ThrowAfterWrite = saved;
        Assert.That((await AccountDeletion.FinalizeAsync(store, finalizer, Identity())).Status, Is.EqualTo("unknown"));
        Assert.That(finalizer.Submits, Is.Zero);
        Assert.That(store.Record.Phase, Is.EqualTo(saved ? DeletionPhase.DataPending : DeletionPhase.ProviderVerified));
    }
    [Test] public async Task LostTransportResponseRetainsPendingAndRecoveryReadsOnly()
    {
        store.Record.Phase = DeletionPhase.ProviderVerified; finalizer.ThrowSubmit = true;
        Assert.That((await AccountDeletion.FinalizeAsync(store, finalizer, Identity())).Status, Is.EqualTo("unknown"));
        Assert.That(store.Record.Phase, Is.EqualTo(DeletionPhase.DataPending));
        await AccountDeletion.StatusAsync(store, finalizer, Identity());
        await AccountDeletion.FinalizeAsync(store, finalizer, Identity());
        Assert.That(finalizer.Submits, Is.EqualTo(1));
        Assert.That(store.Record.Phase, Is.EqualTo(DeletionPhase.DataVerified));
    }
    [TestCase("accepted")][TestCase("missing")][TestCase("owner")][TestCase("phase")]
    public async Task IncompleteOrMismatchedProofCannotAdvance(string failure)
    {
        finalizer.AcceptedOnly = failure == "accepted"; finalizer.NoEvidence = failure == "missing";
        finalizer.MutateOwner = failure == "owner"; finalizer.WrongPhase = failure == "phase" ? DeletionPhase.Complete : null;
        Assert.That((await AccountDeletion.FinalizeAsync(store, finalizer, Identity())).Status, Is.EqualTo("pending"));
        Assert.That(store.Writes, Is.Zero);
    }
    [Test] public async Task CorruptRecordFailsClosed()
    {
        store.Record.Version = 99;
        Assert.That((await AccountDeletion.FinalizeAsync(store, finalizer, Identity())).Status, Is.EqualTo("not_initialized"));
        Assert.That(store.Writes + finalizer.Submits, Is.Zero);
    }
    [Test] public void InstalledApiDeletionSurfaceAudit()
    {
        var assembly = typeof(Unity.Services.CloudCode.Apis.IGameApiClient).Assembly;
        foreach (string name in new[] { "ICloudSaveDataApi", "ICloudSaveFilesApi", "IEconomyCurrenciesApi", "IEconomyInventoryApi", "IPlayerAuthenticationApi" })
        {
            var types = assembly.GetTypes().Where(t => t.IsInterface && t.Name == name).ToArray();
            Assert.That(types, Is.Not.Empty);
            foreach (var type in types)
                foreach (var method in type.GetMethods().Where(m => m.Name.Contains("Delete")))
                    TestContext.Out.WriteLine(type.FullName + "." + method);
            if (name == "IEconomyCurrenciesApi")
                Assert.That(types.SelectMany(t => t.GetMethods()).Any(m => m.Name.Contains("Delete")), Is.False,
                    "If SDK surface changes, re-audit full erasure; setting balance to zero is not deletion.");
        }
        Assert.That(typeof(AccountDeletion).GetMethods().SelectMany(m => m.GetCustomAttributes(false))
            .Any(a => a.GetType().Name.Contains("CloudCodeFunction")), Is.False);
    }
}
