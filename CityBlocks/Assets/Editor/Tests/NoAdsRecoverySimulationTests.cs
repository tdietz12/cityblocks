using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class NoAdsRecoverySimulationTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }

        [MenuItem("Tools/City Blocks/Tests/No Ads Recovery Simulation Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Run in idle Edit Mode.");
            checks = 0;
            SessionState.SetBool("NoAdsRecoverySimulationTests.Passed", false);
            string[] keys = { "cityblocks_iap_recovery_v1", "cityblocks_wallet_cache", "cityblocks_no_ads_cloud_v1_development",
                "cityblocks_no_ads_cloud_v1_production", "cityblocks_step35_starter_probe_v1" };
            var exists = keys.Select(PlayerPrefs.HasKey).ToArray();
            var values = keys.Select(key => PlayerPrefs.GetString(key, "")).ToArray();
            bool legacyExists = PlayerPrefs.HasKey("cityblocks_no_ads_owned");
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            var providerType = typeof(Gameplay.UnityIapProvider);
            var instanceField = providerType.GetField("instance", Flags);
            object instance = instanceField.GetValue(null);
            var recoveryType = providerType.Assembly.GetType("CloudServices.ApplePurchaseRecovery");
            var journalField = recoveryType.GetField("journal", Flags);
            object journal = journalField.GetValue(null);
            string owner = CloudServices.AccountService.PlayerId;
            long session = CloudServices.AccountService.SessionRevision;
            string environment = CloudServices.CloudBootstrap.EnvironmentName;
            var method = providerType.GetMethod("RunNoAdsRecoverySimulationAsync", Flags);
            var task = (Task<string>)method.Invoke(null, null);
            Check(task.IsCompleted, "Detached fixture unexpectedly awaits external work.");
            string report = task.GetAwaiter().GetResult();
            Check(report.StartsWith("SIMULATION — NOT REINSTALL VERIFICATION"), "Simulation disclaimer absent.");
            Check(report.Contains("RESULT: 15/15 PASSED") && !report.Contains("FAIL:"), "Recovery simulation failed.");
            Check(report.Split(new[] { "PASS:" }, StringSplitOptions.None).Length == 16, "Scenario result count differs.");
            Check(report.Contains("PASS: Pending once; duplicates blocked") && report.Contains("PASS: Pending proof missing") &&
                report.Contains("PASS: Pending cloud read failed") && report.Contains("PASS: Pending cloud ownership missing") &&
                report.Contains("PASS: Pending session changed") && report.Contains("PASS: Already-confirmed original blocked"),
                "Required saved-proof pending cases absent.");
            var repeat = (Task<string>)method.Invoke(null, null);
            Check(repeat.IsCompleted && repeat.GetAwaiter().GetResult() == report, "Fixtures leak state between isolated invocations.");
            string source = File.ReadAllText("Assets/Scripts/Gameplay/UnityIapProvider.NoAdsRecoverySimulation.cs");
            foreach (string forbidden in new[] { "PlayerPrefs", "PlayerWallet", "AccountService", "ConnectivityService",
                "ApplePurchaseRecovery.Load(", "ApplePurchaseRecovery.Save(", "ApplePurchaseRecovery.AccountToken(",
                "ApplePurchaseRecovery.Bind(", "ApplePurchaseRecovery.ValidatedNoAdsRestoreProof(", "ApplePurchaseRecovery.HasRetainedNoAdsHistory(",
                "RestoreTransactions(", "ConfirmPurchase(", "PurchaseProduct(", "Instance", "Task.Delay", "Debug.Log", "Resources.Load" })
                Check(!source.Contains(forbidden), "Simulation accesses external/persistent/native state: " + forbidden);
            Check(source.Contains("VerifyValidatedRestoreAsync") && source.Contains("CloudOwnedRecoveryEligible") &&
                source.Contains("ValidatedNoAdsProofMatches") && source.Contains("TryBeginRestoreConfirmation"),
                "Simulation no longer uses production decision predicates.");
            var latch = providerType.GetMethod("TryBeginRestoreConfirmation", Flags);
            for (int mask = 0; mask < 16; mask++)
            {
                bool cloudOnly = (mask & 1) != 0, hasProof = (mask & 2) != 0,
                    hasPending = (mask & 4) != 0, started = (mask & 8) != 0;
                object[] arguments = { cloudOnly, hasProof, hasPending, started };
                bool accepted = (bool)latch.Invoke(null, arguments);
                bool expected = !cloudOnly && hasProof && hasPending && !started;
                Check(accepted == expected && (bool)arguments[3] == (started || expected), "Confirmation latch diverged: " + mask);
                Check(!(bool)latch.Invoke(null, arguments) && (bool)arguments[3] == (started || expected),
                    "Duplicate callback bypassed confirmation latch: " + mask);
            }

            var originalScene= UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool dirty = originalScene.isDirty;
            var scratch = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(scratch);
            try
            {
                var host = new GameObject("Recovery simulation UI fixture"); host.SetActive(false);
                var ui = host.AddComponent<CloudServices.Debugging.NoAdsNativePreflight>();
                var uiType = ui.GetType();
                uiType.GetMethod("BuildUi", Flags).Invoke(ui, null);
                host.SetActive(true);
                var buttons = host.GetComponentsInChildren<UnityEngine.UI.Button>(true);
                var simulate = buttons.Single(button => button.name == "SimulateNoAdsRecovery");
                Check(buttons.Length == 12 && simulate.GetComponentInChildren<TMPro.TMP_Text>().text == "RUN SIMULATED NO ADS RECOVERY",
                    "Approved simulation button absent/ambiguous.");
                uiType.GetMethod("RunRecoverySimulation", Flags).Invoke(ui, null);
                Check(!(bool)uiType.GetField("_simulationSelected", Flags).GetValue(ui), "Editor bypassed device simulation gate.");
                uiType.GetField("_simulationSelected", Flags).SetValue(ui, true);
                uiType.GetField("_simulationStatus", Flags).SetValue(ui, report);
                uiType.GetMethod("Update", Flags).Invoke(ui, null);
                foreach (var button in buttons)
                {
                    if (button.name == "SimulateNoAdsRecovery") Check(button.gameObject.activeSelf && !button.interactable, "Simulation can repeat through UI.");
                    else if (button.name != "Close" && button.name != "OpenPreflight")
                    {
                        Check(!button.gameObject.activeSelf, "Native action visible during simulation: " + button.name);
                        button.onClick.Invoke(); // Queued/direct UI clicks must be blocked too.
                    }
                }
                foreach (string field in new[] { "_restoreAcknowledged", "_reconciliationAcknowledged", "_sandboxAcknowledged", "_connecting" })
                    Check(!(bool)uiType.GetField(field, Flags).GetValue(ui), "Simulation click entered native action: " + field);
                uiType.GetMethod("Update", Flags).Invoke(ui, null);
                var status = (TMPro.TMP_Text)uiType.GetField("_status", Flags).GetValue(ui);
                Check(status.text == report && !status.richText, "Passive provider polling overwrote simulation results.");
                var dialog = (GameObject)uiType.GetField("_dialog", Flags).GetValue(ui);
                buttons.Single(button => button.name == "OpenPreflight").onClick.Invoke();
                Check(dialog.activeSelf, "Simulation results cannot reopen.");
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)host.GetComponentInChildren<Canvas>(true).transform);
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)dialog.transform);
                status.ForceMeshUpdate(true, true);
                Check(status.GetPreferredValues(report, status.rectTransform.rect.width, Mathf.Infinity).y <= status.rectTransform.rect.height,
                    "Expanded simulation results overflow the available status region.");
                var close = buttons.Single(button => button.name == "Close");
                var simRect = (RectTransform)simulate.transform;
                var closeRect = (RectTransform)close.transform;
                Check(simRect.rect.width > 0 && simRect.rect.height >= 42 && closeRect.rect.height >= 42, "Simulation touch bounds invalid.");
                var simCorners = new Vector3[4]; var closeCorners = new Vector3[4];
                simRect.GetWorldCorners(simCorners); closeRect.GetWorldCorners(closeCorners);
                Check(simCorners[0].y > closeCorners[1].y, "Simulation and close controls overlap.");
                Check(simulate.GetComponent<UnityEngine.UI.Image>().raycastTarget && host.GetComponentInChildren<Canvas>(true).GetComponent<UnityEngine.UI.GraphicRaycaster>() != null,
                    "Simulation button is not raycast-ready.");
                close.onClick.Invoke();
                Check(!dialog.activeSelf && (bool)uiType.GetField("_simulationSelected", Flags).GetValue(ui), "Closing resets simulation selection/results.");
            }
            finally
            {
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(originalScene);
                EditorSceneManager.CloseScene(scratch, true);
            }
            for (int i = 0; i < keys.Length; i++)
                Check(PlayerPrefs.HasKey(keys[i]) == exists[i] && PlayerPrefs.GetString(keys[i], "") == values[i], "Protected state changed: " + keys[i]);
            Check(PlayerPrefs.HasKey("cityblocks_no_ads_owned") == legacyExists && PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy,
                "Legacy entitlement changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) && progress.SequenceEqual(File.ReadAllBytes(progressPath)), "Progress changed.");
            Check(ReferenceEquals(instance, instanceField.GetValue(null)) && ReferenceEquals(journal, journalField.GetValue(null)), "Real provider/journal replaced.");
            Check(owner == CloudServices.AccountService.PlayerId && session == CloudServices.AccountService.SessionRevision &&
                environment == CloudServices.CloudBootstrap.EnvironmentName, "Real account scope changed.");
            Check(originalScene.isDirty == dirty && !EditorApplication.isPlaying, "User scene/editor state changed.");
            SessionState.SetBool("NoAdsRecoverySimulationTests.Passed", true);
            Debug.Log("[No Ads Recovery Simulation] " + checks + " isolated checks PASSED; 15/15 detached scenarios including pending confirmation. No native restore, purchase, network call or persistent write. Device IL2CPP extension remains unverified.");
        }
    }
}
