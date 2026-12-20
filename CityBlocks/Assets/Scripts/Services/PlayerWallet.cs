using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace CloudServices
{
    /// <summary>
    /// Last known cloud balances (coins, power-ups, no-ads) from Bootstrap. Read-only for the game: balances only
    /// change through Cloud Code. Cached per player in PlayerPrefs so the UI shows a value instantly on launch and
    /// while offline. Fires Changed whenever new values arrive.
    /// </summary>
    public static class PlayerWallet
    {
        private const string CacheKey = "cityblocks_wallet_cache";
        private const string NoAdsCachePrefix = "cityblocks_no_ads_cloud_v1_";

        [Serializable]
        private sealed class NoAdsCache
        {
            public int version;
            public string playerId;
            public string environment;
            public bool adsRemoved;
            public bool offlineEligible;
        }

        private static NoAdsCache noAdsCache;
        private static string noAdsEnvironment;
        private static bool noAdsSessionObserved;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ObserveNoAdsSession()
        {
            if (noAdsSessionObserved) return;
            noAdsSessionObserved = true;
            AccountService.SessionChanged += OnNoAdsSessionChanged;
        }

        private static bool NoAdsApplies(NoAdsCache cache, string owner, string environment)
        {
            if (cache == null || cache.version != 1 || string.IsNullOrEmpty(cache.playerId) ||
                string.IsNullOrEmpty(environment) || cache.environment != environment || !cache.adsRemoved) return false;
            return string.IsNullOrEmpty(owner) ? cache.offlineEligible : cache.playerId == owner;
        }

        private static void EnsureNoAdsCacheLoaded()
        {
            ObserveNoAdsSession();
            string environment = CloudBootstrap.EnvironmentName;
            if (noAdsEnvironment == environment) return;
            noAdsEnvironment = environment;
            noAdsCache = null;
            string json = PlayerPrefs.GetString(NoAdsCachePrefix + environment, "");
            if (string.IsNullOrEmpty(json)) return;
            try
            {
                var cache = JsonUtility.FromJson<NoAdsCache>(json);
                if (cache != null && cache.version == 1 && cache.environment == environment && !string.IsNullOrEmpty(cache.playerId))
                {
                    noAdsCache = cache;
                    NoAdsDiagnostics.ObserveCache(cache, cache.playerId, environment, false, cache.adsRemoved, cache.offlineEligible);
                }
            }
            catch (Exception exception){ Debug.LogWarning("[PlayerWallet] Ignoring unreadable No Ads cache: " + exception.Message); }
        }

        private static void SaveNoAdsCache()
        {
            PlayerPrefs.SetString(NoAdsCachePrefix + noAdsCache.environment, JsonUtility.ToJson(noAdsCache));
            PlayerPrefs.Save();
        }

        private static void OnNoAdsSessionChanged(string owner)
        {
            EnsureNoAdsCacheLoaded();
            if (noAdsCache != null)
            {
                // Offline startup may reuse the last verified owner; an observed sign-out/switch may not.
                bool eligible = !string.IsNullOrEmpty(owner) && noAdsCache.playerId == owner;
                if (noAdsCache.offlineEligible != eligible)
                {
                    noAdsCache.offlineEligible = eligible;
                    SaveNoAdsCache();
                }
            }
            RaiseChanged();
        }

        private static bool NoAdsSessionMatches(string owner, long session, string environment,
            string currentOwner, long currentSession, string currentEnvironment) =>
            !string.IsNullOrEmpty(owner) && !string.IsNullOrEmpty(environment) && owner == currentOwner &&
            session == currentSession && environment == currentEnvironment;

        private static bool CacheNoAdsSnapshot(PlayerSnapshot snapshot, string owner, long session, string environment)
        {
            if (snapshot == null || !NoAdsSessionMatches(owner, session, environment,
                AccountService.PlayerId, AccountService.SessionRevision, CloudBootstrap.EnvironmentName)) return false;
            EnsureNoAdsCacheLoaded();
            noAdsCache = new NoAdsCache
            {
                version = 1, playerId = owner, environment = environment, adsRemoved = snapshot.AdsRemoved, offlineEligible = true
            };
            SaveNoAdsCache();
            NoAdsDiagnostics.ObserveCache(noAdsCache, owner, environment, true, snapshot.AdsRemoved, true);
            return true;
        }

        [Serializable]
        private class PowerUpEntry { public string name; public long count; }

        [Serializable]
        private class Cache
        {
            public string playerId;
            public long coins;
            public bool adsRemoved;
            public List<PowerUpEntry> powerUps = new List<PowerUpEntry>();
            public string updatedUtc;
        }

        private static Cache current;
        private static bool cacheLoaded;
        private static Task<bool> refreshTask;
        private static int revision;

        /// <summary>Raisedon the main thread when balances change (refresh or cache load for a new player).</summary>
        public static event Action Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            current = null;
            cacheLoaded = false;
            refreshTask = null;
            revision = 0;
            if (noAdsSessionObserved) AccountService.SessionChanged -= OnNoAdsSessionChanged;
            noAdsSessionObserved = false;
            noAdsCache = null;
            noAdsEnvironment = null;
            Changed = null;
        }

        /// <summary>True once balances for the current player are known (from the cloud or the cache).</summary>
        public static bool HasValue { get { EnsureCacheLoaded(); return current != null && current.playerId == CurrentPlayerId; } }
        public static long Coins => HasValue ? current.coins : 0;
        /// <summary>Last session-checked cloud No Ads value for the applicable owner/environment, including offline startup.</summary>
        public static bool AdsRemoved
        {
            get
            {
                if (!CloudBootstrap.IsSignedIn && AccountDeletionService.HasManualRequestReceipt) return false;
                EnsureNoAdsCacheLoaded();
                bool applies = NoAdsApplies(noAdsCache, AccountService.PlayerId, CloudBootstrap.EnvironmentName);
                if (NoAdsDiagnostics.Enabled)
                    NoAdsDiagnostics.ObserveCloudEvaluation(noAdsCache,
                        noAdsCache != null && !string.IsNullOrEmpty(AccountService.PlayerId) && noAdsCache.playerId == AccountService.PlayerId,
                        noAdsCache != null && noAdsCache.offlineEligible);
                return applies;
            }
        }

        #if UNITY_EDITOR || DEVELOPMENT_BUILD
                /// <summary>Manual development inspection only. Loads the existing cache but never refreshes or persists it.</summary>
                internal static string InspectCachedNoAds()
                {
                    if (!NoAdsDiagnostics.Enabled || CloudBootstrap.EnvironmentName != "development")
                        return "Cached cloud check: unavailable_for_build_or_environment";
                    EnsureNoAdsCacheLoaded();
                    string owner = AccountService.PlayerId;
                    string environment = CloudBootstrap.EnvironmentName;
                    bool valid = noAdsCache != null && noAdsCache.version == 1 && !string.IsNullOrEmpty(noAdsCache.playerId) &&
                        noAdsCache.environment == environment;
                    bool applies = NoAdsApplies(noAdsCache, owner, environment);
                    return "EXPLICIT READ-ONLY CLOUD CACHE CHECK\n" +
                        "read_source=cached_cloud_record; valid_record_available=" + (valid ? "yes" : "no") +
                        "\ncached_no_ads=" + (valid ? (noAdsCache.adsRemoved ? "yes" : "no") : "not_available") +
                        "; cloud_owner_matches=" + (valid ? (!string.IsNullOrEmpty(owner) && noAdsCache.playerId == owner ? "yes" : "no") : "not_available") +
                        "\noffline_eligible=" + (valid ? (noAdsCache.offlineEligible ? "yes" : "no") : "not_available") +
                        "; applicable_cloud=" + (applies ? "yes" : "no") +
                        "\nconnectivity_at_check=" + (ConnectivityService.IsOnline ? "online" : "offline") +
                        "; environment=development; session_revision=" + AccountService.SessionRevision +
                        "\nCloud cache only; legacy ownership not checked. No network request or ad decision performed.";
                }
        #endif

                /// <summary>Balance of a power-up by game name (GameController.PowerUpType), 0 if unknown.</summary>
                public static long PowerUp(string name)
                {
                    if (!HasValue) return 0;
            foreach (var entry in current.powerUps) if (entry.name == name) return entry.count;
            return 0;
        }

        /// <summary>
        /// Fetches fresh balances via Bootstrap (concurrent callers share one call). Returns false when offline /
        /// failed; the cached values stay in place.
        /// </summary>
        public static Task<bool> RefreshAsync()
        {
            if (refreshTask == null || refreshTask.IsCompleted) refreshTask = RefreshInternalAsync();
            return refreshTask;
        }

        /// <summary>Discard pre-redemption Bootstrap work, then fetch a fresh wallet for the exact purchase session.</summary>
        internal static Task<bool> RefreshAfterPurchaseAsync(string owner, long session) =>
            RefreshAfterMutationAsync(owner, session, CloudBootstrap.EnvironmentName);

        internal static async Task<bool> RefreshAfterMutationAsync(string owner, long session, string environment)
        {
            if (!ApplePurchaseRecovery.SessionMatches(owner, session, environment)) return false;
            revision++;
            var previous = refreshTask;
            if (previous != null && !previous.IsCompleted) await previous;
            if (!ApplePurchaseRecovery.SessionMatches(owner, session, environment)) return false;
            bool refreshed = await RefreshAsync();
            return refreshed && ApplePurchaseRecovery.SessionMatches(owner, session, environment);
        }

        private static async Task<bool> RefreshInternalAsync()
        {
            if (!await CloudBootstrap.EnsureSignedInAsync()) return false;
            string owner = AccountService.PlayerId;
            long session = AccountService.SessionRevision;
            string environment = CloudBootstrap.EnvironmentName;
            var migration = Gameplay.PowerUpStore.LegacyMigrationPayload(owner);
            int startedRevision = revision;
            PlayerSnapshot snapshot = await CloudFunctions.BootstrapAsync(migration);
            if (!AccountDeletionService.CanMutate || snapshot == null || AccountService.PlayerId != owner || AccountService.SessionRevision != session || revision != startedRevision) return false;
            if (!CacheNoAdsSnapshot(snapshot, owner, session, environment)) return false;
            Apply(snapshot);
            if (migration != null) Gameplay.PowerUpStore.MarkMigrated(owner);
            return true;
        }

        public static void ApplyPowerUpBalance(string playerId, string name, long balance)
        {
            if (!AccountDeletionService.CanMutate || !HasValue || AccountService.PlayerId != playerId) return;
            var entry = current.powerUps.Find(p => p.name == name);
            if (entry == null) current.powerUps.Add(new PowerUpEntry { name = name, count = balance });
            else entry.count = balance;
            revision++;
            PlayerPrefs.SetString(CacheKey, JsonUtility.ToJson(current));
            PlayerPrefs.Save();
            RaiseChanged();
        }

        /// <summary>Stores a snapshot returned by any cloud call and notifies listeners.</summary>
        public static void Apply(PlayerSnapshot snapshot)
        {
            if (!AccountDeletionService.CanMutate || snapshot == null || string.IsNullOrEmpty(CurrentPlayerId)) return;
            var cache = new Cache
            {
                playerId = CurrentPlayerId,
                coins = snapshot.Coins,
                adsRemoved = snapshot.AdsRemoved,
                updatedUtc = DateTime.UtcNow.ToString("o")
            };
            if (snapshot.PowerUps != null)
                foreach (var entry in snapshot.PowerUps) cache.powerUps.Add(new PowerUpEntry { name = entry.Key, count = entry.Value });
            current = cache;
            PlayerPrefs.SetString(CacheKey, JsonUtility.ToJson(cache));
            PlayerPrefs.Save();
            RaiseChanged();
        }

        internal static bool ForgetAfterLocalClosure(string owner, string environment)
        {
            if (CloudBootstrap.IsSignedIn || environment != CloudBootstrap.EnvironmentName) return false;
            revision++;
            refreshTask = null; // Old results are rejected by revision/session checks; new guest refresh need not await them.
            current = null; // No owner is active after sign-out; persisted foreign/unscoped caches are not erased.
            cacheLoaded = true;
            if (noAdsCache != null && noAdsCache.playerId == owner && noAdsCache.environment == environment)
            {
                noAdsCache = null;
                noAdsEnvironment = null;
            }
            RaiseChanged();
            return true;
        }

        private static string CurrentPlayerId
        {
            get
            {
                string signedIn = AccountService.PlayerId;
                if (string.IsNullOrEmpty(signedIn) && AccountDeletionService.HasManualRequestReceipt) return null;
                string owner = signedIn ?? (current != null ? current.playerId : null);
                if (string.IsNullOrEmpty(signedIn) && AccountDeletionService.HasClosedReceiptHistory)
                {
                    if (Unity.Services.Core.UnityServices.State != Unity.Services.Core.ServicesInitializationState.Initialized) return null;
                    var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                    if (auth.Profile != CloudBootstrap.EnvironmentName) return null;
                    owner = auth.PlayerId; // Cached identity, not a sign-in request or a wallet-driven fallback owner.
                }
                return AccountDeletionService.WasOwnerLocallyClosed(owner, CloudBootstrap.EnvironmentName) ? null : owner;
            }
        }

        private static void EnsureCacheLoaded()
        {
            if (cacheLoaded) return;
            cacheLoaded = true;
            string json = PlayerPrefs.GetString(CacheKey, "");
            if (string.IsNullOrEmpty(json)) return;
            try { current = JsonUtility.FromJson<Cache>(json); }
            catch (Exception exception) { Debug.LogWarning("[PlayerWallet] Ignoring unreadable cache: " + exception.Message); }
        }

        private static void RaiseChanged()
        {
            try { Changed?.Invoke(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }
    }
}
