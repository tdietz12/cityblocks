using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class NoAdsCachedCheckTests
    {
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }

        [MenuItem("Tools/City Blocks/Tests/No Ads Cached Read Only Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Run in idle Edit Mode.");
            SessionState.SetBool("NoAdsCachedCheckTests.Passed", false);
            checks = 0;
            var wallet = typeof(CloudServices.PlayerWallet);
            var diagnostics = wallet.Assembly.GetType("CloudServices.NoAdsDiagnostics");
            var savedDiagnostics = diagnostics.GetFields(Static).Where(f => !f.IsLiteral).ToDictionary(f => f, f => f.GetValue(null));
            var cacheField = wallet.GetField("noAdsCache", Static);
            var environmentField = wallet.GetField("noAdsEnvironment", Static);
            var observerField = wallet.GetField("noAdsSessionObserved", Static);
            object savedCache = cacheField.GetValue(null), savedEnvironment = environmentField.GetValue(null), savedObserver = observerField.GetValue(null);
            var inspect = wallet.GetMethod("InspectCachedNoAds", Static);
            var applies = wallet.GetMethod("NoAdsApplies", Static);
            string environment = CloudServices.CloudBootstrap.EnvironmentName;
            Check(environment == "development", "Use the development environment for this fixture.");
            string owner = CloudServices.AccountService.PlayerId;
            long session = CloudServices.AccountService.SessionRevision;
            var accountEvents = typeof(CloudServices.AccountService).GetField("SessionChanged", Static).GetValue(null);
            var walletEvents = wallet.GetField("Changed", Static).GetValue(null);
            string[] keys = { "cityblocks_no_ads_cloud_v1_development", "cityblocks_no_ads_cloud_v1_production",
                "cityblocks_iap_recovery_v1", "cityblocks_step35_starter_probe_v1", "cityblocks_wallet_cache" };
            var values = keys.ToDictionary(k => k, k => PlayerPrefs.GetString(k, ""));
            var existed = keys.ToDictionary(k => k, k => PlayerPrefs.HasKey(k));
            bool hadLegacy = PlayerPrefs.HasKey("cityblocks_no_ads_owned");
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool wasDirty = scene.isDirty;
            var preview = EditorSceneManager.NewPreviewScene();
            try
            {
                // Keep synthetic state local; never publish session events or write fixture data to disk.
                observerField.SetValue(null, true);
                environmentField.SetValue(null, environment);
                diagnostics.GetMethod("Reset", Static).Invoke(null, null);
                var cacheType = cacheField.FieldType;
                for (int mask = 0; mask < 64; mask++)
                {
                    object record = Activator.CreateInstance(cacheType, true);
                    bool version = (mask & 1) != 0, ownerPresent = (mask & 2) != 0, matchingOwner = (mask & 4) != 0,
                        matchingEnvironment = (mask & 8) != 0, owned = (mask & 16) != 0, eligible = (mask & 32) != 0;
                    cacheType.GetField("version", Instance).SetValue(record, version ? 1 : 9);
                    cacheType.GetField("playerId", Instance).SetValue(record, !ownerPresent ? "" :
                        matchingOwner && !string.IsNullOrEmpty(owner) ? owner : "PRIVATE_CACHE_OWNER");
                    cacheType.GetField("environment", Instance).SetValue(record, matchingEnvironment ? environment : "SECRET_ENVIRONMENT");
                    cacheType.GetField("adsRemoved", Instance).SetValue(record, owned);
                    cacheType.GetField("offlineEligible", Instance).SetValue(record, eligible);
                    cacheField.SetValue(null, record);
                    string text = (string)inspect.Invoke(null, null);
                    bool expected = (bool)applies.Invoke(null, new[] { record, owner, environment });
                    Check(text.Contains("applicable_cloud=" + (expected ? "yes" : "no")), "Cached inspection diverged from existing applicability rules: " + mask);
                    Check(!text.Contains("PRIVATE_CACHE_OWNER") && !text.Contains("SECRET_ENVIRONMENT") &&
                        (string.IsNullOrEmpty(owner) || !text.Contains(owner)), "Sensitive cache metadata displayed.");
                    Check(!text.Contains("decision=NoAdsSuppressed"), "Cached applicability fabricated an ad-suppression decision.");
                }
                cacheField.SetValue(null, null);
                string empty = (string)inspect.Invoke(null, null);
                Check(empty.Contains("valid_record_available=no") && empty.Contains("applicable_cloud=no"), "Missing record treated as entitlement.");
                Check(!(bool)diagnostics.GetField("sourcesKnown", Static).GetValue(null) &&
                    !(bool)diagnostics.GetField("decisionKnown", Static).GetValue(null), "Inspection fabricated passive sources or ad decisions.");
                // Exercise the real lazy-load read without changing its key or contents.
                environmentField.SetValue(null, null);
                inspect.Invoke(null, null);
                Check(PlayerPrefs.GetString(keys[0], "") == values[keys[0]], "Lazy cached read changed persisted entitlement.");
                Check(!(bool)diagnostics.GetField("sourcesKnown", Static).GetValue(null) &&
                    !(bool)diagnostics.GetField("decisionKnown", Static).GetValue(null), "Lazy-load inspection fabricated an ad decision.");

                var host = new GameObject("CachedCheckUiFixture");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, preview);
                var view = host.AddComponent<CloudServices.Debugging.NoAdsDiagnosticsView>();
                var type = view.GetType();
                type.GetMethod("BuildUi", Instance).Invoke(view, null);
                var launcher = (UnityEngine.UI.Button)type.GetField("_launcher", Instance).GetValue(view);
                launcher.onClick.Invoke();
                Check(type.GetField("_cachedCheck", Instance).GetValue(view) == null, "Open implicitly inspected cache.");
                if (scene.name == "MainMenu" && !global::UI.AccountSettingsPanel.IsVisible)
                {
                    var dialog = (GameObject)type.GetField("_dialog", Instance).GetValue(view);
                    var button = dialog.GetComponentsInChildren<UnityEngine.UI.Button>().Single(b => b.name == "CheckCachedCloud");
                    button.onClick.Invoke();
                    string text = (string)type.GetField("_cachedCheck", Instance).GetValue(view);
                    Check(text != null && text.StartsWith("EXPLICIT READ-ONLY CLOUD CACHE CHECK"), "Manual check button is not wired.");
                    var label = (TMPro.TMP_Text)type.GetField("_summary", Instance).GetValue(view);
                    Check(label.text.Contains(text), "Manual result is not visible.");
                    Check(!(bool)diagnostics.GetField("decisionKnown", Static).GetValue(null), "Manual button fabricated an ad decision.");
                    type.GetMethod("Close", Instance).Invoke(view, null);
                    type.GetField("_cachedCheck", Instance).SetValue(view, null);
                    button.onClick.Invoke();
                    Check(type.GetField("_cachedCheck", Instance).GetValue(view) == null, "Hidden modal performed a cached check.");
                }
                string walletSource = File.ReadAllText("Assets/Scripts/Services/PlayerWallet.cs");
                int start = walletSource.IndexOf("internal static string InspectCachedNoAds()", StringComparison.Ordinal);
                string body = walletSource.Substring(start, walletSource.IndexOf("#endif", start, StringComparison.Ordinal) - start);
                Check(body.Contains("NoAdsApplies(noAdsCache, owner, environment)") && body.Contains("EnsureNoAdsCacheLoaded();"), "Inspection bypasses existing cache/applicability rules.");
                foreach (string forbidden in new[] { "SaveNoAdsCache", "PlayerPrefs.Set", "PlayerPrefs.Save", "RefreshAsync", "RaiseChanged", "ObserveSources", "RecordDecision", "GetPlayerInfoAsync", "SignInAsync", "Advertisement.", "Receipt", "Redeem", "ConfirmPurchase" })
                    Check(!body.Contains(forbidden), "Read-only method contains an unauthorized operation: " + forbidden);
            }
            finally
            {
                cacheField.SetValue(null, savedCache);
                environmentField.SetValue(null, savedEnvironment);
                observerField.SetValue(null, savedObserver);
                foreach (var entry in savedDiagnostics) entry.Key.SetValue(null, entry.Value);
                EditorSceneManager.ClosePreviewScene(preview);
            }
            foreach (string key in keys) Check(PlayerPrefs.HasKey(key) == existed[key] && PlayerPrefs.GetString(key, "") == values[key], "Cache/journal changed: " + key);
            Check(PlayerPrefs.HasKey("cityblocks_no_ads_owned") == hadLegacy && PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy, "Legacy entitlement changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) && progress.SequenceEqual(File.ReadAllBytes(progressPath)), "Progress changed.");
            Check(Equals(accountEvents, typeof(CloudServices.AccountService).GetField("SessionChanged", Static).GetValue(null)) &&
                Equals(walletEvents, wallet.GetField("Changed", Static).GetValue(null)), "Existing observers changed.");
            Check(CloudServices.AccountService.SessionRevision == session && CloudServices.AccountService.PlayerId == owner, "Account scope changed.");
            Check(scene.isDirty == wasDirty, "Active scene dirty state changed.");
            SessionState.SetBool("NoAdsCachedCheckTests.Passed", true);
            Debug.Log("[No Ads Cached Read Only] " + checks + " isolated EditMode checks PASSED. No grants, network, purchases, ad decisions, or persistent writes. Device tap/startup remains unverified.");
        }
    }
}
