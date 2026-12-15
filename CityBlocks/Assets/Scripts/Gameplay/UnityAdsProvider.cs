using System;
using UnityEngine;
using UnityEngine.Advertisements;

namespace Gameplay
{
    /// <summary>Unity Ads interstitial integration. Dashboard identifiers are read from Resources/UnityAdsSettings.</summary>
    public sealed class UnityAdsProvider : MonoBehaviour,
        IUnityAdsInitializationListener, IUnityAdsLoadListener, IUnityAdsShowListener
    {
        private static UnityAdsProvider instance;
        private UnityAdsSettings settings;
        private string gameId;
        private string interstitialAdUnitId;
        private int requestedLevel;
        private bool initialized;
        private bool adLoaded;
        private bool loading;
        private bool showWhenLoaded;
        private Action afterAdAction;
        private CloudServices.NoAdsDiagnostics.Placement diagnosticPlacement = CloudServices.NoAdsDiagnostics.Placement.Preload;

        // Impression trackingfor the built-in adImpression event (sent once when the shown ad closes).
        private const string PlacementAfterWin = "after_win";
        private const string PlacementReturnToMenu = "return_to_menu";
        private string placementName = PlacementAfterWin;
        private bool impressionOpen;
        private bool impressionClicked;
        private float impressionStartedAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void CreateProvider()
        {
#if UNITY_EDITOR
            if (CityBlocks.Testing.SyntheticLevelTestIsolation.IsActive) return;
#endif
            if (instance != null) return;
            GameObject providerObject = new GameObject("Unity Ads Provider");
            DontDestroyOnLoad(providerObject);
            instance = providerObject.AddComponent<UnityAdsProvider>();
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);
            PowerUpStore.InterstitialRequested += ShowInterstitial;
            settings = Resources.Load<UnityAdsSettings>("UnityAdsSettings");
            if (settings == null)
            {
                Debug.LogWarning("Unity Ads is disabled: create Assets/Resources/UnityAdsSettings.asset.");
                return;
            }

            SelectPlatformSettings();
            if (string.IsNullOrWhiteSpace(gameId) || string.IsNullOrWhiteSpace(interstitialAdUnitId))
            {
                Debug.Log("Unity Ads is waiting for the platform Game ID and interstitial Ad Unit ID in UnityAdsSettings.");
                return;
            }

            Advertisement.Initialize(gameId,
                UseTestAds(settings.testMode, Application.isEditor, Debug.isDebugBuild), this);
        }

        // Development/editor sessions must never request live ads. The existing asset flag
        // remains an explicit test override for a release build when needed.
        internal static bool UseTestAds(bool configuredTestMode, bool isEditor, bool isDevelopmentBuild) =>
            configuredTestMode || isEditor || isDevelopmentBuild;

        private void OnDestroy()
        {
            if (instance != this) return;
            PowerUpStore.InterstitialRequested -= ShowInterstitial;
            instance = null;
        }

        private void SelectPlatformSettings()
        {
            switch (Application.platform)
            {
                case RuntimePlatform.IPhonePlayer:
                    gameId = settings.iOSGameId;
                    interstitialAdUnitId = settings.iOSInterstitialAdUnitId;
                    break;
                case RuntimePlatform.Android:
                    gameId = settings.androidGameId;
                    interstitialAdUnitId = settings.androidInterstitialAdUnitId;
                    break;
            #if UNITY_EDITOR
                case RuntimePlatform.OSXEditor:
                case RuntimePlatform.WindowsEditor:
                case RuntimePlatform.LinuxEditor:
                    gameId = settings.androidGameId;
                    interstitialAdUnitId = settings.androidInterstitialAdUnitId;
                    break;
            #endif
                default:
                    gameId = string.Empty;
                    interstitialAdUnitId = string.Empty;
                    break;
            }
        }

