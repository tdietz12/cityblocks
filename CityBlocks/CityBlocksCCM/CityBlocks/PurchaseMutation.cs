using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    public sealed class ServerPurchaseRequest
    {
        public string OperationId { get; set; } = "";
        public string TransactionId { get; set; } = "";
        public string ProductId { get; set; } = "";
        public string EconomyId { get; set; } = "";
        public string AccountToken { get; set; } = "";
        public string AppReceipt { get; set; } = "";
        public int LocalCost { get; set; }
        public string Currency { get; set; } = "";
    }
    public sealed class ServerPurchaseReward
    {
        public string id { get; set; } = "";
        public int amount { get; set; }
        public bool inventory { get; set; }
    }
    public sealed class ServerPurchaseProof
    {
        public string TransactionId { get; set; } = "";
        public string ProductId { get; set; } = "";
        public string VerifiedReceipt { get; set; } = "";
        public bool Verified { get; set; }
        public List<ServerPurchaseReward> Rewards { get; set; } = new List<ServerPurchaseReward>();
    }
    public sealed class ServerPurchaseAuthorization
    {
        public DeletionIdentity Identity { get; set; } = new DeletionIdentity();
        public string PayloadHash { get; set; } = "";
        public bool VerifiedBeforeGrant { get; set; }
    }
    public interface IServerPurchaseVerifier
    {
        bool Available { get; }
        // Must establish signed transaction/product/account-token ownership BEFORE Economy grants.
        // Receipt inclusion, a client account token, or a post-grant response alone is insufficient.
        Task<ServerPurchaseAuthorization?> VerifyBeforeGrantAsync(DeletionIdentity identity, ServerPurchaseRequest request);
    }
    public interface IServerPurchaseRedeemer
    {
        // No live implementation is supplied. Retain pending on unknown grant outcome.
        Task<ServerPurchaseProof> RedeemAsync(ServerPurchaseRequest request);
    }
    public static class PurchaseMutation
    {
        public static bool LiveEnabled => false;
        public static async Task<ServerMutationResult<ServerPurchaseProof>> RedeemAsync(IPowerUpUseStore journal,
            IServerPurchaseVerifier verifier, IServerPurchaseRedeemer redeemer, DeletionIdentity identity, ServerPurchaseRequest request)
        {
            if (identity == null || !identity.Valid || request == null || request.OperationId != identity.OperationId ||
                !Guid.TryParse(request.AccountToken, out _) || string.IsNullOrWhiteSpace(request.TransactionId) ||
                request.LocalCost <= 0 || string.IsNullOrWhiteSpace(request.Currency) || !Mapped(request))
                return new ServerMutationResult<ServerPurchaseProof> { Status = "invalid" };
            // Clone before any await. Never journal raw app receipts or authorization codes.
            var frozen = JsonSerializer.Deserialize<ServerPurchaseRequest>(JsonSerializer.Serialize(request))!;
            var bound = JsonSerializer.Deserialize<DeletionIdentity>(JsonSerializer.Serialize(identity))!;
            string hash = AccountMutationFence.Hash(JsonSerializer.Serialize(frozen));
            if (!verifier.Available) return new ServerMutationResult<ServerPurchaseProof> { Status = "verification_unavailable" };
            ServerPurchaseAuthorization? authorization;
            try { authorization = await verifier.VerifyBeforeGrantAsync(
                JsonSerializer.Deserialize<DeletionIdentity>(JsonSerializer.Serialize(bound))!,
                JsonSerializer.Deserialize<ServerPurchaseRequest>(JsonSerializer.Serialize(frozen))!); }
            catch (Exception) { return new ServerMutationResult<ServerPurchaseProof> { Status = "verification_unavailable" }; }
            if (authorization == null || !authorization.VerifiedBeforeGrant ||
                !authorization.Identity.Matches(bound) || authorization.PayloadHash != hash)
                return new ServerMutationResult<ServerPurchaseProof> { Status = "verification_unavailable" };
            return await AccountMutationFence.ExecuteAsync(journal, frozen.OperationId, "apple_purchase", hash, async () =>
            {
                var proof = await redeemer.RedeemAsync(frozen);
                if (proof == null || !proof.Verified || proof.TransactionId != frozen.TransactionId ||
                    proof.ProductId != frozen.ProductId || !RewardsMatch(frozen, proof))
                    throw new InvalidOperationException("Purchase result is not verified; retain pending.");
                // Keep proof minimal: native client retains its receipt evidence; server journal never stores a raw receipt.
                proof.VerifiedReceipt = "";
                return proof;
            });
        }
        private static bool RewardsMatch(ServerPurchaseRequest request, ServerPurchaseProof proof)
        {
            if (proof.Rewards == null) return false;
            if (request.EconomyId == "RMP_NOADS") return proof.Rewards.Count == 1 &&
                proof.Rewards[0] != null && proof.Rewards[0].id == "NO_ADS" &&
                proof.Rewards[0].amount == 1 && proof.Rewards[0].inventory;
            int coins = request.EconomyId switch { "RMP_SMALL" => 2500, "RMP_MEDIUM" => 6000,
                "RMP_LARGE" => 16000, "RMP_MEGA" => 35000, _ => 0 };
            int uses = request.EconomyId switch { "RMP_SMALL" => 3, "RMP_MEDIUM" => 5,
                "RMP_LARGE" => 12, "RMP_MEGA" => 25, _ => 0 };
            if (coins == 0 || proof.Rewards.Count != 5) return false;
            foreach (string id in new[] { "COINS", "PU_DELETE", "PU_LOOKAHEAD", "PU_LEVELUP", "PU_EXTRATURNS" })
                if (System.Linq.Enumerable.Count(proof.Rewards, r => r != null && r.id == id &&
                    !r.inventory && r.amount == (id == "COINS" ? coins : uses)) != 1) return false;
            return true;
        }
        private static bool Mapped(ServerPurchaseRequest request) => request.EconomyId switch
        {
            "RMP_NOADS" => request.ProductId == "cityblocks.noads",
            "RMP_SMALL" => request.ProductId == "cityblocks.bundle.small",
            "RMP_MEDIUM" => request.ProductId == "cityblocks.bundle.medium",
            "RMP_LARGE" => request.ProductId == "cityblocks.bundle.large",
            "RMP_MEGA" => request.ProductId == "cityblocks.bundle.mega",
            _ => false // Starter and four legacy IDs are not inferred or enabled here.
        };
    }
    public sealed class PurchaseMutationModule
    {
        private readonly Unity.Services.CloudCode.Apis.IGameApiClient api;
        public PurchaseMutationModule(Unity.Services.CloudCode.Apis.IGameApiClient api) { this.api = api; }
        [Unity.Services.CloudCode.Core.CloudCodeFunction("GetFencedApplePurchaseStatus")]
        public async Task<ServerMutationResult<ServerPurchaseProof>> GetFencedApplePurchaseStatus(
            Unity.Services.CloudCode.Core.IExecutionContext context, string operationId, string transactionId, string productId)
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            if (!PurchaseMutation.LiveEnabled) return new ServerMutationResult<ServerPurchaseProof> { Status = "unavailable" };
            if (!Guid.TryParseExact(operationId, "N", out _)) return new ServerMutationResult<ServerPurchaseProof> { Status = "invalid" };
            try
            {
                var read = await new PowerUpModule.Store(api, context, readOnly: true).ReadAsync();
                var receipt = read == null ? null : System.Linq.Enumerable.SingleOrDefault(read.Journal.ServerMutations, r => r.Id == operationId);
                if (receipt == null) return new ServerMutationResult<ServerPurchaseProof> { Status = "not_found" };
                if (receipt.Kind != "apple_purchase") return new ServerMutationResult<ServerPurchaseProof> { Status = "identity_mismatch" };
                if (receipt.Status != "applied") return new ServerMutationResult<ServerPurchaseProof> { Status = "pending" };
                var proof = JsonSerializer.Deserialize<ServerPurchaseProof>(receipt.ResultJson);
                if (proof == null || !proof.Verified || proof.TransactionId != transactionId || proof.ProductId != productId)
                    return new ServerMutationResult<ServerPurchaseProof> { Status = "identity_mismatch" };
                return new ServerMutationResult<ServerPurchaseProof> { Status = "applied", Value = proof, Replay = true };
            }
            catch (Exception) { return new ServerMutationResult<ServerPurchaseProof> { Status = "unknown" }; }
        }
        [Unity.Services.CloudCode.Core.CloudCodeFunction("RedeemFencedApplePurchase")]
        public Task<ServerMutationResult<ServerPurchaseProof>> RedeemFencedApplePurchase(
            Unity.Services.CloudCode.Core.IExecutionContext context, ServerPurchaseRequest request)
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            // No live pre-grant verifier/adapter exists; do not grant merely because the SDK supports redemption.
            return Task.FromResult(new ServerMutationResult<ServerPurchaseProof> { Status = "verification_unavailable" });
        }
    }
}
