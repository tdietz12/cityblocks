using System.Text.Json;
using CityBlocks.CloudCode;

namespace CityBlocks.Tests
{
    public class StarterClaimTests
    {
        private sealed class Store : IPowerUpUseStore
        {
            public bool Initialized = true;
            public int Writes;
            public bool FailFirstWrite;
            public bool FailCommitWrite;
            public bool LoseReserveResponse;
            public bool LoseCommitResponse;
            public bool SynchronizeReads;
            private int reads;
            private readonly TaskCompletionSource<bool> readGate = new TaskCompletionSource<bool>();
            private int version = 1;
            private PowerUpJournal journal = new PowerUpJournal { WelcomeGrantedAt = "2026-01-01T00:00:00Z" };
            private static PowerUpJournal Copy(PowerUpJournal j) => JsonSerializer.Deserialize<PowerUpJournal>(JsonSerializer.Serialize(j))!;
            public PowerUpJournal Snapshot => Copy(journal);
            public async Task<JournalRead?> ReadAsync()
            {
                var snapshot = Initialized ? new JournalRead { Journal = Copy(journal), WriteLock = version.ToString() } : null;
                if (SynchronizeReads)
                {
                    if (++reads == 2) readGate.TrySetResult(true);
                    await readGate.Task;
                }
                return snapshot;
            }
            public Task<string> WriteAsync(PowerUpJournal j, string writeLock)
            {
                Writes++;
                if (FailFirstWrite && Writes == 1 || FailCommitWrite && Writes == 2 || writeLock != version.ToString())
                    throw new InvalidOperationException("write conflict/unavailable");
                journal = Copy(j);
                version++;
                if (LoseReserveResponse && Writes == 1 || LoseCommitResponse && Writes == 2)
                    throw new InvalidOperationException("lost response after durable write");
                return Task.FromResult(version.ToString());
            }
            public Task<long> ReadBalanceAsync(string currencyId) => Task.FromResult(0L);
            public Task<long> DecrementAsync(string currencyId) => throw new InvalidOperationException("Starter must never debit.");
        }

        private sealed class Redeemer : IStarterRedeemer
        {
            public int Calls;
            public StarterRedeemStatus Status = StarterRedeemStatus.Valid;
            public bool Throw;
            public string? Receipt = Receipt("tx1");
            public Dictionary<string, long> Rewards = new Dictionary<string, long>(StarterClaim.ExpectedRewards);
            public Task<StarterRedeemOutcome> RedeemAsync(string receipt, int localCost, string localCurrency)
            {
                Calls++;
                if (Throw) throw new InvalidOperationException("lost response / 422");
                return Task.FromResult(new StarterRedeemOutcome { Status = Status, VerifiedReceipt = Receipt, Rewards = new Dictionary<string, long>(Rewards) });
            }
        }

        private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-01T12:00:00Z");
        private static string Receipt(string tx, string product = "cityblocks.bundle.starter", string extra = "") =>
            "{\"in_app\":[{\"product_id\":\"" + product + "\",\"transaction_id\":\"" + tx + "\",\"quantity\":\"1\"}" + extra + "]}";
        private static Task<StarterClaimResult> Run(Store store, Redeemer redeemer, string tx = "tx1") =>
            StarterClaim.ExecuteAsync(store, redeemer, tx, "base64receipt", 499, "USD", Now);

        [Test]
        public async Task FirstClaim_AppliesOnce_ThenReplayAndOtherTransactionsBlocked()
        {
            var store = new Store(); var redeemer = new Redeemer();
            Assert.That((await StarterClaim.EligibilityAsync(store)).Status, Is.EqualTo("eligible"));
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("applied"));
            var replay = await Run(store, redeemer);
            Assert.That(replay.Status, Is.EqualTo("applied"));
            Assert.That(replay.Replay, Is.True);
            Assert.That((await Run(store, redeemer, "tx2")).Status, Is.EqualTo("already_claimed"));
            Assert.That(redeemer.Calls, Is.EqualTo(1));
            Assert.That((await StarterClaim.EligibilityAsync(store)).Status, Is.EqualTo("already_claimed"));
        }

        [Test]
        public async Task ConcurrentDifferentTransactions_OnlyOneReachesEconomy()
        {
            var store = new Store(); var redeemer = new Redeemer();
            var results = await Task.WhenAll(Run(store, redeemer, "tx1"), Run(store, redeemer, "tx2"));
            Assert.That(redeemer.Calls, Is.LessThanOrEqualTo(1));
            Assert.That(results.Count(r => r.Status == "applied"), Is.LessThanOrEqualTo(1));
        }

        [Test]
        public async Task ReservationFailure_NeverCallsEconomy()
        {
            var store = new Store { FailFirstWrite = true }; var redeemer = new Redeemer();
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
            Assert.That(redeemer.Calls, Is.Zero);
            Assert.That(store.Snapshot.Starter, Is.Null);
        }

        [Test]
        public async Task AmbiguousEconomyFailure_StaysReserved_AndBlocksOtherTransactions()
        {
            var store = new Store(); var redeemer = new Redeemer { Throw = true };
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
            Assert.That(store.Snapshot.Starter?.Status, Is.EqualTo("reserved"));
            Assert.That((await Run(store, redeemer, "tx2")).Status, Is.EqualTo("already_claimed"));
            Assert.That((await StarterClaim.EligibilityAsync(store)).Status, Is.EqualTo("already_claimed"));
        }

        [Test]
        public async Task SameTransactionRetry_AfterAmbiguity_NeverSubmitsAgain()
        {
            var store = new Store(); var redeemer = new Redeemer { Throw = true };
            await Run(store, redeemer);
            redeemer.Throw = false;
            var result = await Run(store, redeemer);
            Assert.That(result.Status, Is.EqualTo("pending"));
            Assert.That(result.Replay, Is.True);
            Assert.That(store.Snapshot.Starter?.Status, Is.EqualTo("reserved"));
            Assert.That(redeemer.Calls, Is.EqualTo(1));
            Assert.That(store.Writes, Is.EqualTo(1));
        }

