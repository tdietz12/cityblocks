using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class AnalyticsConsentTests
    {
        [MenuItem("Tools/City Blocks/Tests/Analytics Consent Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || Unity.Services.Core.UnityServices.State != Unity.Services.Core.ServicesInitializationState.Uninitialized)
                throw new InvalidOperationException("Run in idle Edit Mode with UGS uninitialized; this suite never sends real telemetry.");
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            const string key = "cityblocks_analytics_consent_v1";
            SessionState.SetBool("AnalyticsConsentTests.Passed", false);
            bool exists = PlayerPrefs.HasKey(key); int savedPreference = PlayerPrefs.GetInt(key);
            var type = typeof(CloudServices.AnalyticsSink);
            var queue = type.GetField("Pending", flags).GetValue(null);
            var savedQueue = ((IEnumerable)queue).Cast<object>().ToArray();
            object savedStarted = type.GetField("collectionStarted", flags).GetValue(null);
            string recovery = PlayerPrefs.GetString("cityblocks_iap_recovery_v1", "");
            int owned = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            int changes = 0; Action<bool> observer = enabled => changes++;
            CloudServices.AnalyticsSink.ConsentChanged += observer;
            var original = EditorSceneManager.GetActiveScene();
            var fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixture);
            int checks = 0;
            void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
            int Count() => (int)queue.GetType().GetProperty("Count").GetValue(queue);
            try
            {
                queue.GetType().GetMethod("Clear").Invoke(queue, null);
                type.GetField("collectionStarted", flags).SetValue(null, false);
                PlayerPrefs.DeleteKey(key);
                Check(CloudServices.AnalyticsSink.AnalyticsEnabled, "Analytics should default ON when no preference exists.");
                PlayerPrefs.SetInt(key, 0);
                Check(!CloudServices.AnalyticsSink.AnalyticsEnabled, "Saved opt-out was overridden by the ON default.");
                CloudServices.AnalyticsSink.Record("consent_fixture", null);
                CloudServices.AnalyticsSink.RecordStandard(new Unity.Services.Analytics.AdImpressionEvent());
                Check(Count() == 0, "Opted-out events buffered.");
                CloudServices.AnalyticsSink.SetAnalyticsEnabled(true);
                Check(CloudServices.AnalyticsSink.AnalyticsEnabled && PlayerPrefs.GetInt(key) == 1, "Opt-in not persisted.");
                CloudServices.AnalyticsSink.Record("consent_fixture", null);
                CloudServices.AnalyticsSink.RecordStandard(new Unity.Services.Analytics.AdImpressionEvent());
                Check(Count() == 2, "Pre-initialization opted-in events not queued.");
                CloudServices.AnalyticsSink.SetAnalyticsEnabled(false);
                Check(!CloudServices.AnalyticsSink.AnalyticsEnabled && Count() == 0 && PlayerPrefs.GetInt(key) == 0, "Revocation not persisted or buffer not cleared.");
                CloudServices.AnalyticsSink.Record("discard_me", null);
                CloudServices.AnalyticsSink.RecordStandard(new Unity.Services.Analytics.AdImpressionEvent());
                Check(Count() == 0, "Events collected during opt-out.");
                CloudServices.AnalyticsSink.SetAnalyticsEnabled(true);
                Check(Count() == 0, "Opt-out events replayed on re-enable.");
                Check(changes == 3, "Consent UI observers not notified.");
                string source = File.ReadAllText("Assets/Scripts/Services/AnalyticsSink.cs");
                Check(source.Contains("#if ENABLE_UNITY_CONSENT") && source.Contains("EndUserConsent.GetConsentState()") && source.Contains("EndUserConsent.SetConsentState(state)"), "Native consent branch missing.");
                Check(!source.Contains("state.AdsIntent ="), "Analytics toggle changes AdsIntent.");
                string bootstrap = File.ReadAllText("Assets/Scripts/Services/CloudBootstrap.cs");
                Check(bootstrap.IndexOf("AnalyticsSink.ApplyInitialConsent();", StringComparison.Ordinal) < bootstrap.IndexOf("await UnityServices.InitializeAsync(options)", StringComparison.Ordinal), "Consent applied after SDK startup.");

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/AccountSettingsPanel.prefab");
                var root = UnityEngine.Object.Instantiate(prefab); root.SetActive(false);
                var ui = root.GetComponent<global::UI.AccountSettingsPanel>(); ui.enabled = false;
                foreach (var animator in root.GetComponentsInChildren<global::UI.UIPanelAnimator>(true)) animator.enabled = false;
                var so = new SerializedObject(ui);
                var button = (UnityEngine.UI.Button)so.FindProperty("analyticsConsentButton").objectReferenceValue;
                Check(button != null && button.onClick.GetPersistentEventCount() == 0, "Privacy control unwired or duplicate action.");
                var label = button.GetComponentInChildren<TMPro.TMP_Text>(true);
                // Invoke the same listener as the player, but with services uninitialized: no SDK/network calls.
                type.GetField("collectionStarted", flags).SetValue(null, false);
                typeof(global::UI.AccountSettingsPanel).GetField("analyticsConsentLabel", flags).SetValue(ui, label);
                typeof(global::UI.AccountSettingsPanel).GetField("open", flags).SetValue(ui, true);
                typeof(global::UI.AccountSettingsPanel).GetMethod("OnAnalyticsConsentClicked", flags).Invoke(ui, null);
                typeof(global::UI.AccountSettingsPanel).GetMethod("RefreshAnalyticsConsent", flags).Invoke(ui, null);
                Check(!CloudServices.AnalyticsSink.AnalyticsEnabled && label.text == "Analytics: OFF", "Settings control did not turn off.");
                root.SetActive(true); root.transform.localScale = Vector3.one;
                var panel = (GameObject)so.FindProperty("panel").objectReferenceValue; panel.SetActive(true);
                var card = (RectTransform)so.FindProperty("card").objectReferenceValue;
                typeof(global::UI.AccountSettingsPanel).GetMethod("FitCard", flags).Invoke(ui, null);
                Canvas.ForceUpdateCanvases();
                var corners = new Vector3[4]; ((RectTransform)button.transform).GetWorldCorners(corners);
                Check(card.sizeDelta.y > 0 && card.sizeDelta.y < 700 && corners.All(c => card.rect.Contains(card.InverseTransformPoint(c))), "Privacy control outside Settings card.");
                Check(label.font == ((UnityEngine.UI.Button)so.FindProperty("refreshStatusButton").objectReferenceValue).GetComponentInChildren<TMPro.TMP_Text>().font, "Privacy font differs from Settings.");
                Check(PlayerPrefs.GetString("cityblocks_iap_recovery_v1", "") == recovery && PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == owned, "Consent changed purchase journal/ownership.");
            }
            finally
            {
                CloudServices.AnalyticsSink.ConsentChanged -= observer;
                if (exists) PlayerPrefs.SetInt(key, savedPreference); else PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
                queue.GetType().GetMethod("Clear").Invoke(queue, null);
                foreach (var item in savedQueue) queue.GetType().GetMethod("Enqueue").Invoke(queue, new[] { item });
                type.GetField("collectionStarted", flags).SetValue(null, savedStarted);
                EditorSceneManager.SetActiveScene(original); EditorSceneManager.CloseScene(fixture, true);
            }
            SessionState.SetBool("AnalyticsConsentTests.Passed", true);
            Debug.Log("[Analytics Consent] " + checks + " checks passed; no real telemetry or ad requests sent.");
        }
    }
}
