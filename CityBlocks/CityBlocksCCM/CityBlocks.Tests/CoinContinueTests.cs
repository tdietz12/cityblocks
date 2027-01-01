using System.Text.Json;
using CityBlocks.CloudCode;

namespace CityBlocks.Tests
{
    public class CoinContinueTests
    {
        private const string Attempt = "11111111111111111111111111111111";
        private sealed class Store : ICoinContinueStore
        {
            public long Balance = 10000;
            public int Debits;
            public int Writes;
            public bool FailReservation;
            public bool LoseReservationResponse;
            public bool LoseDebitResponse;
            public bool FailCommit;
            public bool LoseCommitResponse;
            public bool SyncReads;
            private int version = 1, reads;
            private PowerUpJournal journal = new PowerUpJournal();
            private readonly TaskCompletionSource<bool> gate = new TaskCompletionSource<bool>();
            private static PowerUpJournal Copy(PowerUpJournal j) => JsonSerializer.Deserialize<PowerUpJournal>(JsonSerializer.Serialize(j))!;
            public PowerUpJournal Snapshot => Copy(journal);
            public async Task<JournalRead?> ReadAsync()
            {
                var snapshot = new JournalRead { Journal = Copy(journal), WriteLock = version.ToString() };
                if (SyncReads) { if (++reads == 2) gate.TrySetResult(true); await gate.Task; }
                return snapshot;
            }
            public Task<string> WriteAsync(PowerUpJournal value, string writeLock)
            {
                Writes++;
                if (writeLock != version.ToString() || FailReservation && Writes == 1 || FailCommit && Writes == 2) throw new InvalidOperationException("CAS unavailable");
                journal = Copy(value); version++;
                if (LoseReservationResponse && Writes == 1 || LoseCommitResponse && Writes == 2) throw new InvalidOperationException("lost response");
                return Task.FromResult(version.ToString());
            }
            public Task<long> ReadBalanceAsync(string currency) => Task.FromResult(Balance);
            public Task<long> DecrementAsync(string currency) => throw new InvalidOperationException("Wrong debit path");
            public Task<long> DecrementCoinsAsync(long amount)
            {
                Debits++; Balance -= amount;
                if (LoseDebitResponse) throw new InvalidOperationException("lost debit response");
                return Task.FromResult(Balance);
            }
        }
        [TestCase(1, 500)] [TestCase(2, 1000)] [TestCase(3, 1500)] [TestCase(4, 1500)] [TestCase(99, 1500)]
        public void CostSchedule(int index, int expected) => Assert.That(CoinContinue.Cost(index), Is.EqualTo(expected));

        [Test]
        public async Task SequentialContinues_DebitFixedCosts_AndReplayNeverDebits()
        {
            var store = new Store();
            for (int index = 1; index <= 4; index++)
            {
                var result = await CoinContinue.BuyAsync(store, Attempt, index);
                Assert.That(result.Status, Is.EqualTo("applied")); Assert.That(result.MovesGranted, Is.EqualTo(10));
                Assert.That(result.Cost, Is.EqualTo(CoinContinue.Cost(index)));
                var replay = await CoinContinue.BuyAsync(store, Attempt, index);
                Assert.That(replay.Status, Is.EqualTo("applied")); Assert.That(replay.Replay, Is.True);
                Assert.That(replay.MovesGranted, Is.EqualTo(10));
                Assert.That((await CoinContinue.StatusAsync(store, Attempt, index)).MovesGranted, Is.EqualTo(10));
                Assert.That(store.Debits, Is.EqualTo(index));
            }
            Assert.That(store.Balance, Is.EqualTo(5500));
        }

        [Test]
        public async Task InsufficientThenExplicitRetry_NoReservationUntilAffordable()
        {
            var store = new Store { Balance = 499 };
            Assert.That((await CoinContinue.BuyAsync(store, Attempt, 1)).Status, Is.EqualTo("insufficient"));
            Assert.That(store.Debits, Is.Zero); Assert.That(store.Writes, Is.Zero);
            store.Balance = 500;
            Assert.That((await CoinContinue.BuyAsync(store, Attempt, 1)).Status, Is.EqualTo("applied"));
            Assert.That(store.Balance, Is.Zero);
        }

