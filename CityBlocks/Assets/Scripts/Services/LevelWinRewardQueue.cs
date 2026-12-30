using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace CloudServices
{
    public class LevelWinRewardQueue : MonoBehaviour
    {
        private const string QueueKey = "cityblocks_level_reward_queue";
        private const float RetrySeconds = 30f;
        private static LevelWinRewardQueue instance;
        private static PendingClaims pending;

        [Serializable] private class Entry
        {
            public string playerId;
            public int level;
            public string attemptId;
            public string environment;
            [NonSerialized] public float retryAt;
        }
        [Serializable] private class PendingClaims { public List<Entry> entries = new List<Entry>(); }
        [Serializable] private class WalletOwner { public string playerId; }

        public static event Action<int, LevelWinRewardResult> ClaimReported;
        private bool sending;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { instance = null; pending = null; ClaimReported = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Create()
        {
#if UNITY_EDITOR
            if (CityBlocks.Testing.SyntheticLevelTestIsolation.IsActive) return;
#endif
            if (instance != null) return;
            var go = new GameObject("LevelWinRewardQueue");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<LevelWinRewardQueue>();
        }

        public static void Enqueue(int levelNumber, string attemptId = null)
        {
            if (levelNumber < 1) return;
#if UNITY_EDITOR
            if (CityBlocks.Testing.SyntheticLevelTestIsolation.IsActive) return;
#endif
            if (attemptId != null)
            {
                if (!Guid.TryParseExact(attemptId, "N", out var id) || id == Guid.Empty)
                    throw new ArgumentException("A persisted attempt ID is required.", nameof(attemptId));
                attemptId = id.ToString("N");
            }
            Load();
            string owner = KnownPlayerId();
            string environment = CloudBootstrap.EnvironmentName;
            var existing = pending.entries.Find(e => e.level == levelNumber && e.environment == environment &&
                (e.playerId == owner || attemptId != null && string.IsNullOrEmpty(e.playerId)) &&
                (attemptId == null ? string.IsNullOrEmpty(e.attemptId) : e.attemptId == attemptId));
            if (existing != null)
            {
                existing.retryAt = 0f;
                return;
            }
            var entry = new Entry { playerId = owner, level = levelNumber, attemptId = attemptId, environment = environment };
            pending.entries.Add(entry);
            try { Save(); } // Persist before updating progression or sending.
            catch
            {
                pending.entries.Remove(entry);
                PlayerPrefs.SetString(QueueKey, JsonUtility.ToJson(pending));
                throw;
            }
        }

        internal static bool HasOnlineRoute(int level, string attemptId)
        {
            Load();
            return pending.entries.Exists(e => e.level == level && e.environment == CloudBootstrap.EnvironmentName && e.attemptId == attemptId);
        }

        private readonly Dictionary<string, float> offlineRetryAt = new Dictionary<string, float>();
        private bool offlineSpendRecovered;
        private string observedOwner;

        private void OnEnable()
        {
            ConnectivityService.OnlineChanged += OnOnlineChanged;
            AccountService.SessionChanged += OnSessionChanged;
            Load();
            offlineSpendRecovered = OfflineCampaignRewards.RecoverSpend();
            observedOwner = null;
        }
        private void OnDisable()
        {
            ConnectivityService.OnlineChanged -= OnOnlineChanged;
            AccountService.SessionChanged -= OnSessionChanged;
        }
        private void OnSessionChanged(string owner)
        {
            OfflineCampaignRewards.ObserveSession(owner);
            observedOwner = owner;
            offlineRetryAt.Clear();
        }
        private void OnOnlineChanged(bool online) { if (online) ResetRetryTimes(); }
        private void OnApplicationPause(bool paused) { if (!paused) ResetRetryTimes(); }
        private void ResetRetryTimes()
        {
            offlineRetryAt.Clear();
            if (pending != null) foreach (var entry in pending.entries) entry.retryAt = 0f;
        }

        private void Update()
        {
            if (!offlineSpendRecovered) offlineSpendRecovered = OfflineCampaignRewards.RecoverSpend();
            if (sending || pending == null || !AccountDeletionService.CanMutate ||
                !CloudBootstrap.IsSignedIn || !ConnectivityService.IsOnline) return;
            string owner = AccountService.PlayerId;
            if (string.IsNullOrEmpty(owner)) return;
            if (owner != observedOwner) OnSessionChanged(owner);
            // An install that has never signed in can earn levels offline. Bind legacy wins before sending.
            string environment = CloudBootstrap.EnvironmentName;
            if (pending.entries.Exists(e => e.environment == environment && string.IsNullOrEmpty(e.playerId)))
            {
                foreach (var e in pending.entries)
                    if (e.environment == environment && string.IsNullOrEmpty(e.playerId)) e.playerId = owner;
                Save();
            }
            float now = Time.realtimeSinceStartup;
            var entry = FindReadyClaim(owner, now);
            if (entry != null)
            {
                _ = FlushAsync(entry, owner);
                return;
            }
            if (!offlineSpendRecovered) return;
            var offline = OfflineCampaignRewards.Current.NextToSettle(environment, owner,
                w => !offlineRetryAt.TryGetValue(w.attempt, out float retry) || retry <= now);
            if (offline != null) _ = SettleOfflineAsync(offline, owner, environment);
        }

        private async Task SettleOfflineAsync(OfflineCampaignRewards.Reward reward, string owner, string environment)
        {
            sending = true;
            string attempt = reward.attempt;
            long session = AccountService.SessionRevision;
            var ledger = OfflineCampaignRewards.Current;
            bool settled = false;
            try
            {
                if (reward.state == OfflineCampaignRewards.PaymentState.Available)
                {
                    if (!ledger.Transition(environment, owner, attempt, reward.state, OfflineCampaignRewards.PaymentState.Frozen)) return;
                    reward = ledger.Find(environment, owner, attempt);
                }
                if (reward.state == OfflineCampaignRewards.PaymentState.Frozen)
                {
                    var response = await CloudFunctions.SettleOfflineLevelRewardAsync(reward, owner, session, environment);
                    if (!CurrentSession() || response == null) return;
                    if (response.Status == "not_initialized") { await PlayerWallet.RefreshAsync(); return; }
                    if (response.Status != "applied" && response.Status != "already_claimed")
                    {
                        Debug.LogWarning("[LevelRewards] Offline level " + reward.level + " retained: " + response.Status);
                        return;
                    }
                    if (!ledger.Transition(environment, owner, attempt, reward.state, OfflineCampaignRewards.PaymentState.Confirmed)) return;
                    if (response.Status == "applied") LogGrants(response);
                    response.AttemptId = attempt;
                    ClaimReported?.Invoke(reward.level, response);
                }
                if (await PlayerWallet.RefreshAfterMutationAsync(owner, session, environment) && CurrentSession())
                    settled = ledger.Transition(environment, owner, attempt, OfflineCampaignRewards.PaymentState.Confirmed, OfflineCampaignRewards.PaymentState.Settled);
            }
            catch (Exception exception) { Debug.LogWarning("[LevelRewards] Offline reward retained: " + exception.Message); }
            finally
            {
                if (settled) offlineRetryAt.Remove(attempt);
                else offlineRetryAt[attempt] = Time.realtimeSinceStartup + RetrySeconds;
                sending = false;
            }

            bool CurrentSession() => this != null && ApplePurchaseRecovery.SessionMatches(owner, session, environment);
        }

        private static Entry FindReadyClaim(string owner, float now) =>
            pending.entries.Find(e => e.playerId == owner && e.environment == CloudBootstrap.EnvironmentName && e.retryAt <= now);

        private async Task FlushAsync(Entry entry, string owner)
        {
            sending = true;
            long session = AccountService.SessionRevision;
            string environment = CloudBootstrap.EnvironmentName;
            try
            {
                if (Gameplay.LevelProgressStore.MayContainAttempt(entry.attemptId)) return;
                LevelWinRewardResult response = await CloudFunctions.AwardLevelRewardsAsync(entry.level, entry.attemptId, owner, session, environment);
                if (this == null || !ApplePurchaseRecovery.SessionMatches(owner, session, environment)) return;
                if (response == null)
                {
                    ConnectivityService.ReportCloudResult(false, "level_reward");
                    return;
                }
                response.AttemptId = entry.attemptId;
                ConnectivityService.ReportCloudResult(true, "level_reward");
                if (response.Status == "not_initialized")
                {
                    if (await PlayerWallet.RefreshAsync()) entry.retryAt = Time.realtimeSinceStartup + 1f;
                    return;
                }
                if (response.Status == "applied" || response.Status == "already_claimed")
                {
                    if (response.Status == "applied") LogGrants(response);
                    // Confirm the award to the modal, then update the same wallet the Store and next level read.
                    ClaimReported?.Invoke(entry.level, response);
                    if (await PlayerWallet.RefreshAfterMutationAsync(owner, session, environment) && this != null)
                    {
                        pending.entries.Remove(entry);
                        Save();
                    }
                    Debug.Log("[LevelRewards] Level " + entry.level + ": " + response.Status);
                }
                else
                {
                    ClaimReported?.Invoke(entry.level, response);
                    if (response.Status == "invalid")
                        Debug.LogWarning("[LevelRewards] Level " + entry.level + " is not in the deployed catalog; retained for retry after deployment.");
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[LevelRewards] Claim retained for retry: " + exception.Message);
            }
            finally
            {
                // Back off only this entry so a retired or undeployed level cannot starve later wins.
                if (entry.retryAt <= Time.realtimeSinceStartup) entry.retryAt = Time.realtimeSinceStartup + RetrySeconds;
                sending = false;
            }
        }

        private static void LogGrants(LevelWinRewardResult result)
        {
            if (result.Granted == null || result.BalancesAfter == null) return;
            foreach (var grant in result.Granted)
            {
                if (grant.Value <= 0 || !result.BalancesAfter.TryGetValue(grant.Key, out long balance)) continue;
                int amount = (int)Math.Min(int.MaxValue, grant.Value);
                int after = (int)Math.Min(int.MaxValue, balance);
                if (grant.Key == "COINS") Gameplay.LevelAnalytics.CoinsEarned(amount, "level_win", after);
                else
                {
                    Gameplay.GameController.PowerUpType type;
                    switch (grant.Key)
                    {
                        case "PU_DELETE": type = Gameplay.GameController.PowerUpType.delete; break;
                        case "PU_LEVELUP": type = Gameplay.GameController.PowerUpType.levelUp; break;
                        case "PU_LOOKAHEAD": type = Gameplay.GameController.PowerUpType.lookAhead; break;
                        case "PU_EXTRATURNS": type = Gameplay.GameController.PowerUpType.extraTurns; break;
                        default: continue;
                    }
                    Gameplay.LevelAnalytics.PowerUpGranted(type, amount, "level_win", after);
                }
            }
        }

        private static string KnownPlayerId()
        {
            string owner = AccountService.PlayerId;
            if (!string.IsNullOrEmpty(owner)) return owner;
            string cache = PlayerPrefs.GetString("cityblocks_wallet_cache", "");
            if (string.IsNullOrEmpty(cache)) return "";
            try { return JsonUtility.FromJson<WalletOwner>(cache)?.playerId ?? ""; }
            catch (Exception) { return ""; }
        }
        private static void Load()
        {
            if (pending != null) return;
            string json = PlayerPrefs.GetString(QueueKey, "");
            try { pending = string.IsNullOrEmpty(json) ? new PendingClaims() : JsonUtility.FromJson<PendingClaims>(json); }
            catch (Exception exception) { Debug.LogWarning("[LevelRewards] Unreadable pending queue: " + exception.Message); }
            if (pending == null) pending = new PendingClaims();
            if (pending.entries == null) pending.entries = new List<Entry>();
            bool migrated = false;
            foreach (var entry in pending.entries)
            {
                if (entry == null || !string.IsNullOrEmpty(entry.environment) || !string.IsNullOrEmpty(entry.attemptId)) continue;
                entry.environment = CloudBootstrap.EnvironmentName;
                migrated = true;
            }
            pending.entries.RemoveAll(e => e == null);
            if (migrated) Save();
        }
        private static void Save()
        {
            PlayerPrefs.SetString(QueueKey, JsonUtility.ToJson(pending));
            PlayerPrefs.Save();
        }
    }
}
