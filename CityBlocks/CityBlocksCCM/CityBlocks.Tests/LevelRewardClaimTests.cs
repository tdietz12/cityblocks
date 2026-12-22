using System.Text.Json;
using CityBlocks.CloudCode;

namespace CityBlocks.Tests
{
    public class LevelRewardClaimTests
    {
        private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-01T12:00:00Z");
        private static RewardCatalog Catalog(string rewards = "{\"coins\":20,\"deleteUses\":1}") => RewardCatalog.Parse(
            "{\"schemaVersion\":1,\"firstWinOnly\":true,\"levels\":[{\"levelNumber\":1,\"rewards\":" + rewards +
            "},{\"levelNumber\":2,\"rewards\":" + rewards + "}],\"daily\":[{},{},{},{},{},{},{}]}");

        private sealed class Store : ILevelRewardStore, IPowerUpUseStore
        {
            public PowerUpJournal Journal = new PowerUpJournal { WelcomeGrantedAt = "original-welcome-date" };
            public Dictionary<string, long> Balances = new Dictionary<string, long>();
            public int Credits;
            public int Debits;
            public int Writes;
            public bool Initialized = true;
            public bool FailReserve;
            public bool FailCommit;
            public bool LoseCreditResponse;
            public string LoseCreditResponseForCurrency;
            public bool LoseCommitResponse;
            public bool ConcurrentReads;
            private int reads;
            private int version = 1;
            private readonly TaskCompletionSource<bool> gate = new TaskCompletionSource<bool>();

            public async Task<JournalRead?> ReadAsync()
            {
                if (!Initialized) return null;
                var read = new JournalRead { Journal = JsonSerializer.Deserialize<PowerUpJournal>(JsonSerializer.Serialize(Journal))!, WriteLock = version.ToString() };
                if (ConcurrentReads && reads < 2)
                {
                    if (++reads == 2) gate.TrySetResult(true);
                    await gate.Task;
                }
                return read;
            }
            public Task<string> WriteAsync(PowerUpJournal journal, string writeLock)
            {
                Writes++;
                if (FailCommit && Writes == 2)
                {
                    Journal.DailyStreakDay = 3;
                    version++;
                }
                if (FailReserve && Writes == 1 || writeLock != version.ToString())
                    throw new InvalidOperationException("conflict or unavailable");
                Journal = JsonSerializer.Deserialize<PowerUpJournal>(JsonSerializer.Serialize(journal))!;
                version++;
                if (LoseCommitResponse && Writes == 2) throw new InvalidOperationException("lost commit response");
                return Task.FromResult(version.ToString());
            }
            public Task<long> IncrementAsync(string currencyId, long amount)
            {
                Credits++;
                Balances.TryGetValue(currencyId, out var old);
                Balances[currencyId] = old + amount;
                if (LoseCreditResponse || currencyId == LoseCreditResponseForCurrency) throw new InvalidOperationException("lost credit response");
                return Task.FromResult(old + amount);
            }
            public Task<long> ReadBalanceAsync(string currencyId) => Task.FromResult(Balances.TryGetValue(currencyId, out long value) ? value : 0);
            public Task<long> DecrementAsync(string currencyId)
            {
                Debits++;
                return Task.FromResult(--Balances[currencyId]);
            }
        }

        [TestCase(5, "applied", "ineligible")]
        [TestCase(6, "pending", "ineligible")]
        [TestCase(6, "applied", "eligible")]
        public async Task WelcomeStatusRequiresTheAppliedLevelFiveReceipt(int id, string receiptStatus, string expected)
        {
            var store = new Store();
            Assert.That((await WelcomeRewardClaim.ExecuteAsync(store, false, Now)).Status, Is.EqualTo("ineligible"));
            store.Journal.LevelClaims.Add(new LevelRewardReceipt { LevelNumber = id, Status = receiptStatus });
            var offer = await WelcomeRewardClaim.ExecuteAsync(store, false, Now);
            Assert.That(offer.Status, Is.EqualTo(expected));
            if (expected == "eligible")
            {
                Assert.That(offer.Granted["COINS"], Is.EqualTo(500));
                Assert.That(offer.Granted["PU_LEVELUP"], Is.EqualTo(1));
            }
            Assert.That(store.Writes, Is.Zero);
            Assert.That(store.Credits, Is.Zero);
        }

