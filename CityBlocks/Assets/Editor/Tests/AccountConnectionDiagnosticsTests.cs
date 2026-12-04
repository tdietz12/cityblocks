using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class AccountConnectionDiagnosticsTests
    {
        private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static int checks;
        private sealed class UnreadableMessage : Exception
        {
            public override string Message => throw new Exception("Diagnostic code must not read service messages");
        }
        private static void Check(bool condition, string message)
        { if (!condition) throw new Exception(message); checks++; }
        private static string Token(string payload) => "header." + Convert.ToBase64String(Encoding.UTF8.GetBytes(payload)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".signature_secret";
        private static string[] Routing(string token)
        {
            object[] args = { token, null, null };
            typeof(CloudServices.AccountConnectionDiagnostics).GetMethod("ReadRoutingClaims", Flags).Invoke(null, args);
            return new[] { (string)args[1], (string)args[2] };
        }

        [MenuItem("Tools/City Blocks/Tests/Account Connection Diagnostics Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run in Edit Mode.");
            SessionState.SetBool("AccountConnectionDiagnosticsTests.Passed", false);
            checks = 0;
            var type = typeof(CloudServices.AccountConnectionDiagnostics);
            var fields = type.GetFields(Flags).Where(field => field.IsStatic && !field.IsLiteral && !field.IsInitOnly).ToArray();
            var saved = fields.ToDictionary(field => field, field => field.GetValue(null));
            string[] keys = { "cityblocks_account_kind", "cityblocks_signin_choice", "cityblocks_iap_recovery_v1", "cityblocks_step35_starter_probe_v1" };
            var values = keys.ToDictionary(key => key, key => PlayerPrefs.GetString(key, ""));
            var existed = keys.ToDictionary(key => key, key => PlayerPrefs.HasKey(key));
            int noAds = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            try
            {
                type.GetMethod("Reset", Flags).Invoke(null, null);
                var gate = type.GetMethod("IsEnabledForBuild", Flags);
                Check(!(bool)gate.Invoke(null, new object[] { false, false }), "Release gate enabled.");
                Check((bool)gate.Invoke(null, new object[] { false, true }), "Development gate disabled.");
                Check((bool)gate.Invoke(null, new object[] { true, false }), "Editor gate disabled.");
                const string project = "59df1639-a463-491f-8463-f5c8050ff1a0";
                const string environment = "d2bd855b-8d2a-415c-85cc-ce00b5220dd9";
                var routing = Routing(Token("{\"project_id\":\"" + project + "\",\"aud\":[\"envId:" + environment + "\"],\"receipt\":\"receipt_secret\",\"password\":\"password_secret\",\"sub\":\"account_secret\"}"));
                Check(routing[0] == project && routing[1] == environment, "SDK routing claims not read correctly.");
                foreach (string secret in new[] { "receipt_secret", "password_secret", "account_secret", "signature_secret", "header" })
                    Check(!string.Join(" ", routing).Contains(secret), "Routing diagnostics leaked " + secret);
                Check(Routing("malformed_secret").All(value => value == "unavailable"), "Malformed token did not fail closed.");
                Check(Routing(Token("{\"project_id\":\"secret_not_a_guid\",\"aud\":[\"envId:secret_not_a_guid\"]}")).All(value => value == "unavailable"), "Non-GUID routing metadata exposed.");
                Check(Routing(Token("{\"project_id\":\"" + project + "\",\"aud\":[\"envId:" + environment + "\",\"envId:" + project + "\"]}"))[1] == "unavailable", "Ambiguous environment accepted.");
                Check((string)type.GetMethod("SafeProfile", Flags).Invoke(null, new object[] { "development" }) == "development", "Known profile lost.");
                Check((string)type.GetMethod("SafeProfile", Flags).Invoke(null, new object[] { "secret_profile" }) == "other/unavailable", "Unallowlisted profile exposed.");
                int attempt = CloudServices.AccountConnectionDiagnostics.Begin(CloudServices.AccountConnectionDiagnostics.Lane.BackgroundLink, CloudServices.AccountConnectionDiagnostics.Stage.SignatureRead);
                CloudServices.AccountConnectionDiagnostics.Failure(CloudServices.AccountConnectionDiagnostics.Lane.BackgroundLink, attempt,
                    new Unity.Services.Core.RequestFailedException(10008, "service_message_secret"));
                string summary = CloudServices.AccountConnectionDiagnostics.Summary();
                Check(summary.Contains("SignatureRead") && summary.Contains("10008") && summary.Contains("UnityService"), "Numeric failure stage missing.");
                Check(!summary.Contains("service_message_secret"), "Service message leaked.");
                CloudServices.AccountConnectionDiagnostics.Record(CloudServices.AccountConnectionDiagnostics.Lane.BackgroundLink, attempt,
                    CloudServices.AccountConnectionDiagnostics.Stage.Conflict, CloudServices.AccountConnectionDiagnostics.Outcome.Failed);
                Check(CloudServices.AccountConnectionDiagnostics.Summary().Contains("last=SignatureRead"), "Original failure stage lost.");
                int newer = CloudServices.AccountConnectionDiagnostics.Begin(CloudServices.AccountConnectionDiagnostics.Lane.BackgroundLink, CloudServices.AccountConnectionDiagnostics.Stage.IdentityRead);
                string before = CloudServices.AccountConnectionDiagnostics.Summary();
                CloudServices.AccountConnectionDiagnostics.Record(CloudServices.AccountConnectionDiagnostics.Lane.BackgroundLink, attempt,
                    CloudServices.AccountConnectionDiagnostics.Stage.Linked, CloudServices.AccountConnectionDiagnostics.Outcome.Succeeded);
                Check(CloudServices.AccountConnectionDiagnostics.Summary() == before && newer != attempt, "Stale diagnostic callback overwrote current attempt.");
                CloudServices.AccountConnectionDiagnostics.Failure(CloudServices.AccountConnectionDiagnostics.Lane.BackgroundLink, newer, new UnreadableMessage());
                Check(CloudServices.AccountConnectionDiagnostics.Summary().Contains("Other:unavailable"), "Unknown exception was not safely classified.");
                Action throwingObserver = () => throw new Exception("observer_secret");
                CloudServices.AccountConnectionDiagnostics.Changed += throwingObserver;
                CloudServices.AccountConnectionDiagnostics.Record(CloudServices.AccountConnectionDiagnostics.Lane.BackgroundLink, newer,
                    CloudServices.AccountConnectionDiagnostics.Stage.LinkRequest, CloudServices.AccountConnectionDiagnostics.Outcome.Started);
                CloudServices.AccountConnectionDiagnostics.Changed -= throwingObserver;
                Check(!CloudServices.AccountConnectionDiagnostics.Summary().Contains("observer_secret"), "Observer exception leaked or affected observation.");
                int read = CloudServices.AccountConnectionDiagnostics.Begin(CloudServices.AccountConnectionDiagnostics.Lane.StatusRead, CloudServices.AccountConnectionDiagnostics.Stage.IdentityRead);
                CloudServices.AccountConnectionDiagnostics.ReturnedId(read, true, true);
                Check(CloudServices.AccountConnectionDiagnostics.Summary().Contains("Returned ID matches session: yes"), "Current-session comparison missing.");
                CloudServices.AccountConnectionDiagnostics.ReturnedId(read - 1, true, false);
                Check(CloudServices.AccountConnectionDiagnostics.Summary().Contains("Returned ID matches session: yes"), "Stale comparison overwrote current evidence.");
                type.GetMethod("Reset", Flags).Invoke(null, null);
                int afterReset = CloudServices.AccountConnectionDiagnostics.Begin(CloudServices.AccountConnectionDiagnostics.Lane.StatusRead, CloudServices.AccountConnectionDiagnostics.Stage.IdentityRead);
                CloudServices.AccountConnectionDiagnostics.ReturnedId(read, true, true);
                Check(afterReset != read && CloudServices.AccountConnectionDiagnostics.Summary().Contains("not checked"), "Reset reused an old request identity.");
                foreach (var lane in (CloudServices.AccountConnectionDiagnostics.Lane[])Enum.GetValues(typeof(CloudServices.AccountConnectionDiagnostics.Lane)))
                {
                    int current = CloudServices.AccountConnectionDiagnostics.Begin(lane, CloudServices.AccountConnectionDiagnostics.Stage.CachedSessionRestore);
                    CloudServices.AccountConnectionDiagnostics.Failure(lane, current, new Unity.Services.Core.RequestFailedException(10003, "secret"));
                }
                var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                var preview = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(preview);
                try
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/AccountSettingsPanel.prefab");
                    var fixture = UnityEngine.Object.Instantiate(prefab);
                    fixture.SetActive(false);
                    var ui = fixture.GetComponent<UI.AccountSettingsPanel>();
                    var so = new SerializedObject(ui);
                    var label = (TMPro.TMP_Text)so.FindProperty("connectionDiagnosticsLabel").objectReferenceValue;
                    Check(label != null && !label.raycastTarget && label.textWrappingMode == TMPro.TextWrappingModes.Normal, "Diagnostic row missing or blocks taps.");
                    Check(!label.gameObject.activeSelf, "Diagnostic row is exposed by default in the prefab.");
                    fixture.SetActive(true);
                    var panel = (GameObject)so.FindProperty("panel").objectReferenceValue;
                    panel.SetActive(true);
                    typeof(UI.AccountSettingsPanel).GetMethod("UpdateConnectionDiagnostics", Flags).Invoke(ui, null);
                    typeof(UI.AccountSettingsPanel).GetMethod("FitCard", Flags).Invoke(ui, null);
                    var card = (RectTransform)so.FindProperty("card").objectReferenceValue;
                    Check(card.sizeDelta.y < 740, "Diagnostics exceed the portrait safe content height.");
                    Check(label.GetPreferredValues(label.text, label.rectTransform.rect.width, float.PositiveInfinity).y <= label.rectTransform.sizeDelta.y + 0.1f, "Diagnostic text clipped.");
                }
                finally
                {
                    UnityEngine.SceneManagement.SceneManager.SetActiveScene(active);
                    EditorSceneManager.CloseScene(preview, true);
                }
                string source = File.ReadAllText("Assets/Scripts/Services/AccountConnectionDiagnostics.cs");
                foreach (string forbidden in new[] { ".Message", ".LocalizedDescription", ".UserInfo", "PlayerPrefs.", "GetPlayerInfoAsync(", "SignInAnonymouslyAsync(", "LinkWith", "ClearSessionToken(", "ConfirmPurchase(", "RedeemAsync(" })
                    Check(!source.Contains(forbidden), "Diagnostic component contains forbidden access/action: " + forbidden);
                Check(source.IndexOf("if (!Enabled) return \"\";", StringComparison.Ordinal) < source.IndexOf("auth.AccessToken", StringComparison.Ordinal), "Release build can read token diagnostics.");
                string accountSource = File.ReadAllText("Assets/Scripts/Services/AccountService.cs");
                foreach (var call in new[] {
                    new { Text = "GKLocalPlayer.Authenticate()", Count = 1 },
                    new { Text = "LinkWithAppleGameCenterAsync(", Count = 1 },
                    new { Text = "SignInWithAppleGameCenterAsync(", Count = 1 },
                    new { Text = "GetPlayerInfoAsync()", Count = 4 },
                    new { Text = "player.FetchItems()", Count = 2 } })
                    Check(accountSource.Split(new[] { call.Text }, StringSplitOptions.None).Length - 1 == call.Count,
                        "Existing operation call sites changed: " + call.Text);
            }
            finally { foreach (var item in saved) item.Key.SetValue(null, item.Value); }
            foreach (string key in keys) Check(PlayerPrefs.HasKey(key) == existed[key] && PlayerPrefs.GetString(key, "") == values[key], "Persistent account/journal data changed.");
            Check(PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == noAds, "Legacy No Ads flag changed.");
            SessionState.SetBool("AccountConnectionDiagnosticsTests.Passed", true);
            Debug.Log("[AccountConnectionDiagnosticsTests] PASSED " + checks + " synthetic routing, redaction, stage and layout checks. No live network/native operations.");
        }
    }
}
