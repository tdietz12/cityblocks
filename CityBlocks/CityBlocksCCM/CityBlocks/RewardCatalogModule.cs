using System.Collections.Generic;
using Unity.Services.CloudCode.Core;

namespace CityBlocks.CloudCode
{
    public class RewardCatalogStatus
    {
        // Schema-1 flag for the legacy AwardLevelRewards endpoint.
        public bool FirstWinOnly { get; set; } = true;
        public string AttemptRewardPolicy { get; set; } = "per_completed_attempt";
        public int LevelCount { get; set; }
        public int DailyCount { get; set; }
    }

    public sealed class FirstTimeLevelRewardContract
    {
        public int Version { get; set; } = 1;
        public int WelcomeLevelId { get; set; }
        public Dictionary<int, Dictionary<string, long>> Levels { get; set; } = new Dictionary<int, Dictionary<string, long>>();
        public Dictionary<string, long> Welcome { get; set; } = new Dictionary<string, long>();
        public Dictionary<string, long> DailyDayOne { get; set; } = new Dictionary<string, long>();
    }

    public class RewardCatalogModule
    {
        [CloudCodeFunction("GetFirstTimeLevelRewardContract")]
        public FirstTimeLevelRewardContract GetFirstTimeLevelRewardContract(List<int> levelIds)
        {
            if (levelIds == null || levelIds.Count == 0 || levelIds.Count > RewardCatalog.Deployed.LevelCount)
                throw new System.ArgumentException("Invalid campaign prefix.", nameof(levelIds));
            var contract = new FirstTimeLevelRewardContract
            {
                WelcomeLevelId = WelcomeRewardClaim.LevelId,
                Welcome = WelcomeRewardClaim.CreateGrants(),
                DailyDayOne = RewardCatalog.Deployed.ForStreakDay(1).Grants()
            };
            foreach (int id in levelIds)
                contract.Levels.Add(id, RewardCatalog.Deployed.ForLevel(id).Grants());
            return contract;
        }

        [CloudCodeFunction("GetRewardCatalogStatus")]
        public RewardCatalogStatus GetRewardCatalogStatus() => new RewardCatalogStatus
        {
            LevelCount = RewardCatalog.Deployed.LevelCount,
            DailyCount = RewardCatalog.Deployed.DailyCount
        };
    }
}