        [TestCase("bad", 1)] [TestCase(Attempt, 0)] [TestCase(Attempt, -1)] [TestCase(Attempt, 2)]
        public async Task InvalidOrOutOfOrder_NoDebit(string attempt, int index)
        {
            var store = new Store();
            Assert.That((await CoinContinue.BuyAsync(store, attempt, index)).Status, Is.EqualTo("invalid"));
            Assert.That(store.Debits, Is.Zero); Assert.That(store.Writes, Is.Zero);
        }

        [Test]
        public async Task ConcurrentSameRequest_OnlyOneDebit()
        {
            var store = new Store { SyncReads = true };
            await Task.WhenAll(CoinContinue.BuyAsync(store, Attempt, 1), CoinContinue.BuyAsync(store, Attempt, 1));
            Assert.That(store.Debits, Is.EqualTo(1)); Assert.That(store.Balance, Is.EqualTo(9500));
        }

        [Test]
        public async Task LostReservationResponse_ReplayNeverDebits()
        {
            var store = new Store { LoseReservationResponse = true };
            Assert.That((await CoinContinue.BuyAsync(store, Attempt, 1)).Status, Is.EqualTo("pending"));
            Assert.That((await CoinContinue.BuyAsync(store, Attempt, 1)).Status, Is.EqualTo("pending"));
            Assert.That(store.Debits, Is.Zero); Assert.That(store.Snapshot.HasPendingOperation, Is.True);
        }

        [Test]
        public async Task FailedReservation_NoDebit()
        {
            var store = new Store { FailReservation = true };
            Assert.That((await CoinContinue.BuyAsync(store, Attempt, 1)).Status, Is.EqualTo("pending"));
            Assert.That(store.Debits, Is.Zero);
        }

        [TestCase(true, false)] [TestCase(false, true)]
        public async Task LostDebitOrCommit_StaysPendingWithoutResubmission(bool loseDebit, bool failCommit)
        {
            var store = new Store { LoseDebitResponse = loseDebit, FailCommit = failCommit };
            Assert.That((await CoinContinue.BuyAsync(store, Attempt, 1)).Status, Is.EqualTo("pending"));
            Assert.That((await CoinContinue.StatusAsync(store, Attempt, 1)).Status, Is.EqualTo("pending"));
            Assert.That((await CoinContinue.BuyAsync(store, Attempt, 1)).Status, Is.EqualTo("pending"));
            Assert.That(store.Debits, Is.EqualTo(1));
            Assert.That((await CoinContinue.BuyAsync(store, "22222222222222222222222222222222", 1)).Status, Is.EqualTo("pending"));
            Assert.That(store.Debits, Is.EqualTo(1));
        }

        [Test]
        public async Task LostAppliedCommitResponse_StatusReadRecoversWithoutDebit()
        {
            var store = new Store { LoseCommitResponse = true };
            Assert.That((await CoinContinue.BuyAsync(store, Attempt, 1)).Status, Is.EqualTo("pending"));
            Assert.That((await CoinContinue.StatusAsync(store, Attempt, 1)).Status, Is.EqualTo("applied"));
            Assert.That(store.Debits, Is.EqualTo(1)); Assert.That(store.Writes, Is.EqualTo(2));
        }

        [Test]
        public async Task StatusReadNeverCreatesOrDebits()
        {
            var store = new Store();
            Assert.That((await CoinContinue.StatusAsync(store, Attempt, 1)).Status, Is.EqualTo("not_found"));
            Assert.That(store.Writes, Is.Zero); Assert.That(store.Debits, Is.Zero);
        }

        [Test]
        public void LegacyJournalWithoutContinues_PreservesOldFields()
        {
            var journal = JsonSerializer.Deserialize<PowerUpJournal>("{\"WelcomeGrantedAt\":\"old\",\"DailyStreakDay\":4}")!;
            Assert.That(journal.ContinueClaims, Is.Empty); Assert.That(journal.DailyStreakDay, Is.EqualTo(4));
            Assert.That(journal.WelcomeGrantedAt, Is.EqualTo("old")); Assert.That(journal.HasPendingOperation, Is.False);
        }
    }
}
