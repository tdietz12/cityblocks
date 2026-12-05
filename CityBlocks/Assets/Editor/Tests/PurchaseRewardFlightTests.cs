using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class PurchaseRewardFlightTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, Flags).SetValue(target, value);
        private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, Flags).GetValue(target);
        private static void Call(object target, string method, params object[] args) => target.GetType().GetMethod(method, Flags).Invoke(target, args);
        private static Gameplay.PurchaseFeedback Feedback(Gameplay.PurchaseFeedbackState state, string rewards = "2,500 coins\n3 each: Delete, Look Ahead, Level Up, Extra Turns") =>
            (Gameplay.PurchaseFeedback)Activator.CreateInstance(typeof(Gameplay.PurchaseFeedback), Flags, null,
                new object[] { 1L, 1L, state, "cityblocks.bundle.small", rewards }, null);

        [MenuItem("Tools/City Blocks/Tests/Purchase Reward Flight Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Use idle Edit Mode.");
            SessionState.SetBool("PurchaseRewardFlightTests.Passed", false); checks = 0;
            string[] keys = { "cityblocks_iap_recovery_v1", "cityblocks_step35_starter_probe_v1", "cityblocks_wallet_cache",
                "cityblocks_no_ads_cloud_v1_development", "cityblocks_no_ads_cloud_v1_production", "cityblocks_no_ads_owned" };
            var exists = keys.ToDictionary(k => k, PlayerPrefs.HasKey); var saved = keys.ToDictionary(k => k, k => PlayerPrefs.GetString(k, ""));
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            bool walletKnown = CloudServices.PlayerWallet.HasValue; long walletCoins = walletKnown ? CloudServices.PlayerWallet.Coins : 0;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene(); bool dirty = scene.isDirty;

            // Scene wiring (read-only).
            var sceneFlight = scene.GetRootGameObjects().Select(r => r.GetComponentInChildren<global::UI.PurchaseRewardFlight>(true)).FirstOrDefault(f => f != null);
            Check(sceneFlight != null, "MainMenu modal lacks reward flight.");
            var sceneTarget = Get<RectTransform>(sceneFlight, "target");
            Check(sceneTarget != null && sceneTarget.name == "CoinIcon" && sceneTarget.parent.GetComponent<global::UI.CoinChipUI>() != null, "Flight not targeting coin chip icon.");

            var fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixture);
            try
            {
                // Fixture chip canvas mirroring StartPanel (overlay, same scaler).
                var chipCanvas = new GameObject("FixtureChipCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
                chipCanvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var chip = new GameObject("CoinIcon", typeof(RectTransform)); chip.transform.SetParent(chipCanvas.transform, false);
                var chipRect = (RectTransform)chip.transform; chipRect.anchorMin = chipRect.anchorMax = new Vector2(0.8f, 0.9f); chipRect.sizeDelta = new Vector2(14, 14);

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/PurchaseResultModal.prefab");
                var ui = UnityEngine.Object.Instantiate(prefab); ui.SetActive(false);
                var modal = ui.GetComponent<global::UI.PurchaseResultModal>();
                var flight = Get<global::UI.PurchaseRewardFlight>(modal, "rewardFlight");
                Check(flight != null && flight.transform.parent.name == "ResultPanel" && flight.transform.GetSiblingIndex() == flight.transform.parent.childCount - 1, "Flight layer not topmost in result panel.");
                Check(flight.GetComponent<UnityEngine.UI.Graphic>() == null, "Flight layer can block input.");
                Check(Get<Sprite>(flight, "coinSprite") != null && AssetDatabase.GetAssetPath(Get<Sprite>(flight, "coinSprite")) == "Assets/UI/FigmaImport/Vector.png", "Coin sprite differs from chip icon.");
                Set(flight, "target", chipRect);
                var panel = Get<GameObject>(modal, "panel"); panel.GetComponent<global::UI.UIPanelAnimator>().enabled = false;
                Call(modal, "Awake"); modal.enabled = false; ui.SetActive(true);
                Canvas.ForceUpdateCanvases();

                foreach (Gameplay.PurchaseFeedbackState state in Enum.GetValues(typeof(Gameplay.PurchaseFeedbackState)))
                {
                    Call(modal, "RenderFeedback", Feedback(state));
                    Canvas.ForceUpdateCanvases();
                    UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)panel.transform);
                    bool success = state == Gameplay.PurchaseFeedbackState.Success;
                    if (!success) { Check(!flight.IsPlaying && flight.ActiveCoinCount == 0, "Flight played for " + state); Call(modal, "Close"); continue; }
                    // Re-render after layout so source/target positions are valid.
                    Call(modal, "RenderFeedback", Feedback(state));
                    Check(flight.IsPlaying, "Success did not start flight.");
                    flight.Advance(Get<float>(flight, "startDelay") + Get<float>(flight, "flightDuration") * 0.5f);
                    Check(flight.ActiveCoinCount > 0, "No coins visible mid-flight.");
                    var coins = flight.GetComponentsInChildren<UnityEngine.UI.Image>(true);
                    Check(coins.Length == Get<int>(flight, "coinCount") && coins.All(c => !c.raycastTarget && c.sprite != null), "Coin pool invalid or blocks input.");
                    flight.Advance(flight.TotalDuration);
                    Check(!flight.IsPlaying && flight.ActiveCoinCount == 0, "Flight did not clean up at end.");
                    // Destination check: last coin path ends at chip.
                    var destination = Get<Vector2>(flight, "destination");
                    Vector2 expected; RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)flight.transform,
                        RectTransformUtility.WorldToScreenPoint(null, chipRect.TransformPoint(chipRect.rect.center)), null, out expected);
                    Check((destination - expected).sqrMagnitude < 1f, "Flight destination is not the coin chip.");
                }

                // Success without confirmed rewards never flies.
                Call(modal, "RenderFeedback", Feedback(Gameplay.PurchaseFeedbackState.Success, null));
                Check(!flight.IsPlaying, "Flight without confirmed reward summary.");

                // Cleanup paths.
                Call(modal, "RenderFeedback", Feedback(Gameplay.PurchaseFeedbackState.Success));
                flight.Advance(Get<float>(flight, "startDelay") + 0.1f);
                Call(modal, "Close"); Check(!flight.IsPlaying && flight.ActiveCoinCount == 0, "Close left coins flying.");
                Call(modal, "RenderFeedback", Feedback(Gameplay.PurchaseFeedbackState.Success));
                Call(modal, "OnAccountChanged", "other"); Check(!flight.IsPlaying && flight.ActiveCoinCount == 0, "Account change left coins flying.");
                Call(modal, "RenderFeedback", Feedback(Gameplay.PurchaseFeedbackState.Success));
                chip.SetActive(false); flight.Advance(0.01f); Check(!flight.IsPlaying && flight.ActiveCoinCount == 0, "Hidden chip did not stop flight.");
                Call(modal, "RenderFeedback", Feedback(Gameplay.PurchaseFeedbackState.Success)); Check(!flight.IsPlaying, "Flew to hidden chip.");
                chip.SetActive(true); chipRect.anchorMin = chipRect.anchorMax = new Vector2(3f, 3f); Canvas.ForceUpdateCanvases();
                Call(modal, "RenderFeedback", Feedback(Gameplay.PurchaseFeedbackState.Success)); Check(!flight.IsPlaying, "Flew to off-screen chip.");
                Set(flight, "target", null);
                Call(modal, "RenderFeedback", Feedback(Gameplay.PurchaseFeedbackState.Success)); Check(!flight.IsPlaying, "Flew with missing target.");
                Check(Get<GameObject>(modal, "panel").activeSelf, "Missing target broke modal presentation.");

                // No replay on re-enable: completed success snapshot is suppressed in OnEnable.
                string modalSource = File.ReadAllText("Assets/Scripts/UI/PurchaseResultModal.cs");
                int enable = modalSource.IndexOf("private void OnEnable", StringComparison.Ordinal);
                int suppress = modalSource.IndexOf("PurchaseFeedbackState.Success ||", enable, StringComparison.Ordinal);
                int play = modalSource.IndexOf("rewardFlight.Play", StringComparison.Ordinal);
                Check(suppress > enable && play > suppress && modalSource.IndexOf("rewardFlight.Play", play + 1, StringComparison.Ordinal) < 0, "Flight may replay or play from multiple paths.");
                string flightSource = File.ReadAllText("Assets/Scripts/UI/PurchaseRewardFlight.cs");
                Check(!flightSource.Contains("PlayerWallet") && !flightSource.Contains("PlayerPrefs") && !flightSource.Contains("UnityIapProvider") &&
                    !flightSource.Contains("Find(") && !flightSource.Contains("FindObject"), "Flight touches wallet/purchase state or uses runtime search.");
                Check(flightSource.Contains("Time.unscaledDeltaTime"), "Flight not on unscaled time.");
                if (File.Exists("Library/RewardFlightStoreBefore.bytes"))
                    Check(File.ReadAllBytes("Assets/Prefabs/UI/StoreOffersWindow.prefab").SequenceEqual(File.ReadAllBytes("Library/RewardFlightStoreBefore.bytes")), "Store prefab changed.");
            }
            finally
            {
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
                EditorSceneManager.CloseScene(fixture, true);
            }
            foreach (var key in keys) Check(PlayerPrefs.HasKey(key) == exists[key] && PlayerPrefs.GetString(key, "") == saved[key], "Journal/cache modified: " + key);
            Check(PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy, "Legacy ownership modified.");
            Check(CloudServices.PlayerWallet.HasValue == walletKnown && (!walletKnown || CloudServices.PlayerWallet.Coins == walletCoins), "Wallet changed.");
            Check(progress == null ? !File.Exists(progressPath) : progress.SequenceEqual(File.ReadAllBytes(progressPath)), "Progress modified.");
            Check(scene.isDirty == dirty && !EditorApplication.isPlaying, "MainMenu/editor state changed.");
            SessionState.SetBool("PurchaseRewardFlightTests.Passed", true); SessionState.SetInt("PurchaseRewardFlightTests.Checks", checks);
            Debug.Log("[Purchase Reward Flight] " + checks + " detached checks PASSED. No purchase, wallet change or Play Mode. Phone rendering unverified.");
        }
    }
}
