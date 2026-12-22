using System.Text.Json;
using CityBlocks.CloudCode;

namespace CityBlocks.Tests
{
    public class TestPowerUpGrantTests
    {
        private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-01T12:00:00Z");

        private sealed class Store : ILevelRewardStore
        {
            public PowerUpJournal Journal = new PowerUpJournal();
            public Dictionary<string, long> Balances = new Dictionary<string, long>();
            public bool Initialized = true, FailReserve, LoseCredit;
            public int Reads, Writes, Credits;
            private int version = 1;
            public Task<JournalRead?> ReadAsync()
            {
                Reads++;
                return Task.FromResult(Initialized ? new JournalRead
                {
                    Journal = JsonSerializer.Deserialize<PowerUpJournal>(JsonSerializer.Serialize(Journal))!, WriteLock = version.ToString()
                } : null);
            }
            public Task<string> WriteAsync(PowerUpJournal journal, string writeLock)
            {
                Writes++;
                if (FailReserve || writeLock != version.ToString()) throw new InvalidOperationException("conflict");
                Journal = JsonSerializer.Deserialize<PowerUpJournal>(JsonSerializer.Serialize(journal))!;
                return Task.FromResult((++version).ToString());
            }
            public Task<long> IncrementAsync(string currencyId, long amount)
            {
                Credits++;
                Balances[currencyId] = (Balances.TryGetValue(currencyId, out long old) ? old : 0) + amount;
                if (LoseCredit) throw new InvalidOperationException("lost response");
                return Task.FromResult(Balances[currencyId]);
            }
        }

        [TestCase("production")]
        [TestCase("Development")]
        [TestCase("")]
        [TestCase(null)]
        public async Task NonDevelopmentEnvironmentsNeverTouchPlayerData(string? environment)
        {
            var store = new Store();
            Assert.That((await TestPowerUpGrant.ExecuteAsync(store, environment, Now)).Status, Is.EqualTo("unavailable"));
            Assert.That(store.Reads + store.Writes + store.Credits, Is.Zero);
        }

        [Test]
        public async Task DevelopmentAddsTenOfEachPowerUpOnly()
        {
            var store = new Store();
            var result = await TestPowerUpGrant.ExecuteAsync(store, "development", Now);
            Assert.That(result.Status, Is.EqualTo("applied"));
            Assert.That(store.Balances.Keys, Is.EquivalentTo(EconomyIds.PowerUpCurrencies.Values));
            Assert.That(store.Balances.Values, Has.All.EqualTo(10));
            Assert.That(store.Balances.ContainsKey(EconomyIds.Coins), Is.False);
            Assert.That(store.Journal.HasPendingOperation, Is.False);
            Assert.That((await TestPowerUpGrant.ExecuteAsync(store, "development", Now)).Status, Is.EqualTo("applied"));
            Assert.That(store.Balances.Values, Has.All.EqualTo(20));
        }

        [Test]
        public async Task PendingOperationAndUninitializedPlayerAreRefused()
        {
            var store = new Store();
            store.Journal.LevelClaims.Add(new LevelRewardReceipt { LevelNumber = 1, Status = "pending" });
            Assert.That((await TestPowerUpGrant.ExecuteAsync(store, "development", Now)).Status, Is.EqualTo("busy"));
            store.Initialized = false;
            Assert.That((await TestPowerUpGrant.ExecuteAsync(store, "development", Now)).Status, Is.EqualTo("not_initialized"));
            Assert.That(store.Credits + store.Writes, Is.Zero);
        }

        [Test]
        public async Task UncertainCreditIsNeverRepeated()
        {
            var store = new Store { LoseCredit = true };
            Assert.That((await TestPowerUpGrant.ExecuteAsync(store, "development", Now)).Status, Is.EqualTo("pending"));
            int credits = store.Credits;
            store.LoseCredit = false;
            Assert.That((await TestPowerUpGrant.ExecuteAsync(store, "development", Now)).Status, Is.EqualTo("busy"));
            Assert.That(store.Credits, Is.EqualTo(credits));
            var failed = new Store { FailReserve = true };
            Assert.That((await TestPowerUpGrant.ExecuteAsync(failed, "development", Now)).Status, Is.EqualTo("pending"));
            Assert.That(failed.Credits, Is.Zero);
        }
    }
}