        [Test]
        public async Task WelcomeClaimPaysExactlyOnceWithoutChangingTheFirstWin()
        {
            var store = new Store();
            var ordinary = await LevelRewardClaim.ExecuteAsync(store, RewardCatalog.Deployed, 6, Now);
            Assert.That(ordinary.Granted["COINS"], Is.EqualTo(20));
            store.ConcurrentReads = true;
            var claims = await Task.WhenAll(WelcomeRewardClaim.ExecuteAsync(store, true, Now),
                WelcomeRewardClaim.ExecuteAsync(store, true, Now));
            Assert.That(claims.Count(r => r.Status == "applied"), Is.EqualTo(1));
            var applied = claims.Single(r => r.Status == "applied");
            Assert.That(applied.Granted["COINS"], Is.EqualTo(500));
            Assert.That(applied.Granted["PU_LEVELUP"], Is.EqualTo(1));
            Assert.That(applied.BalancesAfter["PU_LEVELUP"], Is.EqualTo(1));
            Assert.That(store.Balances["COINS"], Is.EqualTo(520));
            Assert.That(store.Balances["PU_LEVELUP"], Is.EqualTo(1));
            Assert.That(store.Credits, Is.EqualTo(3));
            Assert.That(store.Journal.LevelClaims.Single().Grants["COINS"], Is.EqualTo(20));
            Assert.That(store.Journal.WelcomeGrantedAt, Is.EqualTo("original-welcome-date"));
            Assert.That(store.Journal.HasPendingOperation, Is.False);
            var replay = await WelcomeRewardClaim.ExecuteAsync(store, true, Now);
            Assert.That(replay.Status, Is.EqualTo("already_claimed"));
            Assert.That(replay.Granted, Is.Empty);
            Assert.That(replay.BalancesAfter, Is.Empty);
        }

        [TestCase(true, false, false, "eligible", 0)]
        [TestCase(false, true, false, "pending", 1)]
        [TestCase(false, false, true, "already_claimed", 2)]
        public async Task WelcomeClaimDoesNotRepeatAnUncertainCredit(bool reserveFailure, bool lostCredit, bool lostCommit, string nextStatus, int credits)
        {
            var store = new Store { FailReserve = reserveFailure, LoseCreditResponse = lostCredit, LoseCommitResponse = lostCommit };
            store.Journal.LevelClaims.Add(new LevelRewardReceipt { LevelNumber = 6, Status = "applied" });
            Assert.That((await WelcomeRewardClaim.ExecuteAsync(store, true, Now)).Status, Is.EqualTo(lostCommit ? "applied" : "pending"));
            Assert.That((await WelcomeRewardClaim.ExecuteAsync(store, false, Now)).Status, Is.EqualTo(nextStatus));
            if (!reserveFailure) Assert.That((await WelcomeRewardClaim.ExecuteAsync(store, true, Now)).Status, Is.EqualTo(nextStatus));
            Assert.That(store.Credits, Is.EqualTo(credits));
            Assert.That(store.Journal.HasPendingOperation, Is.False);
            if (lostCredit)
            {
                store.LoseCreditResponse = false;
                var normalReward = await LevelRewardClaim.ExecuteAsync(store, Catalog("{\"coins\":20}"), 1, Now);
                Assert.That(normalReward.Status, Is.EqualTo("applied"));
                Assert.That(store.Balances["COINS"], Is.EqualTo(520));
                Assert.That(store.Journal.WelcomeRewardClaim?.Status, Is.EqualTo("pending"));
            }
        }