        [Test]
        public async Task DefinitiveInvalidReceipt_NeverReleasesSlot()
        {
            var store = new Store(); var redeemer = new Redeemer { Status = StarterRedeemStatus.Invalid };
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
            Assert.That(store.Snapshot.Starter?.Status, Is.EqualTo("reserved"));
            Assert.That((await StarterClaim.EligibilityAsync(store)).Status, Is.EqualTo("already_claimed"));
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
            Assert.That(redeemer.Calls, Is.EqualTo(1));
            Assert.That(store.Writes, Is.EqualTo(1));
        }

        [Test]
        public async Task InvalidOnRetryOfReservedClaim_DoesNotRelease()
        {
            var store = new Store(); var redeemer = new Redeemer { Throw = true };
            await Run(store, redeemer);
            redeemer.Throw = false; redeemer.Status = StarterRedeemStatus.Invalid;
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
            Assert.That(store.Snapshot.Starter?.Status, Is.EqualTo("reserved"));
        }

        [TestCase("tx-other")]
        [TestCase("product")]
        [TestCase("duplicate")]
        [TestCase("missing")]
        public async Task IdentityMismatch_StaysPending(string mode)
        {
            var store = new Store(); var redeemer = new Redeemer();
            redeemer.Receipt = mode == "tx-other" ? Receipt("txX") : mode == "product" ? Receipt("tx1", "cityblocks.bundle.small") :
                mode == "duplicate" ? Receipt("tx1", extra: ",{\"product_id\":\"cityblocks.bundle.starter\",\"transaction_id\":\"tx1\"}") : null;
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
            Assert.That(store.Snapshot.Starter?.Status, Is.EqualTo("reserved"));
        }

        [Test]
        public async Task RewardMismatch_StaysPending()
        {
            var store = new Store(); var redeemer = new Redeemer();
            redeemer.Rewards["COINS"] = 1001;
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
            redeemer.Rewards = new Dictionary<string, long>(StarterClaim.ExpectedRewards) { ["INVENTORY"] = 1 };
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
        }

        [Test]
        public async Task LostCommit_AfterVerifiedGrant_NeverRegrants()
        {
            var store = new Store { FailCommitWrite = true }; var redeemer = new Redeemer();
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
            Assert.That(store.Snapshot.Starter?.Status, Is.EqualTo("reserved"));
            Assert.That((await Run(store, redeemer, "tx2")).Status, Is.EqualTo("already_claimed"));
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
            Assert.That(redeemer.Calls, Is.EqualTo(1));
        }

        [TestCase("", "r", 499, "USD")]
        [TestCase("tx 1", "r", 499, "USD")]
        [TestCase("tx1", "", 499, "USD")]
        [TestCase("tx1", "r", 0, "USD")]
        [TestCase("tx1", "r", 499, "US")]
        public async Task InvalidInput_NoWritesOrEconomy(string tx, string receipt, int cost, string currency)
        {
            var store = new Store(); var redeemer = new Redeemer();
            var result = await StarterClaim.ExecuteAsync(store, redeemer, tx, receipt, cost, currency, Now);
            Assert.That(result.Status, Is.EqualTo("invalid"));
            Assert.That(store.Writes, Is.Zero);
            Assert.That(redeemer.Calls, Is.Zero);
        }

        [Test]
        public async Task BootstrapRequired_NoWritesOrEconomy()
        {
            var store = new Store { Initialized = false }; var redeemer = new Redeemer();
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("not_initialized"));
            Assert.That((await StarterClaim.EligibilityAsync(store)).Status, Is.EqualTo("not_initialized"));
            Assert.That(store.Writes, Is.Zero);
            Assert.That(redeemer.Calls, Is.Zero);
        }

        [TestCase("tx1")]
        [TestCase("tx2")]
        public async Task ConcurrentReservations_ExactlyOneSubmission(string secondTransaction)
        {
            var store = new Store { SynchronizeReads = true }; var redeemer = new Redeemer();
            await Task.WhenAll(Run(store, redeemer, "tx1"), Run(store, redeemer, secondTransaction));
            Assert.That(redeemer.Calls, Is.EqualTo(1));
            Assert.That(store.Snapshot.Starter?.Status, Is.EqualTo("applied"));
        }

        [Test]
        public async Task LostReservationResponse_NeverSubmitsOnReplay()
        {
            var store = new Store { LoseReserveResponse = true }; var redeemer = new Redeemer();
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
            Assert.That(store.Snapshot.Starter?.Status, Is.EqualTo("reserved"));
            Assert.That(redeemer.Calls, Is.Zero);
            Assert.That(store.Writes, Is.EqualTo(1));
        }

        [Test]
        public async Task LostCommitResponse_ReplayReadsAppliedWithoutSubmitting()
        {
            var store = new Store { LoseCommitResponse = true }; var redeemer = new Redeemer();
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("pending"));
            Assert.That((await Run(store, redeemer)).Status, Is.EqualTo("applied"));
            Assert.That(redeemer.Calls, Is.EqualTo(1));
            Assert.That(store.Writes, Is.EqualTo(2));
        }

        [Test]
        public void JournalWithoutStarterField_DeserializesAsNeverClaimed()
        {
            var old = JsonSerializer.Deserialize<PowerUpJournal>("{\"WelcomeGrantedAt\":\"x\",\"Receipts\":[]}")!;
            Assert.That(old.Starter, Is.Null);
            Assert.That(old.HasPendingOperation, Is.False);
        }
    }
}
