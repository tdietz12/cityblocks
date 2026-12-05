using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    /// <summary>Durable, account-wide Starter claim stored in the existing CAS journal.</summary>
    public class StarterClaimRecord
    {
        public string TransactionId { get; set; } = "";
        // reserved: redemption may or may not have reached Economy; applied: validated grant recorded.
        public string Status { get; set; } = "reserved";
        public long ReservedAt { get; set; }
    }

    public class StarterClaimResult
    {
        // eligible, applied, already_claimed, pending, invalid, invalid_receipt, not_initialized, retry
        public string Status { get; set; } = "pending";
        public bool Replay { get; set; }
    }

    public enum StarterRedeemStatus { Valid, Invalid, Unknown }

    public class StarterRedeemOutcome
    {
        public StarterRedeemStatus Status { get; set; } = StarterRedeemStatus.Unknown;
        /// <summary>Economy's verified Apple receipt JSON (verification.store.receipt), used only for identity checks.</summary>
        public string? VerifiedReceipt { get; set; }
        public Dictionary<string, long> Rewards { get; set; } = new Dictionary<string, long>();
    }

    public interface IStarterRedeemer
    {
        /// <summary>Calls Economy RedeemAppleAppStorePurchase for RMP_STARTER. Must throw or return Unknown on any ambiguity.</summary>
        Task<StarterRedeemOutcome> RedeemAsync(string receipt, int localCost, string localCurrency);
    }

    public static class StarterClaim
    {
        public static readonly IReadOnlyDictionary<string, long> ExpectedRewards = new Dictionary<string, long>
        {
            { "COINS", 1000 }, { "PU_DELETE", 2 }, { "PU_LOOKAHEAD", 2 }, { "PU_LEVELUP", 2 }, { "PU_EXTRATURNS", 2 }
        };

        public static bool ValidTransactionId(string? transactionId) =>
            !string.IsNullOrWhiteSpace(transactionId) && transactionId!.Length <= 64 && transactionId.All(char.IsLetterOrDigit);

        /// <summary>Read-only eligibility. Any existing record (reserved or applied) makes the account ineligible.</summary>
        public static async Task<StarterClaimResult> EligibilityAsync(IPowerUpUseStore store)
        {
            JournalRead? read = await store.ReadAsync();
            if (read == null || string.IsNullOrEmpty(read.WriteLock)) return new StarterClaimResult { Status = "not_initialized" };
            return new StarterClaimResult { Status = read.Journal.Starter == null ? "eligible" : "already_claimed" };
        }

        /// <summary>
        /// A reservation permits exactly one Economy submission. All existing non-applied records remain pending;
        /// neither duplicate delivery nor an invalid/lost response releases the reservation or resubmits payment.
        /// </summary>
        public static async Task<StarterClaimResult> ExecuteAsync(IPowerUpUseStore store, IStarterRedeemer redeemer,
            string transactionId, string receipt, int localCost, string localCurrency, DateTimeOffset now)
        {
            if (!ValidTransactionId(transactionId) || string.IsNullOrWhiteSpace(receipt) || localCost <= 0 ||
                string.IsNullOrWhiteSpace(localCurrency) || localCurrency.Length != 3) return new StarterClaimResult { Status = "invalid" };
            JournalRead? read = await store.ReadAsync();
            if (read == null || string.IsNullOrEmpty(read.WriteLock)) return new StarterClaimResult { Status = "not_initialized" };

            StarterClaimRecord? existing = read.Journal.Starter;
            if (existing != null)
            {
                if (existing.TransactionId != transactionId) return new StarterClaimResult { Status = "already_claimed" };
                return new StarterClaimResult { Status = existing.Status == "applied" ? "applied" : "pending", Replay = true };
            }
            // Share the CAS anchor with other wallet operations without overwriting their pending intents.
            if (read.Journal.HasPendingOperation) return new StarterClaimResult { Status = "pending" };
            read.Journal.Starter = new StarterClaimRecord { TransactionId = transactionId, Status = "reserved", ReservedAt = now.ToUnixTimeMilliseconds() };
            string writeLock;
            try { writeLock = await store.WriteAsync(read.Journal, read.WriteLock); }
            catch (Exception) { return new StarterClaimResult { Status = "pending" }; }
            if (string.IsNullOrEmpty(writeLock)) return new StarterClaimResult { Status = "pending" };

            StarterRedeemOutcome outcome;
            try { outcome = await redeemer.RedeemAsync(receipt, localCost, localCurrency); }
            catch (Exception) { return new StarterClaimResult { Status = "pending" }; }
            // Even a definitive rejection keeps the slot reserved. No automatic release/reset or retry.
            if (outcome == null || outcome.Status != StarterRedeemStatus.Valid ||
                !IdentityMatches(outcome.VerifiedReceipt, transactionId) || !RewardsMatch(outcome.Rewards))
                return new StarterClaimResult { Status = "pending" };

            read.Journal.Starter.Status = "applied";
            try
            {
                if (string.IsNullOrEmpty(await store.WriteAsync(read.Journal, writeLock))) return new StarterClaimResult { Status = "pending" };
            }
            catch (Exception) { return new StarterClaimResult { Status = "pending" }; }
            return new StarterClaimResult { Status = "applied" };
        }

        public static bool RewardsMatch(IReadOnlyDictionary<string, long>? rewards) => rewards != null &&
            rewards.Count == ExpectedRewards.Count && ExpectedRewards.All(e => rewards.TryGetValue(e.Key, out long v) && v == e.Value);

        /// <summary>Exactly one in_app entry for this transaction, product Starter, quantity 1.</summary>
        public static bool IdentityMatches(string? verifiedReceipt, string transactionId)
        {
            if (string.IsNullOrWhiteSpace(verifiedReceipt)) return false;
            try
            {
                using var document = JsonDocument.Parse(verifiedReceipt);
                JsonElement root = document.RootElement;
                if (root.TryGetProperty("receipt", out JsonElement inner) && inner.ValueKind == JsonValueKind.Object) root = inner;
                if (!root.TryGetProperty("in_app", out JsonElement items) || items.ValueKind != JsonValueKind.Array) return false;
                var matches = items.EnumerateArray().Where(i => Text(i, "transaction_id") == transactionId).ToList();
                return matches.Count == 1 && Text(matches[0], "product_id") == Rules.StarterProductId &&
                    (Text(matches[0], "quantity") ?? "1") == "1";
            }
            catch (JsonException) { return false; }
        }

        private static string? Text(JsonElement element, string name) =>
            !element.TryGetProperty(name, out JsonElement value) ? null :
            value.ValueKind == JsonValueKind.String ? value.GetString() :
            value.ValueKind == JsonValueKind.Number ? value.GetRawText() : null;
    }
}
