using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class NoAdsDiagnosticsTests
    {
        private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Type Diagnostics = typeof(CloudServices.PlayerWallet).Assembly.GetType("CloudServices.NoAdsDiagnostics");
        private static int checks;
        private static object Call(string method, params object[] args) => Diagnostics.GetMethod(method, Flags).Invoke(null, args);
        private static object Value(string type, string name) => Enum.Parse(Diagnostics.GetNestedType(type, BindingFlags.NonPublic), name);
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
        private static int Count(string source, string token) => source.Split(new[] { token }, StringSplitOptions.None).Length - 1;

        [MenuItem("Tools/City Blocks/Tests/No Ads Diagnostics Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run in Edit Mode.");
            SessionState.SetBool("NoAdsDiagnosticsTests.Passed", false);
            checks = 0;
            var saved = Diagnostics.GetFields(Flags).Where(field => !field.IsLiteral).ToDictionary(field => field, field => field.GetValue(null));
            string[] keys = { "cityblocks_iap_recovery_v1", "cityblocks_step35_starter_probe_v1", "cityblocks_wallet_cache",
                "cityblocks_no_ads_cloud_v1_development", "cityblocks_no_ads_cloud_v1_production" };
            var values = keys.ToDictionary(key => key, key => PlayerPrefs.GetString(key, ""));
            var existed = keys.ToDictionary(key => key, key => PlayerPrefs.HasKey(key));
            bool hadLegacy = PlayerPrefs.HasKey("cityblocks_no_ads_owned");
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string path = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(path) ? File.ReadAllBytes(path) : null;
            var logs = new List<string>();
            Application.LogCallback callback = (message, stack, type) => { if (message.StartsWith("[NoAdsDiagnostics]", StringComparison.Ordinal)) logs.Add(message); };
            Application.logMessageReceived += callback;
            try
            {
                Call("Reset");
                Check(!(bool)Call("IsEnabledForBuild", false, false), "Release diagnostics enabled.");
                Check((bool)Call("IsEnabledForBuild", true, false) && (bool)Call("IsEnabledForBuild", false, true), "Development/Editor diagnostics unavailable.");
                for (int mask = 0; mask < 32; mask++)
                {
                    bool record = (mask & 1) != 0, accepted = (mask & 2) != 0, owner = (mask & 4) != 0,
                        environment = (mask & 8) != 0, session = (mask & 16) != 0;
                    string expected = !record || !environment ? "Unavailable" : !accepted ? "LoadedFromDisk" :
                        owner && session ? "AcceptedRefreshCurrentSession" : "AcceptedRefreshEarlierSession";
                    Check(Call("ResolveOrigin", record, accepted, owner, environment, session).ToString() == expected, "Provenance gate mismatch: " + mask);
                }
                Check((bool)Call("ScopeMatches", "A", 1L, "development", "A", 1L, "development"), "Matching scope rejected.");
                Check(!(bool)Call("ScopeMatches", "A", 1L, "development", "B", 2L, "development"), "Different account scope accepted.");
                Check(!(bool)Call("ScopeMatches", "A", 1L, "development", "A", 3L, "development"), "A-B-A evidence accepted.");
                Check(!(bool)Call("ScopeMatches", "A", 1L, "development", "A", 1L, "production"), "Cross-environment evidence accepted.");
                Check((bool)Call("ScopeMatches", null, 0L, "development", null, 0L, "development"), "Offline startup scope rejected.");
                Check(!(bool)Call("ScopeMatches", null, 0L, "development", null, 1L, "development"), "Offline evidence leaked into a new session.");
                for (int mask = 0; mask < 8; mask++)
                {
                    bool local = (mask & 1) != 0, prefs = (mask & 2) != 0, cloud = (mask & 4) != 0;
                    string line = (string)Call("FormatDecision", Value("Placement", "AfterWin"), Value("Decision", "NoAdsSuppressed"),
                        true, local, prefs, cloud, Value("Origin", "LoadedFromDisk"), false, true, "development");
                    Check(line.Contains("legacy_local=" + (local ? "yes" : "no")) && line.Contains("legacy_prefs=" + (prefs ? "yes" : "no")) &&
                        line.Contains("applicable_cloud=" + (cloud ? "yes" : "no")), "Independent ownership facts lost: " + mask);
                }
                string stale = (string)Call("FormatDecision", Value("Placement", "ReturnToMenu"), Value("Decision", "AdUnavailable"),
                    false, true, true, true, Value("Origin", "AcceptedRefreshCurrentSession"), true, true, "sentinel-sensitive-environment");
                Check(stale.Contains("sources=stale_or_unavailable") && stale.Contains("applicable_cloud=not_checked") &&
                    stale.Contains("cloud_origin=Unavailable") && !stale.Contains("sentinel"), "Stale facts or unallowlisted environment leaked.");
                object cache = new object();
                Call("ObserveCache", cache, "sentinel-owner-never-display", CloudServices.CloudBootstrap.EnvironmentName, false, true, true);
                Call("ObserveCloudEvaluation", cache, false, true);
                Call("ObserveSources", true, true, true);
                Call("RecordDecision", Value("Placement", "AfterWin"), Value("Decision", "NoAdsSuppressed"));
                Check(logs.Any(line => line.Contains("cache=loaded_from_disk")), "Disk provenance not logged.");
                Check(logs.Any(line => line.Contains("decision=NoAdsSuppressed") && line.Contains("legacy_local=yes") &&
                    line.Contains("legacy_prefs=yes") && line.Contains("applicable_cloud=yes") && line.Contains("cloud_origin=LoadedFromDisk")), "Observed decision facts missing.");
                Check(logs.All(line => !line.Contains("sentinel-owner")), "Raw owner displayed.");
                string diagnosticSource = File.ReadAllText("Assets/Scripts/Services/NoAdsDiagnostics.cs");
                foreach (string forbidden in new[] { "PlayerPrefs", "GetPlayerInfoAsync", "SignInAsync", "RecoverGameCenterAsync", "AccessToken", "AppReceipt", "EconomyService", "Advertisement.", "AnalyticsSink" })
                    Check(!diagnosticSource.Contains(forbidden), "Passive diagnostics contain a forbidden operation: " + forbidden);
                string ads = File.ReadAllText("Assets/Scripts/Gameplay/UnityAdsProvider.cs");
                Check(Count(ads, "Advertisement.Show(") == 3 && Count(ads, "Advertisement.Load(") == 1 &&
                    Count(ads, "Advertisement.Initialize(") == 1, "Native ad call-site counts changed.");
                Check(ads.Contains("Decision.ProviderUnavailable") && ads.Contains("Decision.AdUnavailable") &&
                    ads.Contains("Decision.QueuedForLoad") && ads.Contains("Placement.DelayedLoad"), "Decision paths not distinguished.");
                string store = File.ReadAllText("Assets/Scripts/Gameplay/PowerUpStore.cs");
                Check(store.Contains("return local || prefs || cloud;") && store.Contains("if (!CloudServices.NoAdsDiagnostics.Enabled)") &&
                    store.Contains("return local || PlayerPrefs.GetInt(NoAdsEntitlementKey, 0) == 1 || CloudServices.PlayerWallet.AdsRemoved;"), "Additive entitlement or release short-circuit changed.");
                string wallet = File.ReadAllText("Assets/Scripts/Services/PlayerWallet.cs");
                int cacheStart = wallet.IndexOf("private static bool CacheNoAdsSnapshot", StringComparison.Ordinal);
                string cacheBody = wallet.Substring(cacheStart, wallet.IndexOf("[Serializable]", cacheStart, StringComparison.Ordinal) - cacheStart);
                Check(cacheBody.IndexOf("!NoAdsSessionMatches", StringComparison.Ordinal) < cacheBody.IndexOf("NoAdsDiagnostics.ObserveCache", StringComparison.Ordinal) &&
                    cacheBody.IndexOf("SaveNoAdsCache();", StringComparison.Ordinal) < cacheBody.IndexOf("NoAdsDiagnostics.ObserveCache", StringComparison.Ordinal), "Refresh provenance recorded before accepted guard/save.");
                foreach (string reason in new[] { "LevelPolicyDisabled", "NotWinning" })
                    for (int mask = 0; mask < 8; mask++)
                    {
                        bool local = (mask & 1) != 0, prefs = (mask & 2) != 0, cloud = (mask & 4) != 0;
                        string line = (string)Call("FormatDecision", Value("Placement", "ReturnToMenu"), Value("Decision", reason),
                            true, local, prefs, cloud, Value("Origin", "LoadedFromDisk"), false, true, "development");
                        Check(line.Contains("placement=ReturnToMenu; decision=" + reason) && !line.Contains("NoAdsSuppressed") &&
                            line.Contains("legacy_local=" + (local ? "yes" : "no")) && line.Contains("legacy_prefs=" + (prefs ? "yes" : "no")) &&
                            line.Contains("applicable_cloud=" + (cloud ? "yes" : "no")), "Caller bypass misattributes No Ads suppression: " + reason + ":" + mask);
                    }
                string sessionSource = File.ReadAllText("Assets/Scripts/Gameplay/LevelSession.cs");
                int returnStart = sessionSource.IndexOf("public void ReturnToMenu()", StringComparison.Ordinal);
                int returnEnd = sessionSource.IndexOf("public void ExitToMenu()", returnStart, StringComparison.Ordinal);
                string returnBody = sessionSource.Substring(returnStart, returnEnd - returnStart);
                int navigationStart = sessionSource.IndexOf("private void NavigateAfterWin(", StringComparison.Ordinal);
                int navigationEnd = sessionSource.IndexOf("internal static bool TryNavigateAfterWin(", navigationStart, StringComparison.Ordinal);
                string navigationBody = sessionSource.Substring(navigationStart, navigationEnd - navigationStart);
                Check(Count(returnBody, "NavigateAfterWin(LevelFlow.GoToMenu, true);") == 1 &&
                    Count(navigationBody, "returningToMenu, continuation, UnityAdsProvider.ShowAfterWin);") == 1,
                    "Menu navigation must use the shared ad-provider route exactly once.");
                int diagnosticGate = navigationBody.IndexOf("if (!showAd && CloudServices.NoAdsDiagnostics.Enabled)", StringComparison.Ordinal);
                Check(diagnosticGate >= 0 && diagnosticGate < navigationBody.IndexOf("_ = PowerUpStore.AdsRemoved;", StringComparison.Ordinal) &&
                    diagnosticGate < navigationBody.IndexOf("NoAdsDiagnostics.RecordDecision", StringComparison.Ordinal), "Release caller evaluates extra entitlement facts or emits diagnostics.");
                Check(navigationBody.Contains("eligibleExit ? CloudServices.NoAdsDiagnostics.Decision.LevelPolicyDisabled : CloudServices.NoAdsDiagnostics.Decision.NotWinning") &&
                    !navigationBody.Contains("Decision.NoAdsSuppressed"), "Caller policy bypass incorrectly labelled as suppression.");
                foreach (string forbidden in new[] { "Advertisement.", "RequestInterstitialAfterWin", "RefreshAsync", "EnsureSignedInAsync", "SignInAsync", "RecoverGameCenterAsync", "Redeem", "ConfirmPurchase", "PlayerPrefs", "showAdAfterWin =" })
                    Check(!returnBody.Contains(forbidden) && !navigationBody.Contains(forbidden), "Caller diagnostic adds an unauthorized operation: " + forbidden);
            }
            finally
            {
                Application.logMessageReceived -= callback;
                foreach (var entry in saved) entry.Key.SetValue(null, entry.Value);
            }
            foreach (string key in keys) Check(PlayerPrefs.HasKey(key) == existed[key] && PlayerPrefs.GetString(key, "") == values[key], "Persistent cache/journal changed: " + key);
            Check(PlayerPrefs.HasKey("cityblocks_no_ads_owned") == hadLegacy && PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy, "Legacy ownership changed.");
            Check(progress == null ? !File.Exists(path) : File.Exists(path) && progress.SequenceEqual(File.ReadAllBytes(path)), "Progress changed.");
            SessionState.SetBool("NoAdsDiagnosticsTests.Passed", true);
            Debug.Log("[No Ads Diagnostics] " + checks + " synthetic checks PASSED. No native ad, purchase, auth, cloud call, or Play Mode run.");
        }
    }
}
