using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Unity.Services.CloudCode;
using UnityEngine;

namespace CloudServices
{
    /// <summary>
    /// Client calls to the City Blocks Cloud Code module (CityBlocksCCM, deployed from Assets/CloudCode/CityBlocks.ccmr).
    /// Each call makes sure the player is signed in first and returns null instead of throwing when offline / failing.
    /// </summary>
    public static class CloudFunctions
    {
        /// <summary>Module name = file name of the .ccmr reference.</summary>
        public const string ModuleName = "CityBlocks";

        /// <summary>
        /// Calls Bootstrap: grants the welcome bundle once (server side), migrates local power-ups once when
        /// <paramref name="legacyPowerUps"/> is given (game name → count; sent from Step 26 on), and returns balances.
        /// Logs coins_earned / powerup_granted for anything this call granted. Null if offline / failed.
        /// </summary>
        public static async Task<PlayerSnapshot> BootstrapAsync(Dictionary<string, int> legacyPowerUps = null)
        {
            if (!await CloudBootstrap.EnsureSignedInAsync()) return null;
            var args = new Dictionary<string, object>();
            if (legacyPowerUps != null) args["legacyPowerUps"] = legacyPowerUps;
            try
            {
                PlayerSnapshot snapshot = await CloudCodeService.Instance.CallModuleEndpointAsync<PlayerSnapshot>(ModuleName, "Bootstrap", args);
                if (snapshot == null) return null;
                if (snapshot.WelcomeCoinsGranted > 0)
                    Gameplay.LevelAnalytics.CoinsEarned((int)snapshot.WelcomeCoinsGranted, "welcome", (int)snapshot.Coins);
                if (snapshot.Migrated != null)
                {
                    foreach (var moved in snapshot.Migrated)
                    {
                        if (moved.Value <= 0 || !Enum.TryParse(moved.Key, true, out Gameplay.GameController.PowerUpType type)) continue;
                        Gameplay.LevelAnalytics.PowerUpGranted(type, (int)moved.Value, "migration", (int)snapshot.PowerUp(moved.Key));
                    }
                }
                return snapshot;
            }
            catch (CloudCodeException exception)
            {
                Debug.LogWarning("[CloudFunctions] Bootstrap failed (" + exception.Reason + "): " + exception.Message);
                return null;
            }
        }

        /// <summary>Reports a campaign win. The server selects amounts and deduplicates claims.</summary>
        public static async Task<LevelWinRewardResult> AwardLevelRewardsAsync(int levelNumber, string attemptId,
            string owner, long session, string environment)
        {
            if (!await CloudBootstrap.EnsureSignedInAsync() || !ApplePurchaseRecovery.SessionMatches(owner, session, environment)) return null;
            var args = new Dictionary<string, object> { { "levelNumber", levelNumber } };
            bool legacy = string.IsNullOrEmpty(attemptId);
            if (!legacy) args["attemptId"] = attemptId;
            try
            {
                return await CloudCodeService.Instance.CallModuleEndpointAsync<LevelWinRewardResult>(ModuleName,
                    legacy ? "AwardLevelRewards" : "AwardLevelAttemptRewards", args);
            }
            catch (CloudCodeException exception)
            {
                Debug.LogWarning("[CloudFunctions] AwardLevelRewards failed (" + exception.Reason + "): " + exception.Message);
                return null;
            }
        }

        internal static async Task<LevelWinRewardResult> SettleOfflineLevelRewardAsync(OfflineCampaignRewards.Reward reward,
            string owner, long session, string environment)
        {
            if (!ApplePurchaseRecovery.SessionMatches(owner, session, environment) ||
                reward == null || reward.owner != owner || reward.environment != environment ||
                reward.state != OfflineCampaignRewards.PaymentState.Frozen) return null;
            var args = new Dictionary<string, object>
            {
                { "levelNumber", reward.level }, { "attemptId", reward.attempt }, { "rewardContract", reward.Contract },
                { "coinsSpent", reward.spent.coins }, { "deleteSpent", reward.spent.deleteUses },
                { "levelUpSpent", reward.spent.levelUpUses }, { "lookAheadSpent", reward.spent.lookAheadUses },
                { "extraTurnsSpent", reward.spent.extraTurnsUses }
            };
            try
            {
                var response = await CloudCodeService.Instance.CallModuleEndpointAsync<LevelWinRewardResult>(ModuleName,
                    "SettleOfflineLevelRewardV1", args);
                return ApplePurchaseRecovery.SessionMatches(owner, session, environment) && response?.LevelNumber == reward.level
                    ? response : null;
            }
            catch (CloudCodeException exception)
            {
                Debug.LogWarning("[LevelRewards] Offline settlement unavailable (" + exception.Reason + "); retained for retry.");
                return null;
            }
        }

        public static async Task<LevelWinRewardResult> WelcomeRewardAsync(bool claim, string owner, long session, string environment)
        {
            if (!PowerUpStoreAvailable() || !ApplePurchaseRecovery.SessionMatches(owner, session, environment)) return null;
            try
            {
                var response = await CloudCodeService.Instance.CallModuleEndpointAsync<LevelWinRewardResult>(ModuleName,
                    claim ? "ClaimWelcomeReward" : "GetWelcomeRewardStatus");
                return ApplePurchaseRecovery.SessionMatches(owner, session, environment) ? response : null;
            }
            catch (CloudCodeException exception)
            {
                // An older deployment may not have these endpoints. Leave other Main Menu flows unaffected.
                Debug.LogWarning("[WelcomeReward] Request unavailable (" + exception.Reason + ").");
                return null;
            }
        }

