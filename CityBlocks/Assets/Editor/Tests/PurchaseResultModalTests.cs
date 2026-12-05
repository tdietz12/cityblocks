using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class PurchaseResultModalTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static readonly Type Provider = typeof(Gameplay.UnityIapProvider);
        private static readonly Type Recovery = Provider.Assembly.GetType("CloudServices.ApplePurchaseRecovery");
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
        private static object Call(object target, string method, params object[] args) => target.GetType().GetMethod(method, Flags).Invoke(target, args);
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, Flags).SetValue(target, value);
        private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, Flags).GetValue(target);
        private static Gameplay.PurchaseFeedback Feedback(Gameplay.PurchaseFeedbackState state, string product = "cityblocks.bundle.small", string rewards = "2,500 coins\n3 each: Delete, Look Ahead, Level Up, Extra Turns", long sequence = 1) =>
            (Gameplay.PurchaseFeedback)Activator.CreateInstance(typeof(Gameplay.PurchaseFeedback), Flags, null, new object[] { 1L, sequence, state, product, rewards }, null);
        private static object Entry(string product, string economy, int coins, int uses)
        {
            var entry = Activator.CreateInstance(Recovery.GetNestedType("Entry", Flags), true);
            Set(entry, "product", product); Set(entry, "economyId", economy); Set(entry, "validated", true); Set(entry, "confirmed", true);
            var rewards = Get<IList>(entry, "rewards"); var type = Recovery.GetNestedType("Reward", Flags);
            foreach (var id in new[] { "COINS", "PU_DELETE", "PU_LOOKAHEAD", "PU_LEVELUP", "PU_EXTRATURNS" })
            {
                var reward = Activator.CreateInstance(type, true); Set(reward, "id", id); Set(reward, "amount", id == "COINS" ? coins : uses); rewards.Add(reward);
            }
            return entry;
        }
        private static string ConfirmedRewards(object entry) => (string)Provider.GetMethod("ConfirmedFeedbackRewards", Flags).Invoke(null, new object[] { entry });

        [MenuItem("Tools/City Blocks/Tests/Purchase Result Modal Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Use idle Edit Mode.");
            SessionState.SetBool("PurchaseResultModalTests.Passed", false); checks = 0;
            string[] keys = { "cityblocks_iap_recovery_v1", "cityblocks_step35_starter_probe_v1", "cityblocks_wallet_cache", "cityblocks_no_ads_cloud_v1_development", "cityblocks_no_ads_cloud_v1_production", "cityblocks_no_ads_owned" };
            var exists = keys.ToDictionary(k => k, k => PlayerPrefs.HasKey(k)); var saved = keys.ToDictionary(k => k, k => PlayerPrefs.GetString(k, ""));
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json"); byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene(); bool dirty = scene.isDirty;
            object instance = Provider.GetField("instance", Flags).GetValue(null);
            object observers = Provider.GetField("PurchaseFeedbackChanged", Flags).GetValue(null);
            var fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive); UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixture);
            try
            {
                var transition = typeof(Gameplay.PurchaseFeedback).GetMethod("MayTransition", Flags);
                foreach (Gameplay.PurchaseFeedbackState state in Enum.GetValues(typeof(Gameplay.PurchaseFeedbackState)))
                {
                    var feedback = Feedback(state);
                    Check(!string.IsNullOrEmpty(feedback.Title) && !string.IsNullOrEmpty(feedback.Message) && !string.IsNullOrEmpty(feedback.Footer), "State has missing presentation.");
                    Check(state == Gameplay.PurchaseFeedbackState.Success ? feedback.RewardSummary.Contains("2,500") : feedback.RewardSummary == "", "Unconfirmed rewards presented as credited.");
                    Check(!(bool)transition.Invoke(null, new object[] { feedback, state }), "Duplicate state accepted.");
                    if (state == Gameplay.PurchaseFeedbackState.Success || state == Gameplay.PurchaseFeedbackState.Cancelled || state == Gameplay.PurchaseFeedbackState.Failed)
                        foreach (Gameplay.PurchaseFeedbackState next in Enum.GetValues(typeof(Gameplay.PurchaseFeedbackState)))
                            Check(!(bool)transition.Invoke(null, new object[] { feedback, next }), "Terminal result reopened.");
                }
                Check((bool)transition.Invoke(null, new object[] { Feedback(Gameplay.PurchaseFeedbackState.Pending), Gameplay.PurchaseFeedbackState.Success }), "Pending cannot complete.");
                Check((bool)transition.Invoke(null, new object[] { Feedback(Gameplay.PurchaseFeedbackState.Uncertain), Gameplay.PurchaseFeedbackState.Success }), "Uncertain cannot finish after proof.");
                Check(!(bool)transition.Invoke(null, new object[] { Feedback(Gameplay.PurchaseFeedbackState.Uncertain), Gameplay.PurchaseFeedbackState.Pending }), "Uncertainty silently reverted to ordinary pending.");
                Check(Feedback(Gameplay.PurchaseFeedbackState.Uncertain).Message.Contains("Do not buy again") && Feedback(Gameplay.PurchaseFeedbackState.Pending).Message.Contains("not confirmed"), "Pending/uncertain wording implies grant or retry.");
                Check(Feedback(Gameplay.PurchaseFeedbackState.Success, "cityblocks.bundle.medium").OfferName == "Medium Bundle", "Wrong Medium title.");
                var small = Entry("cityblocks.bundle.small", "RMP_SMALL", 2500, 3);
                var medium = Entry("cityblocks.bundle.medium", "RMP_MEDIUM", 6000, 5);
                Check(ConfirmedRewards(small).Contains("2,500 coins") && ConfirmedRewards(medium).Contains("6,000 coins"), "Exact confirmed wallet rewards not formatted.");
                Set(small, "confirmed", false); Check(ConfirmedRewards(small) == null, "Validation alone displayed success."); Set(small, "confirmed", true);
                Set(small, "validated", false); Check(ConfirmedRewards(small) == null, "Confirmation alone displayed success."); Set(small, "validated", true);
                Set(Get<IList>(medium, "rewards")[0], "amount", 6001); Check(ConfirmedRewards(medium) == null, "Mismatched server rewards displayed success.");
                Check(ConfirmedRewards(null) == null, "Missing proof displayed success.");

                var host = new GameObject("Detached purchase feedback provider"); host.SetActive(false); var provider = host.AddComponent<Gameplay.UnityIapProvider>();
                Provider.GetField("instance", Flags).SetValue(null, provider);
                Provider.GetMethod("BeginPurchaseFeedback", Flags).Invoke(provider, new object[] { "cityblocks.bundle.small", "fixture-owner", 1L, 0L });
                Check(provider.CurrentPurchaseFeedback == null && Get<object>(provider, "controller") == null, "Editor created a native attempt/result.");
                Set(provider, "purchaseFeedback", Feedback(Gameplay.PurchaseFeedbackState.Pending)); Set(provider, "feedbackOwner", "fixture-owner"); Set(provider, "feedbackEnvironment", "development"); Set(provider, "feedbackSession", 1L);
                Provider.GetMethod("PublishPurchaseFeedback", Flags).Invoke(provider, new object[] { Gameplay.PurchaseFeedbackState.Success, "fake rewards" });
                Check(Get<Gameplay.PurchaseFeedback>(provider, "purchaseFeedback").State == Gameplay.PurchaseFeedbackState.Pending && provider.CurrentPurchaseFeedback == null, "Stale/unknown SDK session published success.");
                int observed = 0;
                Action<Gameplay.PurchaseFeedback> bad = feedback => throw new InvalidOperationException("Detached observer fixture");
                Action<Gameplay.PurchaseFeedback> good = feedback => observed++;
                Gameplay.UnityIapProvider.PurchaseFeedbackChanged += bad; Gameplay.UnityIapProvider.PurchaseFeedbackChanged += good;
                Provider.GetMethod("RaisePurchaseFeedbackChanged", Flags).Invoke(null, new object[] { null });
                Check(observed == 1, "Failing presentation observer blocked remaining observers.");
                Gameplay.UnityIapProvider.PurchaseFeedbackChanged -= bad; Gameplay.UnityIapProvider.PurchaseFeedbackChanged -= good;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/PurchaseResultModal.prefab");
                Check(prefab != null, "Purchase result prefab missing.");
                var uiHost = UnityEngine.Object.Instantiate(prefab); uiHost.SetActive(false); uiHost.transform.localScale = Vector3.one;
                var modal = uiHost.GetComponent<global::UI.PurchaseResultModal>();
                Check(modal != null && uiHost.GetComponentsInChildren<UnityEngine.EventSystems.EventSystem>(true).Length == 0, "Modal missing or duplicate EventSystem.");
                var canvas = uiHost.GetComponent<Canvas>(); Check(canvas.renderMode == RenderMode.ScreenSpaceOverlay && canvas.sortingOrder > 32000 && canvas.GetComponent<UnityEngine.UI.GraphicRaycaster>() != null, "Modal cannot appear over development preflight.");
                Check(uiHost.GetComponent<UnityEngine.UI.CanvasScaler>().referenceResolution == new Vector2(393, 852), "Project UI scaling changed.");
                var panel = Get<GameObject>(modal, "panel"); Check(!panel.activeSelf, "Result visible on fresh launch.");
                Check(uiHost.GetComponentsInChildren<UnityEngine.UI.Button>(true).Length == 1, "Modal exposes purchase/restore/retry actions.");
                var close = Get<UnityEngine.UI.Button>(modal, "closeButton");
                var animator = panel.GetComponent<global::UI.UIPanelAnimator>(); animator.enabled = false;
                Call(modal, "Awake"); modal.enabled = false; uiHost.SetActive(true);
                foreach (Gameplay.PurchaseFeedbackState state in Enum.GetValues(typeof(Gameplay.PurchaseFeedbackState)))
                {
                    var feedback = Feedback(state);
                    Call(modal, "RenderFeedback", feedback);
                    animator.Advance(animator.EntranceDuration + .2f);
                    Canvas.ForceUpdateCanvases(); var card = animator.CardTransform; UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(card);
                    Check(panel.activeSelf && Get<TMPro.TMP_Text>(modal, "titleLabel").text == feedback.Title && Get<TMPro.TMP_Text>(modal, "messageLabel").text == feedback.Message, "Incorrect rendered state.");
                    var reward = Get<TMPro.TMP_Text>(modal, "rewardLabel"); Check(reward.gameObject.activeSelf == (state == Gameplay.PurchaseFeedbackState.Success), "Unconfirmed reward row exposed.");
                    foreach (var text in uiHost.GetComponentsInChildren<TMPro.TMP_Text>(true))
                    {
                        Check(!text.richText && !text.raycastTarget && text.font != null && !text.enableAutoSizing, "Untrusted rich text/input blocker or missing font.");
                        if (!text.gameObject.activeInHierarchy) continue;
                        text.ForceMeshUpdate();
                        Check(text.rectTransform.rect.width > 0 && text.rectTransform.rect.height > 0, "Text has no layout area.");
                        Check(text.preferredHeight <= text.rectTransform.rect.height + 2, "Text clipped in " + state + ": " + text.name);
                    }
                    Check(close.targetGraphic.raycastTarget && ((RectTransform)close.transform).rect.height >= 40 && close.IsInteractable(), "Close touch target invalid.");
                    var corners = new Vector3[4]; ((RectTransform)close.transform).GetWorldCorners(corners);
                    Check(corners.All(c => card.rect.Contains(card.InverseTransformPoint(c))), "Close outside card bounds.");
                    close.onClick.Invoke(); Check(!panel.activeSelf, "Actual close listener failed in Edit Mode.");
                }
                Call(modal, "RenderFeedback", Feedback(Gameplay.PurchaseFeedbackState.Pending)); Call(modal, "OnAccountChanged", "other-owner");
                Check(!panel.activeSelf, "Account change retained visible result.");
                Call(modal, "OnFeedbackChanged", Feedback(Gameplay.PurchaseFeedbackState.Success)); Check(!panel.activeSelf, "Foreign snapshot bypassed current-provider scope.");
                Call(modal, "OnFeedbackChanged", new object[] { null }); Check(!panel.activeSelf, "Cleared feedback reopened modal.");
                Provider.GetMethod("ClearPurchaseFeedback", Flags).Invoke(provider, null); Check(provider.CurrentPurchaseFeedback == null, "Memory result not cleared.");
                Check(Get<object>(provider, "controller") == null && Get<HashSet<string>>(provider, "processing").Count == 0, "Presentation fixture started native operations.");

                string source = File.ReadAllText("Assets/Scripts/Gameplay/UnityIapProvider.cs");
                int start = source.IndexOf("private void OnPurchaseConfirmed", StringComparison.Ordinal);
                int confirmed = source.IndexOf("entry.confirmed = true", source.IndexOf("if (entry == null || !entry.validated)", start, StringComparison.Ordinal), StringComparison.Ordinal);
                int save = source.IndexOf("CloudServices.ApplePurchaseRecovery.Save()", confirmed, StringComparison.Ordinal);
                int presentation = source.IndexOf("PublishConfirmedFeedback(entry)", save, StringComparison.Ordinal);
                Check(confirmed > start && save > confirmed && presentation > save, "Success presentation precedes durable native confirmation.");
                source = File.ReadAllText("Assets/Scripts/Gameplay/UnityIapProvider.PurchaseFeedback.cs");
                Check(!source.Contains("PurchaseProduct(") && !source.Contains("ConfirmPurchase(") && !source.Contains("RedeemAppleAppStorePurchaseAsync") && !source.Contains("PlayerPrefs"), "Presentation layer purchases/grants/retries or persists proof.");
                source = File.ReadAllText("Assets/Scripts/UI/PurchaseResultModal.cs");
                Check(!source.Contains("RestorePurchases") && !source.Contains("RefreshAppleReceipt") && !source.Contains("BuySmall") && !source.Contains("BuyMedium"), "Modal can initiate purchases/recovery.");
                if (File.Exists("Library/PurchaseFeedbackStoreBefore.bytes"))
                    Check(File.ReadAllBytes("Assets/Prefabs/UI/StoreOffersWindow.prefab").SequenceEqual(File.ReadAllBytes("Library/PurchaseFeedbackStoreBefore.bytes")), "Existing store prefab/shape settings changed.");
            }
            finally
            {
                Provider.GetField("instance", Flags).SetValue(null, instance);
                Provider.GetField("PurchaseFeedbackChanged", Flags).SetValue(null, observers);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene); EditorSceneManager.CloseScene(fixture, true);
            }
            foreach (var key in keys) Check(PlayerPrefs.HasKey(key) == exists[key] && PlayerPrefs.GetString(key, "") == saved[key], "Journal/cache modified: " + key);
            Check(PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy, "Legacy ownership modified.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) && progress.SequenceEqual(File.ReadAllBytes(progressPath)), "Progress modified.");
            Check(scene.isDirty == dirty && !EditorApplication.isPlaying, "MainMenu/editor state changed.");
            SessionState.SetBool("PurchaseResultModalTests.Passed", true); SessionState.SetInt("PurchaseResultModalTests.Checks", checks);
            Debug.Log("[Purchase Result Modal] " + checks + " detached state/safety/layout checks PASSED. No native purchase, redemption, grant, account change or Play Mode performed. Phone rendering remains unverified.");
        }
    }
}