        [Test]
        public async Task WelcomeSavesConfirmedCreditWithoutAnotherGrantAfterAWriteConflict()
        {
            var store = new Store { FailCommit = true };
            store.Journal.LevelClaims.Add(new LevelRewardReceipt { LevelNumber = 6, Status = "applied" });
            Assert.That((await WelcomeRewardClaim.ExecuteAsync(store, true, Now)).Status, Is.EqualTo("applied"));
            Assert.That(store.Writes, Is.EqualTo(3));
            Assert.That(store.Credits, Is.EqualTo(2));
            Assert.That(store.Balances["COINS"], Is.EqualTo(500));
            Assert.That(store.Journal.WelcomeRewardClaim?.Status, Is.EqualTo("applied"));
            Assert.That(store.Journal.DailyStreakDay, Is.EqualTo(3));
        }

        [Test]
        public async Task WelcomeClaimDoesNotRetryAfterLosingTheBoosterCreditResponse()
        {
            var store = new Store { LoseCreditResponseForCurrency = "PU_LEVELUP" };
            store.Journal.LevelClaims.Add(new LevelRewardReceipt { LevelNumber = 6, Status = "applied" });
            Assert.That((await WelcomeRewardClaim.ExecuteAsync(store, true, Now)).Status, Is.EqualTo("pending"));
            Assert.That((await WelcomeRewardClaim.ExecuteAsync(store, true, Now)).Status, Is.EqualTo("pending"));
            Assert.That(store.Balances["COINS"], Is.EqualTo(500));
            Assert.That(store.Balances["PU_LEVELUP"], Is.EqualTo(1));
            Assert.That(store.Credits, Is.EqualTo(2));
        }

        [Test]
        public async Task WelcomeClaimDoesNotCrossAnExistingMutationFence()
        {
            var store = new Store();
            store.Journal.LevelClaims.Add(new LevelRewardReceipt { LevelNumber = 6, Status = "applied" });
            store.Journal.DeletionOperationId = "closure";
            Assert.That((await WelcomeRewardClaim.ExecuteAsync(store, true, Now)).Status, Is.EqualTo("busy"));
            Assert.That(store.Credits, Is.Zero);
            Assert.That(store.Writes, Is.Zero);
        }

