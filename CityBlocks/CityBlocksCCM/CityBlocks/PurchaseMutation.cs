using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    /// <summary>
    /// Use the server-issued AccountToken with Apple before opening the payment sheet.
    /// SignedTransaction is order.Info.Apple.jwsRepresentation; AppReceipt/cost/currency are retained legacy fields,
    /// not grant authority. Reuse the transaction identity after interruption; status never grants anything.
    /// </summary>
    public sealed class ServerPurchaseRequest
{
        public string OperationId { get; set; } = "";
        public string TransactionId { get; set; } = "";
        public string ProductId { get; set; } = "";
        public string EconomyId { get; set; } = "";
        public string AccountToken { get; set; } = "";
        public string AppReceipt { get; set; } = "";
        public string SignedTransaction { get; set; } = "";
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
        public string Owner { get; set; } = "";
        public string Environment { get; set; } = "";
        public string AccountToken { get; set; } = "";
        public string OperationId { get; set; } = "";
public string SignedTransactionHash { get; set; } = "";
        public bool Verified { get; set; }
        public List<ServerPurchaseReward> Rewards { get; set; } = new List<ServerPurchaseReward>();
}
    public static class PurchaseMutation
    {
        // Backend support is implemented. Client checkout gates and deployed modules are unchanged by this source edit.
        public static bool LiveEnabled => true;
    }

    public sealed class PurchaseMutationModule
    {
        private readonly Unity.Services.CloudCode.Apis.IGameApiClient api;
        public PurchaseMutationModule(Unity.Services.CloudCode.Apis.IGameApiClient api) { this.api = api; }

        [Unity.Services.CloudCode.Core.CloudCodeFunction("GetApplePurchaseAccountToken")]
        public Task<ServerPurchaseAccount> GetApplePurchaseAccountToken(Unity.Services.CloudCode.Core.IExecutionContext context)
        {
            EnsureContext(context);
            return ApplePurchaseFulfillment.AccountAsync(new Store(api, context));
        }

        [Unity.Services.CloudCode.Core.CloudCodeFunction("GetFencedApplePurchaseStatus")]
        public Task<ServerMutationResult<ServerPurchaseProof>> GetFencedApplePurchaseStatus(
            Unity.Services.CloudCode.Core.IExecutionContext context, string operationId, string transactionId, string productId)
        {
            EnsureContext(context);
            return ApplePurchaseFulfillment.StatusAsync(new Store(api, context, readOnly: true), operationId, transactionId, productId);
        }

        [Unity.Services.CloudCode.Core.CloudCodeFunction("RedeemFencedApplePurchase")]
        public Task<ServerMutationResult<ServerPurchaseProof>> RedeemFencedApplePurchase(
            Unity.Services.CloudCode.Core.IExecutionContext context, ServerPurchaseRequest request)
        {
            EnsureContext(context);
            return ApplePurchaseFulfillment.RedeemAsync(new Store(api, context), request, DateTimeOffset.UtcNow);
        }

        private static void EnsureContext(Unity.Services.CloudCode.Core.IExecutionContext context)
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            if (context.ProjectId != "59df1639-a463-491f-8463-f5c8050ff1a0" ||
                (context.EnvironmentId != "d2bd855b-8d2a-415c-85cc-ce00b5220dd9" && context.EnvironmentId != "1d180f4b-47aa-4b56-b5ce-92ac83466f57"))
                throw new InvalidOperationException("Purchase project/environment mismatch.");
        }

        private sealed class Store : IApplePurchaseStore
        {
            private readonly Unity.Services.CloudCode.Apis.IGameApiClient api;
            private readonly Unity.Services.CloudCode.Core.IExecutionContext context;
            private readonly PowerUpModule.Store journal;
            private readonly bool readOnly;
            public string Owner => context.PlayerId!;
            public string Environment => context.EnvironmentId;
            public bool Development => Environment == "d2bd855b-8d2a-415c-85cc-ce00b5220dd9";
            public Store(Unity.Services.CloudCode.Apis.IGameApiClient api,
                Unity.Services.CloudCode.Core.IExecutionContext context, bool readOnly = false)
            {
                this.api = api; this.context = context; this.readOnly = readOnly;
                journal = new PowerUpModule.Store(api, context, readOnly: readOnly);
            }
            public Task<JournalRead?> ReadAsync() => journal.ReadAsync();
            public Task<string> WriteAsync(PowerUpJournal value, string writeLock) => journal.WriteAsync(value, writeLock);
            public Task<long> ReadBalanceAsync(string currencyId) => journal.ReadBalanceAsync(currencyId);
            public Task<long> DecrementAsync(string currencyId) => throw new InvalidOperationException("Purchases never debit power-ups.");

            public async Task<ServerPurchaseDefinition> ReadDefinitionAsync(string economyId)
            {
                var response = await api.EconomyConfiguration.GetPlayerConfigurationAsync(context, context.ServiceToken,
                    context.ProjectId, Owner);
                var matches = new List<Unity.Services.Economy.Model.RealMoneyPurchaseResource>();
                foreach (var resource in response.Data.Results)
                    if (resource.ActualInstance is Unity.Services.Economy.Model.RealMoneyPurchaseResource purchase && purchase.Id == economyId)
                        matches.Add(purchase);
if (matches.Count != 1 || matches[0].StoreIdentifiers == null || matches[0].Rewards == null)
                    throw new InvalidOperationException("Published Economy purchase definition missing or ambiguous.");
                var result = new ServerPurchaseDefinition { ProductId = matches[0].StoreIdentifiers.AppleAppStore ?? "" };
                foreach (var reward in matches[0].Rewards)
                    result.Rewards.Add(new ServerPurchaseReward { id = reward.ResourceId, amount = reward.Amount,
                        inventory = reward.ResourceId == "NO_ADS" });
                return result;
            }

            public async Task GrantCurrencyAsync(string currencyId, int amount)
            {
                if (readOnly) throw new InvalidOperationException("Status cannot grant currency.");
                await AccountLifecycleGuard.EnsureMutationAllowedAsync(api, context);
                await api.EconomyCurrencies.IncrementPlayerCurrencyBalanceAsync(context, context.ServiceToken,
                    context.ProjectId, Owner, currencyId, new Unity.Services.Economy.Model.CurrencyModifyBalanceRequest(currencyId, amount, null!));
            }

            public async Task GrantInventoryAsync(string inventoryId, string transactionId)
            {
                if (readOnly || inventoryId != "NO_ADS") throw new InvalidOperationException("Inventory grant not allowed.");
                await AccountLifecycleGuard.EnsureMutationAllowedAsync(api, context);
                var inventory = await api.EconomyInventory.GetPlayerInventoryAsync(context, context.ServiceToken,
                    context.ProjectId, Owner, inventoryItemIds: new List<string> { "NO_ADS" });
                if (System.Linq.Enumerable.Any(inventory.Data.Results, item => item.InventoryItemId == "NO_ADS")) return;
                await api.EconomyInventory.AddInventoryItemAsync(context, context.ServiceToken, context.ProjectId, Owner,
                    new Unity.Services.Economy.Model.AddInventoryRequest(inventoryId, null!, null!));
            }
        }
    }
}
