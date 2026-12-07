using System.Text.Json;
using CityBlocks.CloudCode;

namespace CityBlocks.Tests;

public class MutationFenceTests
{
    private const string Operation = "11111111111111111111111111111111";
    private const string Deletion = "22222222222222222222222222222222";
    private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
    private sealed class Store : ICoinContinueStore, ILevelRewardStore, IServerProgressStore
    {
        public PowerUpJournal Journal = new() { WelcomeGrantedAt = "existing" };
        public ServerProgressData? Progress;
        public int Version = 1, Writes, Debits, Credits, ProgressReads, ProgressWrites;
        public long Balance = 10000;
        public bool Conflict, LoseReservation, LoseCommit, LoseProgressResult, Missing, SyncReads;
        public int ProgressConflicts;
        private int reads;
        private readonly TaskCompletionSource<bool> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<JournalRead?> ReadAsync()
        {
            if (Missing) return null;
            var read = new JournalRead { Journal = Copy(Journal), WriteLock = Version.ToString() };
            if (SyncReads && Interlocked.Increment(ref reads) <= 2)
            {
                if (reads == 2) gate.TrySetResult(true);
                await gate.Task;
            }
            return read;
        }
        public Task<string> WriteAsync(PowerUpJournal journal, string writeLock)
        {
            lock (gate)
            {
                Writes++;
                if (Conflict || writeLock != Version.ToString()) throw new InvalidOperationException("CAS conflict");
                Journal = Copy(journal); Version++;
                if (LoseReservation && Writes == 1 || LoseCommit && Writes == 2) throw new IOException("return lost");
                return Task.FromResult(Version.ToString());
            }
        }
        public Task<long> ReadBalanceAsync(string currency) => Task.FromResult(Balance);
        public Task<long> DecrementAsync(string currency) { Debits++; return Task.FromResult(--Balance); }
        public Task<long> DecrementCoinsAsync(long amount) { Debits++; Balance -= amount; return Task.FromResult(Balance); }
        public Task<long> IncrementAsync(string currency, long amount) { Credits++; return Task.FromResult(amount); }
        async Task<ServerProgressRead> IServerProgressStore.ReadAsync()
        {
            await Task.CompletedTask; ProgressReads++;
            return new ServerProgressRead { Data = Progress == null ? null : Copy(Progress), WriteLock = Progress == null ? null : "progress-lock" };
        }
        public Task<bool> TrySaveAsync(ServerProgressData data, string? writeLock)
        {
            ProgressWrites++;
            if (ProgressConflicts-- > 0) { Progress = new ServerProgressData { highestUnlockedLevel = 30, completedLevels = new() { 29 } }; return Task.FromResult(false); }
            Progress = Copy(data);
            if (LoseProgressResult) throw new IOException("progress saved, return lost");
            return Task.FromResult(true);
        }
    }
    private static DeletionIdentity Identity() => new() { ProjectId = "project", EnvironmentId = "development", PlayerId = "owner", OperationId = Operation };
    private static ServerPurchaseRequest Purchase() => new() { OperationId = Operation, TransactionId = "transaction",
        ProductId = "cityblocks.bundle.small", EconomyId = "RMP_SMALL", AccountToken = Deletion,
        AppReceipt = "MAA=", LocalCost = 499, Currency = "USD" };
    private sealed class Verifier : IServerPurchaseVerifier
    {
        public bool Available { get; set; } = true;
        public bool Verified = true, WrongOwner, WrongHash;
        public int Calls;
        public TaskCompletionSource<bool>? Wait;
        public async Task<ServerPurchaseAuthorization?> VerifyBeforeGrantAsync(DeletionIdentity identity, ServerPurchaseRequest request)
        {
            Calls++;
            if (Wait != null) await Wait.Task;
            var bound = Copy(identity);
            if (WrongOwner) bound.PlayerId = "other";
            return new ServerPurchaseAuthorization { Identity = bound, VerifiedBeforeGrant = Verified,
                PayloadHash = WrongHash ? new string('a', 64) : AccountMutationFence.Hash(JsonSerializer.Serialize(request)) };
        }
    }
    private sealed class Redeemer : IServerPurchaseRedeemer
    {
        public int Grants;
        public bool LoseResponse, WrongTransaction;
        public ServerPurchaseRequest? Submitted;
        public Task<ServerPurchaseProof> RedeemAsync(ServerPurchaseRequest request)
        {
            Submitted = Copy(request); Grants++;
            if (LoseResponse) throw new IOException("grant outcome uncertain");
            return Task.FromResult(new ServerPurchaseProof { Verified = true, ProductId = request.ProductId,
                TransactionId = WrongTransaction ? "other" : request.TransactionId, VerifiedReceipt = "must-not-be-retained",
                Rewards = new()
                {
                    new ServerPurchaseReward { id = "COINS", amount = 2500 },
                    new ServerPurchaseReward { id = "PU_DELETE", amount = 3 },
                    new ServerPurchaseReward { id = "PU_LOOKAHEAD", amount = 3 },
                    new ServerPurchaseReward { id = "PU_LEVELUP", amount = 3 },
                    new ServerPurchaseReward { id = "PU_EXTRATURNS", amount = 3 }
                } });
        }
    }

