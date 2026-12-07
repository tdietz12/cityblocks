using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    public sealed class ServerPurchaseAccount
    {
        public string Status { get; set; } = "pending";
        public string Owner { get; set; } = "";
        public string Environment { get; set; } = "";
        public string AccountToken { get; set; } = "";
        public bool CanStartPurchase { get; set; }
    }

    public sealed class ServerPurchaseDefinition
    {
        public string ProductId { get; set; } = "";
        public List<ServerPurchaseReward> Rewards { get; set; } = new List<ServerPurchaseReward>();
    }

    public interface IApplePurchaseStore : IPowerUpUseStore
    {
        string Owner { get; }
        string Environment { get; }
        bool Development { get; }
        Task<ServerPurchaseDefinition> ReadDefinitionAsync(string economyId);
        Task GrantCurrencyAsync(string currencyId, int amount);
        Task GrantInventoryAsync(string inventoryId, string transactionId);
    }

    // Internal progress stays in the existing protected ServerMutations receipt, not in client preferences.
    internal sealed class ApplePurchaseWork
    {
        public ApplePurchaseWork() { }
        public string Stage { get; set; } = "ready";
        public int NextReward { get; set; }
        public ServerPurchaseProof Proof { get; set; } = new ServerPurchaseProof();
    }

    public static class ApplePurchaseFulfillment
    {
        private const string Kind = "apple_signed_purchase";

        public static async Task<ServerPurchaseAccount> AccountAsync(IApplePurchaseStore store)
        {
            var result = new ServerPurchaseAccount { Owner = store.Owner, Environment = store.Environment };
            try
            {
                var read = await store.ReadAsync();
                if (!Valid(read)) { result.Status = "not_initialized"; return result; }
                if (!string.IsNullOrEmpty(read!.Journal.DeletionOperationId)) { result.Status = "deletion_pending"; return result; }
                result.CanStartPurchase = !read.Journal.HasPendingOperation &&
                    (read.Journal.Starter == null || read.Journal.Starter.Status == "applied");
                if (!string.IsNullOrEmpty(read.Journal.ApplePurchaseAccountToken))
{
                    if (!Guid.TryParse(read.Journal.ApplePurchaseAccountToken, out var existing)) { result.Status = "invalid_account_token"; return result; }
                    result.Status = "ready"; result.AccountToken = existing.ToString(); return result;
                }
                if (read.Journal.HasPendingOperation ||
                    (read.Journal.Starter != null && read.Journal.Starter.Status != "applied")) return result;
                read.Journal.ApplePurchaseAccountToken = Guid.NewGuid().ToString();
                string committed = await store.WriteAsync(read.Journal, read.WriteLock);
if (string.IsNullOrEmpty(committed)) return result;
                result.Status = "ready"; result.AccountToken = read.Journal.ApplePurchaseAccountToken;
            }
            catch (Exception) { /* Never rotate or guess a token after an uncertain CAS reply. */ }
            return result;
        }

        public static async Task<ServerMutationResult<ServerPurchaseProof>> StatusAsync(IApplePurchaseStore store,
            string operationId, string transactionId, string productId)
        {
            if (!ValidIdentity(operationId, transactionId) || Expected(productId, out _) == null) return Result("invalid");
            try
            {
                var read = await store.ReadAsync();
                if (!Valid(read)) return Result("not_initialized");
                var receipt = read!.Journal.ServerMutations.SingleOrDefault(r => r.Id == ReceiptId(transactionId));
                if (receipt == null) return Result("not_found");
                return From(receipt, store, transactionId, productId);
            }
            catch (Exception) { return Result("unknown"); }
        }

        public static async Task<ServerMutationResult<ServerPurchaseProof>> RedeemAsync(IApplePurchaseStore store,
            ServerPurchaseRequest request, DateTimeOffset now)
        {
            if (request == null || !ValidIdentity(request.OperationId, request.TransactionId)) return Result("invalid");
            var expected = Expected(request.ProductId, out string economyId);
            if (expected == null || request.EconomyId != economyId) return Result("unsupported_product");
            try
            {
                var read = await store.ReadAsync();
                if (!Valid(read)) return Result("not_initialized");
                var journal = read!.Journal;
                if (!Guid.TryParse(journal.ApplePurchaseAccountToken, out var registered) ||
                    !Guid.TryParse(request.AccountToken, out var requested) || registered != requested)
                    return Result("account_token_mismatch");
                string id = ReceiptId(request.TransactionId);
                var receipt = journal.ServerMutations.SingleOrDefault(r => r.Id == id);
                ApplePurchaseWork work;
                string writeLock = read.WriteLock;
                if (receipt != null)
                {
                    var replay = From(receipt, store, request.TransactionId, request.ProductId);
                    if (replay.Status != "pending") return replay;
                    work = JsonSerializer.Deserialize<ApplePurchaseWork>(receipt.ResultJson) ?? throw new InvalidOperationException("Invalid purchase progress.");
                    // A known-completed step may continue; an uncertain Economy call must never be repeated.
                    if (work.Stage != "ready") return Result("pending");
                    if (!RewardsMatch(expected, work.Proof.Rewards) || work.NextReward < 0 || work.NextReward > expected.Count)
                        return Result("identity_mismatch");
                }
                else
                {
                    if (!string.IsNullOrEmpty(journal.DeletionOperationId)) return Result("deletion_pending");
                    if (journal.HasPendingOperation || journal.ServerMutations.Count >= 4096 ||
                        (journal.Starter != null && journal.Starter.Status != "applied")) return Result("pending");
                    if (string.IsNullOrEmpty(request.SignedTransaction)) return Result("verification_unavailable");
var verified = AppleSignedTransaction.Verify(request.SignedTransaction, request.TransactionId,
                        request.ProductId, registered.ToString(), store.Development, now);
                    var definition = await store.ReadDefinitionAsync(economyId);
                    if (definition.ProductId != request.ProductId || !RewardsMatch(expected, definition.Rewards))
                        return Result("configuration_mismatch");
                    work = new ApplePurchaseWork { Proof = new ServerPurchaseProof {
                        TransactionId = verified.TransactionId, ProductId = verified.ProductId,
                        Owner = store.Owner, Environment = store.Environment, AccountToken = verified.AccountToken, OperationId = request.OperationId,
                        SignedTransactionHash = AccountMutationFence.Hash(request.SignedTransaction),
Verified = true, Rewards = expected } };
                    receipt = new ServerMutationReceipt { Id = id, Kind = Kind,
                        PayloadHash = IdentityHash(work.Proof, registered.ToString()), ResultJson = JsonSerializer.Serialize(work) };
                    journal.ServerMutations.Add(receipt);
                    writeLock = await store.WriteAsync(journal, writeLock);
                    if (string.IsNullOrEmpty(writeLock)) return Result("conflict");
                }
                if (!string.IsNullOrEmpty(journal.DeletionOperationId)) return Result("deletion_pending");
                for (int i = work.NextReward; i < expected.Count; i++)
                {
                    // Durable CAS claim precedes each service-token grant. Competing/replayed calls cannot both grant.
                    work.Stage = "grant_started";
                    receipt.ResultJson = JsonSerializer.Serialize(work);
                    writeLock = await store.WriteAsync(journal, writeLock);
                    if (string.IsNullOrEmpty(writeLock)) return Result("pending");
                    var reward = expected[i];
                    if (reward.inventory) await store.GrantInventoryAsync(reward.id, request.TransactionId);
                    else await store.GrantCurrencyAsync(reward.id, reward.amount);
                    work.NextReward = i + 1;
                    work.Stage = "ready";
                    receipt.ResultJson = JsonSerializer.Serialize(work);
                    writeLock = await store.WriteAsync(journal, writeLock);
                    if (string.IsNullOrEmpty(writeLock)) return Result("pending");
                }
                receipt.Status = "applied";
                receipt.ResultJson = JsonSerializer.Serialize(work);
                if (string.IsNullOrEmpty(await store.WriteAsync(journal, writeLock))) return Result("pending");
                return new ServerMutationResult<ServerPurchaseProof> { Status = "applied", Value = work.Proof };
            }
            catch (Exception)
            {
                // If the completion write succeeded but its reply was lost, this read returns the saved proof.
                // It never grants, clears a receipt or retries an uncertain Economy mutation.
                return await StatusAsync(store, request.OperationId, request.TransactionId, request.ProductId);
            }
        }

        private static ServerMutationResult<ServerPurchaseProof> From(ServerMutationReceipt receipt, IApplePurchaseStore store,
            string transactionId, string productId)
        {
            if (receipt.Kind != Kind) return Result("identity_mismatch");
            var work = JsonSerializer.Deserialize<ApplePurchaseWork>(receipt.ResultJson);
            if (work?.Proof == null || !work.Proof.Verified || work.Proof.Owner != store.Owner ||
                work.Proof.Environment != store.Environment || work.Proof.TransactionId != transactionId ||
                work.Proof.ProductId != productId || !Guid.TryParse(work.Proof.AccountToken, out var token) ||
                !Guid.TryParseExact(work.Proof.OperationId, "N", out _) || work.Proof.SignedTransactionHash?.Length != 64 ||
                receipt.PayloadHash != IdentityHash(work.Proof, token.ToString())) return Result("identity_mismatch");
            var expected = Expected(productId, out _);
            if (expected == null || !RewardsMatch(expected, work.Proof.Rewards) ||
                work.NextReward < 0 || work.NextReward > expected.Count ||
                (work.Stage != "ready" && work.Stage != "grant_started")) return Result("identity_mismatch");
            if (receipt.Status != "applied") return Result("pending");
            if (work.Stage != "ready" || work.NextReward != expected.Count) return Result("identity_mismatch");
            return new ServerMutationResult<ServerPurchaseProof> { Status = "applied", Value = work.Proof, Replay = true };
}
        private static bool Valid(JournalRead? read) => read?.Journal != null && !string.IsNullOrEmpty(read.WriteLock) &&
            read.Journal.ServerMutations != null && read.Journal.ServerMutations.All(r => r != null &&
                Guid.TryParseExact(r.Id, "N", out _) && !string.IsNullOrEmpty(r.Kind) && r.PayloadHash?.Length == 64 &&
                (r.Status == "pending" || r.Status == "applied")) &&
            read.Journal.ServerMutations.GroupBy(r => r.Id).All(g => g.Count() == 1);
        private static bool ValidIdentity(string operationId, string transactionId) => Guid.TryParseExact(operationId, "N", out _) &&
            !string.IsNullOrEmpty(transactionId) && transactionId.Length <= 64 && transactionId.All(c => c >= '0' && c <= '9');
        private static string ReceiptId(string transactionId) => AccountMutationFence.Hash("apple_signed_purchase|" + transactionId).Substring(0, 32);
        private static string IdentityHash(ServerPurchaseProof proof, string token) => AccountMutationFence.Hash(
            proof.Owner + "|" + proof.Environment + "|" + proof.TransactionId + "|" + proof.ProductId + "|" + token);
        private static ServerMutationResult<ServerPurchaseProof> Result(string status) => new ServerMutationResult<ServerPurchaseProof> { Status = status };
        public static bool RewardsMatch(List<ServerPurchaseReward> expected, List<ServerPurchaseReward> actual) =>
            expected != null && actual != null && expected.Count == actual.Count &&
            expected.All(e => actual.Count(a => a != null && a.id == e.id && a.amount == e.amount && a.inventory == e.inventory) == 1);
        public static List<ServerPurchaseReward>? Expected(string productId, out string economyId)
        {
            economyId = "";
            if (productId == "cityblocks.noads")
            {
                economyId = "RMP_NOADS";
                return new List<ServerPurchaseReward> { new ServerPurchaseReward { id = "NO_ADS", amount = 1, inventory = true } };
            }
            int coins, uses;
            switch (productId)
            {
                case "cityblocks.bundle.small": economyId = "RMP_SMALL"; coins = 2500; uses = 3; break;
                case "cityblocks.bundle.medium": economyId = "RMP_MEDIUM"; coins = 6000; uses = 5; break;
                case "cityblocks.bundle.large": economyId = "RMP_LARGE"; coins = 16000; uses = 12; break;
                case "cityblocks.bundle.mega": economyId = "RMP_MEGA"; coins = 35000; uses = 25; break;
                default: return null; // Starter, Rescue and legacy IDs remain closed.
            }
            return new List<ServerPurchaseReward> {
                new ServerPurchaseReward { id = "COINS", amount = coins }, new ServerPurchaseReward { id = "PU_DELETE", amount = uses },
                new ServerPurchaseReward { id = "PU_LOOKAHEAD", amount = uses }, new ServerPurchaseReward { id = "PU_LEVELUP", amount = uses },
                new ServerPurchaseReward { id = "PU_EXTRATURNS", amount = uses } };
        }
    }
}