        private bool SuppressInterstitial()
        {
            if (!PowerUpStore.AdsRemoved) return false;
            CloudServices.NoAdsDiagnostics.RecordDecision(diagnosticPlacement, CloudServices.NoAdsDiagnostics.Decision.NoAdsSuppressed);
            return CancelOwnedInterstitial(true, ref afterAdAction, ref showWhenLoaded);
        }

        private void ShowInterstitial(int levelNumber)
        {
            diagnosticPlacement = CloudServices.NoAdsDiagnostics.Placement.AfterWin;
            if (SuppressInterstitial()) return;
            requestedLevel = levelNumber;
            placementName = PlacementAfterWin;
            if (!initialized || string.IsNullOrWhiteSpace(interstitialAdUnitId))
            {
                CloudServices.NoAdsDiagnostics.RecordDecision(diagnosticPlacement, CloudServices.NoAdsDiagnostics.Decision.ProviderNotReady);
                return;
            }
            if (adLoaded)
            {
                adLoaded = false;
                CloudServices.NoAdsDiagnostics.RecordDecision(diagnosticPlacement, CloudServices.NoAdsDiagnostics.Decision.ShowRequested);
                Advertisement.Show(interstitialAdUnitId, this);
            }
            else
            {
                showWhenLoaded = true;
                CloudServices.NoAdsDiagnostics.RecordDecision(diagnosticPlacement, CloudServices.NoAdsDiagnostics.Decision.QueuedForLoad);
                LoadInterstitial();
            }
        }

        private void LoadInterstitial()
        {
            diagnosticPlacement = CloudServices.NoAdsDiagnostics.Placement.Preload;
            if (SuppressInterstitial()) return;
            if (!initialized || loading || adLoaded || string.IsNullOrWhiteSpace(interstitialAdUnitId)) return;
            loading = true;
            Advertisement.Load(interstitialAdUnitId, this);
        }

        public void OnInitializationComplete()
        {
            initialized = true;
            LoadInterstitial();
        }

        public void OnInitializationFailed(UnityAdsInitializationError error, string message)
        {
            Debug.LogError("Unity Ads initialization failed: " + error + " - " + message);
        }

        internal static bool AcceptInterstitialLoad(string adUnitId, string expectedAdUnitId, ref bool isLoading, ref bool isLoaded)
        {
            if (adUnitId != expectedAdUnitId) return false;
            isLoading = false;
            isLoaded = true;
            return true;
        }

        public void OnUnityAdsAdLoaded(string adUnitId)
        {
            if (!AcceptInterstitialLoad(adUnitId, interstitialAdUnitId, ref loading, ref adLoaded)) return;
            diagnosticPlacement = CloudServices.NoAdsDiagnostics.Placement.DelayedLoad;
            if (SuppressInterstitial()) return;
            if (showWhenLoaded)
            {
                showWhenLoaded = false;
                adLoaded = false;
                CloudServices.NoAdsDiagnostics.RecordDecision(diagnosticPlacement, CloudServices.NoAdsDiagnostics.Decision.ShowRequested);
                Advertisement.Show(interstitialAdUnitId, this);
            }
        }

        public void OnUnityAdsFailedToLoad(string adUnitId, UnityAdsLoadError error, string message)
        {
            loading = false;
            adLoaded = false;
            LevelAnalytics.AdLoadFailed("interstitial", "load:" + error + ":" + message);
            Debug.LogWarning("Unity Ads failed to load "+ adUnitId + ": " + error + " - " + message);
            CompleteDeferredAction();
        }

        public void OnUnityAdsShowFailure(string adUnitId, UnityAdsShowError error, string message)
        {
            adLoaded = false;
            ReportImpression(adUnitId, "incomplete");
            LevelAnalytics.AdLoadFailed("interstitial", "show:" + error + ":" + message);
            Debug.LogWarning("Unity Ads failed to show "+ adUnitId + ": " + error + " - " + message);
            CompleteDeferredAction();
            LoadInterstitial();
        }

        public void OnUnityAdsShowStart(string adUnitId)
        {
            impressionOpen = true;
            impressionClicked = false;
            impressionStartedAt = Time.realtimeSinceStartup;
        }