    [Test] public void AllNewAndDeletionLiveGatesRemainClosed()
    {
        Assert.That(AccountMutationFence.LiveAcquisitionEnabled, Is.False);
        Assert.That(ProgressMutation.LiveEnabled, Is.False);
        Assert.That(PurchaseMutation.LiveEnabled, Is.False);
        Assert.That(AccountDeletion.LiveEnabled, Is.False);
    }
    [Test] public void LegacyJournalDefaultsPreserveExistingFields()
    {
        var journal = JsonSerializer.Deserialize<PowerUpJournal>("{\"WelcomeGrantedAt\":\"old\",\"DailyStreakDay\":4}")!;
        Assert.That(journal.WelcomeGrantedAt, Is.EqualTo("old")); Assert.That(journal.DailyStreakDay, Is.EqualTo(4));
        Assert.That(journal.ServerMutations, Is.Empty); Assert.That(journal.HasPendingOperation, Is.False);
    }
    [TestCase(false, true)][TestCase(true, false)][TestCase(false, false)]
    public async Task UnclosedLegacyWritersOrPurchaseOutcomesPreventAcquisition(bool legacyClosed, bool purchasesResolved)
    {
        var store = new Store();
        Assert.That(await AccountMutationFence.AcquireAsync(store, Deletion, legacyClosed, purchasesResolved), Is.EqualTo("unavailable"));
        Assert.That(store.Writes, Is.Zero);
    }
    [Test] public async Task FenceBlocksAllExistingSharedJournalMutationPaths()
    {
        var store = new Store();
        Assert.That(await AccountMutationFence.AcquireAsync(store, Deletion, true, true), Is.EqualTo("fenced"));
        int writes = store.Writes;
        await CoinContinue.BuyAsync(store, Operation, 1);
        await PowerUpUse.ExecuteAsync(store, EconomyIds.PowerUpCurrencies.Keys.First(),
            PowerUpUse.CreateUseId(DateTimeOffset.UtcNow), DateTimeOffset.UtcNow);
        await LevelRewardClaim.ExecuteAsync(store, RewardCatalog.Deployed, 1, DateTimeOffset.UtcNow);
        await DailyRewardClaim.ExecuteAsync(store, RewardCatalog.Deployed, DateTimeOffset.UtcNow);
        await DailyRewardMigration.ImportAsync(store, RewardCatalog.Deployed, 3, "2026-01-01", DateTimeOffset.UtcNow);
        var progress = await ProgressMutation.SynchronizeAsync(store, store, Operation, new ServerProgressData());
        Assert.That(progress.Status, Is.EqualTo("deletion_pending"));
        Assert.That(store.Writes, Is.EqualTo(writes)); Assert.That(store.Debits + store.Credits + store.ProgressWrites, Is.Zero);
    }
    [Test] public async Task FenceVsSpendCasRaceAllowsOnlyOneWinner()
    {
        var store = new Store { SyncReads = true };
        var fence = AccountMutationFence.AcquireAsync(store, Deletion, true, true);
        var spend = CoinContinue.BuyAsync(store, Operation, 1);
        await Task.WhenAll(fence, spend);
        bool fenced = !string.IsNullOrEmpty(store.Journal.DeletionOperationId);
        Assert.That(fenced ? store.Debits == 0 : store.Debits == 1, Is.True);
        Assert.That(fenced && store.Journal.ContinueClaims.Count > 0, Is.False);
    }
    [Test] public async Task FenceVsProgressCasRaceAllowsOnlyOneWinner()
    {
        var store = new Store { SyncReads = true };
        await Task.WhenAll(AccountMutationFence.AcquireAsync(store, Deletion, true, true),
            ProgressMutation.SynchronizeAsync(store, store, Operation, new ServerProgressData { highestUnlockedLevel = 5 }));
        bool fenced = !string.IsNullOrEmpty(store.Journal.DeletionOperationId);
        Assert.That(fenced ? store.ProgressWrites == 0 : store.ProgressWrites == 1, Is.True);
    }
    [Test] public async Task PendingGrantOrMigrationBlocksDeletionWithoutPruningHistory()
    {
        var store = new Store(); int calls = 0;
        await AccountMutationFence.ExecuteAsync<int>(store, Operation, "bootstrap_migration", AccountMutationFence.Hash("migration"), () =>
        { calls++; throw new IOException("grant outcome uncertain"); });
        Assert.That(await AccountMutationFence.AcquireAsync(store, Deletion, true, true), Is.EqualTo("unresolved_operations"));
        Assert.That(store.Journal.ServerMutations.Single().Status, Is.EqualTo("pending")); Assert.That(calls, Is.EqualTo(1));
    }
    [Test] public async Task AppliedHistorySurvivesFenceAndSameFenceIsReadOnlyReplay()
    {
        var store = new Store();
        await AccountMutationFence.ExecuteAsync(store, Operation, "test", AccountMutationFence.Hash("test"), () => Task.FromResult(7));
        Assert.That(await AccountMutationFence.AcquireAsync(store, Deletion, true, true), Is.EqualTo("fenced"));
        int writes = store.Writes;
        Assert.That(await AccountMutationFence.AcquireAsync(store, Deletion, true, true), Is.EqualTo("fenced"));
        Assert.That(await AccountMutationFence.AcquireAsync(store, Operation, true, true), Is.EqualTo("different_operation"));
        Assert.That(store.Writes, Is.EqualTo(writes)); Assert.That(store.Journal.ServerMutations.Single().ResultJson, Is.EqualTo("7"));
    }
    [Test] public async Task UnknownFenceWriteRecoversWithoutClearingOrOverwriting()
    {
        var store = new Store { LoseReservation = true };
        Assert.That(await AccountMutationFence.AcquireAsync(store, Deletion, true, true), Is.EqualTo("unknown"));
        int writes = store.Writes;
        Assert.That(await AccountMutationFence.AcquireAsync(store, Deletion, true, true), Is.EqualTo("fenced"));
        Assert.That(store.Writes, Is.EqualTo(writes));
    }
    [TestCase("continue")][TestCase("daily")][TestCase("level")][TestCase("powerup")][TestCase("starter")]
    public async Task EveryPendingJournalOperationBlocksFence(string kind)
    {
        var store = new Store();
        switch (kind)
        {
            case "continue": store.Journal.ContinueClaims.Add(new CoinContinueReceipt()); break;
            case "daily": store.Journal.DailyClaims.Add(new DailyRewardReceipt()); break;
            case "level": store.Journal.LevelClaims.Add(new LevelRewardReceipt()); break;
            case "powerup": store.Journal.Receipts.Add(new PowerUpReceipt()); break;
            default: store.Journal.Starter = new StarterClaimRecord { Status = "reserved" }; break;
        }
        Assert.That(await AccountMutationFence.AcquireAsync(store, Deletion, true, true), Is.EqualTo("unresolved_operations"));
        Assert.That(store.Writes, Is.Zero);
    }
    [Test] public async Task ReservationConflictNeverRunsTransport()
    {
        var store = new Store { Conflict = true }; int calls = 0;
        await AccountMutationFence.ExecuteAsync(store, Operation, "test", AccountMutationFence.Hash("test"), () => { calls++; return Task.FromResult(1); });
        Assert.That(calls, Is.Zero);
    }
    [TestCase(true, false)][TestCase(false, true)]
    public async Task LostReservationOrCommitNeverResubmits(bool reservation, bool commit)
    {
        var store = new Store { LoseReservation = reservation, LoseCommit = commit }; int calls = 0;
        string hash = AccountMutationFence.Hash("test");
        Func<Task<int>> mutate = () => { calls++; return Task.FromResult(1); };
        await AccountMutationFence.ExecuteAsync(store, Operation, "test", hash, mutate);
        await AccountMutationFence.ExecuteAsync(store, Operation, "test", hash, mutate);
        int writes = store.Writes;
        var status = await AccountMutationFence.StatusAsync<int>(store, Operation, "test", hash);
        Assert.That(calls, Is.EqualTo(reservation ? 0 : 1)); Assert.That(store.Writes, Is.EqualTo(writes));
        Assert.That(status.Status, Is.EqualTo(reservation ? "pending" : "applied"));
    }
    [Test] public async Task ReusedOperationWithDifferentPayloadOrKindCannotMutate()
    {
        var store = new Store(); string hash = AccountMutationFence.Hash("first");
        await AccountMutationFence.ExecuteAsync(store, Operation, "progress", hash, () => Task.FromResult(1));
        Assert.That((await AccountMutationFence.ExecuteAsync(store, Operation, "purchase", hash, () => Task.FromResult(2))).Status, Is.EqualTo("identity_mismatch"));
        Assert.That((await AccountMutationFence.ExecuteAsync(store, Operation, "progress", AccountMutationFence.Hash("second"), () => Task.FromResult(2))).Status, Is.EqualTo("identity_mismatch"));
        Assert.That(store.Writes, Is.EqualTo(2));
    }
    [Test] public async Task MissingOrCorruptJournalCannotCreateAReservationOrFence()
    {
        var store = new Store { Missing = true };
        Assert.That(await AccountMutationFence.AcquireAsync(store, Deletion, true, true), Is.EqualTo("not_initialized"));
        store.Missing = false; store.Journal.ServerMutations = null!;
        Assert.That(await AccountMutationFence.AcquireAsync(store, Deletion, true, true), Is.EqualTo("not_initialized"));
        Assert.That(store.Writes, Is.Zero);
    }
    [Test] public void ServerMergeMatchesExistingPermanentProgressRulesAndDoesNotMutateInput()
    {
        var a = new ServerProgressData { highestUnlockedLevel = 5, completedLevels = new() { 3, 1, 3, -1 }, endlessRecordScore = 20 };
        var b = new ServerProgressData { highestUnlockedLevel = 7, completedLevels = new() { 2 }, endlessRecordLevel = 4, levelTutorialComplete = true };
        string before = JsonSerializer.Serialize(a);
        var merged = ProgressMutation.Merge(a, b);
        Assert.That(merged.completedLevels, Is.EqualTo(new[] { 1, 2, 3 })); Assert.That(merged.highestUnlockedLevel, Is.EqualTo(7));
        Assert.That(merged.endlessRecordScore, Is.EqualTo(20)); Assert.That(merged.endlessRecordLevel, Is.EqualTo(4));
        Assert.That(merged.levelTutorialComplete, Is.True); Assert.That(JsonSerializer.Serialize(a), Is.EqualTo(before));
    }
    [Test] public async Task ProgressCasConflictRereadsAndMergesWithoutLosingRemoteLevels()
    {
        var store = new Store { ProgressConflicts = 1 };
        var result = await ProgressMutation.SynchronizeAsync(store, store, Operation, new ServerProgressData { highestUnlockedLevel = 5, completedLevels = new() { 4 } });
        Assert.That(result.Status, Is.EqualTo("applied")); Assert.That(result.Value!.highestUnlockedLevel, Is.EqualTo(30));
        Assert.That(result.Value.completedLevels, Is.EqualTo(new[] { 4, 29 })); Assert.That(store.ProgressReads, Is.EqualTo(2));
        int writes = store.ProgressWrites;
        await ProgressMutation.SynchronizeAsync(store, store, Operation, new ServerProgressData { highestUnlockedLevel = 5, completedLevels = new() { 4 } });
        Assert.That(store.ProgressWrites, Is.EqualTo(writes));
    }
    [Test] public async Task LostProgressWriteOutcomeIsRetainedAndNotRewritten()
    {
        var store = new Store { LoseProgressResult = true }; var snapshot = new ServerProgressData { highestUnlockedLevel = 5 };
        await ProgressMutation.SynchronizeAsync(store, store, Operation, snapshot);
        await ProgressMutation.SynchronizeAsync(store, store, Operation, snapshot);
        Assert.That(store.ProgressWrites, Is.EqualTo(1)); Assert.That(store.Journal.HasPendingOperation, Is.True);
    }
    [Test] public async Task ProgressCasExhaustionStaysPendingAfterThreeAttempts()
    {
        var store = new Store { ProgressConflicts = 3 };
        var result = await ProgressMutation.SynchronizeAsync(store, store, Operation, new ServerProgressData { highestUnlockedLevel = 50 });
        Assert.That(result.Status, Is.EqualTo("pending")); Assert.That(store.ProgressWrites, Is.EqualTo(3));
        Assert.That(store.Journal.HasPendingOperation, Is.True);
    }
    [TestCase("unavailable")][TestCase("unverified")][TestCase("owner")][TestCase("payload")]
    public async Task PreGrantAuthorizationFailureNeverReservesOrGrants(string reason)
    {
        var store = new Store(); var verifier = new Verifier { Available = reason != "unavailable", Verified = reason != "unverified",
            WrongOwner = reason == "owner", WrongHash = reason == "payload" }; var redeemer = new Redeemer();
        var result = await PurchaseMutation.RedeemAsync(store, verifier, redeemer, Identity(), Purchase());
        Assert.That(result.Status, Is.EqualTo("verification_unavailable")); Assert.That(store.Writes + redeemer.Grants, Is.Zero);
    }
    [Test] public async Task PurchaseReservationBlocksFenceUntilGrantOutcomeIsResolved()
    {
        var store = new Store(); var redeemer = new Redeemer { LoseResponse = true };
        await PurchaseMutation.RedeemAsync(store, new Verifier(), redeemer, Identity(), Purchase());
        await PurchaseMutation.RedeemAsync(store, new Verifier(), redeemer, Identity(), Purchase());
        Assert.That(redeemer.Grants, Is.EqualTo(1));
        Assert.That(await AccountMutationFence.AcquireAsync(store, Deletion, true, true), Is.EqualTo("unresolved_operations"));
    }
    [Test] public async Task VerifiedPurchaseReplayDoesNotGrantTwiceOrJournalRawReceipt()
    {
        var store = new Store(); var redeemer = new Redeemer(); var verifier = new Verifier();
        var result = await PurchaseMutation.RedeemAsync(store, verifier, redeemer, Identity(), Purchase());
        Assert.That(result.Status, Is.EqualTo("applied"));
        await PurchaseMutation.RedeemAsync(store, verifier, redeemer, Identity(), Purchase());
        Assert.That(redeemer.Grants, Is.EqualTo(1));
        string journal = JsonSerializer.Serialize(store.Journal);
        Assert.That(journal.Contains("must-not-be-retained"), Is.False); Assert.That(journal.Contains("MAA="), Is.False);
    }
    [Test] public async Task RequestAndIdentityAreFrozenBeforeVerifierAwait()
    {
        var store = new Store(); var wait = new TaskCompletionSource<bool>(); var verifier = new Verifier { Wait = wait };
        var redeemer = new Redeemer(); var identity = Identity(); var request = Purchase();
        var task = PurchaseMutation.RedeemAsync(store, verifier, redeemer, identity, request);
        request.TransactionId = "changed"; identity.PlayerId = "changed"; wait.SetResult(true);
        Assert.That((await task).Status, Is.EqualTo("applied")); Assert.That(redeemer.Submitted!.TransactionId, Is.EqualTo("transaction"));
    }
    [Test] public async Task WrongPostGrantTransactionKeepsPendingRatherThanClaimingSuccess()
    {
        var store = new Store(); var redeemer = new Redeemer { WrongTransaction = true };
        Assert.That((await PurchaseMutation.RedeemAsync(store, new Verifier(), redeemer, Identity(), Purchase())).Status, Is.EqualTo("pending"));
        Assert.That(store.Journal.HasPendingOperation, Is.True);
    }
    [TestCase("RMP_STARTER", "cityblocks.bundle.starter")][TestCase("legacy", "CityBlocks400Gems")]
    public async Task StarterAndLegacyProductsRemainUnsupported(string economy, string product)
    {
        var request = Purchase(); request.EconomyId = economy; request.ProductId = product;
        var store = new Store(); var redeemer = new Redeemer();
        Assert.That((await PurchaseMutation.RedeemAsync(store, new Verifier(), redeemer, Identity(), request)).Status, Is.EqualTo("invalid"));
        Assert.That(store.Writes + redeemer.Grants, Is.Zero);
    }
    [Test] public void ClientPreparationGatesAndLegacyDirectLanesArePreservedInCurrentSource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Assets"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null);
        string helper = File.ReadAllText(Path.Combine(dir!.FullName, "Assets/Scripts/Services/ServerMutationPreparation.cs"));
        Assert.That(helper, Does.Contain("ProgressWritesEnabled => false")); Assert.That(helper, Does.Contain("PurchaseWritesEnabled => false"));
        Assert.That(helper, Does.Contain("recovery ? \"GetFencedProgressStatus\" : \"SynchronizeProgress\""));
        string purchases = File.ReadAllText(Path.Combine(dir.FullName, "Assets/Scripts/Services/ApplePurchaseRecovery.cs"));
        Assert.That(purchases, Does.Contain("RedeemAppleAppStorePurchaseAsync("));
        Assert.That(purchases, Does.Contain("!string.IsNullOrEmpty(entry.serverOperationId) || ServerMutationPreparation.PurchaseWritesEnabled"));
        string progress = File.ReadAllText(Path.Combine(dir.FullName, "Assets/Scripts/Services/CloudProgressService.cs"));
        Assert.That(progress, Does.Contain(": await SynchronizeCoreAsync(snapshot, ReadAsync, TrySaveAsync, isOwner)"));
    }
}
