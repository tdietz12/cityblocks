using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Unity.Services.CloudCode.Apis;
using Unity.Services.CloudCode.Core;

namespace CityBlocks.CloudCode
{
    public class LevelRewardsModule
    {
        private readonly IGameApiClient api;
        private readonly ILogger<LevelRewardsModule> logger;
        public LevelRewardsModule(IGameApiClient api, ILogger<LevelRewardsModule> logger)
        {
            this.api = api;
            this.logger = logger;
        }

        // The caller reports a win, not reward amounts. Board simulation is not validated here.
        [CloudCodeFunction("AwardLevelRewards")]
        public async Task<LevelRewardResult> AwardLevelRewards(IExecutionContext context, int levelNumber)
        {
            var result = await LevelRewardClaim.ExecuteAsync(new Store(api, context), RewardCatalog.Deployed,
                levelNumber, DateTimeOffset.UtcNow);
            logger.LogInformation("First-win reward for {PlayerId} level {LevelNumber}: {Status}",
                context.PlayerId, levelNumber, result.Status);
            return result;
        }

        [CloudCodeFunction("AwardLevelAttemptRewards")]
        public async Task<LevelRewardResult> AwardLevelAttemptRewards(IExecutionContext context, int levelNumber, string attemptId)
        {
            var result = await LevelRewardClaim.ForAttemptAsync(new Store(api, context), RewardCatalog.Deployed,
                levelNumber, DateTimeOffset.UtcNow, attemptId);
            logger.LogInformation("Attempt reward for {PlayerId} level {LevelNumber}: {Status}",
                context.PlayerId, levelNumber, result.Status);
            return result;
        }

        [CloudCodeFunction("SettleOfflineLevelRewardV1")]
        public async Task<LevelRewardResult> SettleOfflineLevelRewardV1(IExecutionContext context, int levelNumber,
            string attemptId, string rewardContract, long coinsSpent, long deleteSpent, long levelUpSpent,
            long lookAheadSpent, long extraTurnsSpent)
        {
            var spent = new RewardBundle { Coins = coinsSpent, DeleteUses = deleteSpent, LevelUpUses = levelUpSpent,
                LookAheadUses = lookAheadSpent, ExtraTurnsUses = extraTurnsSpent };
            var result = await LevelRewardClaim.SettleOfflineAsync(new Store(api, context), RewardCatalog.Deployed,
                levelNumber, DateTimeOffset.UtcNow, attemptId, rewardContract, spent);
            logger.LogInformation("Offline reward settlement for {PlayerId} level {LevelNumber}: {Status}",
                context.PlayerId, levelNumber, result.Status);
            return result;
        }

        [CloudCodeFunction("GetWelcomeRewardStatus")]
        public async Task<LevelRewardResult> GetWelcomeRewardStatus(IExecutionContext context)
        {
            await AccountLifecycleGuard.EnsureMutationAllowedAsync(api, context);
            return await WelcomeRewardClaim.ExecuteAsync(new Store(api, context, readOnly: true), false, DateTimeOffset.UtcNow);
        }

        [CloudCodeFunction("ClaimWelcomeReward")]
        public Task<LevelRewardResult> ClaimWelcomeReward(IExecutionContext context) =>
            WelcomeRewardClaim.ExecuteAsync(new Store(api, context), true, DateTimeOffset.UtcNow);

        // Editor test tool only. The environment check runs before any player data is read.
        [CloudCodeFunction("GrantTestPowerUps")]
        public async Task<TestPowerUpGrantResult> GrantTestPowerUps(IExecutionContext context)
        {
            if (context.EnvironmentName != TestPowerUpGrant.AllowedEnvironment) return new TestPowerUpGrantResult { Status = "unavailable" };
            var result = await TestPowerUpGrant.ExecuteAsync(new Store(api, context), context.EnvironmentName, DateTimeOffset.UtcNow);
            logger.LogInformation("Development test power-up grant for {PlayerId}: {Status}", context.PlayerId, result.Status);
            return result;
        }

        internal sealed class Store : ILevelRewardStore
        {
            private readonly IGameApiClient api;
            private readonly IExecutionContext context;
            private readonly string playerId;
            private readonly bool readOnly;
            public Store(IGameApiClient api, IExecutionContext context, bool readOnly = false)
            {
                this.api = api;
                this.context = context;
                this.readOnly = readOnly;
                playerId = context.PlayerId ?? throw new InvalidOperationException("A signed-in player is required.");
            }
            public async Task<JournalRead?> ReadAsync()
            {
                if (!readOnly) await AccountLifecycleGuard.EnsureMutationAllowedAsync(api, context);
                var response = await api.CloudSaveData.GetProtectedItemsAsync(context, context.ServiceToken,
                    context.ProjectId, playerId, new List<string> { Rules.WelcomeGrantedKey });
                var item = response.Data.Results.FirstOrDefault(i => i.Key == Rules.WelcomeGrantedKey);
                if (item == null) return null;
                string value = item.Value?.ToString() ?? "";
                var journal = value.TrimStart().StartsWith("{")
                    ? JsonSerializer.Deserialize<PowerUpJournal>(value) ?? throw new InvalidOperationException("Invalid journal.")
                    : new PowerUpJournal { WelcomeGrantedAt = value };
                return new JournalRead { Journal = journal, WriteLock = item.WriteLock };
            }
            public async Task<string> WriteAsync(PowerUpJournal journal, string writeLock)
            {
                if (readOnly) throw new InvalidOperationException("Read-only recovery cannot write a journal.");
                var response = await api.CloudSaveData.SetProtectedItemAsync(context, context.ServiceToken,
                    context.ProjectId, playerId, new Unity.Services.CloudSave.Model.SetItemBody(
                        Rules.WelcomeGrantedKey, JsonSerializer.Serialize(journal), writeLock));
                return response.Data.WriteLock;
            }
            public async Task<long> IncrementAsync(string currencyId, long amount)
            {
                if (readOnly) throw new InvalidOperationException("Read-only recovery cannot grant currency.");
                var response = await api.EconomyCurrencies.IncrementPlayerCurrencyBalanceAsync(context, context.ServiceToken,
                    context.ProjectId, playerId, currencyId,
                    new Unity.Services.Economy.Model.CurrencyModifyBalanceRequest(currencyId, amount, null!));
                return response.Data.Balance;
            }
        }
    }
}
