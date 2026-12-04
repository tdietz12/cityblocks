using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class NoAdsEntitlementCacheTests
    {
        private const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
        private const string Prefix = "cityblocks_no_ads_cloud_v1_";
        private static readonly Type Wallet = typeof(CloudServices.PlayerWallet);
        private static readonly Type Record = Wallet.GetNestedType("NoAdsCache", BindingFlags.NonPublic);
        private static int checks;
        private static object Call(string method, params object[] args) => Wallet.GetMethod(method, Flags).Invoke(null, args);
        private static FieldInfo Field(string name) => Wallet.GetField(name, Flags);
        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
            checks++;
        }
        private static object Cache(string owner, string environment, bool owned = true, bool offline = true, int version = 1)
        {
            object cache = Activator.CreateInstance(Record, true);
            Record.GetField("version").SetValue(cache, version);
            Record.GetField("playerId").SetValue(cache, owner);
            Record.GetField("environment").SetValue(cache, environment);
            Record.GetField("adsRemoved").SetValue(cache, owned);
            Record.GetField("offlineEligible").SetValue(cache, offline);
            return cache;
        }
        private static bool Applies(object cache, string owner, string environment) => (bool)Call("NoAdsApplies", cache, owner, environment);
        private static void Install(object cache, string environment)
        {
            Field("noAdsCache").SetValue(null, cache);
            Field("noAdsEnvironment").SetValue(null, environment);
        }
        private static void ColdLoad()
        {
            Install(null, null);
            Call("EnsureNoAdsCacheLoaded");
        }

        [MenuItem("Tools/City Blocks/Tests/No Ads Entitlement Cache Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Run entitlement cache checks in Edit Mode.");
            SessionState.SetBool("NoAdsEntitlementCacheTests.Passed", false);
            checks = 0;
            string environment = CloudServices.CloudBootstrap.EnvironmentName;
            string key = Prefix + environment;
            bool hadKey = PlayerPrefs.HasKey(key);
            string original = PlayerPrefs.GetString(key, "");
            object oldCache = Field("noAdsCache").GetValue(null);
            object oldEnvironment = Field("noAdsEnvironment").GetValue(null);
            bool oldObserved = (bool)Field("noAdsSessionObserved").GetValue(null);
            object highest = typeof(Gameplay.LevelProgressStore).GetField("cachedHighestUnlockedLevel", Flags).GetValue(null);
            string wallet = PlayerPrefs.GetString("cityblocks_wallet_cache", "");
            string journal = PlayerPrefs.GetString("cityblocks_iap_recovery_v1", "");
            string spike = PlayerPrefs.GetString("cityblocks_step35_starter_probe_v1", "");
            bool hadLegacy = PlayerPrefs.HasKey("cityblocks_no_ads_owned");
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            string otherKey = Prefix + (environment == "development" ? "production" : "development");
            bool hadOther = PlayerPrefs.HasKey(otherKey);
            string other = PlayerPrefs.GetString(otherKey, "");
            Action changed = (Action)Wallet.GetField("Changed", Flags).GetValue(null);
            var diagnosticType = Wallet.Assembly.GetType("CloudServices.NoAdsDiagnostics");
            var diagnosticFields = diagnosticType.GetFields(Flags);
            var diagnosticState = Array.ConvertAll(diagnosticFields, field => field.GetValue(null));
            try
            {
                var a = Cache("A", environment);
                Check(Applies(a, "A", environment), "Same owner entitlement rejected.");
                Check(!Applies(a, "B", environment), "Entitlement leaked to another owner.");
                Check(Applies(a, null, environment), "Offline startup lost eligible entitlement.");
                Check(!Applies(a, "A", environment == "development" ? "production" : "development"), "Cross-environment entitlement accepted.");
                Check(!Applies(null, "A", environment), "Missing record granted entitlement.");
                Check(!Applies(Cache("", environment), null, environment), "Ownerless cache granted entitlement.");
                Check(!Applies(Cache("A", ""), "A", environment), "Environmentless cache granted entitlement.");
                Check(!Applies(Cache("A", environment, false), "A", environment), "Cloud false granted entitlement.");
                Check(!Applies(Cache("A", environment, true, false), null, environment), "Signed-out cache applied offline.");
                Check(Applies(Cache("A", environment, true, false), "A", environment), "Known signed-in owner lost retained entitlement.");
                Check(!Applies(Cache("A", environment, true, true, 0), "A", environment), "Untagged schema granted entitlement.");
                Check(!Applies(Cache("A", environment, true, true, 2), "A", environment), "Unknown schema granted entitlement.");
                Check((bool)Call("NoAdsSessionMatches", "A", 10L, environment, "A", 10L, environment), "Matching refresh rejected.");
                Check(!(bool)Call("NoAdsSessionMatches", "A", 10L, environment, "B", 11L, environment), "Switched-owner refresh accepted.");
                Check(!(bool)Call("NoAdsSessionMatches", "A", 10L, environment, "A", 12L, environment), "Stale A-B-A refresh accepted.");
                Check(!(bool)Call("NoAdsSessionMatches", "A", 10L, environment, null, 11L, environment), "Signed-out refresh accepted.");
                Check(!(bool)Call("NoAdsSessionMatches", "", 10L, environment, "", 10L, environment), "Empty refresh owner accepted.");
                Check(!(bool)Call("NoAdsSessionMatches", "A", 10L, "development", "A", 10L, "production"), "Changed-environment refresh accepted.");
                Check(!(bool)Call("NoAdsSessionMatches", "A", 10L, "", "A", 10L, ""), "Empty refresh environment accepted.");

                var copied = JsonUtility.FromJson(JsonUtility.ToJson(a), Record);
                Check(Applies(copied, "A", environment) && Applies(copied, null, environment), "Serialized owner/offline entitlement lost.");
                Check(!Applies(JsonUtility.FromJson("{}", Record), "A", environment), "Empty JSON granted entitlement.");
                Install(a, environment);
                Call("SaveNoAdsCache");
                ColdLoad();
                Check(Applies(Field("noAdsCache").GetValue(null), "A", environment), "Persisted cache failed to reload.");
                Check(Applies(Field("noAdsCache").GetValue(null), null, environment), "Persisted cache lost offline eligibility.");
                // Do not invoke external Changed listeners when simulating sessions in an Editor fixture.
                var changedField = Wallet.GetField("Changed", Flags);
                changedField.SetValue(null, null);
                Call("OnNoAdsSessionChanged", new object[] { null });
                Check(!Applies(Field("noAdsCache").GetValue(null), null, environment), "Observed sign-out retained offline access.");
                ColdLoad();
                Check(!Applies(Field("noAdsCache").GetValue(null), null, environment), "Sign-out invalidation not persisted across restart.");
                Check(Applies(Field("noAdsCache").GetValue(null), "A", environment), "Sign-out erased owner entitlement data.");
                Call("OnNoAdsSessionChanged", "B");
                Check(!Applies(Field("noAdsCache").GetValue(null), "B", environment), "Account switch granted old owner's entitlement.");
                Call("OnNoAdsSessionChanged", "A");
                Check(Applies(Field("noAdsCache").GetValue(null), null, environment), "Verified same-owner sign-in did not restore offline eligibility.");
                Install(Cache("B", environment, false), environment);
                Call("SaveNoAdsCache");
                ColdLoad();
                Check(!Applies(Field("noAdsCache").GetValue(null), "B", environment), "Persisted cloud false became owned.");
                string beforeRejected = PlayerPrefs.GetString(key);
                Check(!(bool)Call("CacheNoAdsSnapshot", null, "A", 10L, environment), "Null cloud refresh accepted.");
                Check(!(bool)Call("CacheNoAdsSnapshot", new CloudServices.PlayerSnapshot { AdsRemoved = true },
                    "fixture-" + Guid.NewGuid().ToString("N"), -1L, environment), "Unowned refresh accepted.");
                Check(PlayerPrefs.GetString(key) == beforeRejected, "Rejected refresh overwrote cache.");
                Install(Cache(CloudServices.AccountService.PlayerId ?? "offline-fixture", environment), environment);
                Check(CloudServices.PlayerWallet.AdsRemoved, "Public cloud getter ignored eligible owned cache.");
                Check(Gameplay.PowerUpStore.AdsRemoved, "Game facade ignored additive cloud entitlement.");
                Install(Cache("no-owner", environment, false), environment);
                PlayerPrefs.SetInt("cityblocks_no_ads_owned", 1);
                Check(Gameplay.PowerUpStore.AdsRemoved, "Cloud false revoked legacy PlayerPrefs entitlement.");
                PlayerPrefs.SetInt("cityblocks_no_ads_owned", legacy);
                Check(!CloudServices.PlayerWallet.AdsRemoved, "Legacy ownership was imported into the cloud cache.");
                PlayerPrefs.SetString(key, "{}");
                ColdLoad();
                Check(!CloudServices.PlayerWallet.AdsRemoved, "Malformed/incomplete record granted cloud ownership.");
                Check(PlayerPrefs.GetString(key) == "{}", "Invalid record was destructively cleared.");
            }
            finally
            {
                if (hadKey) PlayerPrefs.SetString(key, original); else PlayerPrefs.DeleteKey(key);
                if (hadLegacy) PlayerPrefs.SetInt("cityblocks_no_ads_owned", legacy); else PlayerPrefs.DeleteKey("cityblocks_no_ads_owned");
                PlayerPrefs.Save();
                Field("noAdsCache").SetValue(null, oldCache);
                Field("noAdsEnvironment").SetValue(null, oldEnvironment);
                if (!oldObserved && (bool)Field("noAdsSessionObserved").GetValue(null))
                {
                    var callback = (Action<string>)Delegate.CreateDelegate(typeof(Action<string>), Wallet.GetMethod("OnNoAdsSessionChanged", Flags));
                    CloudServices.AccountService.SessionChanged -= callback;
                }
                Field("noAdsSessionObserved").SetValue(null, oldObserved);
                Wallet.GetField("Changed", Flags).SetValue(null, changed);
                typeof(Gameplay.LevelProgressStore).GetField("cachedHighestUnlockedLevel", Flags).SetValue(null, highest);
                for (int i = 0; i < diagnosticFields.Length; i++) diagnosticFields[i].SetValue(null, diagnosticState[i]);
            }
            Check(PlayerPrefs.HasKey(key) == hadKey && PlayerPrefs.GetString(key, "") == original, "Original cloud entitlement cache not restored.");
            Check(PlayerPrefs.HasKey(otherKey) == hadOther && PlayerPrefs.GetString(otherKey, "") == other, "Other environment cache changed.");
            Check(PlayerPrefs.GetString("cityblocks_wallet_cache", "") == wallet, "Existing balance cache changed.");
            Check(PlayerPrefs.GetString("cityblocks_iap_recovery_v1", "") == journal, "Purchase journal changed.");
            Check(PlayerPrefs.GetString("cityblocks_step35_starter_probe_v1", "") == spike, "Receipt probe journal changed.");
            Check(PlayerPrefs.HasKey("cityblocks_no_ads_owned") == hadLegacy && PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy,
                "Legacy entitlement not restored.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) &&
                Convert.ToBase64String(progress) == Convert.ToBase64String(File.ReadAllBytes(progressPath)), "Progress/migration data changed.");
            SessionState.SetBool("NoAdsEntitlementCacheTests.Passed", true);
            Debug.Log("[No Ads Entitlement Cache] " + checks + " deterministic checks PASSED. No native purchase, cloud calls or Play Mode performed.");
        }
    }
}
