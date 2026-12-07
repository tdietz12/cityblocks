using System.Text.Json;
using CityBlocks.CloudCode;

namespace CityBlocks.Tests;

public class ManualDeletionRequestsTests
{
    private const string Operation = "11111111111111111111111111111111";
    private const string OtherOperation = "22222222222222222222222222222222";
    private static AccountOwner Owner() => new() { ProjectId = "project", EnvironmentId = "development", PlayerId = "owner" };
    private sealed class Store : IManualDeletionQueueStore
    {
        public ManualDeletionQueue Queue = new();
        public int Version = 1, Writes, Reads;
        public bool Missing, Conflict, LoseResponse, SyncReads;
        private readonly TaskCompletionSource<bool> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
        public async Task<ManualDeletionQueueRead?> ReadAsync()
        {
            if (Missing) return null;
            var read = new ManualDeletionQueueRead { Queue = Copy(Queue), WriteLock = Version.ToString() };
            int count = Interlocked.Increment(ref Reads);
            if (SyncReads && count <= 2) { if (count == 2) gate.TrySetResult(true); await gate.Task; }
            return read;
        }
        public Task<string> WriteAsync(ManualDeletionQueue queue, string expectedWriteLock)
        {
            lock (gate)
            {
                Writes++;
                if (Conflict || expectedWriteLock != Version.ToString()) throw new InvalidOperationException("CAS conflict");
                Queue = Copy(queue); Version++;
                if (LoseResponse) throw new IOException("saved, reply lost");
                return Task.FromResult(Version.ToString());
            }
        }
    }
    [Test] public void ManualSubmissionIsProductionScopedAndHasNoDeletionTransport()
    {
        Assert.That(ManualDeletionRequests.IsEnabledFor("59df1639-a463-491f-8463-f5c8050ff1a0", "1d180f4b-47aa-4b56-b5ce-92ac83466f57"), Is.True);
        Assert.That(ManualDeletionRequests.IsEnabledFor("59df1639-a463-491f-8463-f5c8050ff1a0", "d2bd855b-8d2a-415c-85cc-ce00b5220dd9"), Is.False);
        Assert.That(typeof(IManualDeletionQueueStore).GetMethods().Select(m => m.Name), Is.EquivalentTo(new[] { "ReadAsync", "WriteAsync" }));
    }
    [Test] public async Task RequestHasExactlyThreeDayDeadlineInUtc()
    {
        var store = new Store(); var now = new DateTimeOffset(2026, 12, 30, 23, 0, 0, TimeSpan.FromHours(-5));
        var response = await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "analytics-install", now);
        Assert.That(response.Status, Is.EqualTo("received")); Assert.That(response.Request!.PlayerId, Is.EqualTo("owner"));
        Assert.That(DateTimeOffset.Parse(response.Request.RequestedAtUtc), Is.EqualTo(now.ToUniversalTime()));
        Assert.That(DateTimeOffset.Parse(response.Request.DueAtUtc), Is.EqualTo(now.ToUniversalTime().AddDays(3)));
        Assert.That(DateTimeOffset.Parse(response.Request.DueAtUtc).Offset, Is.EqualTo(TimeSpan.Zero));
        Assert.That(response.Request.AnalyticsUserId, Is.EqualTo("analytics-install"));
    }
    [Test] public async Task ExplicitReplayNeverDuplicatesOrExtendsDeadline()
    {
        var store = new Store(); var now = DateTimeOffset.UtcNow;
        await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "original", now);
        int writes = store.Writes;
        var repeat = await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "changed", now.AddDays(1));
        Assert.That(store.Queue.Requests, Has.Count.EqualTo(1)); Assert.That(store.Writes, Is.EqualTo(writes));
        Assert.That(repeat.Request!.AnalyticsUserId, Is.EqualTo("original"));
        Assert.That(DateTimeOffset.Parse(repeat.Request.DueAtUtc), Is.EqualTo(now.AddDays(3)));
    }
    [Test] public async Task SameAccountOnAnotherDeviceReceivesCanonicalCase()
    {
        var store = new Store(); await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "", DateTimeOffset.UtcNow);
        var other = await ManualDeletionRequests.SubmitAsync(store, Owner(), OtherOperation, "", DateTimeOffset.UtcNow);
        Assert.That(other.Status, Is.EqualTo("received")); Assert.That(other.Request!.OperationId, Is.EqualTo(Operation));
        Assert.That(store.Queue.Requests, Has.Count.EqualTo(1)); Assert.That(store.Writes, Is.EqualTo(1));
    }
    [Test] public async Task LostQueueWriteReplyIsRecoveredByReadOnlyStatus()
    {
        var store = new Store { LoseResponse = true };
        Assert.That((await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "", DateTimeOffset.UtcNow)).Status, Is.EqualTo("check_status"));
        int writes = store.Writes;
        Assert.That((await ManualDeletionRequests.StatusAsync(store, Owner(), Operation)).Status, Is.EqualTo("received"));
        Assert.That(store.Writes, Is.EqualTo(writes));
        Assert.That((await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "", DateTimeOffset.UtcNow)).Status, Is.EqualTo("received"));
        Assert.That(store.Writes, Is.EqualTo(writes));
    }
    [Test] public async Task ConcurrentDuplicateRequestsUseOneCasSlot()
    {
        var store = new Store { SyncReads = true };
        await Task.WhenAll(ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "", DateTimeOffset.UtcNow),
            ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "", DateTimeOffset.UtcNow));
        Assert.That(store.Queue.Requests, Has.Count.EqualTo(1));
        Assert.That((await ManualDeletionRequests.StatusAsync(store, Owner(), Operation)).Status, Is.EqualTo("received"));
    }
    [TestCase("ProjectId")][TestCase("EnvironmentId")][TestCase("PlayerId")]
    public async Task StatusNeverReturnsAnotherOwnersCase(string field)
    {
        var store = new Store(); await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "", DateTimeOffset.UtcNow);
        var other = Owner(); typeof(AccountOwner).GetProperty(field)!.SetValue(other, "other");
        var response = await ManualDeletionRequests.StatusAsync(store, other, Operation);
        Assert.That(response.Status, Is.EqualTo("not_found")); Assert.That(response.Request, Is.Null);
        Assert.That(store.Writes, Is.EqualTo(1));
    }
    [Test] public async Task OperationIdCannotBeReusedByAnotherAccount()
    {
        var store = new Store(); await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "", DateTimeOffset.UtcNow);
        var other = Owner(); other.PlayerId = "other";
        Assert.That((await ManualDeletionRequests.SubmitAsync(store, other, Operation, "", DateTimeOffset.UtcNow)).Status, Is.EqualTo("identity_mismatch"));
        Assert.That(store.Queue.Requests, Has.Count.EqualTo(1));
    }
    [Test] public async Task MissingOrInvalidQueueIsNeverCreatedOrOverwritten()
    {
        var store = new Store { Missing = true };
        Assert.That((await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "", DateTimeOffset.UtcNow)).Status, Is.EqualTo("unavailable"));
        Assert.That(store.Writes, Is.Zero);
        store.Missing = false; store.Queue.Version = 99;
        Assert.That((await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "", DateTimeOffset.UtcNow)).Status, Is.EqualTo("unavailable"));
        Assert.That(store.Writes, Is.Zero);
    }
    [Test] public async Task ExplicitCasDenialKeepsQueueUnchanged()
    {
        var store = new Store { Conflict = true };
        Assert.That((await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "", DateTimeOffset.UtcNow)).Status, Is.EqualTo("check_status"));
        Assert.That(store.Queue.Requests, Is.Empty);
    }
    [Test] public async Task QueueFullDoesNotDiscardAnOlderRequest()
    {
        var store = new Store(); var now = DateTimeOffset.UtcNow;
        for (int i = 0; i < 256; i++) store.Queue.Requests.Add(new ManualDeletionRequest
        { ProjectId = "project", EnvironmentId = "development", PlayerId = "owner" + i, OperationId = Guid.NewGuid().ToString("N"),
            RequestedAtUtc = now.ToString("o"), DueAtUtc = now.AddDays(3).ToString("o") });
        Assert.That((await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "", now)).Status, Is.EqualTo("queue_full"));
        Assert.That(store.Queue.Requests, Has.Count.EqualTo(256)); Assert.That(store.Writes, Is.Zero);
    }
    [Test] public async Task MissingStatusDoesNotClaimDeletionCompleted()
    {
        var store = new Store(); await ManualDeletionRequests.SubmitAsync(store, Owner(), Operation, "", DateTimeOffset.UtcNow);
        store.Queue.Requests.Clear(); int writes = store.Writes;
        var status = await ManualDeletionRequests.StatusAsync(store, Owner(), Operation);
        Assert.That(status.Status, Is.EqualTo("not_found")); Assert.That(status.Request, Is.Null); Assert.That(store.Writes, Is.EqualTo(writes));
    }
    [TestCase("bad")][TestCase("")]
    public async Task InvalidOperationNeverWrites(string operation)
    {
        var store = new Store();
        Assert.That((await ManualDeletionRequests.SubmitAsync(store, Owner(), operation, "", DateTimeOffset.UtcNow)).Status, Is.EqualTo("invalid"));
        Assert.That(store.Writes, Is.Zero);
    }
}
