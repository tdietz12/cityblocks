using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class NoAdsInterstitialTests
    {
        private const string EntitlementKey = "cityblocks_no_ads_owned";
        private delegate bool CancelInterstitial(bool owned, ref Action pendingAction, ref bool queuedShow);
        private delegate void CompleteAd(ref Action pendingAction, ref bool queuedShow);
        private delegate bool WinNavigation(ref bool started, bool showAd, int levelNumber, bool returningToMenu,
            Action continuation, Action<int, Action, bool> requestAd);
        private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.NonPublic;
        private static int checks;
        private static FieldInfo Field(string name) => typeof(Gameplay.UnityAdsProvider).GetField(name, InstanceFlags);
        private static void Set(Gameplay.UnityAdsProvider provider, string name, object value) => Field(name).SetValue(provider, value);
        private static T Get<T>(Gameplay.UnityAdsProvider provider, string name) => (T)Field(name).GetValue(provider);
        private static object Call(Gameplay.UnityAdsProvider provider, string name, params object[] args) =>
            typeof(Gameplay.UnityAdsProvider).GetMethod(name, InstanceFlags).Invoke(provider, args);
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            checks++;
        }

        [MenuItem("Tools/City Blocks/Tests/Unity Ads Release Routing Checks")]
        public static void RunReleaseRouting()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Run release routing checks in Edit Mode.");
            SessionState.SetBool("AdsReleaseRoutingTests.Passed", false);
            checks = 0;
            const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.NonPublic;
            var mode = typeof(Gameplay.UnityAdsProvider).GetMethod("UseTestAds", staticFlags);
            Check(mode != null, "Release/test routing helper missing.");
            foreach (bool configured in new[] { false, true })
                foreach (bool editor in new[] { false, true })
                    foreach (bool development in new[] { false, true })
                        Check((bool)mode.Invoke(null, new object[] { configured, editor, development }) ==
                            (configured || editor || development), "Incorrect release/editor/development test-mode routing.");

            var settings = AssetDatabase.LoadAssetAtPath<Gameplay.UnityAdsSettings>("Assets/Resources/UnityAdsSettings.asset");
            Check(settings != null && !settings.testMode, "Ordinary release must not retain the authored test override.");
            Check(settings.iOSGameId == "5497695" && settings.iOSInterstitialAdUnitId == "Interstitial_iOS",
                "Existing iOS game/ad-unit identifiers changed.");
            Check(settings.androidGameId == "5497694" && settings.androidInterstitialAdUnitId == "Interstitial_Android",
                "Unrelated Android identifiers changed.");

            // Exercise the pure cancellation helper only. These booleans are synthetic inputs;
            // no real ownership flag, wallet, account, preference or SDK state is changed.
            var cancelMethod = typeof(Gameplay.UnityAdsProvider).GetMethod("CancelOwnedInterstitial", staticFlags);
            var cancel = (CancelInterstitial)Delegate.CreateDelegate(typeof(CancelInterstitial), cancelMethod);
            int completed = 0;
            Action ownedAction = null;
            bool ownedQueued = true;
            Action continuation = () =>
            {
                Check(ownedAction == null && !ownedQueued, "Suppression must clear state before callback.");
                completed++;
                cancel(true, ref ownedAction, ref ownedQueued); // Reentry must not repeat the continuation.
            };
            ownedAction = continuation;
            Check(cancel(true, ref ownedAction, ref ownedQueued), "Owned interstitial was not suppressed.");
            Check(completed == 1 && ownedAction == null && !ownedQueued,
                "Owned suppression did not cancel the queue and complete exactly once.");
            cancel(true, ref ownedAction, ref ownedQueued);
            Check(completed == 1, "Repeated suppression ran a completed continuation again.");
            Action unownedAction = continuation;
            bool unownedQueued = true;
            Check(!cancel(false, ref unownedAction, ref unownedQueued), "Synthetic non-owner was incorrectly suppressed.");
            Check(ReferenceEquals(unownedAction, continuation) && unownedQueued && completed == 1,
                "Synthetic non-owner cancellation changed its pending state.");

            string provider = File.ReadAllText("Assets/Scripts/Gameplay/UnityAdsProvider.cs");
            Check(provider.Contains("UseTestAds(settings.testMode, Application.isEditor, Debug.isDebugBuild)"),
                "Ads initialization does not use the verified routing helper.");
            Check(provider.Contains("if (!PowerUpStore.AdsRemoved) return false;") &&
                provider.Contains("if (PowerUpStore.AdsRemoved)"), "No Ads suppression guards changed.");
            SessionState.SetInt("AdsReleaseRoutingTests.Checks", checks);
            SessionState.SetBool("AdsReleaseRoutingTests.Passed", true);
            Debug.Log("[Unity Ads release routing] " + checks + " checks PASSED. No SDK initialization/load/show, preferences, cloud calls or Play Mode.");
        }

        [MenuItem("Tools/City Blocks/Tests/After Win Next And Menu Ad Checks")]
        public static void RunWinNavigation()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Run win-navigation checks in Edit Mode.");
            SessionState.SetBool("WinNavigationTests.Passed", false);
            checks = 0;
            const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.NonPublic;
            var method = typeof(Gameplay.LevelSession).GetMethod("TryNavigateAfterWin", staticFlags);
            Check(method != null, "Shared win-navigation method is missing.");
            var navigate = (WinNavigation)Delegate.CreateDelegate(typeof(WinNavigation), method);
            foreach (bool menu in new[] { false, true })
                foreach (bool winning in new[] { false, true })
                    foreach (bool flag in new[] { false, true })
                    {
                        bool started = false;
                        int requests = 0, destinations = 0;
                        Action pending = null;
                        Action<int, Action, bool> request = (level, finish, returning) =>
                        {
                            requests++;
                            Check(level == 16 && returning == menu, "Wrong completed level or destination attribution.");
                            pending = finish;
                        };
                        bool expectAd = flag && (menu || winning);
                        Check(navigate(ref started, expectAd, 16, menu, () => destinations++, request),
                            "First transition was rejected.");
                        Check(started && requests == (expectAd ? 1 : 0), "Incorrect per-level exit policy.");
                        Check(destinations == (expectAd ? 0 : 1), "Transition waited for an ad on the wrong exit.");
                        Check(!navigate(ref started, true, 17, !menu, () => destinations++, request),
                            "Repeated/cross-destination tap started a second transition.");
                        pending?.Invoke(); pending?.Invoke();
                        Check(destinations == 1, "Repeated callback loaded a destination more than once.");
                    }

            var completionMethod = typeof(Gameplay.UnityAdsProvider).GetMethod("CompleteDeferredAction", staticFlags);
            var completeAd = (CompleteAd)Delegate.CreateDelegate(typeof(CompleteAd), completionMethod);
            foreach (bool menu in new[] { false, true })
            {
                bool started = false;
                int destinations = 0, requests = 0;
                Check(navigate(ref started, true, 16, menu, () => destinations++, (level, finish, returning) =>
                {
                    requests++;
                    // Immediate completion models the provider's ownership/unavailable bypass.
                    finish(); finish();
                }), "Immediate completion transition failed.");
                Check(requests == 1 && destinations == 1, "Immediate completion duplicated or stalled.");

                started = false;
                destinations = 0;
                Action pending = null;
                bool queued = true;
                Check(navigate(ref started, true, 16, menu, () => destinations++,
                    (level, finish, returning) => pending = finish), "Deferred transition failed.");
                Check(destinations == 0 && pending != null, "Deferred transition did not wait for provider completion.");
                completeAd(ref pending, ref queued); completeAd(ref pending, ref queued);
                Check(destinations == 1 && pending == null && !queued,
                    "Actual provider completion helper did not clear and finish exactly once.");
            }

            foreach (bool callbackBeforeThrow in new[] { false, true })
            {
                bool started = false;
                int destinations = 0;
                Check(navigate(ref started, true, 16, false, () => destinations++, (level, finish, menu) =>
                {
                    if (callbackBeforeThrow) finish();
                    throw new InvalidOperationException("Synthetic request failure; no SDK call.");
                }), "Request failure did not complete the transition.");
                Check(destinations == 1, "Exception fallback stalled or repeated navigation.");
            }
            {
                bool started = false;
                int destinations = 0, rejectedReentry = 0;
                Action<int, Action, bool> immediate = (level, finish, menu) => finish();
                Check(navigate(ref started, true, 16, false, () =>
                {
                    destinations++;
                    if (!navigate(ref started, true, 16, true, () => destinations++, immediate)) rejectedReentry++;
                }, immediate), "Reentrant transition was rejected before its first destination.");
                Check(destinations == 1 && rejectedReentry == 1, "Navigation callback reentry was not guarded.");
            }
            {
                bool started = false;
                Check(!navigate(ref started, true, 16, false, null, null) && !started,
                    "Missing destination must not start or lock a transition.");
            }

            string ui = File.ReadAllText("Assets/Scripts/UI/LevelRulesUI.cs");
            string session = File.ReadAllText("Assets/Scripts/Gameplay/LevelSession.cs");
            string provider = File.ReadAllText("Assets/Scripts/Gameplay/UnityAdsProvider.cs");
            Check(ui.Contains("nextLevelButton.onClick.AddListener(NextLevel)") && ui.Contains("session.NextLevel();"),
                "Next button is not wired to the guarded session path.");
            Check(ui.Contains("lossMenuButton.onClick.AddListener(ReturnToMenu)") && ui.Contains("session.ReturnToMenu();") &&
                File.ReadAllText("Assets/Scripts/UI/BackButton.cs").Contains("LevelFlow.ActiveSession.ReturnToMenu();"),
                "Loss and fallback Back buttons must use the campaign menu path.");
            Check(session.Contains("bool eligibleExit = returningToMenu || (game != null && game.state == GameController.GameState.win);") &&
                session.Contains("eligibleExit && Definition != null && Definition.showAdAfterWin") &&
                session.Contains("game == null || game.state != GameController.GameState.win) return;"),
                "Menu-return policy or Next Level winning-state guard changed.");
            Check(File.ReadAllText("Assets/Editor/LevelDefinitionEditor.Prefabs.cs").Contains(
                "PropertyField(showAdAfterWinProp, new GUIContent(\"Show Ad After Completion\","),
                "Level inspector must relabel the existing serialized checkbox.");
            Check(session.Contains("if (Definition.returnToMainMenuAfterCompletion)") &&
                session.Contains("if (next == null) return;") &&
                session.Contains("NavigateAfterWin(() => LevelFlow.StartById(LevelCatalog.GetId(next)), false);") &&
                session.Contains("NavigateAfterWin(LevelFlow.GoToMenu, true);"), "Next/Menu routing or final-level guard missing.");
            Check(provider.Contains("ShowAfterWin(levelNumber, continuation, true);") &&
                provider.Contains("instance.placementName = returningToMenu ? PlacementReturnToMenu : PlacementAfterWin;"),
                "Legacy menu entry or next-level placement attribution changed.");
            Check(provider.Contains("if (PowerUpStore.AdsRemoved)") &&
                provider.Contains("string.IsNullOrWhiteSpace(instance.interstitialAdUnitId) || !instance.adLoaded)"),
                "Ownership/unavailable guards missing.");
            SessionState.SetInt("WinNavigationTests.Checks", checks);
            SessionState.SetBool("WinNavigationTests.Passed", true);
            Debug.Log("[After-win navigation] " + checks + " checks PASSED. Synthetic callbacks only; no SDK, scene load, preferences, cloud calls or Play Mode.");
        }

        [MenuItem("Tools/City Blocks/Tests/No Ads Interstitial Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Run No Ads checks in Edit Mode.");
            SessionState.SetBool("NoAdsInterstitialTests.Passed", false);
            checks = 0;
            bool hadEntitlement = PlayerPrefs.HasKey(EntitlementKey);
            int entitlement = PlayerPrefs.GetInt(EntitlementKey, 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            string wallet = PlayerPrefs.GetString("cityblocks_wallet_cache", "");
            string recovery = PlayerPrefs.GetString("cityblocks_iap_recovery_v1", "");
            var instanceField = typeof(Gameplay.UnityAdsProvider).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
            var oldInstance = instanceField.GetValue(null);
            var highestField = typeof(Gameplay.LevelProgressStore).GetField("cachedHighestUnlockedLevel", BindingFlags.Static | BindingFlags.NonPublic);
            var oldHighest = highestField.GetValue(null);
            var walletType = typeof(CloudServices.PlayerWallet);
            const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.NonPublic;
            var walletFields = Array.ConvertAll(new[] { "noAdsCache", "noAdsEnvironment", "noAdsSessionObserved" }, name => walletType.GetField(name, staticFlags));
            var walletState = Array.ConvertAll(walletFields, field => field.GetValue(null));
            var diagnosticType = walletType.Assembly.GetType("CloudServices.NoAdsDiagnostics");
            var diagnosticFields = diagnosticType.GetFields(staticFlags);
            var diagnosticState = Array.ConvertAll(diagnosticFields, field => field.GetValue(null));
            string environment = CloudServices.CloudBootstrap.EnvironmentName;
            string owner = CloudServices.AccountService.PlayerId;
            long session = CloudServices.AccountService.SessionRevision;
            var accountEventsField = typeof(CloudServices.AccountService).GetField("SessionChanged", staticFlags);
            var walletEventsField = walletType.GetField("Changed", staticFlags);
            var accountEvents = accountEventsField.GetValue(null);
            var walletEvents = walletEventsField.GetValue(null);
            string[] protectedKeys = { "cityblocks_no_ads_cloud_v1_development", "cityblocks_no_ads_cloud_v1_production",
                "cityblocks_step35_starter_probe_v1", "cityblocks_powerup_legacy_owner" };
            var protectedExists = Array.ConvertAll(protectedKeys, key => PlayerPrefs.HasKey(key));
            var protectedValues = Array.ConvertAll(protectedKeys, key => PlayerPrefs.GetString(key, ""));
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool sceneWasDirty = scene.isDirty;
            GameObject host = null;
            try
            {
                Check(oldInstance == null, "An existing provider would be affected; close Play Mode first.");
                host = new GameObject("No Ads deterministic test (inactive)");
                host.SetActive(false); // Prevent Awake and native Advertisement.Initialize.
                var provider = host.AddComponent<Gameplay.UnityAdsProvider>();
                Check(instanceField.GetValue(null) == null, "Inactive fixture unexpectedly ran Awake.");
                Check(host.GetComponents<Component>().Length == 2, "Unexpected fixture components.");
                PlayerPrefs.SetInt(EntitlementKey, 1); // Restored in finally; never grants through production code.
                Check(Gameplay.PowerUpStore.AdsRemoved, "Existing PlayerPrefs entitlement is not honored.");
                Set(provider, "initialized", true);
                Set(provider, "interstitialAdUnitId", "test-interstitial");
                Set(provider, "adLoaded", true);
                Set(provider, "showWhenLoaded", true);
                int completed = 0;
                Set(provider, "afterAdAction", new Action(() => completed++));
                Call(provider, "ShowInterstitial", 39);
                Check(completed == 1, "Suppressed after-win continuation did not run once.");
                Check(!Get<bool>(provider, "showWhenLoaded"), "Suppressed after-win queue retained.");
                Check(Get<bool>(provider, "adLoaded"), "Suppressed after-win consumed a ready ad.");
                Check(Get<int>(provider, "requestedLevel") == 0, "Suppressed after-win entered show path.");
                Check(Get<Action>(provider, "afterAdAction") == null, "Continuation not cleared.");
                Call(provider, "ShowInterstitial", 39);
                Check(completed == 1, "Repeated suppression invoked continuation twice.");

                Set(provider, "adLoaded", false);
                Set(provider, "showWhenLoaded", true);
                Set(provider, "afterAdAction", new Action(() => completed++));
                Call(provider, "LoadInterstitial");
                Check(!Get<bool>(provider, "loading"), "Suppressed load entered SDK loading state.");
                Check(!Get<bool>(provider, "showWhenLoaded") && completed == 2, "Suppressed preload failed to cancel/complete.");

                Set(provider, "loading", true);
                Set(provider, "showWhenLoaded", true);
                Set(provider, "afterAdAction", new Action(() => completed++));
                provider.OnUnityAdsAdLoaded("other-placement");
                Check(Get<bool>(provider, "loading") && Get<bool>(provider, "showWhenLoaded") && completed == 2,
                    "Unrelated callback changed interstitial state.");
                provider.OnUnityAdsAdLoaded("test-interstitial");
                Check(!Get<bool>(provider, "loading"), "Matching callback left loading stuck.");
                Check(Get<bool>(provider, "adLoaded"), "Suppressed callback consumed loaded ad.");
                Check(!Get<bool>(provider, "showWhenLoaded") && completed == 3, "Delayed callback did not suppress queued show.");
                provider.OnUnityAdsAdLoaded("test-interstitial");
                Check(completed == 3, "Repeated delayed callback completed twice.");

                instanceField.SetValue(null, provider);
                Gameplay.UnityAdsProvider.ShowBeforeReturningToMenu(39, () => completed++);
                Check(completed == 4 && Get<bool>(provider, "adLoaded"), "Owned menu return did not bypass SDK.");
                instanceField.SetValue(null, null);
                Gameplay.UnityAdsProvider.ShowBeforeReturningToMenu(39, () => completed++);
                Check(completed == 5, "Missing provider did not complete menu return.");

                bool clearedBeforeCallback = false;
                Set(provider, "showWhenLoaded", true);
                Set(provider, "afterAdAction", new Action(() =>
                {
                    clearedBeforeCallback = Get<Action>(provider, "afterAdAction") == null && !Get<bool>(provider, "showWhenLoaded");
                    Call(provider, "SuppressInterstitial");
                    completed++;
                }));
                Check((bool)Call(provider, "SuppressInterstitial"), "Owned suppression returned false.");
                Check(clearedBeforeCallback && completed == 6, "Reentrant continuation was not cleared before invocation.");

                // Synthetic in-memory cloud transition only: never refresh, publish account events,
                // persist a cloud cache, or call the SDK to manufacture a queued request.
                Check(environment == "development", "Cloud fixture requires the development environment.");
                Check(!Gameplay.PowerUpStore.LoadProgress().adsRemoved,
                    "Cloud-only fixture requires no local progress entitlement; preserved ownership will not be disabled.");
                walletFields[2].SetValue(null, true); // Prevent new session subscriptions/lazy disk loads.
                walletFields[1].SetValue(null, environment);
                PlayerPrefs.SetInt(EntitlementKey, 0); // Editor fixture only; restored in finally.
                var cacheType = walletFields[0].FieldType;
                object pendingCache = Activator.CreateInstance(cacheType, true);
                object ownedCache = Activator.CreateInstance(cacheType, true);
                string cacheOwner = string.IsNullOrEmpty(owner) ? "SYNTHETIC_OFFLINE_OWNER" : owner;
                foreach (object record in new[] { pendingCache, ownedCache })
                {
                    cacheType.GetField("version").SetValue(record, 1);
                    cacheType.GetField("playerId").SetValue(record, cacheOwner);
                    cacheType.GetField("environment").SetValue(record, environment);
                    cacheType.GetField("offlineEligible").SetValue(record, true);
                }
                cacheType.GetField("adsRemoved").SetValue(ownedCache, true);
                diagnosticType.GetMethod("Reset", staticFlags).Invoke(null, null);
                walletFields[0].SetValue(null, pendingCache);
                Check(!CloudServices.PlayerWallet.AdsRemoved && !Gameplay.PowerUpStore.AdsRemoved,
                    "Synthetic pending cloud cache unexpectedly suppressed ads.");
                Check(!(bool)diagnosticType.GetField("legacyLocal", staticFlags).GetValue(null) &&
                    !(bool)diagnosticType.GetField("legacyPrefs", staticFlags).GetValue(null),
                    "Cloud-only fixture has an independent legacy suppression source.");

                Set(provider, "adLoaded", false);
                Set(provider, "loading", true);
                Set(provider, "showWhenLoaded", true);
                int cloudCompleted = 0;
                bool cloudClearedBeforeCallback = false;
                Set(provider, "afterAdAction", new Action(() =>
                {
                    cloudClearedBeforeCallback = Get<Action>(provider, "afterAdAction") == null &&
                        !Get<bool>(provider, "showWhenLoaded");
                    cloudCompleted++;
                    // Matching callback reentry must not show or invoke the continuation twice.
                    provider.OnUnityAdsAdLoaded("test-interstitial");
                }));
                Check(Get<bool>(provider, "loading") && Get<bool>(provider, "showWhenLoaded") && cloudCompleted == 0,
                    "Synthetic queue was not pending before cloud ownership arrived.");
                walletFields[0].SetValue(null, ownedCache);
                // This is fixture attribution, NOT evidence of a real service refresh.
                diagnosticType.GetMethod("ObserveCache", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                    .Invoke(null, new object[] { ownedCache, cacheOwner, environment, true, true, true });
                Check(CloudServices.PlayerWallet.AdsRemoved && Gameplay.PowerUpStore.AdsRemoved,
                    "Synthetic cloud entitlement did not become applicable.");
                Check(Get<bool>(provider, "loading") && Get<bool>(provider, "showWhenLoaded") && cloudCompleted == 0,
                    "Cache replacement prematurely consumed the synthetic queue.");
                provider.OnUnityAdsAdLoaded("other-placement");
                Check(Get<bool>(provider, "loading") && Get<bool>(provider, "showWhenLoaded") && cloudCompleted == 0,
                    "Unrelated callback changed the cloud-only pending queue.");
                provider.OnUnityAdsAdLoaded("test-interstitial");
                Check(!Get<bool>(provider, "loading") && Get<bool>(provider, "adLoaded"),
                    "Cloud-suppressed delayed callback did not retain the loaded ad without showing it.");
                Check(!Get<bool>(provider, "showWhenLoaded") && Get<Action>(provider, "afterAdAction") == null,
                    "Cloud suppression left a queued show or continuation.");
                Check(cloudCompleted == 1 && cloudClearedBeforeCallback,
                    "Cloud-only continuation did not complete exactly once with state cleared before reentry.");
                provider.OnUnityAdsAdLoaded("test-interstitial");
                Check(cloudCompleted == 1 && Get<bool>(provider, "adLoaded"),
                    "Repeated cloud-suppressed callback completed again or consumed the ad.");
                Check(diagnosticType.GetField("lastPlacement", staticFlags).GetValue(null).ToString() == "DelayedLoad" &&
                    diagnosticType.GetField("lastDecision", staticFlags).GetValue(null).ToString() == "NoAdsSuppressed",
                    "Delayed cloud suppression decision was not recorded.");
                Check((bool)diagnosticType.GetField("decisionSourcesCurrent", staticFlags).GetValue(null) &&
                    (bool)diagnosticType.GetField("decisionCloud", staticFlags).GetValue(null) &&
                    !(bool)diagnosticType.GetField("decisionLocal", staticFlags).GetValue(null) &&
                    !(bool)diagnosticType.GetField("decisionPrefs", staticFlags).GetValue(null),
                    "Synthetic decision was not current and cloud-only.");
                Check((bool)diagnosticType.GetField("decisionOwnerMatches", staticFlags).GetValue(null) == !string.IsNullOrEmpty(owner),
                    "Synthetic cloud owner applicability disagreed with the actual account scope.");
                Check((bool)diagnosticType.GetField("decisionOfflineEligible", staticFlags).GetValue(null),
                    "Synthetic cloud offline eligibility was not retained.");
                Check(!Get<bool>(provider, "impressionOpen") && Get<int>(provider, "requestedLevel") == 0,
                    "Cloud suppression entered an impression/show request path.");
            }
            finally
            {
                instanceField.SetValue(null, oldInstance);
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
                highestField.SetValue(null, oldHighest);
                if (!(bool)walletState[2] && (bool)walletFields[2].GetValue(null))
                {
                    var observer = (Action<string>)Delegate.CreateDelegate(typeof(Action<string>), walletType.GetMethod("OnNoAdsSessionChanged", staticFlags));
                    CloudServices.AccountService.SessionChanged -= observer;
                }
                for (int i = 0; i < walletFields.Length; i++) walletFields[i].SetValue(null, walletState[i]);
                for (int i = 0; i < diagnosticFields.Length; i++) diagnosticFields[i].SetValue(null, diagnosticState[i]);
                if (hadEntitlement) PlayerPrefs.SetInt(EntitlementKey, entitlement);
                else PlayerPrefs.DeleteKey(EntitlementKey);
                PlayerPrefs.Save();
            }
            Check(PlayerPrefs.HasKey(EntitlementKey) == hadEntitlement && PlayerPrefs.GetInt(EntitlementKey, 0) == entitlement,
                "Original entitlement not restored.");
            Check(PlayerPrefs.GetString("cityblocks_wallet_cache", "") == wallet, "Wallet cache changed.");
            Check(PlayerPrefs.GetString("cityblocks_iap_recovery_v1", "") == recovery, "Purchase recovery journal changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) &&
                Convert.ToBase64String(File.ReadAllBytes(progressPath)) == Convert.ToBase64String(progress), "Player progress changed.");
            Check(instanceField.GetValue(null) == oldInstance && highestField.GetValue(null).Equals(oldHighest), "Static state not restored.");
            for (int i = 0; i < protectedKeys.Length; i++)
                Check(PlayerPrefs.HasKey(protectedKeys[i]) == protectedExists[i] &&
                    PlayerPrefs.GetString(protectedKeys[i], "") == protectedValues[i], "Protected cache/journal changed: " + protectedKeys[i]);
            for (int i = 0; i < walletFields.Length; i++)
                Check(Equals(walletFields[i].GetValue(null), walletState[i]), "Cloud wallet fixture state not restored.");
            for (int i = 0; i < diagnosticFields.Length; i++)
                Check(Equals(diagnosticFields[i].GetValue(null), diagnosticState[i]), "Diagnostic fixture state not restored.");
            Check(Equals(accountEvents, accountEventsField.GetValue(null)) && Equals(walletEvents, walletEventsField.GetValue(null)),
                "Existing account/wallet observers changed.");
            Check(CloudServices.AccountService.PlayerId == owner && CloudServices.AccountService.SessionRevision == session &&
                CloudServices.CloudBootstrap.EnvironmentName == environment, "Actual account/session/environment changed.");
            Check(scene.isDirty == sceneWasDirty, "Active scene dirty state changed.");
            SessionState.SetBool("NoAdsInterstitialTests.Passed", true);
            Debug.Log("[No Ads Interstitial] " + checks + " deterministic checks PASSED, including synthetic cloud-only delayed-load transition. No native SDK show/load, cloud calls or Play Mode performed; not device race evidence.");
        }
    }
}
