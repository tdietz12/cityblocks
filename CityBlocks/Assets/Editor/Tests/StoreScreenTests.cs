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
    }
}
