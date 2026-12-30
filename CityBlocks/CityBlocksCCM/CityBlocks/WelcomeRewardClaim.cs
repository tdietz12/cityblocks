using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    public static class WelcomeRewardClaim
    {
        // Campaign position 5 is stable ID 6. Never use the client-supplied campaign position.
        public const int LevelId = 6;
        public const long Coins = 500;

        internal static Dictionary<string, long> CreateGrants() => new Dictionary<string, long>
        {
            [EconomyIds.Coins] = Coins,
            [EconomyIds.PowerUpCurrencies["levelUp"]] = 1
        };

        internal static bool IsUnlocked(PowerUpJournal journal) => journal.WelcomeRewardClaim?.Status == "applied" ||
            journal.LevelClaims.Any(r => r.LevelNumber == LevelId && r.Status == "applied");

        public static async Task<LevelRewardResult> ExecuteAsync(ILevelRewardStore store, bool claim, DateTimeOffset now)
        {
            var result = new LevelRewardResult { LevelNumber = LevelId, ServerTimeUtc = now.UtcDateTime.ToString("o") };
            var read = await store.ReadAsync();
            if (read == null || string.IsNullOrEmpty(read.WriteLock)) { result.Status = "not_initialized"; return result; }
            var journal = read.Journal;
            if (journal.WelcomeRewardClaim != null)
            {
                var existing = journal.WelcomeRewardClaim;
                result.Status = existing.Status == "applied" ? "already_claimed" : "pending";
                if (existing.Status == "applied") result.WelcomeOfferExpiresUtc = existing.WelcomeOfferExpiresUtc;
                return result;
            }
            if (!IsUnlocked(journal))
            {
                result.Status = "ineligible";
                return result;
            }
            var grants = CreateGrants();
            if (!claim)
            {
                result.Status = "eligible";
                result.Granted = grants; // Preview only; credits are confirmed only with status "applied".
                return result;
            }
            if (journal.HasPendingOperation) { result.Status = "busy"; return result; }

            var receipt = new LevelRewardReceipt
            {
                LevelNumber = LevelId,
                ClaimedAtUtc = result.ServerTimeUtc,
                WelcomeOfferExpiresUtc = now.UtcDateTime.AddHours(24).ToString("o"),
                Grants = grants
            };
            journal.WelcomeRewardClaim = receipt;
            try
            {
                string writeLock = await store.WriteAsync(journal, read.WriteLock);
                if (string.IsNullOrEmpty(writeLock)) return result;
                foreach (var grant in receipt.Grants)
                    receipt.BalancesAfter[grant.Key] = await store.IncrementAsync(grant.Key, grant.Value);
                receipt.Status = "applied";
                if (!await SaveConfirmedCreditAsync(store, journal, writeLock, receipt)) return result;
                result.Status = "applied";
                result.WelcomeOfferExpiresUtc = receipt.WelcomeOfferExpiresUtc;
                result.Granted = new Dictionary<string, long>(receipt.Grants);
                result.BalancesAfter = new Dictionary<string, long>(receipt.BalancesAfter);
            }
            catch (Exception)
            {
                // The reservation or credit may have succeeded. Never retry an Economy increment blindly.
            }
            return result;
        }

        private static async Task<bool> SaveConfirmedCreditAsync(ILevelRewardStore store,
            PowerUpJournal journal, string writeLock, LevelRewardReceipt receipt)
        {
            try
            {
                if (!string.IsNullOrEmpty(await store.WriteAsync(journal, writeLock))) return true;
            }
            catch (Exception) { /* The journal can change, or the write response can be lost. */ }

            var latest = await store.ReadAsync();
            var saved = latest?.Journal.WelcomeRewardClaim;
            if (latest == null || string.IsNullOrEmpty(latest.WriteLock) || saved == null ||
                saved.LevelNumber != receipt.LevelNumber || saved.ClaimedAtUtc != receipt.ClaimedAtUtc) return false;
            if (saved.Status == "applied") return true;
            if (saved.Status != "pending") return false;
            latest.Journal.WelcomeRewardClaim = receipt;
            return !string.IsNullOrEmpty(await store.WriteAsync(latest.Journal, latest.WriteLock));
        }
    }
}
