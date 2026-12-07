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
    public static class PurchaseMutation
    {
        // Compatibility gate only; no server purchase migration or grant implementation exists.
        public static bool LiveEnabled => false;
    }
public sealed class PurchaseMutationModule
    {
        private readonly Unity.Services.CloudCode.Apis.IGameApiClient api;
        public PurchaseMutationModule(Unity.Services.CloudCode.Apis.IGameApiClient api) { this.api = api; }
        [Unity.Services.CloudCode.Core.CloudCodeFunction("GetFencedApplePurchaseStatus")]
        public Task<ServerMutationResult<ServerPurchaseProof>> GetFencedApplePurchaseStatus(
            Unity.Services.CloudCode.Core.IExecutionContext context, string operationId, string transactionId, string productId)
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            // Preserve the existing unavailable response, including for malformed operation IDs.
            return Task.FromResult(new ServerMutationResult<ServerPurchaseProof> { Status = "unavailable" });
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
