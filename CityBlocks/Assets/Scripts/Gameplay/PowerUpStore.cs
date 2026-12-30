using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    /// <summary>Inventory and purchase boundary for power-up use bundles.</summary>
    public static class PowerUpStore
    {
        private const string NoAdsEntitlementKey = "cityblocks_no_ads_owned";
        public static event Action<string> PurchaseRequested;
        public static event Action<int> InterstitialRequested;

        public static LevelProgressData LoadProgress()
        {
            LevelProgressData data = LevelProgressStore.Load();
            if (data.powerUps == null) data.powerUps = new PowerUpInventory();
            return data;
        }

        private static bool cloudUseBusy;
        public static bool IsBusy => cloudUseBusy;
        public static string Feedback { get; private set; } = "";
        public static bool CanUse => CloudServices.AccountDeletionService.CanMutate && CloudServices.ConnectivityService.IsOnline && CloudServices.CloudBootstrap.IsSignedIn &&
            CloudServices.PlayerWallet.HasValue && MigrationReady && !cloudUseBusy;
        public static bool CanAccessStore => CloudServices.AccountDeletionService.CanMutate && CloudServices.ConnectivityService.IsOnline && CloudServices.CloudBootstrap.IsSignedIn;
        private static bool MigrationReady => !string.IsNullOrEmpty(CloudServices.AccountService.PlayerId) &&
            PlayerPrefs.GetInt("cityblocks_powerups_migrated_" + CloudServices.AccountService.PlayerId, 0) == 1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCloudStatics() { cloudUseBusy = false; Feedback = ""; }

        public static Dictionary<string, int> LegacyMigrationPayload(string playerId)
        {
            if (PlayerPrefs.GetInt("cityblocks_powerups_migrated_" + playerId, 0) == 1) return null;
            string owner = PlayerPrefs.GetString("cityblocks_powerup_legacy_owner", "");
            if (string.IsNullOrEmpty(owner))
            {
                owner = playerId;
                PlayerPrefs.SetString("cityblocks_powerup_legacy_owner", owner);
                PlayerPrefs.Save();
            }
            var result = new Dictionary<string, int>();
            if (owner != playerId) return result;
            var inventory = LoadProgress().powerUps;
            int testCopies = PlayerPrefs.GetInt("cityblocks_powerup_test_excluded_" + playerId, 0);
            foreach (GameController.PowerUpType type in new[] { GameController.PowerUpType.delete, GameController.PowerUpType.levelUp,
                GameController.PowerUpType.lookAhead, GameController.PowerUpType.extraTurns })
                result[type.ToString()] = Mathf.Max(0, inventory.Get(type) - testCopies);
            return result;
        }

        public static void MarkMigrated(string playerId)
        {
            PlayerPrefs.SetInt("cityblocks_powerups_migrated_" + playerId, 1);
            PlayerPrefs.Save();
        }

        public static int Uses(GameController.PowerUpType type) =>
            (int)Math.Min(int.MaxValue, CloudServices.PlayerWallet.PowerUp(type.ToString()));

        internal static long OfflineUses(GameController.PowerUpType type) =>
            CloudServices.OfflineCampaignRewards.Available(OfflineCurrency(type));

        internal static bool CanUseOffline(GameController.PowerUpType type) =>
            CloudServices.OfflineCampaignRewards.TryGetOwner(out string owner) &&
            (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(PlayerPrefs.GetString("cityblocks_powerup_pending_" + owner, ""))) &&
            OfflineUses(type) > 0;

        internal static CloudServices.OfflineCampaignRewards.Currency OfflineCurrency(GameController.PowerUpType type) => type switch
        {
            GameController.PowerUpType.delete => CloudServices.OfflineCampaignRewards.Currency.Delete,
            GameController.PowerUpType.levelUp => CloudServices.OfflineCampaignRewards.Currency.LevelUp,
            GameController.PowerUpType.lookAhead => CloudServices.OfflineCampaignRewards.Currency.LookAhead,
            GameController.PowerUpType.extraTurns => CloudServices.OfflineCampaignRewards.Currency.ExtraTurns,
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };

        // Retained for old callers, but it must never deduct local inventory now.
        public static bool TryUse(GameController.PowerUpType type) => false;

        [Serializable] private class PendingUse { public string useId; public string type; public string context; }

        /// <summary>A saved last-use request can still be resolved after the wallet refreshes to zero.</summary>
        public static bool CanRequestUse(GameController.PowerUpType type)
        {
            if (!CanUse) return false;
            return CanRequestUse(true, Uses(type),
                PlayerPrefs.GetString("cityblocks_powerup_pending_" + CloudServices.AccountService.PlayerId, ""), type);
        }

        // Pure eligibility seam: never changes a saved request, balance, or account.
        internal static bool CanRequestUse(bool canUse, int uses, string savedRequest, GameController.PowerUpType type)
        {
            if (!canUse) return false;
            if (uses > 0) return true;
            if (string.IsNullOrEmpty(savedRequest)) return false;
            try
            {
                var pending = JsonUtility.FromJson<PendingUse>(savedRequest);
                return pending != null && !string.IsNullOrEmpty(pending.useId) &&
                    !string.IsNullOrEmpty(pending.context) && pending.type == type.ToString();
            }
            catch (Exception) { return false; }
        }

        public static async System.Threading.Tasks.Task<bool> TryUseAsync(GameController.PowerUpType type, string contextId)
        {
            if (!CanUse) { Feedback = CloudServices.ConnectivityService.IsOnline ? "Inventory is syncing or a use is pending." : "Offline — connect to use power-ups."; return false; }
            cloudUseBusy = true;
            Feedback = "Confirming power-up...";
            string owner = CloudServices.AccountService.PlayerId;
            string key = "cityblocks_powerup_pending_" + owner;
            try
            {
                PendingUse pending = null;
                string saved = PlayerPrefs.GetString(key, "");
                if (!string.IsNullOrEmpty(saved)) pending = JsonUtility.FromJson<PendingUse>(saved);
                if (pending == null)
                {
                    if (Uses(type) <= 0) { Feedback = "No uses available."; return false; }
                    if (!await CloudServices.ConnectivityService.EnsureOnlineAsync("powerup")) { Feedback = "Offline — connect to use power-ups."; return false; }
                    DateTime? time = await CloudServices.CloudFunctions.GetServerTimeAsync();
                    if (!time.HasValue || CloudServices.AccountService.PlayerId != owner) { Feedback = "Couldn't confirm server time."; return false; }
                    pending = new PendingUse
                    {
                        useId = new DateTimeOffset(time.Value).ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Guid.NewGuid().ToString("N"),
                        type = type.ToString(), context = contextId
                    };
                    PlayerPrefs.SetString(key, JsonUtility.ToJson(pending));
                    PlayerPrefs.Save();
                }
                var response = await CloudServices.CloudFunctions.UsePowerUpAsync(pending.type, pending.useId, owner);
                if (!CloudServices.AccountDeletionService.CanMutate || CloudServices.AccountService.PlayerId != owner) return false;
                if (response == null){ CloudServices.ConnectivityService.ReportCloudResult(false, "powerup"); Feedback = "Use saved for retry. Connect and try again."; return false; }
                CloudServices.ConnectivityService.ReportCloudResult(true, "powerup");
                if (response.Status == "applied" || response.Status == "insufficient")
                {
                    PlayerPrefs.DeleteKey(key);
                    PlayerPrefs.Save(); // Persist completion before the caller activates an effect.
                    CloudServices.PlayerWallet.ApplyPowerUpBalance(owner, pending.type, response.BalanceAfter);
                    _ = CloudServices.PlayerWallet.RefreshAsync();
                    if (response.Status == "insufficient"){ Feedback = "No uses available."; return false; }
                    if (pending.context != contextId || pending.type != type.ToString())
                    {
                        Feedback = "Previous request resolved. Retry your current power-up.";
                        return false;
                    }
                    Feedback = "";
                    return true;
                }
                Feedback = response.Status == "pending" ? "Use pending — no extra charge. Resolve it before using another." : "Use needs recovery before retrying.";
                return false;
            }
            catch (Exception exception)
            {
                Feedback = "Couldn't confirm use. Request retained for retry.";
                Debug.LogWarning("[PowerUps] " + exception.Message);
                return false;
            }
            finally { cloudUseBusy = false; }
        }

        /// <summary>Legacy purchase entry point. New purchases must be redeemed through Economy.</summary>
        public static void ConfirmNoAdsPurchase()
        {
            Debug.LogWarning("[IAP] Local No Ads purchase grants are disabled. Existing cached entitlements are preserved.");
        }

        // Preserve legacy device-local ownership; the new cloud cache never grants or migrates a purchase.
        public static bool AdsRemoved
        {
            get
            {
                bool local = LoadProgress().adsRemoved;
                if (!CloudServices.NoAdsDiagnostics.Enabled)
                    return local || PlayerPrefs.GetInt(NoAdsEntitlementKey, 0) == 1 || CloudServices.PlayerWallet.AdsRemoved;
                bool prefs = PlayerPrefs.GetInt(NoAdsEntitlementKey, 0) == 1;
                bool cloud = CloudServices.PlayerWallet.AdsRemoved; // Cache read only, including when legacy ownership also applies.
                CloudServices.NoAdsDiagnostics.ObserveSources(local, prefs, cloud);
                return local || prefs || cloud;
            }
        }

        /// <summary>Compatibility boundary only; never grant, mark processed, confirm, spend or resume locally.</summary>
        public static bool FulfillPurchase(StoreOfferDefinition offer, string transactionId, double value, string currency)
        {
            Debug.LogWarning("[IAP] Local purchase fulfillment is disabled. Server validation and native confirmation belong to UnityIapProvider.");
            return false;
        }

        public static void RestoreNoAdsEntitlement()
        {
            Debug.LogWarning("[IAP] Local No Ads restoration is disabled. Restore through the validated purchase provider.");
        }

        public static void RequestPurchase(string productId)
        {
            if (!CanAccessStore) { Feedback = "Offline — connect to open the store."; return; }
            if (!string.IsNullOrWhiteSpace(productId)) PurchaseRequested?.Invoke(productId);
        }

        public static void RequestInterstitialAfterWin(int levelNumber)
        {
            if (AdsRemoved)
            {
                CloudServices.NoAdsDiagnostics.RecordDecision(CloudServices.NoAdsDiagnostics.Placement.AfterWin,
                    CloudServices.NoAdsDiagnostics.Decision.NoAdsSuppressed);
                return;
            }
            if (InterstitialRequested == null)
                CloudServices.NoAdsDiagnostics.RecordDecision(CloudServices.NoAdsDiagnostics.Placement.AfterWin,
                    CloudServices.NoAdsDiagnostics.Decision.NoSubscriber);
            InterstitialRequested?.Invoke(levelNumber);
        }
    }
}
