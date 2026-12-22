using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    public class TestPowerUpGrantResult
    {
        // applied, unavailable, busy, pending, not_initialized
        public string Status { get; set; } = "pending";
        public Dictionary<string, long> BalancesAfter { get; set; } = new Dictionary<string, long>();
    }

    /// <summary>Editor test helper. Refuses every environment except "development", before reading or writing anything.</summary>
    public static class TestPowerUpGrant
    {
        public const string AllowedEnvironment = "development";
        public const long Amount = 10;

        public static async Task<TestPowerUpGrantResult> ExecuteAsync(ILevelRewardStore store, string? environmentName, DateTimeOffset now)
        {
            var result = new TestPowerUpGrantResult();
            if (!string.Equals(environmentName, AllowedEnvironment, StringComparison.Ordinal)) { result.Status = "unavailable"; return result; }
            var read = await store.ReadAsync();
            if (read == null || string.IsNullOrEmpty(read.WriteLock)) { result.Status = "not_initialized"; return result; }
            if (read.Journal.HasPendingOperation) { result.Status = "busy"; return result; }

            var receipt = new PowerUpReceipt
            {
                UseId = "dev_test_grant:" + Guid.NewGuid().ToString("N"), PowerUp = "dev_test_grant",
                IssuedAt = now.ToUnixTimeMilliseconds(), Status = "pending"
            };
            read.Journal.Receipts.Add(receipt);
            string writeLock;
            try { writeLock = await store.WriteAsync(read.Journal, read.WriteLock); }
            catch (Exception) { return result; } // Nothing was credited.
            if (string.IsNullOrEmpty(writeLock)) return result;
            try
            {
                foreach (string currency in EconomyIds.PowerUpCurrencies.Values.OrderBy(id => id, StringComparer.Ordinal))
                    result.BalancesAfter[currency] = await store.IncrementAsync(currency, Amount);
                receipt.Status = "applied";
                if (string.IsNullOrEmpty(await store.WriteAsync(read.Journal, writeLock))) return result;
                result.Status = "applied";
            }
            catch (Exception)
            {
                // A credit may have succeeded; leave the receipt pending rather than granting again.
            }
            return result;
        }
    }
}
