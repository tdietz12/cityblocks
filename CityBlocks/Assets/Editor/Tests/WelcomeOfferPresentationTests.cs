using System;
using System.Linq;
using System.Reflection;
using CloudServices;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class WelcomeOfferPresentationTests
    {
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

        [MenuItem("Tools/City Blocks/Tests/Welcome Offer Presentation")]
        private static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run in Edit Mode.");
            int checks = 0;
            void Check(bool result, string detail)
            {
                if (!result) throw new InvalidOperationException(detail);
                checks++;
            }

            var clock = typeof(global::UI.WelcomeRewardUI).GetMethod("ReadOfferDeadline", Static);
            var now = DateTimeOffset.Parse("2026-03-01T12:00:00Z");
            var response = new LevelWinRewardResult
            {
                Status = "applied",
                ServerTimeUtc = now.ToString("o"),
                WelcomeOfferExpiresUtc = now.AddDays(1).ToString("o")
            };
            double Deadline() => (double)clock.Invoke(null, new object[] { response, 100d });
            Check(Deadline() == 86500, "Confirmed claim has one 24-hour window.");
            response.Status = "pending";
            Check(Deadline() == 0, "Pending claim cannot start the timer.");
            response.Status = "already_claimed";
            response.ServerTimeUtc = now.AddHours(23).ToString("o");
            Check(Deadline() == 3700, "Re-entry uses the original deadline.");
            response.ServerTimeUtc = response.WelcomeOfferExpiresUtc;
            Check(Deadline() == 0, "Exact expiry no longer shows the promotion.");
            response.ServerTimeUtc = now.AddDays(2).ToString("o");
            Check(Deadline() == 0, "Expired receipts cannot revive the promotion.");
            response.WelcomeOfferExpiresUtc = null;
            Check(Deadline() == 0, "Old receipt cannot start a timer.");
            response.ServerTimeUtc = now.ToString("o");
            response.WelcomeOfferExpiresUtc = now.AddDays(2).ToString("o");
            Check(Deadline() == 0, "Out-of-range timing is ignored.");

            var session = typeof(SessionTracker);
            var later = session.GetMethod("IsLaterSession", Static);
            bool Later(int first, int current) => (bool)later.Invoke(null, new object[] { first, current });
            Check(!Later(0, 12) && !Later(12, 12) && !Later(12, 11), "Only a later session unlocks Daily Reward.");
            Check(Later(12, 13), "A later session unlocks Daily regardless of campaign progress.");
            var key = session.GetMethod("DailySessionKey", Static);
            string Key(string owner, string env) => (string)key.Invoke(null, new object[] { owner, env });
            Check(Key("A", "dev") != Key("B", "dev") && Key("A", "dev") != Key("A", "prod") && Key(null, "dev") == null,
                "Session records are scoped to owner and environment.");
            var gated = CloudDailyRewards.CheckAndClaimAsync();
            Check(gated.IsCompletedSuccessfully && gated.Result == null, "Live Daily facade must exit before any network call.");

            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/MainMenu.unity");
            try
            {
                T Get<T>() where T : Component => scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<T>(true)).Single();
                var welcome = Get<global::UI.WelcomeRewardUI>();
                var store = Get<global::UI.StoreScreen>();
                var daily = Get<global::UI.DailyLoginStreakUI>();
                var endless = Get<global::UI.PlayButton_MainMenu>();
                var w = new SerializedObject(welcome);
                var panel = (GameObject)w.FindProperty("panel").objectReferenceValue;
                var claim = panel.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single();
                Check(claim.name == "ClaimButton" && Mathf.Approximately(((RectTransform)claim.transform).anchoredPosition.x, 0), "Claim is the only button and centered.");
                Check(claim.targetGraphic.raycastTarget && panel.GetComponent<UnityEngine.UI.Image>().raycastTarget, "Claim and backdrop receive raycasts.");
                Check(w.FindProperty("feedback").objectReferenceValue != null && w.FindProperty("store").objectReferenceValue == store, "Claim status and Store are wired.");
                Check(Get<UnityEngine.EventSystems.EventSystem>() != null, "MainMenu has one EventSystem.");
                Check(endless.endlessUnlockLevel == 101 && Gameplay.LevelCatalog.GetPosition(Gameplay.LevelCatalog.GetById(101)) == 10, "Endless uses campaign position 10.");
                Check(endless.GetComponentInChildren<TMPro.TMP_Text>(true).text.Contains("Clear Level 10"), "Endless presents the correct requirement.");
                daily.TryAutoOpen();
                Check(!daily.IsShowingOrPending, "Daily remains hidden before the required session.");

                var s = new SerializedObject(store);
                Check(s.FindProperty("welcomePromotion").objectReferenceValue == welcome, "MainMenu opted in to Welcome promotion.");
                var shared = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/StoreOffersWindow.prefab").GetComponent<global::UI.StoreScreen>();
                Check(new SerializedObject(shared).FindProperty("welcomePromotion").objectReferenceValue == null, "Shared Store prefab is unaffected.");
                var scroll = (UnityEngine.UI.ScrollRect)s.FindProperty("welcomeScroll").objectReferenceValue;
                var text = (TMPro.TMP_Text)s.FindProperty("welcomeCountdown").objectReferenceValue;
                var row = (RectTransform)text.transform.parent;
                var offers = s.FindProperty("offers");
                int starter = Enumerable.Range(0, offers.arraySize).Single(i => ((Gameplay.StoreOfferDefinition)offers.GetArrayElementAtIndex(i).objectReferenceValue).starterOffer);
                Check(offers.arraySize == 10 && text.transform.parent.GetComponent<global::UI.StoreOfferCard>() != null, "Existing catalog and Starter card are reused.");
                typeof(global::UI.StoreScreen).GetField("welcomeIndex", Instance).SetValue(store, starter);
                var draw = typeof(global::UI.StoreScreen).GetMethod("UpdateWelcomeRow", Instance);
                draw.Invoke(store, new object[] { 86400d });
                Check(row.gameObject.activeSelf && text.text.Contains("LIMITED TIME OFFER") && text.text.Contains("24:00:00"), "Active row renders the offer and timer.");
                Check(row.GetComponentsInChildren<TMPro.TMP_Text>(true).Any(t => t.text == "Welcome Pack"), "Active Starter card reads Welcome Pack.");
                draw.Invoke(store, new object[] { .01d });
                Check(text.text.Contains("00:00:01"), "A positive fraction does not display zero.");
                Vector2 preferred = text.GetPreferredValues(text.text);
                Check(text.rectTransform.rect.width >= preferred.x && text.rectTransform.rect.height >= preferred.y && !text.raycastTarget,
                    "Countdown fits its dedicated slot without intercepting clicks.");
                Check(text.rectTransform.anchoredPosition.y - text.rectTransform.rect.height >= -row.GetComponent<UnityEngine.UI.LayoutElement>().preferredHeight + 25,
                    "Countdown clears the reward icons.");
                draw.Invoke(store, new object[] { 0d });
                Check(!row.gameObject.activeSelf && scroll.content.Cast<Transform>().Count(t => t.gameObject.activeSelf) == 7, "Expired row collapses without removing ordinary offers.");
                Check(scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true))
                    .All(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) == 0), "MainMenu has no missing scripts.");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }

            SessionState.SetBool("CityBlocks.WelcomeOfferPresentation.Passed", true);
            Debug.Log($"[WelcomeOfferPresentationTests] {checks} checks passed in isolated Edit Mode; no network or reward grants.");
        }
    }
}
