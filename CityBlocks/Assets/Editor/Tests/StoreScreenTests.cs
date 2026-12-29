using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class StoreScreenTests
    {
        private const BindingFlags InstanceFlags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        private const BindingFlags StaticFlags = BindingFlags.NonPublic | BindingFlags.Static;
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
        private static int Observers(Type type, string field, object target)
        {
            var listeners = type.GetField(field, StaticFlags).GetValue(null) as Delegate;
            return listeners == null ? 0 : listeners.GetInvocationList().Count(d => ReferenceEquals(d.Target, target));
        }

        [MenuItem("Tools/City Blocks/Tests/Store Screen Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run StoreScreen checks in Edit Mode.");
            SessionState.SetBool("StoreScreenTests.Passed", false); checks = 0;
            var original = UnityEngine.SceneManagement.SceneManager.GetActiveScene(); bool dirty = original.isDirty;
            var preview = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(preview);
            global::UI.StoreScreen screen = null;
            try
            {
                var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/StoreOffersWindow.prefab");
                Check(source.GetComponent<global::UI.StoreScreen>() != null, "Prefab not migrated.");
                var host = (GameObject)PrefabUtility.InstantiatePrefab(source, preview);
                screen = host.GetComponent<global::UI.StoreScreen>();
                var properties = new SerializedObject(screen);
                foreach (string name in new[] { "offers", "offerButtons", "offerTitles", "offerPrices", "offerCards" })
                    Check(properties.FindProperty(name).arraySize == 10, "Catalog binding count changed: " + name);
                foreach (string name in new[] { "dailySpecialWindow", "closeStoreButton", "dailySpecialTitle", "dailySpecialDescription" })
                    Check(properties.FindProperty(name).objectReferenceValue != null, "Missing preserved reference: " + name);
                Check(host.GetComponentsInChildren<global::UI.StoreOfferCard>(true).Length == 6, "Card count changed.");
                var panel = (GameObject)properties.FindProperty("dailySpecialWindow").objectReferenceValue;
                Check(!panel.activeSelf, "Store should start hidden.");
                Check(Observers(typeof(Gameplay.UnityIapProvider), "StorePricesChanged", screen) == 0, "Fixture already subscribed unexpectedly.");
                typeof(global::UI.StoreScreen).GetMethod("OnEnable", InstanceFlags).Invoke(screen, null);
                Check(Observers(typeof(Gameplay.UnityIapProvider), "StorePricesChanged", screen) == 1, "Price observer missing.");
                Check(Observers(typeof(CloudServices.PlayerWallet), "Changed", screen) == 1, "Wallet observer missing.");
                Check(Observers(typeof(Gameplay.LevelProgressStore), "Saved", screen) == 1, "Local entitlement observer missing.");
                typeof(global::UI.StoreScreen).GetMethod("OnDisable", InstanceFlags).Invoke(screen, null);
                Check(Observers(typeof(Gameplay.UnityIapProvider), "StorePricesChanged", screen) == 0 &&
                    Observers(typeof(CloudServices.PlayerWallet), "Changed", screen) == 0 &&
                    Observers(typeof(Gameplay.LevelProgressStore), "Saved", screen) == 0, "Observer cleanup failed.");
                panel.SetActive(true); screen.ToggleStore(); Check(!panel.activeSelf, "Toggle did not close the open store.");
                panel.SetActive(true); screen.CloseDailySpecial(); Check(!panel.activeSelf, "Serialized close alias failed.");
                panel.SetActive(true); screen.CloseNoAdsOffer(); Check(!panel.activeSelf, "No Ads close alias failed.");
                screen.CloseDailySpecial(); Check(!panel.activeSelf, "Repeated close reopened store.");
                CheckContinueNavigation(preview, screen, panel);
                // An empty catalog must not open, log analytics, request metadata or alter purchase state.
                typeof(global::UI.StoreScreen).GetField("offers", InstanceFlags).SetValue(screen, Array.Empty<Gameplay.StoreOfferDefinition>());
                screen.OpenDailySpecial(); screen.OpenNoAdsOffer(); screen.ToggleStore();
                Check(!panel.activeSelf, "Empty catalog opened store.");
                Check(typeof(global::UI.StoreScreen).GetMethod("OpenStore", InstanceFlags) != null, "Store-open implementation missing.");
                SessionState.SetBool("StoreScreenTests.Passed", true);
                Debug.Log("[StoreScreenTests] PASS: " + checks + " checks. Edit Mode lifecycle/close checks, not device open/animation verification.");
            }
            finally
            {
                if (screen != null) typeof(global::UI.StoreScreen).GetMethod("OnDisable", InstanceFlags).Invoke(screen, null);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(original); EditorSceneManager.CloseScene(preview, true);
                if (original.isDirty != dirty) throw new Exception("StoreScreen fixture changed original scene.");
            }
        }

        private static void CheckContinueNavigation(UnityEngine.SceneManagement.Scene scene, global::UI.StoreScreen screen, GameObject storePanel)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/LevelRulesUI.prefab");
            var host = (GameObject)PrefabUtility.InstantiatePrefab(source, scene);
            var rules = host.GetComponentInChildren<global::UI.LevelRulesUI>(true);
            var loss = (GameObject)new SerializedObject(rules).FindProperty("lossPanel").objectReferenceValue;
            var session = host.AddComponent<Gameplay.LevelSession>();
            var awaitingFailure = typeof(Gameplay.LevelSession).GetField("awaitingFailureDecision", InstanceFlags);
            awaitingFailure.SetValue(session, true);
            var rulesType = typeof(global::UI.LevelRulesUI);
            rulesType.GetField("session", InstanceFlags).SetValue(rules, session);
            rulesType.GetField("continueStore", InstanceFlags).SetValue(rules, screen);
            var open = rulesType.GetMethod("OpenContinueStore", InstanceFlags);
            var update = typeof(global::UI.StoreScreen).GetMethod("Update", InstanceFlags);

            loss.SetActive(true);
            open.Invoke(rules, null);
            Check(screen.IsShowing && !loss.activeInHierarchy, "The loss overlay still blocks the Store.");
            update.Invoke(screen, null);
            Check(!loss.activeInHierarchy, "The loss overlay returned while the Store was still open.");
            screen.CloseDailySpecial();
            update.Invoke(screen, null);
            Check(!storePanel.activeSelf && loss.activeInHierarchy && session.AwaitingFailureDecision && session.ContinuesUsed == 0,
                "Closing the Store did not return to the same failed attempt without spending a continue.");

            open.Invoke(rules, null);
            Check(screen.IsShowing && !loss.activeInHierarchy, "The Store did not reopen from Continue.");
            awaitingFailure.SetValue(session, false);
            screen.CloseDailySpecial();
            update.Invoke(screen, null);
            Check(!loss.activeInHierarchy, "Closing the Store restored an obsolete failure prompt.");
        }
    }
}
