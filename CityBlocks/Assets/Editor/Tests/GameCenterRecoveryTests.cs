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
    internal static class GameCenterRecoveryTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static int checks;
        private static void Check(bool value, string message)
        {
            if (!value) throw new Exception(message);
            checks++;
        }
        private static object Call(Type type, object target, string method, params object[] args) =>
            type.GetMethod(method, Flags).Invoke(target, args);
        private static Task<CloudServices.AccountService.GameCenterRecoveryResult> Verify(string expected, string owner,
            Func<bool> current, Func<Task<string>> linked, Func<Task<string>> native) =>
            (Task<CloudServices.AccountService.GameCenterRecoveryResult>)Call(typeof(CloudServices.AccountService), null,
                "VerifyRecoveryIdentityAsync", expected, owner, current, linked, native);

        [MenuItem("Tools/City Blocks/Tests/Game Center Recovery Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run in Edit Mode.");
            SessionState.SetBool("GameCenterRecoveryTests.Passed", false);
            checks = 0;
            var type = typeof(CloudServices.AccountService);
            var status = CloudServices.AccountService.GameCenterStatus.Failed;
            bool Choice(bool signedIn, bool verified, bool pending, string kind, bool chosen) =>
                (bool)Call(type, null, "CanOfferAccountChoice", signedIn, verified, pending, kind, chosen, status);
            Check(Choice(true, true, false, "anonymous", false), "Verified unlinked first-run choice unavailable.");
            Check(!Choice(true, false, false, "anonymous", false), "Unknown identity treated as guest.");
            Check(!Choice(true, true, true, "anonymous", false), "Pending verification offered account choices.");
            Check(!Choice(false, true, false, "anonymous", false), "Offline signed-out player treated as guest.");
            Check(!Choice(true, true, false, "gamecenter", false), "Game Center owner offered Apple/Guest.");
            Check(!Choice(true, true, false, "apple", false), "Apple owner offered first-run choices.");
            Check(!Choice(true, true, false, "anonymous", true), "Existing first-run choice forgotten.");
            status = CloudServices.AccountService.GameCenterStatus.Pending;
            Check(!Choice(true, true, false, "anonymous", false), "Pending native authentication treated as failed.");
            status = CloudServices.AccountService.GameCenterStatus.Unsupported;
            Check(Choice(true, true, false, "anonymous", false), "Non-iOS first-run path changed.");

            var success = CloudServices.AccountService.GameCenterRecoveryResult.Recovered;
            var failed = CloudServices.AccountService.GameCenterRecoveryResult.Failed;
            var different = CloudServices.AccountService.GameCenterRecoveryResult.DifferentAccount;
            Func<Task<string>> linked = () => Task.FromResult("native-A");
            Func<Task<string>> native = () => Task.FromResult("native-A");
            Check(Verify("A", "A", () => true, linked, native).GetAwaiter().GetResult() == success, "Matching retained owner rejected.");
            Check(Verify(null, "A", () => true, linked, native).GetAwaiter().GetResult() == success, "Cold retained-session identity rejected.");
            int reads = 0;
            Func<Task<string>> counted = () => { reads++; return Task.FromResult("native-A"); };
            Check(Verify("A", "B", () => true, counted, counted).GetAwaiter().GetResult() == different && reads == 0,
                "Different retained owner performed identity work.");
            Check(Verify("A", "A", () => false, counted, counted).GetAwaiter().GetResult() == failed && reads == 0,
                "Stale session performed identity work.");
            Check(Verify("A", "A", () => true, () => Task.FromResult<string>(null), counted).GetAwaiter().GetResult() == different && reads == 0,
                "Missing linked identity attempted native recovery/link.");
            Check(Verify("A", "A", () => true, linked, () => Task.FromResult("native-B")).GetAwaiter().GetResult() == different,
                "Different native Game Center account accepted.");
            Check(Verify("A", "A", () => true, linked, () => Task.FromResult<string>(null)).GetAwaiter().GetResult() == failed,
                "Native failure/cancellation accepted.");
            int revision = 1;
            var delayedInfo = new TaskCompletionSource<string>();
            var infoRun = Verify("A", "A", () => revision == 1, () => delayedInfo.Task, counted);
            Check(!infoRun.IsCompleted, "Identity callback did not wait.");
            revision = 3; // A -> B -> A is still a different session.
            delayedInfo.SetResult("native-A");
            Check(infoRun.GetAwaiter().GetResult() == failed && reads == 0, "A-B-A identity response accepted.");
            revision = 1;
            var delayedNative = new TaskCompletionSource<string>();
            var nativeRun = Verify("A", "A", () => revision == 1, linked, () => delayedNative.Task);
            Check(!nativeRun.IsCompleted, "Native callback did not wait.");
            revision = 2;
            delayedNative.SetResult("native-A");
            Check(nativeRun.GetAwaiter().GetResult() == failed, "Stale native callback accepted.");
            bool Close(bool choice, bool recovery, bool verifying) =>
                (bool)Call(typeof(UI.SignInPanel), null, "ShouldClosePrompt", choice, recovery, verifying);
            Check(Close(false, false, false), "Resolved linked-owner popup remained open.");
            Check(!Close(false, false, true), "Verification in progress dismissed recovery.");
            Check(!Close(false, true, false), "Unresolved recovery dismissed.");
            Check(!Close(true, false, false), "Valid first-run choice dismissed.");
            for (int mask = 0; mask < 8; mask++)
            {
                bool choiceEligible = (mask & 1) != 0;
                bool networkAvailable = (mask & 2) != 0;
                bool actionBusy = (mask & 4) != 0;
                Check((bool)Call(typeof(UI.SignInPanel), null, "ShouldCloseOfflineRecovery", choiceEligible, networkAvailable, actionBusy) ==
                    (!choiceEligible && !networkAvailable && !actionBusy), "Offline close gate mismatch: " + mask);
            }
            Check((bool)Call(typeof(UI.SignInPanel), null, "ShouldCloseOfflineRecovery", false, false, false),
                "Idle offline recovery stayed open while background identity verification was pending.");
            string panelSource = File.ReadAllText("Assets/Scripts/UI/SignInPanel.cs");
            int updateStart = panelSource.IndexOf("private void Update()", StringComparison.Ordinal);
            int updateEnd = panelSource.IndexOf("private void Open()", updateStart, StringComparison.Ordinal);
            string updateBody = panelSource.Substring(updateStart, updateEnd - updateStart);
            Check(updateBody.Contains("Application.internetReachability != NetworkReachability.NotReachable") &&
                updateBody.Contains("AccountService.ShouldOfferGameCenterRecovery && networkAvailable"), "Recovery presentation lacks the offline network gate.");
            Check(updateBody.Contains("ShouldCloseOfflineRecovery(choice, networkAvailable, busy)"), "Open recovery prompts do not use the safe offline close gate.");
            Check(updateBody.Contains("(choice || (recovery && !recoveryDismissed))") &&
                updateBody.Contains("dailyReward == null || !dailyReward.IsShowingOrPending"), "First-run eligibility or daily-popup sequencing changed.");
            foreach (string forbidden in new[] { "RecoverGameCenterAsync", "SignInAsync(", "SignInWithAppleAsync", "SignOut", "ContinueAsGuest", "PlayerPrefs", "PlayerWallet", "Purchase", "recoveryDismissed =" })
                Check(!updateBody.Contains(forbidden), "Offline presentation path adds an unauthorized action: " + forbidden);
            Check(CloudServices.AccountService.RecoverGameCenterAsync().GetAwaiter().GetResult() ==
                CloudServices.AccountService.GameCenterRecoveryResult.Unavailable, "Editor initiated native recovery.");

            string source = File.ReadAllText("Assets/Scripts/Services/AccountService.cs");
            int start = source.IndexOf("public static async Task<GameCenterRecoveryResult> RecoverGameCenterAsync()", StringComparison.Ordinal);
            int end = source.IndexOf("public static async Task<AppleSignInResult> SignInWithAppleAsync()", start, StringComparison.Ordinal);
            string recovery = source.Substring(start, end - start);
            foreach (string forbidden in new[] { ".SignOut(", "ClearSessionToken(", "LinkWithAppleGameCenterAsync(", "SwitchAsync(",
                "SignInWithAppleGameCenterAsync(", "PlayerWallet.", "ConfirmPurchase(", "RedeemAsync(" })
                Check(!recovery.Contains(forbidden), "Recovery contains forbidden mutation: " + forbidden);
            Check(recovery.IndexOf("!auth.SessionTokenExists", StringComparison.Ordinal) < recovery.IndexOf("await auth.SignInAnonymouslyAsync()", StringComparison.Ordinal),
                "Cached-session restoration lacks no-new-guest guard.");
            Check(recovery.Contains("SessionRevision != beforeSignIn + 1"), "Retained restoration lacks session-transition guard.");
            Check(recovery.Contains("gameCenterAuth.IsCompleted"), "Pending authentication sheet can be replaced.");

            bool LinkContext(string owner, long session, string environment, string currentOwner, long currentSession, string currentEnvironment) =>
                (bool)Call(type, null, "LinkContextMatches", owner, session, environment, currentOwner, currentSession, currentEnvironment);
            Check(LinkContext("A", 1, "production", "A", 1, "production"), "Exact Apple-link initiating context rejected.");
            Check(!LinkContext("A", 1, "production", "B", 1, "production"), "Apple-link owner change accepted.");
            Check(!LinkContext("A", 1, "production", "A", 3, "production"), "A-B-A session accepted for Apple-link callback.");
            Check(!LinkContext("A", 1, "production", "A", 1, "development"), "Apple-link environment change accepted.");
            Check(!LinkContext(null, 1, "production", null, 1, "production") &&
                !LinkContext("A", 1, null, "A", 1, null), "Missing Apple-link owner/environment accepted.");
            int linkStart = source.IndexOf("public static async Task<LinkResult> LinkAppleAsync()", StringComparison.Ordinal);
            int linkEnd = source.IndexOf("public static Task<bool> SwitchToAppleAccountAsync()", linkStart, StringComparison.Ordinal);
            string linkSource = source.Substring(linkStart, linkEnd - linkStart);
            Check(linkSource.IndexOf("string owner = PlayerId;", StringComparison.Ordinal) <
                linkSource.IndexOf("await RequestAppleIdTokenAsync()", StringComparison.Ordinal) &&
                linkSource.Contains("long session = SessionRevision;") && linkSource.Contains("string environment = CloudBootstrap.EnvironmentName;"),
                "Apple-link context captured after native token request.");
            Check(linkSource.Contains("await AuthenticationService.Instance.LinkWithAppleAsync(idToken);\n                if (!current()) return LinkResult.Failed;") &&
                linkSource.Contains("if (!current()) return LinkResult.Failed;\n                pendingAppleToken = idToken;"),
                "Apple-link successful/conflict callbacks publish stale state.");
            int publishStart = source.IndexOf("private static void PublishSession(string playerId)", StringComparison.Ordinal);
            int publishEnd = source.IndexOf("[RuntimeInitializeOnLoadMethod", publishStart, StringComparison.Ordinal);
            Check(source.Substring(publishStart, publishEnd - publishStart).Contains("pendingAppleToken = null;"),
                "Session transition retained an Apple account-switch token.");

            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
bool dirty = scene.isDirty;
            var preview = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(preview);
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/SignInPanel.prefab");
                var fixture = UnityEngine.Object.Instantiate(prefab);
                fixture.SetActive(false);
                var ui = fixture.GetComponent<UI.SignInPanel>();
                var so = new SerializedObject(ui);
                foreach (string field in new[] { "panel", "appleButton", "guestButton", "gameCenterButton", "titleLabel", "bodyLabel", "feedbackLabel" })
                    Check(so.FindProperty(field).objectReferenceValue != null, "Missing prefab reference: " + field);
                var canvas = fixture.GetComponent<Canvas>();
                Check(canvas != null && fixture.GetComponent<UnityEngine.UI.GraphicRaycaster>() != null, "Canvas/raycaster missing.");
                Check(fixture.GetComponent<UnityEngine.UI.CanvasScaler>().referenceResolution == new Vector2(393, 852), "Project UI scaling changed.");
                var buttons = fixture.GetComponentsInChildren<UnityEngine.UI.Button>(true);
                Check(buttons.Length == 3, "Unexpected sign-in controls.");
                var card = fixture.GetComponentsInChildren<RectTransform>(true).Single(t => t.name == "Card");
                foreach (var button in buttons)
                {
                    var rect = (RectTransform)button.transform;
                    Check(rect.anchorMin == rect.anchorMax && rect.sizeDelta.x >= 280 && rect.sizeDelta.y >= 44, "Invalid button sizing.");
                    Check(Math.Abs(rect.anchoredPosition.y) + rect.sizeDelta.y / 2 < card.sizeDelta.y / 2, "Button outside card.");
                    Check(button.targetGraphic != null && button.targetGraphic.raycastTarget, "Button raycast target missing.");
                }
                for (int i = 0; i < buttons.Length; i++) for (int j = i + 1; j < buttons.Length; j++)
                {
                    var a = (RectTransform)buttons[i].transform;
                    var b = (RectTransform)buttons[j].transform;
                    Check(Math.Abs(a.anchoredPosition.y - b.anchoredPosition.y) > (a.sizeDelta.y + b.sizeDelta.y) / 2, "Adjacent buttons overlap.");
                }
                var appleText = ((UnityEngine.UI.Button)so.FindProperty("appleButton").objectReferenceValue).GetComponentInChildren<TMPro.TMP_Text>(true);
                var gameCenterText = ((UnityEngine.UI.Button)so.FindProperty("gameCenterButton").objectReferenceValue).GetComponentInChildren<TMPro.TMP_Text>(true);
                Check(gameCenterText.font == appleText.font && gameCenterText.fontSharedMaterial == appleText.fontSharedMaterial,
                    "Game Center font/material differs from Apple.");
                Check(gameCenterText.fontSize == 18 && gameCenterText.fontStyle == appleText.fontStyle && gameCenterText.fontWeight == appleText.fontWeight,
                    "Game Center typography differs from Apple.");
                Check(gameCenterText.text == "Retry Game Center", "Game Center label casing changed.");
                Check(gameCenterText.characterSpacing == appleText.characterSpacing && gameCenterText.wordSpacing == appleText.wordSpacing,
                    "Game Center text spacing differs from Apple.");
                var appleImage = ((UnityEngine.UI.Button)so.FindProperty("appleButton").objectReferenceValue).GetComponent<UnityEngine.UI.Image>();
                var gameCenterImage = ((UnityEngine.UI.Button)so.FindProperty("gameCenterButton").objectReferenceValue).GetComponent<UnityEngine.UI.Image>();
                Check(gameCenterImage.color == appleImage.color && gameCenterText.color == appleText.color,
                    "Game Center button contrast differs from Apple.");
                var appleButton = (UnityEngine.UI.Button)so.FindProperty("appleButton").objectReferenceValue;
                var gameCenterButton = (UnityEngine.UI.Button)so.FindProperty("gameCenterButton").objectReferenceValue;
                Check(((RectTransform)gameCenterButton.transform).sizeDelta == ((RectTransform)appleButton.transform).sizeDelta,
                    "Game Center dimensions differ from Apple.");
                Check(gameCenterButton.colors.Equals(appleButton.colors) && gameCenterButton.transition == appleButton.transition,
                    "Game Center button state colors differ from Apple.");
                var logo = gameCenterButton.GetComponentsInChildren<UnityEngine.UI.Image>(true).Single(i => i.name == "GameCenterLogo");
                Check(logo.sprite != null && AssetDatabase.GetAssetPath(logo.sprite) == "Assets/UI/GameCenterLogo.png" &&
                    logo.preserveAspect && !logo.raycastTarget, "Supplied logo is missing, stretched, or blocks taps.");
                Check(((RectTransform)logo.transform).sizeDelta == new Vector2(40, 40) &&
                    gameCenterButton.GetComponent<UnityEngine.UI.HorizontalLayoutGroup>() != null, "Icon/text layout differs from Apple.");
                Check(gameCenterText.GetPreferredValues(gameCenterText.text, 200, float.PositiveInfinity).y <= 40,
                    "Game Center button label is clipped by its icon.");
                var title = (TMPro.TMP_Text)so.FindProperty("titleLabel").objectReferenceValue;
                var body = (TMPro.TMP_Text)so.FindProperty("bodyLabel").objectReferenceValue;
                var feedback = (TMPro.TMP_Text)so.FindProperty("feedbackLabel").objectReferenceValue;
                foreach (var text in new[] { title, body, feedback })
                {
                    Check(text.textWrappingMode == TMPro.TextWrappingModes.Normal && text.overflowMode != TMPro.TextOverflowModes.Overflow,
                        text.name + " can bleed outside the card.");
                    Check(!text.raycastTarget && !text.enableAutoSizing, text.name + " blocks controls or unexpectedly changes point size.");
                }
                foreach (string sample in new[] { "ACCOUNT", "SAVE YOUR PROGRESS", "GAME CENTER RECOVERY" })
                    Check(title.GetPreferredValues(sample, title.rectTransform.sizeDelta.x, float.PositiveInfinity).y <= title.rectTransform.sizeDelta.y,
                        "Title is clipped: " + sample);
                foreach (string sample in new[] { body.text,
                    "Retry your retained Game Center account. Your current account and progress will not be replaced." })
                    Check(body.GetPreferredValues(sample, body.rectTransform.sizeDelta.x, float.PositiveInfinity).y <= body.rectTransform.sizeDelta.y,
                        "Normal/recovery description is clipped.");
                foreach (string sample in new[] {
                    "Game Center does not match this retained player. Nothing switched. Check Account Settings after closing this panel.",
                    "No retained session is available for safe recovery. No new account was created.",
                    "Game Center is still waiting. Finish its sign-in sheet, then retry." })
                    Check(feedback.GetPreferredValues(sample, feedback.rectTransform.sizeDelta.x, float.PositiveInfinity).y <= feedback.rectTransform.sizeDelta.y,
                        "Recovery feedback is clipped.");
                string choiceKey = "cityblocks_signin_choice";
                bool hadChoice = PlayerPrefs.HasKey(choiceKey);
                string choiceBefore = PlayerPrefs.GetString(choiceKey, "");
                Call(typeof(UI.SignInPanel), ui, "Awake");
                Call(typeof(UI.SignInPanel), ui, "Open");
                Call(typeof(UI.SignInPanel), ui, "Close");
                Check(!(bool)typeof(UI.SignInPanel).GetField("open", Flags).GetValue(ui) &&
                    (float)typeof(UI.SignInPanel).GetField("eligibleSince", Flags).GetValue(ui) == -1f,
                    "Safe recovery close did not reset presentation state.");
                Check(!(bool)typeof(UI.SignInPanel).GetField("recoveryDismissed", Flags).GetValue(ui) &&
                    PlayerPrefs.HasKey(choiceKey) == hadChoice && PlayerPrefs.GetString(choiceKey, "") == choiceBefore,
                    "Automatic close persisted a recovery dismissal or Guest choice.");
                Call(typeof(UI.SignInPanel), ui, "Open");
                Call(typeof(UI.SignInPanel), ui, "OnGuestClicked");
                Check(PlayerPrefs.HasKey(choiceKey) == hadChoice && PlayerPrefs.GetString(choiceKey, "") == choiceBefore,
                    "NOT NOW saved a Guest choice.");
                Check((bool)typeof(UI.SignInPanel).GetField("recoveryDismissed", Flags).GetValue(ui), "Recovery dismissal was not retained for menu visit.");

                var settingsHost = new GameObject("Settings callback fixture"); settingsHost.SetActive(false);
                var settings = settingsHost.AddComponent<global::UI.AccountSettingsPanel>();
                var settingsType = settings.GetType(); int switches = 0;
                settingsType.GetField("busy", Flags).SetValue(settings, true);
                settingsType.GetField("pendingSwitch", Flags).SetValue(settings, new Func<Task<bool>>(() =>
                    { switches++; return Task.FromResult(true); }));
                Call(settingsType, settings, "OnSessionChanged", "B");
                Check(settingsType.GetField("pendingSwitch", Flags).GetValue(settings) == null && switches == 0,
                    "Closed/busy Settings retained or dispatched an old-session switch action.");
                Check(!(bool)Call(settingsType, settings, "AccountActionContextMatches", "A", 1L, "production"),
                    "Closed Settings accepted a stale Apple-link result.");
                string settingsSource = File.ReadAllText("Assets/Scripts/UI/AccountSettingsPanel.cs");
                int appleStart = settingsSource.IndexOf("private async void OnAppleClicked()", StringComparison.Ordinal);
                int appleEnd = settingsSource.IndexOf("private void OnGameCenterClicked()", appleStart, StringComparison.Ordinal);
                string appleSource = settingsSource.Substring(appleStart, appleEnd - appleStart);
                Check(appleSource.IndexOf("string owner = AccountService.PlayerId;", StringComparison.Ordinal) <
                    appleSource.IndexOf("await AccountService.LinkAppleAsync()", StringComparison.Ordinal) &&
                    appleSource.IndexOf("if (!AccountActionContextMatches(owner, session, environment))", StringComparison.Ordinal) <
                    appleSource.IndexOf("switch (result)", StringComparison.Ordinal), "Settings publishes link/switch result without initiating-session checks.");
                Check(settingsSource.Contains("if (!AccountActionContextMatches(switchOwner, switchSession, switchEnvironment)) { HideConfirm(); return; }"),
                    "Settings switch confirmation lacks exact initiating-context guard.");
            }
finally
            {
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
                EditorSceneManager.CloseScene(preview, true);
            }
            Check(scene.isDirty == dirty, "Tests dirtied MainMenu.");
            SessionState.SetBool("GameCenterRecoveryTests.Passed", true);
            Debug.Log("[GameCenterRecoveryTests] PASSED " + checks + " checks. Synthetic callbacks only; no live account, purchase, or grant operations.");
        }
    }
}