        [Test]
        public async Task FirstWinPaysConfiguredBundle_ReplayDoesNotPay()
        {
            var store = new Store();
            var first = await LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now);
            var replay = await LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now);
            Assert.That(first.Status, Is.EqualTo("applied"));
            Assert.That(first.Granted["COINS"], Is.EqualTo(20));
            Assert.That(first.Granted["PU_DELETE"], Is.EqualTo(1));
            Assert.That(replay.Status, Is.EqualTo("already_claimed"));
            Assert.That(replay.Granted, Is.Empty);
            Assert.That(store.Credits, Is.EqualTo(2));
            Assert.That(store.Journal.WelcomeGrantedAt, Is.EqualTo("original-welcome-date"));
        }

        [Test]
        public async Task DifferentLevelsCanEachPayOnce()
        {
            var store = new Store();
            await LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now);
            await LevelRewardClaim.ExecuteAsync(store, Catalog(), 2, Now);
            Assert.That(store.Balances["COINS"], Is.EqualTo(40));
            Assert.That(store.Journal.LevelClaims.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task ConcurrentSameLevel_OnlyOneBundlePays()
        {
            var store = new Store { ConcurrentReads = true };
            var a = LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now);
            var b = LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now);
            var results = await Task.WhenAll(a, b);
            Assert.That(results.Count(r => r.Status == "applied"), Is.EqualTo(1));
            Assert.That(store.Credits, Is.EqualTo(2));
        }

        [Test]
        public async Task ReservationFailure_NeverCredits()
        {
            var store = new Store { FailReserve = true };
            Assert.That((await LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now)).Status, Is.EqualTo("pending"));
            Assert.That(store.Credits, Is.Zero);
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public async Task UncertainGrantBlocksRetriesAndOtherLevels(bool loseCreditResponse, bool failCommit)
        {
            var store = new Store { LoseCreditResponse = loseCreditResponse, FailCommit = failCommit };
            Assert.That((await LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now)).Status, Is.EqualTo("pending"));
            int credits = store.Credits;
            Assert.That((await LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now)).Status, Is.EqualTo("pending"));
            Assert.That((await LevelRewardClaim.ExecuteAsync(store, Catalog(), 2, Now)).Status, Is.EqualTo("pending"));
            Assert.That(store.Credits, Is.EqualTo(credits));
        }

        [Test]
        public async Task LostCommitResponse_RecordedClaimRecoversWithoutMoreCredits()
        {
            var store = new Store { LoseCommitResponse = true };
            Assert.That((await LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now)).Status, Is.EqualTo("pending"));
            Assert.That((await LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now)).Status, Is.EqualTo("already_claimed"));
            Assert.That(store.Credits, Is.EqualTo(2));
        }

        [Test]
        public async Task PendingDebitBlocksReward_AndPendingRewardBlocksDebit()
        {
            var store = new Store();
            store.Journal.Receipts.Add(new PowerUpReceipt { UseId = PowerUpUse.CreateUseId(Now), PowerUp = "delete", Status = "pending" });
            Assert.That((await LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now)).Status, Is.EqualTo("pending"));
            Assert.That(store.Credits, Is.Zero);
            store.Journal.Receipts.Clear();
            store.Journal.LevelClaims.Add(new LevelRewardReceipt { LevelNumber = 1, Status = "pending" });
            Assert.That((await PowerUpUse.ExecuteAsync(store, "delete", PowerUpUse.CreateUseId(Now), Now)).Status, Is.EqualTo("pending"));
            Assert.That(store.Debits, Is.Zero);
        }

        [Test]
        public async Task ZeroRewardStillMarksFirstWinClaimed()
        {
            var store = new Store();
            Assert.That((await LevelRewardClaim.ExecuteAsync(store, Catalog("{}"), 1, Now)).Status, Is.EqualTo("applied"));
            Assert.That((await LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now)).Status, Is.EqualTo("already_claimed"));
            Assert.That(store.Credits, Is.Zero);
        }

        [Test]
        public async Task DistinctAttemptsPayWithoutChangingTheFirstWin()
        {
            var store = new Store();
            var catalog = RewardCatalog.Deployed;
            await LevelRewardClaim.ExecuteAsync(store, catalog, 6, Now);
            string first = Guid.NewGuid().ToString("N"), second = Guid.NewGuid().ToString("N");
            Assert.That((await LevelRewardClaim.ForAttemptAsync(store, catalog, 6, Now.AddMinutes(1), first)).Status, Is.EqualTo("applied"));
            Assert.That((await LevelRewardClaim.ForAttemptAsync(store, catalog, 6, Now.AddMinutes(2), second)).Status, Is.EqualTo("applied"));
            Assert.That((await LevelRewardClaim.ForAttemptAsync(store, catalog, 6, Now, first.ToUpperInvariant())).Status, Is.EqualTo("already_claimed"));
            Assert.That((await LevelRewardClaim.ForAttemptAsync(store, catalog, 5, Now, first)).Status, Is.EqualTo("invalid"));
            Assert.That((await LevelRewardClaim.ExecuteAsync(store, catalog, 6, Now)).Status, Is.EqualTo("already_claimed"));
            Assert.That(store.Balances["COINS"], Is.EqualTo(60));
            Assert.That(store.Journal.LevelClaims[0].ClaimedAtUtc, Is.EqualTo(Now.UtcDateTime.ToString("o")));
            Assert.That(store.Journal.LevelClaims[0].AttemptId, Is.Null);
            Assert.That((await WelcomeRewardClaim.ExecuteAsync(store, true, Now)).Status, Is.EqualTo("applied"));
            Assert.That((await WelcomeRewardClaim.ExecuteAsync(store, true, Now)).Status, Is.EqualTo("already_claimed"));
        }

        [TestCase(true, false, "pending")]
        [TestCase(false, true, "already_claimed")]
        public async Task AttemptDoesNotRepeatAnUncertainGrant(bool creditLost, bool commitLost, string retryStatus)
        {
            var store = new Store { LoseCreditResponse = creditLost, LoseCommitResponse = commitLost };
            string id = Guid.NewGuid().ToString("N");
            Assert.That((await LevelRewardClaim.ForAttemptAsync(store, Catalog(), 1, Now, id)).Status, Is.EqualTo("pending"));
            int credits = store.Credits;
            Assert.That((await LevelRewardClaim.ForAttemptAsync(store, Catalog(), 1, Now, id)).Status, Is.EqualTo(retryStatus));
            Assert.That(store.Credits, Is.EqualTo(credits));
            if (creditLost)
                Assert.That((await LevelRewardClaim.ForAttemptAsync(store, Catalog(), 1, Now, Guid.NewGuid().ToString("N"))).Status, Is.EqualTo("pending"));
        }

        [Test]
        public async Task ConcurrentAttemptCreditsOnceAndZeroBundleCanRecordFirstWin()
        {
            var store = new Store { ConcurrentReads = true };
            string id = Guid.NewGuid().ToString("N");
            var a = LevelRewardClaim.ForAttemptAsync(store, Catalog(), 1, Now, id);
            var b = LevelRewardClaim.ForAttemptAsync(store, Catalog(), 1, Now, id);
            Assert.That((await Task.WhenAll(a, b)).Count(r => r.Status == "applied"), Is.EqualTo(1));
            Assert.That(store.Credits, Is.EqualTo(2));
            Assert.That((await LevelRewardClaim.ForAttemptAsync(store, Catalog("{}"), 2, Now, Guid.NewGuid().ToString("N"))).Status, Is.EqualTo("applied"));
            Assert.That(store.Journal.LevelClaims.Count, Is.EqualTo(2));
            Assert.That(store.Credits, Is.EqualTo(2));
        }

        [Test]
        public async Task FullCampaignAndRepeatTestRunsFitButFullJournalDoesNotCredit()
        {
            var store = new Store();
            for (int i = 0; i < 300; i++)
            {
                store.Journal.LevelClaims.Add(new LevelRewardReceipt
                {
                    LevelNumber = i % 100 + 1,
                    AttemptId = Guid.NewGuid().ToString("N"), Status = "applied", ClaimedAtUtc = Now.ToString("o"),
                    Grants = Catalog().ForLevel(1).Grants(), BalancesAfter = Catalog().ForLevel(1).Grants()
                });
            }
            var catalog = Catalog();
            Assert.That((await LevelRewardClaim.ForAttemptAsync(store, catalog, 1, Now, Guid.NewGuid().ToString("N"))).Status, Is.EqualTo("applied"));
            int credits = store.Credits, writes = store.Writes;
            store.Journal.WelcomeGrantedAt = new string('x', 256 * 1024);
            Assert.That((await LevelRewardClaim.ForAttemptAsync(store, catalog, 1, Now, Guid.NewGuid().ToString("N"))).Status, Is.EqualTo("capacity"));
            Assert.That(store.Credits, Is.EqualTo(credits));
            Assert.That(store.Writes, Is.EqualTo(writes));
        }

        [Test]
        public async Task InvalidLevelAndUninitializedPlayerDoNotWrite()
        {
            var store = new Store();
            Assert.That((await LevelRewardClaim.ExecuteAsync(store, Catalog(), 99, Now)).Status, Is.EqualTo("invalid"));
            store.Initialized = false;
            Assert.That((await LevelRewardClaim.ExecuteAsync(store, Catalog(), 1, Now)).Status, Is.EqualTo("not_initialized"));
            Assert.That(store.Writes, Is.Zero);
        }
    }
}
