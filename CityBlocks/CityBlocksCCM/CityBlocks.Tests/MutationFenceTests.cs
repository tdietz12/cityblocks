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
    public class ContextProxy : System.Reflection.DispatchProxy
    {
        public string PlayerId = "owner";
        public string ProjectId = "project";
        public string EnvironmentId = "development";
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args) => method!.Name switch
        {
            "get_ProjectId" => ProjectId,
            "get_EnvironmentId" => EnvironmentId,
            "get_PlayerId" => PlayerId,
            // Any unexpected dependency use fails rather than reaching a live service.
            _ => throw new InvalidOperationException("Unexpected context access: " + method.Name)
        };
    }

    [Test] public void MigrationGatesRemainClosedAndAppleFulfillmentRemainsEnabled()
    {
        Assert.That(AccountMutationFence.LiveAcquisitionEnabled, Is.False);
        Assert.That(ProgressMutation.LiveEnabled, Is.False);
        Assert.That(PurchaseMutation.LiveEnabled, Is.True);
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
    private const string PurchaseProject = "59df1639-a463-491f-8463-f5c8050ff1a0";
    private const string PurchaseDevelopment = "d2bd855b-8d2a-415c-85cc-ce00b5220dd9";
    private const string PurchaseProduction = "1d180f4b-47aa-4b56-b5ce-92ac83466f57";
    private const string PurchaseProduct = "cityblocks.noads";
    private const string PurchaseTransaction = "123456789";
    private const string PurchaseToken = "96b00000-0000-4000-8000-000000000001";

    [TestCase(PurchaseProject, "other")]
    [TestCase("other", PurchaseProduction)]
    public void AppleEndpointsRejectOtherProjectsAndEnvironments(string project, string environment)
    {
        var context = NewPurchaseContext(project, environment);
        var module = new PurchaseMutationModule(null!);
        Assert.That(Assert.Throws<InvalidOperationException>(() => module.GetApplePurchaseAccountToken(context))!.Message,
            Is.EqualTo("Purchase project/environment mismatch."));
        Assert.Throws<InvalidOperationException>(() => module.GetFencedApplePurchaseStatus(context, Operation, PurchaseTransaction, PurchaseProduct));
        Assert.Throws<InvalidOperationException>(() => module.RedeemFencedApplePurchase(context, new ServerPurchaseRequest()));
    }

    [TestCase(PurchaseDevelopment)]
    [TestCase(PurchaseProduction)]
    public async Task AppleEndpointsAcceptTheIntendedEnvironmentAndRejectMalformedRequests(string environment)
    {
        var context = NewPurchaseContext(PurchaseProject, environment);
        var module = new PurchaseMutationModule(null!);
        var status = await module.GetFencedApplePurchaseStatus(context, "invalid", PurchaseTransaction, PurchaseProduct);
        Assert.That(status.Status, Is.EqualTo("invalid"));
        Assert.That(status.Value, Is.Null);
        Assert.That(status.Replay, Is.False);
        Assert.That((await module.RedeemFencedApplePurchase(context, null!)).Status, Is.EqualTo("invalid"));
        var request = new ServerPurchaseRequest { OperationId = Operation, TransactionId = PurchaseTransaction,
            ProductId = PurchaseProduct, EconomyId = "wrong" };
        var result = await module.RedeemFencedApplePurchase(context, request);
        Assert.That(result.Status, Is.EqualTo("unsupported_product"));
        Assert.That(result.Value, Is.Null);
    }

    [Test]
    public async Task AppleStatusDoesNotWriteGrantOrReadThePurchaseDefinition()
    {
        var store = new PurchaseStore();
        var result = await ApplePurchaseFulfillment.StatusAsync(store, Operation, PurchaseTransaction, PurchaseProduct);
        Assert.That(result.Status, Is.EqualTo("not_found"));
        Assert.That(result.Value, Is.Null);
        Assert.That(store.Reads, Is.EqualTo(1));
        Assert.That(store.DefinitionReads + store.Writes + store.Grants, Is.Zero);
    }

    [TestCase("", PurchaseToken, "verification_unavailable")]
    [TestCase("invalid-apple-jws", PurchaseToken, "not_found")]
    [TestCase("invalid-apple-jws", "96b00000-0000-4000-8000-000000000002", "account_token_mismatch")]
    public async Task AppleRedemptionCannotGrantWithoutAValidAccountBoundTransaction(string signedTransaction, string accountToken, string expected)
    {
        var store = new PurchaseStore();
        var request = new ServerPurchaseRequest { OperationId = Operation, TransactionId = PurchaseTransaction,
            ProductId = PurchaseProduct, EconomyId = "RMP_NOADS", AccountToken = accountToken, SignedTransaction = signedTransaction };
        string before = JsonSerializer.Serialize(request);
        var result = await ApplePurchaseFulfillment.RedeemAsync(store, request, DateTimeOffset.UnixEpoch);
        Assert.That(result.Status, Is.EqualTo(expected));
        Assert.That(result.Value, Is.Null);
        Assert.That(result.Replay, Is.False);
        Assert.That(store.DefinitionReads + store.Writes + store.Grants, Is.Zero);
        Assert.That(store.Journal.ServerMutations, Is.Empty);
        Assert.That(JsonSerializer.Serialize(request), Is.EqualTo(before));
    }

    private static Unity.Services.CloudCode.Core.IExecutionContext NewPurchaseContext(string project, string environment)
    {
        var context = System.Reflection.DispatchProxy.Create<Unity.Services.CloudCode.Core.IExecutionContext, ContextProxy>();
        var proxy = (ContextProxy)(object)context;
        proxy.ProjectId = project;
        proxy.EnvironmentId = environment;
        return context;
    }

    private sealed class PurchaseStore : IApplePurchaseStore
    {
        public string Owner => "owner";
        public string Environment => PurchaseDevelopment;
        public bool Development => true;
        public int Reads, DefinitionReads, Writes, Grants;
        public PowerUpJournal Journal { get; } = new() { ApplePurchaseAccountToken = PurchaseToken };
        public Task<JournalRead?> ReadAsync()
        {
            Reads++;
            return Task.FromResult<JournalRead?>(new JournalRead { Journal = Copy(Journal), WriteLock = "lock" });
        }
        public Task<string> WriteAsync(PowerUpJournal journal, string writeLock) { Writes++; throw new InvalidOperationException(); }
        public Task<ServerPurchaseDefinition> ReadDefinitionAsync(string economyId) { DefinitionReads++; throw new InvalidOperationException(); }
        public Task GrantCurrencyAsync(string currencyId, int amount) { Grants++; throw new InvalidOperationException(); }
        public Task GrantInventoryAsync(string inventoryId, string transactionId) { Grants++; throw new InvalidOperationException(); }
        public Task<long> ReadBalanceAsync(string currencyId) => throw new InvalidOperationException();
        public Task<long> DecrementAsync(string currencyId) => throw new InvalidOperationException();
    }

    [Test] public async Task RetainedBootstrapStatusRemainsUnavailableWithoutApiAccess()
    {
        var context = System.Reflection.DispatchProxy.Create<Unity.Services.CloudCode.Core.IExecutionContext, ContextProxy>();
        Assert.That(await new PlayerModule(null!, null!).GetRetainedBootstrapStatus(context), Is.EqualTo("unavailable"));
    }

    [TestCase("")][TestCase(null)]
    public void RetainedEndpointsRejectUnsignedContextsBeforeDependencies(string? playerId)
    {
        var context = NewPurchaseContext(PurchaseProject, PurchaseDevelopment);
        ((ContextProxy)(object)context).PlayerId = playerId!;
        var module = new PurchaseMutationModule(null!);
        Assert.That(Assert.Throws<InvalidOperationException>(() => module.GetApplePurchaseAccountToken(context))!.Message,
            Is.EqualTo("A signed-in player is required."));
        Assert.Throws<InvalidOperationException>(() => module.GetFencedApplePurchaseStatus(context, Operation, PurchaseTransaction, PurchaseProduct));
        Assert.Throws<InvalidOperationException>(() => module.RedeemFencedApplePurchase(context, new ServerPurchaseRequest()));
        Assert.Throws<InvalidOperationException>(() => new PlayerModule(null!, null!).GetRetainedBootstrapStatus(context));
    }

    [Test] public void GameplayManualOwnerContractKeepsItsSerializedScopeAndComparisons()
    {
        var owner = new AccountOwner { ProjectId = "project", EnvironmentId = "development", PlayerId = "owner" };
        Assert.That(owner.Valid, Is.True); Assert.That(owner.Matches(Copy(owner)), Is.True);
        Assert.That(owner.Matches(null), Is.False);
        Assert.That(typeof(AccountOwner).GetProperties().Select(p => p.Name),
            Is.EquivalentTo(new[] { "ProjectId", "EnvironmentId", "PlayerId", "Valid" }));
        foreach (string field in new[] { "ProjectId", "EnvironmentId", "PlayerId" })
        {
            var other = Copy(owner); typeof(AccountOwner).GetProperty(field)!.SetValue(other, "other");
            Assert.That(owner.Matches(other), Is.False);
            typeof(AccountOwner).GetProperty(field)!.SetValue(other, "");
            Assert.That(other.Valid, Is.False); Assert.That(owner.Matches(other), Is.False);
        }
    }

    // Moved from the retired lifecycle suite: these protect active status-only recovery stores.
    [Test] public void ActualReadOnlyStoresRejectEveryWriteAndGrantBeforeAnyApiCall()
    {
        var assembly = typeof(PlayerModule).Assembly;
        var context = System.Reflection.DispatchProxy.Create<Unity.Services.CloudCode.Core.IExecutionContext, ContextProxy>();
        var powerType = assembly.GetType("CityBlocks.CloudCode.PowerUpModule+Store", true)!;
        var power = (ICoinContinueStore)Activator.CreateInstance(powerType, new object?[] { null, context, "", true })!;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await power.WriteAsync(new PowerUpJournal(), "lock"));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await power.DecrementAsync("PU_DELETE"));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await power.DecrementCoinsAsync(500));
        var rewardType = assembly.GetType("CityBlocks.CloudCode.LevelRewardsModule+Store", true)!;
        var rewards = (ILevelRewardStore)Activator.CreateInstance(rewardType, new object?[] { null, context, true })!;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await rewards.WriteAsync(new PowerUpJournal(), "lock"));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await rewards.IncrementAsync("COINS", 500));
    }

    [Test] public async Task ManualMutationGuardRetainsEnvironmentGateAndFailsClosedForUnavailableProductionQueue()
    {
        var context = System.Reflection.DispatchProxy.Create<Unity.Services.CloudCode.Core.IExecutionContext, ContextProxy>();
        var guard = typeof(PlayerModule).Assembly.GetType("CityBlocks.CloudCode.AccountLifecycleGuard", true)!
            .GetMethod("EnsureMutationAllowedAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        await (Task)guard.Invoke(null, new object?[] { null, context, "" })!;
        var proxy = (ContextProxy)(object)context;
        proxy.ProjectId = "59df1639-a463-491f-8463-f5c8050ff1a0";
        proxy.EnvironmentId = "1d180f4b-47aa-4b56-b5ce-92ac83466f57";
        // Null API and unexpected ServiceToken access cannot make network calls; production must fail closed.
        Assert.CatchAsync<Exception>(async () => await (Task)guard.Invoke(null, new object?[] { null, context, "" })!);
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
        string backend = Path.Combine(dir.FullName, "CityBlocksCCM/CityBlocks");
        string bootstrap = File.ReadAllText(Path.Combine(backend, "PlayerModule.cs"));
        Assert.That(bootstrap, Does.Contain("return BootstrapJournalAsync(context, legacyPowerUps, true, \"\");"));
        Assert.That(bootstrap, Does.Contain("if (!allowInitialization) throw new InvalidOperationException"));
        Assert.That(bootstrap, Does.Contain("if (!string.IsNullOrEmpty(read.Journal.DeletionOperationId))"));
        Assert.That(bootstrap, Does.Contain("AccountMutationFence.ExecuteAsync(store"));
        Assert.That(bootstrap, Does.Contain("CoinContinue.StatusAsync(new PowerUpModule.Store(gameApiClient, context, readOnly: true)"));
        string guard = File.ReadAllText(Path.Combine(backend, "PrivateLifecycleStore.cs"));
        Assert.That(guard, Does.Contain("return ManualDeletionRequests.EnsureNoRequestAsync(api, context);"));
        Assert.That(guard, Does.Not.Contain("SetPrivateCustomItemAsync"));
        Assert.That(guard, Does.Not.Contain("class PrivateLifecycleStore"));
    }
}
