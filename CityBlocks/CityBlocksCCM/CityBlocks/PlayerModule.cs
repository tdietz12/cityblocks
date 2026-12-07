using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Unity.Services.CloudCode.Apis;
using Unity.Services.CloudCode.Core;
using Unity.Services.CloudSave.Model;
using Unity.Services.Economy.Model;

namespace CityBlocks.CloudCode
{
    /// <summary>
    /// City Blocks player functions (module name "CityBlocks", from Assets/CloudCode/CityBlocks.ccmr).
    /// Option B backend: only these functions may change Economy balances; the client reads them.
    /// </summary>
    public class PlayerModule
    {
        private readonly IGameApiClient gameApiClient;
        private readonly ILogger<PlayerModule> logger;

        public PlayerModule(IGameApiClient gameApiClient, ILogger<PlayerModule> logger)
        {
            this.gameApiClient = gameApiClient;
            this.logger = logger;
        }

        [CloudCodeFunction("BuyContinue")]
        public Task<CoinContinueResult> BuyContinue(IExecutionContext context, string attemptId, int continueIndex)
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            return CoinContinue.BuyAsync(new PowerUpModule.Store(gameApiClient, context), attemptId, continueIndex);
        }

        [CloudCodeFunction("GetContinueStatus")]
        public Task<CoinContinueResult> GetContinueStatus(IExecutionContext context, string attemptId, int continueIndex)
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            return CoinContinue.StatusAsync(new PowerUpModule.Store(gameApiClient, context, readOnly: true), attemptId, continueIndex);
        }

        /// <summary>Current server time in UTC, ISO 8601 round-trip format(e.g. 2026-01-31T09:15:00.0000000Z).</summary>
        [CloudCodeFunction("GetServerTime")]
        public string GetServerTime() => FormatUtc(DateTime.UtcNow);

        /// <summary>
        /// Called on launch / resume. Grants the welcome bundle once (500 coins) and, when the client sends its local
        /// power-up counts, moves them into Economy once (capped). Returns balances, no-ads and server time.
        /// All Economy writes use the service token (Access Control refuses player-token writes).
        /// </summary>
        [CloudCodeFunction("Bootstrap")]
        public async Task<BootstrapResult> Bootstrap(IExecutionContext context, Dictionary<string, int>? legacyPowerUps = null)
        {
            if (!RetainedAccountLifecycle.LiveEnabled)
                return await BootstrapJournalAsync(context, legacyPowerUps, true, "");
            var lifecycle = new PrivateLifecycleStore(gameApiClient, context);
            string operationId = Guid.NewGuid().ToString("N");
            var result = await RetainedAccountLifecycle.BootstrapAsync(lifecycle, lifecycle.Owner, operationId,
                initialized => BootstrapJournalAsync(context, legacyPowerUps, !initialized, operationId));
            if (result.Status != "applied" || result.Value == null)
                throw new InvalidOperationException("Bootstrap lifecycle is unavailable or pending; no automatic grant retry.");
            return result.Value;
        }

        [CloudCodeFunction("GetRetainedBootstrapStatus")]
        public async Task<string> GetRetainedBootstrapStatus(IExecutionContext context)
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            if (!RetainedAccountLifecycle.LiveEnabled) return "unavailable";
            var lifecycle = new PrivateLifecycleStore(gameApiClient, context);
            var read = await lifecycle.ReadAsync();
            if (!RetainedAccountLifecycle.Matches(read, lifecycle.Owner)) return "not_initialized";
            if (read!.Record.State != AccountLifecycleState.Active) return "deletion_pending";
            if (!string.IsNullOrEmpty(read.Record.BootstrapPendingOperationId)) return "pending";
            return read.Record.BootstrapInitialized ? "initialized" : "not_initialized";
        }

        private async Task<BootstrapResult> BootstrapJournalAsync(IExecutionContext context,
            Dictionary<string, int>? legacyPowerUps, bool allowInitialization, string bootstrapOperationId)
        {
            var store = new PowerUpModule.Store(gameApiClient, context, bootstrapOperationId);
            var read = await store.ReadAsync();
            if (read == null)
            {
                if (!allowInitialization) throw new InvalidOperationException("Initialized player marker is missing; no grants or recreation.");
                return await BootstrapCoreAsync(context, legacyPowerUps, true);
            }
            if (!string.IsNullOrEmpty(read.Journal.DeletionOperationId))
                throw new InvalidOperationException("Account deletion is pending.");
            var migration = await gameApiClient.CloudSaveData.GetProtectedItemsAsync(context, context.ServiceToken,
                context.ProjectId, context.PlayerId!, new List<string> { Rules.LegacyMigratedKey });
            if (legacyPowerUps == null || migration.Data.Results.Any(item => item.Key == Rules.LegacyMigratedKey))
                return await BootstrapCoreAsync(context, null, false);
            string payload = System.Text.Json.JsonSerializer.Serialize(new SortedDictionary<string, int>(legacyPowerUps));
            var result = await AccountMutationFence.ExecuteAsync(store, Guid.NewGuid().ToString("N"), "bootstrap_migration",
                AccountMutationFence.Hash(payload), () => BootstrapCoreAsync(context, legacyPowerUps, false));
            if (result.Status != "applied" || result.Value == null)
                throw new InvalidOperationException("Bootstrap migration is pending; no automatic grant retry.");
            return result.Value;
        }

        private async Task<BootstrapResult> BootstrapCoreAsync(IExecutionContext context,
            Dictionary<string, int>? legacyPowerUps, bool allowInitialization)
        {
            string token = context.ServiceToken;
            string projectId = context.ProjectId;
            string playerId = context.PlayerId ?? throw new InvalidOperationException("Bootstrap needs a signed-in player.");
            var result = new BootstrapResult();

            var flags = await gameApiClient.CloudSaveData.GetProtectedItemsAsync(context, token, projectId, playerId,
                new List<string> { Rules.WelcomeGrantedKey, Rules.LegacyMigratedKey });
            var done = new HashSet<string>(flags.Data.Results.Select(item => item.Key));
            if (!allowInitialization && !done.Contains(Rules.WelcomeGrantedKey))
                throw new InvalidOperationException("Initialized account marker disappeared; bootstrap grants refused.");

            if (!done.Contains(Rules.WelcomeGrantedKey))
            {
                await IncrementAsync(context, token, projectId, playerId, EconomyIds.Coins, Rules.WelcomeCoins);
                await SetFlagAsync(context, token, projectId, playerId, Rules.WelcomeGrantedKey);
                result.WelcomeCoinsGranted = Rules.WelcomeCoins;
                logger.LogInformation("Welcome bundle granted to {PlayerId}", playerId);
            }

            if (legacyPowerUps != null && !done.Contains(Rules.LegacyMigratedKey))
            {
                foreach (var grant in Rules.PlanMigration(legacyPowerUps))
                {
                    await IncrementAsync(context, token, projectId, playerId, EconomyIds.PowerUpCurrencies[grant.Key], grant.Value);
                    result.Migrated[grant.Key] = grant.Value;
                }
                await SetFlagAsync(context, token, projectId, playerId, Rules.LegacyMigratedKey);
                logger.LogInformation("Legacy power-ups migrated for {PlayerId}: {Count} types", playerId, result.Migrated.Count);
            }

            var balances = await gameApiClient.EconomyCurrencies.GetPlayerCurrenciesAsync(context, token, projectId, playerId);
            foreach (var balance in balances.Data.Results)
            {
                if (balance.CurrencyId == EconomyIds.Coins) result.Coins = balance.Balance;
                foreach (var powerUp in EconomyIds.PowerUpCurrencies)
                    if (powerUp.Value == balance.CurrencyId) result.PowerUps[powerUp.Key] = balance.Balance;
            }
            foreach (var powerUp in EconomyIds.PowerUpCurrencies.Keys)
                if (!result.PowerUps.ContainsKey(powerUp)) result.PowerUps[powerUp] = 0;

            var inventory = await gameApiClient.EconomyInventory.GetPlayerInventoryAsync(context, token, projectId, playerId,
                inventoryItemIds: new List<string> { EconomyIds.NoAds });
            result.AdsRemoved = inventory.Data.Results.Any(item => item.InventoryItemId == EconomyIds.NoAds);

            result.ServerTimeUtc = FormatUtc(DateTime.UtcNow);
            return result;
        }

        /// <summary>
        /// Fail closed until trusted pre-grant Apple transaction/owner validation is implemented.
        /// Economy redemption validates and grants in one request; checking its response afterward is too late.
        /// </summary>
        [CloudCodeFunction("GetStarterEligibility")]
        public Task<StarterClaimResult> GetStarterEligibility(IExecutionContext context)
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            return Task.FromResult(new StarterClaimResult { Status = "verification_unavailable" });
        }

        [CloudCodeFunction("RedeemStarterPurchase")]
        public Task<StarterClaimResult> RedeemStarterPurchase(IExecutionContext context, string transactionId, string receipt,
            int localCost, string localCurrency)
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            // No reservation, Economy call, receipt logging, or grant. A client-supplied transaction ID is not ownership proof.
            return Task.FromResult(new StarterClaimResult { Status = "verification_unavailable" });
        }

        private sealed class StarterRedeemer : IStarterRedeemer
        {
            private readonly IGameApiClient api;
            private readonly IExecutionContext context;
            public StarterRedeemer(IGameApiClient api, IExecutionContext context) { this.api = api; this.context = context; }

            public async Task<StarterRedeemOutcome> RedeemAsync(string receipt, int localCost, string localCurrency)
            {
                var response = await api.EconomyPurchases.RedeemAppleAppStorePurchaseAsync(context, context.ServiceToken,
                    context.ProjectId, context.PlayerId!,
                    new PlayerPurchaseAppleappstoreRequest(Rules.StarterEconomyId, receipt, localCost, localCurrency));
                var data = response.Data;
                var outcome = new StarterRedeemOutcome { VerifiedReceipt = data?.Verification?.Store?.Receipt };
                string status = data?.Verification?.Status.ToString() ?? "";
                outcome.Status = status.Equals("VALID", StringComparison.OrdinalIgnoreCase) ? StarterRedeemStatus.Valid :
                    status.StartsWith("INVALID", StringComparison.OrdinalIgnoreCase) && !status.Contains("ALREADY", StringComparison.OrdinalIgnoreCase)
                        ? StarterRedeemStatus.Invalid : StarterRedeemStatus.Unknown;
                var currencies = data?.Rewards?.Currency;
                if (currencies != null)
                    foreach (var currency in currencies)
                    {
                        if (currency == null) { outcome.Status = StarterRedeemStatus.Unknown; continue; }
                        long amount = currency.Amount;
                        outcome.Rewards[currency.Id] = outcome.Rewards.TryGetValue(currency.Id, out long sum) ? sum + amount : amount;
                    }
                // Inventory rewards are never expected for Starter; their presence fails RewardsMatch via an extra key.
                var inventory = data?.Rewards?.Inventory;
                if (inventory != null && inventory.Count > 0) outcome.Rewards["INVENTORY"] = inventory.Count;
                return outcome;
            }
        }

        private Task IncrementAsync(IExecutionContext context, string token, string projectId, string playerId, string currencyId, long amount)
            => gameApiClient.EconomyCurrencies.IncrementPlayerCurrencyBalanceAsync(context, token, projectId, playerId, currencyId,
                new CurrencyModifyBalanceRequest(currencyId, amount, null!));

        private Task SetFlagAsync(IExecutionContext context, string token, string projectId, string playerId, string key)
            => gameApiClient.CloudSaveData.SetProtectedItemAsync(context, token, projectId, playerId,
                new SetItemBody(key, FormatUtc(DateTime.UtcNow), null!));

        public static string FormatUtc(DateTime utc) => utc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
    }
}
