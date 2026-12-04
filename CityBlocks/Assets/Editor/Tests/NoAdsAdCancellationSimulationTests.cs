using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class NoAdsAdCancellationSimulationTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }

        [MenuItem("Tools/City Blocks/Tests/No Ads Ad Cancellation Simulation Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Run in idle Edit Mode.");
            checks = 0;
            SessionState.SetBool("NoAdsAdCancellationSimulationTests.Passed", false);
            string[] keys = { "cityblocks_iap_recovery_v1", "cityblocks_wallet_cache", "cityblocks_no_ads_cloud_v1_development",
                "cityblocks_no_ads_cloud_v1_production", "cityblocks_step35_starter_probe_v1" };
            var exists = keys.Select(PlayerPrefs.HasKey).ToArray();
            var values = keys.Select(key => PlayerPrefs.GetString(key, "")).ToArray();
            bool legacyExists = PlayerPrefs.HasKey("cityblocks_no_ads_owned");
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            var adsType = typeof(Gameplay.UnityAdsProvider);
            var adsInstance = adsType.GetField("instance", Flags);
            object oldAds = adsInstance.GetValue(null);
            var iapType = typeof(Gameplay.UnityIapProvider);
            var iapInstance = iapType.GetField("instance", Flags);
            object oldIap = iapInstance.GetValue(null);
            var walletFields = typeof(CloudServices.PlayerWallet).GetFields(BindingFlags.NonPublic | BindingFlags.Static);
            var walletState = walletFields.Select(field => field.GetValue(null)).ToArray();
            var diagnosticsType = iapType.Assembly.GetType("CloudServices.NoAdsDiagnostics");
            var diagnosticFields = diagnosticsType.GetFields(BindingFlags.NonPublic | BindingFlags.Static);
            var diagnosticState = diagnosticFields.Select(field => field.GetValue(null)).ToArray();
            string owner = CloudServices.AccountService.PlayerId;
            long session = CloudServices.AccountService.SessionRevision;
            string environment = CloudServices.CloudBootstrap.EnvironmentName;
            var simulationType = adsType.Assembly.GetType("Gameplay.NoAdsAdCancellationSimulation");
            var method = simulationType.GetMethod("Run", Flags);
            string report = (string)method.Invoke(null, null);
            Check(report.StartsWith("SIMULATION — NOT LIVE AD-NETWORK VERIFICATION"), "Live-network disclaimer missing.");
            Check(report.Contains("RESULT: 4/4 PASSED") && !report.Contains("FAIL:"), "Ad cancellation simulation failed.");
            Check(report.Split(new[] { "PASS:" }, StringSplitOptions.None).Length == 5, "Ad scenario count differs.");
            Check(report == (string)method.Invoke(null, null), "Detached simulation leaks state between invocations.");
            string source = File.ReadAllText("Assets/Scripts/Gameplay/NoAdsAdCancellationSimulation.cs");
            foreach (string forbidden in new[] { "PlayerPrefs", "PlayerWallet", "PowerUpStore", "AccountService", "ConnectivityService", "NoAdsDiagnostics",
                "Advertisement", "AddComponent", "new GameObject", "Instance", "Resources.Load", "Debug.Log" })
                Check(!source.Contains(forbidden), "Simulation accesses live/persistent state: " + forbidden);
            Check(source.Contains("AcceptInterstitialLoad") && source.Contains("CancelOwnedInterstitial"), "Production state helpers not exercised.");
            var accept = adsType.GetMethod("AcceptInterstitialLoad", Flags);
            for (int mask = 0; mask < 4; mask++)
            {
                foreach (bool matches in new[] { false, true })
                {
                    bool loading = (mask & 1) != 0, loaded = (mask & 2) != 0;
                    object[] arguments = { matches ? "test" : "other", "test", loading, loaded };
                    Check((bool)accept.Invoke(null, arguments) == matches && (bool)arguments[2] == (matches ? false : loading) &&
                        (bool)arguments[3] == (matches ? true : loaded), "Matching callback state transition diverged.");
                }
            }

            var originalScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool dirty = originalScene.isDirty;
            var scratch = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(scratch);
            try
            {
                var host = new GameObject("Ad cancellation simulation UI fixture"); host.SetActive(false);
                var ui = host.AddComponent<CloudServices.Debugging.NoAdsNativePreflight>();
                var uiType = ui.GetType();
                uiType.GetMethod("BuildUi", Flags).Invoke(ui, null);
                host.SetActive(true);
                var buttons = host.GetComponentsInChildren<UnityEngine.UI.Button>(true);
                Check(buttons.Length == 12, "Unexpected simulation/native control count.");
                var adButton = buttons.Single(button => button.name == "SimulateAdCancellation");
                var recoveryButton = buttons.Single(button => button.name == "SimulateNoAdsRecovery");
                var dialog = (GameObject)uiType.GetField("_dialog", Flags).GetValue(ui);
                dialog.SetActive(true);
                Canvas.ForceUpdateCanvases();
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)host.GetComponentInChildren<Canvas>(true).transform);
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)dialog.transform);
                var row = (GameObject)uiType.GetField("_simulationRow", Flags).GetValue(ui);
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)row.transform);
                Check(((RectTransform)row.transform).rect.height >= 42 && ((RectTransform)row.transform).rect.height <= 53,
                    "Simulation choices unexpectedly add vertical height: row=" + ((RectTransform)row.transform).rect.height +
                    "; dialog=" + ((RectTransform)dialog.transform).rect.height + "; active=" + row.activeInHierarchy);
                var adCorners = new Vector3[4]; var recoveryCorners = new Vector3[4];
                ((RectTransform)adButton.transform).GetWorldCorners(adCorners);
                ((RectTransform)recoveryButton.transform).GetWorldCorners(recoveryCorners);
                Check(recoveryCorners[2].x < adCorners[0].x, "Simulation choices overlap.");
                foreach (var button in new[] { adButton, recoveryButton })
                {
                    var rect = (RectTransform)button.transform;
                    var label = button.GetComponentInChildren<TMPro.TMP_Text>();
                    label.ForceMeshUpdate(true, true);
                    Check(rect.rect.width >= 100 && rect.rect.height >= 42, "Simulation touch region too small.");
                    Check(label.GetPreferredValues(label.text, label.rectTransform.rect.width, Mathf.Infinity).y <= label.rectTransform.rect.height,
                        "Simulation choice label clipped.");
                }
                Check(adButton.GetComponentInChildren<TMPro.TMP_Text>().text == "RUN SIMULATED AD CANCELLATION", "Ad simulation label ambiguous.");
                uiType.GetMethod("RunAdCancellationSimulation", Flags).Invoke(ui, null);
                Check(!(bool)uiType.GetField("_simulationSelected", Flags).GetValue(ui), "Editor bypassed device simulation guard.");
                uiType.GetField("_simulationSelected", Flags).SetValue(ui, true);
                uiType.GetField("_adSimulationSelected", Flags).SetValue(ui, true);
                uiType.GetField("_simulationStatus", Flags).SetValue(ui, report);
                uiType.GetMethod("Update", Flags).Invoke(ui, null);
                foreach (var button in buttons)
                {
                    if (button.name == "SimulateAdCancellation") Check(button.gameObject.activeSelf && !button.interactable, "Selected simulation can repeat.");
                    else if (button.name != "Close" && button.name != "OpenPreflight") Check(!button.gameObject.activeSelf, "Other action visible in ad simulation: " + button.name);
                    if (button.name != "Close" && button.name != "OpenPreflight") button.onClick.Invoke();
                }
                foreach (string field in new[] { "_restoreAcknowledged", "_reconciliationAcknowledged", "_sandboxAcknowledged", "_connecting" })
                    Check(!(bool)uiType.GetField(field, Flags).GetValue(ui), "Ad simulation changed native action state: " + field);
                Check((bool)uiType.GetField("_adSimulationSelected", Flags).GetValue(ui), "Recovery click converted selected simulation mode.");
                uiType.GetMethod("Update", Flags).Invoke(ui, null);
                var status = (TMPro.TMP_Text)uiType.GetField("_status", Flags).GetValue(ui);
                Check(status.text == report && !status.richText, "Passive polling overwrote simulation results.");
                buttons.Single(button => button.name == "OpenPreflight").onClick.Invoke();
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)dialog.transform);
                Check(status.GetPreferredValues(report, status.rectTransform.rect.width, Mathf.Infinity).y <= status.rectTransform.rect.height,
                    "Ad simulation result text clipped.");
                var close = buttons.Single(button => button.name == "Close");
                ((RectTransform)adButton.transform).GetWorldCorners(adCorners);
                var closeCorners = new Vector3[4]; ((RectTransform)close.transform).GetWorldCorners(closeCorners);
                Check(adCorners[0].y > closeCorners[1].y, "Ad simulation/close controls overlap.");
                close.onClick.Invoke(); Check(!dialog.activeSelf, "Close failed in ad simulation.");
                buttons.Single(button => button.name == "OpenPreflight").onClick.Invoke();
                Check(dialog.activeSelf && status.text == report, "Reopen lost ad simulation results.");
            }
            finally
            {
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(originalScene);
                EditorSceneManager.CloseScene(scratch, true);
            }
            for (int i = 0; i < keys.Length; i++) Check(PlayerPrefs.HasKey(keys[i]) == exists[i] && PlayerPrefs.GetString(keys[i], "") == values[i], "Protected state changed: " + keys[i]);
            Check(PlayerPrefs.HasKey("cityblocks_no_ads_owned") == legacyExists && PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy, "Legacy entitlement changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) && progress.SequenceEqual(File.ReadAllBytes(progressPath)), "Progress changed.");
            Check(ReferenceEquals(oldAds, adsInstance.GetValue(null)) && ReferenceEquals(oldIap, iapInstance.GetValue(null)), "Real provider instance changed.");
            for (int i = 0; i < walletFields.Length; i++) Check(Equals(walletState[i], walletFields[i].GetValue(null)), "Real wallet state changed.");
            for (int i = 0; i < diagnosticFields.Length; i++) Check(Equals(diagnosticState[i], diagnosticFields[i].GetValue(null)), "Real diagnostics changed.");
            Check(owner == CloudServices.AccountService.PlayerId && session == CloudServices.AccountService.SessionRevision &&
                environment == CloudServices.CloudBootstrap.EnvironmentName, "Actual account scope changed.");
            Check(originalScene.isDirty == dirty && !EditorApplication.isPlaying, "User scene/editor state changed.");
            SessionState.SetBool("NoAdsAdCancellationSimulationTests.Passed", true);
            Debug.Log("[No Ads Ad Cancellation Simulation] " + checks + " isolated checks PASSED; 4/4 detached scenarios. No live ad-network timing, SDK call or persistent write; device extension unverified.");
        }
    }
}