        public void OnUnityAdsShowClick(string adUnitId)
        {
            impressionClicked = true;
        }

        public void OnUnityAdsShowComplete(string adUnitId, UnityAdsShowCompletionState showCompletionState)
        {
            string completion = showCompletionState == UnityAdsShowCompletionState.COMPLETED ? "completed"
                : showCompletionState == UnityAdsShowCompletionState.SKIPPED ? "partial" : "incomplete";
            ReportImpression(adUnitId, completion);
            CompleteDeferredAction();
            LoadInterstitial();
        }

        /// <summary>Sends the built-in adImpression once per shown ad (only if the ad actually started showing).</summary>
        private void ReportImpression(string adUnitId, string completion)
        {
            if (!impressionOpen) return;
            impressionOpen = false;
            long watchedMs = (long)Mathf.Max(0f, (Time.realtimeSinceStartup - impressionStartedAt) * 1000f);
            LevelAnalytics.AdImpression("UnityAds", adUnitId, placementName, "interstitial", completion, impressionClicked, watchedMs);
        }

        private void OnApplicationQuit()
        {
            // The game was closed while an ad was showing: still count the impression.
            ReportImpression(interstitialAdUnitId, "incomplete");
        }

        public static void ShowBeforeReturningToMenu(int levelNumber, Action continuation) =>
            ShowAfterWin(levelNumber, continuation, true);

        public static void ShowAfterWin(int levelNumber, Action continuation, bool returningToMenu)
        {
            var placement = returningToMenu ? CloudServices.NoAdsDiagnostics.Placement.ReturnToMenu :
                CloudServices.NoAdsDiagnostics.Placement.AfterWin;
            if (PowerUpStore.AdsRemoved)
            {
                CloudServices.NoAdsDiagnostics.RecordDecision(placement,
                    CloudServices.NoAdsDiagnostics.Decision.NoAdsSuppressed);
                continuation?.Invoke();
                return;
            }
            if (instance == null || !instance.initialized ||
                string.IsNullOrWhiteSpace(instance.interstitialAdUnitId) || !instance.adLoaded)
            {
                var decision = instance == null ? CloudServices.NoAdsDiagnostics.Decision.ProviderUnavailable :
                    !instance.initialized || string.IsNullOrWhiteSpace(instance.interstitialAdUnitId) ?
                    CloudServices.NoAdsDiagnostics.Decision.ProviderNotReady : CloudServices.NoAdsDiagnostics.Decision.AdUnavailable;
                CloudServices.NoAdsDiagnostics.RecordDecision(placement, decision);
                continuation?.Invoke();
                return;
            }

            instance.requestedLevel = levelNumber;
            instance.placementName = returningToMenu ? PlacementReturnToMenu : PlacementAfterWin;
            instance.diagnosticPlacement = placement;
            instance.afterAdAction = continuation;
            if (instance.adLoaded)
            {
                try
                {
                    if (instance.SuppressInterstitial()) return;
                    instance.adLoaded = false;
                    CloudServices.NoAdsDiagnostics.RecordDecision(instance.diagnosticPlacement, CloudServices.NoAdsDiagnostics.Decision.ShowRequested);
                    Advertisement.Show(instance.interstitialAdUnitId, instance);
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("Unity Ads could not show the interstitial: " + exception.Message);
                    instance.CompleteDeferredAction();
                    instance.LoadInterstitial();
                }
            }
        }

        internal static bool CancelOwnedInterstitial(bool owned, ref Action pendingAction, ref bool queuedShow)
        {
            if (!owned) return false;
            CompleteDeferredAction(ref pendingAction, ref queuedShow);
            return true;
        }

        private static void CompleteDeferredAction(ref Action pendingAction, ref bool queuedShow)
        {
            Action continuation = pendingAction;
            pendingAction = null;
            queuedShow = false;
            continuation?.Invoke();
        }

        private void CompleteDeferredAction() => CompleteDeferredAction(ref afterAdAction, ref showWhenLoaded);
    }
}
