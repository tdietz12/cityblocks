using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    public interface ILevelRewardStore
    {
        Task<JournalRead?> ReadAsync();
        Task<string> WriteAsync(PowerUpJournal journal, string writeLock);
        Task<long> IncrementAsync(string currencyId, long amount);
    }

    public static class LevelRewardClaim
    {
        private const int JournalSoftLimitBytes = 256 * 1024;

        public static Task<LevelRewardResult> ExecuteAsync(ILevelRewardStore store, RewardCatalog catalog,
            int levelNumber, DateTimeOffset now) => ClaimAsync(store, catalog, levelNumber, now, null);

        public static Task<LevelRewardResult> ForAttemptAsync(ILevelRewardStore store, RewardCatalog catalog,
            int levelNumber, DateTimeOffset now, string attemptId)
        {
            if (!Guid.TryParseExact(attemptId, "N", out var id) || id == Guid.Empty)
                return Task.FromResult(new LevelRewardResult { LevelNumber = levelNumber, Status = "invalid" });
            return ClaimAsync(store, catalog, levelNumber, now, id.ToString("N"));
        }

        private static async Task<LevelRewardResult> ClaimAsync(ILevelRewardStore store, RewardCatalog catalog,
            int levelNumber, DateTimeOffset now, string? attemptId)
        {
            var result = new LevelRewardResult { LevelNumber = levelNumber, ServerTimeUtc = now.UtcDateTime.ToString("o") };
            RewardBundle bundle;
            try { bundle = catalog.ForLevel(levelNumber); }
            catch (ArgumentOutOfRangeException) { result.Status = "invalid"; return result; }

            var read = await store.ReadAsync();
            if (read == null || string.IsNullOrEmpty(read.WriteLock)) { result.Status = "not_initialized"; return result; }
            var existing = attemptId == null
                ? read.Journal.LevelClaims.FirstOrDefault(r => r.LevelNumber == levelNumber)
                : read.Journal.LevelClaims.FirstOrDefault(r => r.AttemptId == attemptId);
            if (existing != null)
            {
                result.Status = existing.LevelNumber != levelNumber ? "invalid"
                    : existing.Status == "applied" ? "already_claimed" : "pending";
                return result;
            }
            if (read.Journal.HasPendingOperation) return result;
            // Preserve the first applied receipt by stable ID, and never prune attempt dedupe keys.
            if (read.Journal.LevelClaims.Count >= 4096) return result;

            var receipt = new LevelRewardReceipt { LevelNumber = levelNumber, AttemptId = attemptId,
                ClaimedAtUtc = result.ServerTimeUtc, Grants = bundle.Grants() };
            read.Journal.LevelClaims.Add(receipt);
            // Keep room for finalized balances plus other journal metadata. Never prune dedupe keys.
            if (attemptId != null && System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(read.Journal).Length > JournalSoftLimitBytes)
            {
                result.Status = "capacity";
                return result;
            }
            string reservedLock;
            try { reservedLock = await store.WriteAsync(read.Journal, read.WriteLock); }
            catch (Exception) { return result; } // A concurrent claimant wins, or the reservation response was lost.
            if (string.IsNullOrEmpty(reservedLock)) return result;

            try
            {
                foreach (var grant in receipt.Grants)
                    receipt.BalancesAfter[grant.Key] = await store.IncrementAsync(grant.Key, grant.Value);
                receipt.Status = "applied";
                if (string.IsNullOrEmpty(await store.WriteAsync(read.Journal, reservedLock))) return result;
                result.Status = "applied";
                result.Granted = new Dictionary<string, long>(receipt.Grants);
                result.BalancesAfter = new Dictionary<string, long>(receipt.BalancesAfter);
            }
            catch (Exception)
            {
                // Multi-currency grants are not one transaction. A failure may follow a successful credit.
                // Keep the pending receipt; neither this level nor any other operation retries credits blindly.
                // Recovery must inspect Economy/server records, not accept client-provided grant amounts.
            }
            return result;
        }
    }
}
