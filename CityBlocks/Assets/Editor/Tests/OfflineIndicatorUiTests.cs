using System;
using System.Reflection;
using CloudServices;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class OfflineIndicatorUiTests
    {
        private static int checks;

        private static void Check(bool value, string message)
        {
            if (!value) throw new Exception(message);
            checks++;
        }

        [MenuItem("Tools/City Blocks/Tests/Offline Indicator UI Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Run in idle Edit Mode.");
            SessionState.SetBool("OfflineIndicatorUiTests.Passed", false);
            checks = 0;
            const BindingFlags instanceFlags = BindingFlags.Instance | BindingFlags.NonPublic;
            const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.NonPublic;
            var type = typeof(global::UI.OfflineIndicatorUI);
            var rawState = typeof(ConnectivityService).GetField("isOnline", staticFlags);
            var eventField = typeof(ConnectivityService).GetField("OnlineChanged", staticFlags);
            var update = type.GetMethod("Update", instanceFlags);
            var callback = type.GetMethod("OnOnlineChanged", instanceFlags);
            var enable = type.GetMethod("OnEnable", instanceFlags);
            var disable = type.GetMethod("OnDisable", instanceFlags);
            Check(rawState != null && eventField != null && update != null && callback != null && enable != null && disable != null,
                "Missing regression reflection target.");
            bool savedRaw = (bool)rawState.GetValue(null);
            var savedListeners = eventField.GetValue(null);
            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool savedDirty = activeScene.isDirty;
            var preview = EditorSceneManager.NewPreviewScene();
            global::UI.OfflineIndicatorUI ui = null;
            bool subscribed = false;
            try
            {
                var root = new GameObject("OfflineIndicatorFixture");
                root.SetActive(false);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, preview);
                ui = root.AddComponent<global::UI.OfflineIndicatorUI>();
                var badge = new GameObject("Badge");
                badge.transform.SetParent(root.transform, false);
                type.GetField("badge", instanceFlags).SetValue(ui, badge);

                rawState.SetValue(null, false);
                badge.SetActive(false);
                enable.Invoke(ui, null);
                subscribed = true;
                Check(badge.activeSelf, "OnEnable failed to show offline badge.");
                Check(Equals(eventField.GetValue(null), Delegate.Combine((Delegate)savedListeners,
                    Delegate.CreateDelegate(typeof(Action<bool>), ui, callback))), "OnEnable subscription differs.");

                // Do not publish events: other observers must never see synthetic state.
                rawState.SetValue(null, true);
                bool expectedBadge = !ConnectivityService.IsOnline;
                badge.SetActive(!expectedBadge);
                update.Invoke(ui, null);
                Check(badge.activeSelf == expectedBadge, "Update did not repair state without an event.");
                Check((bool)rawState.GetValue(null), "UI changed connectivity decisions.");
                Check(!expectedBadge || Application.internetReachability == NetworkReachability.NotReachable,
                    "Combined connectivity did not respect reachability.");

                // A stale/mismatched event payload must not override the combined property.
                badge.SetActive(!expectedBadge);
                callback.Invoke(ui, new object[] { !ConnectivityService.IsOnline });
                Check(badge.activeSelf == expectedBadge, "Event payload overrode effective connectivity.");

                rawState.SetValue(null, false);
                badge.SetActive(false);
                callback.Invoke(ui, new object[] { true });
                Check(badge.activeSelf, "Raw online event hid badge while effective state was offline.");
                badge.SetActive(false);
                update.Invoke(ui, null);
                Check(badge.activeSelf, "Silent offline transition was not reconciled.");
                update.Invoke(ui, null);
                Check(badge.activeSelf, "Repeated offline update changed visibility.");
                Check(root.activeSelf == false && ui.enabled, "Badge updates changed the host or component.");

                disable.Invoke(ui, null);
                subscribed = false;
                Check(Equals(eventField.GetValue(null), savedListeners), "OnDisable failed to restore observers.");
                rawState.SetValue(null, true);
                badge.SetActive(ConnectivityService.IsOnline);
                enable.Invoke(ui, null);
                subscribed = true;
                Check(badge.activeSelf == !ConnectivityService.IsOnline, "Re-enable did not reconcile current state.");
                disable.Invoke(ui, null);
                subscribed = false;
                type.GetField("badge", instanceFlags).SetValue(ui, null);
                update.Invoke(ui, null);
                callback.Invoke(ui, new object[] { true });
                Check(true, "Null badge callbacks completed.");
            }
            finally
            {
                if (subscribed && ui != null) disable.Invoke(ui, null);
                rawState.SetValue(null, savedRaw);
                EditorSceneManager.ClosePreviewScene(preview);
            }
            Check((bool)rawState.GetValue(null) == savedRaw, "Connectivity state was not restored.");
            Check(Equals(eventField.GetValue(null), savedListeners), "Connectivity observers were not restored.");
            Check(activeScene.isDirty == savedDirty, "Regression tests changed the active scene dirty state.");
            SessionState.SetBool("OfflineIndicatorUiTests.Passed", true);
            Debug.Log("[OfflineIndicatorUiTests] PASSED " + checks + " isolated lifecycle/state checks. " +
                "EditMode invokes UI callbacks directly; device reachability transitions remain unverified. " +
                "No cloud, authentication, wallet, purchase, reward or persistent-data operations.");
        }
    }
}