        private static bool PowerUpStoreAvailable() => Gameplay.PowerUpStore.CanAccessStore;

        public static Task<DailyRewardResponse> GetDailyRewardStatusAsync() => CallDailyAsync("GetDailyRewardStatusV2", null);
        public static Task<DailyRewardResponse> ClaimDailyRewardAsync() => CallDailyAsync("ClaimDailyRewardV2", null);
        public static Task<DailyRewardResponse> MigrateDailyRewardStateAsync(int streakDay, string lastClaimUtcDate)
            => CallDailyAsync("MigrateDailyRewardStateV2", new Dictionary<string, object>
            {
                { "streakDay", streakDay }, { "lastClaimUtcDate", lastClaimUtcDate ?? "" }
            });

        private static async Task<DailyRewardResponse> CallDailyAsync(string endpoint, Dictionary<string, object> args)
        {
            string owner = AccountService.PlayerId;
            long revision = AccountService.SessionRevision;
            if (!await CloudBootstrap.EnsureSignedInAsync()) return null;
            if (!string.IsNullOrEmpty(owner) && !CloudDailyRewards.IsCurrentSession(owner, revision)) return null;
            owner = AccountService.PlayerId;
            revision = AccountService.SessionRevision;
            try
            {
                var response = await CloudCodeService.Instance.CallModuleEndpointAsync<DailyRewardResponse>(ModuleName, endpoint, args);
                return CloudDailyRewards.IsCurrentSession(owner, revision) ? response : null;
            }
catch (CloudCodeException exception)
            {
                Debug.LogWarning("[DailyRewards] " + endpoint + " failed (" + exception.Reason + "): " + exception.Message);
                return null;
            }
        }

        public static async Task<PowerUpUseResponse> UsePowerUpAsync(string powerUp, string useId, string expectedPlayerId)
        {
            if (!await CloudBootstrap.EnsureSignedInAsync() || AccountService.PlayerId != expectedPlayerId) return null;
            try
            {
                return await CloudCodeService.Instance.CallModuleEndpointAsync<PowerUpUseResponse>(ModuleName, "UsePowerUp",
                    new Dictionary<string, object> { { "powerUp", powerUp }, { "useId", useId } });
            }
            catch (CloudCodeException exception)
            {
                Debug.LogWarning("[PowerUps] Use request retained: " + exception.Message);
                return null;
            }
        }

        /// <summary>Starter stays display-only. Eligibility is read-only and bound to the caller's exact account/session.</summary>
        public sealed class StarterEligibilityResponse
        {
            public string Status { get; set; }
            public bool Replay { get; set; }
        }

        public static async Task<StarterEligibilityResponse> GetStarterEligibilityAsync(string expectedOwner, long expectedSession)
        {
            string environment = CloudBootstrap.EnvironmentName;
            if (!ApplePurchaseRecovery.SessionMatches(expectedOwner, expectedSession, environment) || !ConnectivityService.IsOnline) return null;
            try
            {
                var result = await Unity.Services.CloudCode.CloudCodeService.Instance.CallModuleEndpointAsync<StarterEligibilityResponse>(
                    ModuleName, "GetStarterEligibility", new Dictionary<string, object>());
                return ApplePurchaseRecovery.SessionMatches(expectedOwner, expectedSession, environment) ? result : null;
            }
            catch (Exception)
            {
                // Never print Cloud Code request/response payloads. No retry or account initialization here.
                Debug.LogWarning("[Starter] Eligibility unavailable; checkout remains closed.");
                return null;
            }
        }

        /// <summary>Server eligibility alone never enables Starter or authorizes a native payment.</summary>
        internal static bool StarterCheckoutAllowed(StarterEligibilityResponse response) => false;

        public sealed class CoinContinueResponse
        {
            public string Status { get; set; }
            public string AttemptId { get; set; }
            public int ContinueIndex { get; set; }
            public long Cost { get; set; }
            public int MovesGranted { get; set; }
            public long BalanceAfter { get; set; }
            public bool Replay { get; set; }
        }

        internal static async Task<CoinContinueResponse> ContinueRequestAsync(bool statusOnly, string attemptId, int continueIndex,
            string owner, long session, string environment)
        {
            if (!ConnectivityService.IsOnline || !ApplePurchaseRecovery.SessionMatches(owner, session, environment)) return null;
            try
            {
                var response = await Unity.Services.CloudCode.CloudCodeService.Instance.CallModuleEndpointAsync<CoinContinueResponse>(
                    ModuleName, statusOnly ? "GetContinueStatusV2" : "BuyContinueV2",
                    new Dictionary<string, object> { { "attemptId", attemptId }, { "continueIndex", continueIndex } });
                return ApplePurchaseRecovery.SessionMatches(owner, session, environment) ? response : null;
            }
            catch (Exception) { Debug.LogWarning("[Continue] Result unavailable; no automatic spend retry."); return null; }
        }

        /// <summary>Server time in UTC, or null if offline / the call failed.</summary>
        public static async Task<DateTime?> GetServerTimeAsync()
        {
            if (!await CloudBootstrap.EnsureSignedInAsync()) return null;
            try
            {
                string value = await CloudCodeService.Instance.CallModuleEndpointAsync<string>(ModuleName, "GetServerTime");
                return DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
            }
            catch (CloudCodeException exception)
            {
                Debug.LogWarning("[CloudFunctions] GetServerTime failed (" + exception.Reason + "): " + exception.Message);
                return null;
            }
            catch (FormatException exception)
            {
                Debug.LogWarning("[CloudFunctions] GetServerTime returned an unexpected value: " + exception.Message);
                return null;
            }
        }
    }
}
