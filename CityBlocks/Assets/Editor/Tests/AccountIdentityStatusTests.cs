using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class AccountIdentityStatusTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static int checks;
        private sealed class ReadRun
        {
            internal Task Task;
            internal Action<object> Complete;
            internal Action Fail;
            internal Action Timeout;
            internal Func<int> Reads;
            internal object Result() { Task.GetAwaiter().GetResult(); return Task.GetType().GetProperty("Result").GetValue(Task); }
        }
        private static void Check(bool value, string message)
        { if (!value) throw new Exception(message); checks++; }
        private static object Facts(string owner, bool gameCenter, bool apple) => Activator.CreateInstance(
            typeof(CloudServices.AccountService).GetNestedType("IdentityFacts", Flags), Flags, null,
            new object[] { owner, gameCenter, apple }, null);
        private static ReadRun Begin(string owner, Func<bool> current, object facts, bool delayed = false)
        {
            var type = facts.GetType();
            return (ReadRun)typeof(AccountIdentityStatusTests).GetMethod("BeginTyped", Flags).MakeGenericMethod(type)
                .Invoke(null, new object[] { owner, current, facts, delayed });
        }
        private static ReadRun BeginTyped<T>(string owner, Func<bool> current, object facts, bool delayed)
        {
            var remote = new TaskCompletionSource<T>();
            var timeout = new TaskCompletionSource<bool>();
            int reads = 0;
            Func<Task<T>> read = () => { reads++; return remote.Task; };
            if (!delayed) remote.SetResult((T)facts);
            var task = (Task)typeof(CloudServices.AccountService).GetMethod("ReadIdentityGuardedAsync", Flags)
                .Invoke(null, new object[] { owner, current, read, timeout.Task });
            return new ReadRun { Task = task, Reads = () => reads, Complete = value => remote.SetResult((T)value),
                Fail = () => remote.SetException(new Exception("Synthetic identity read failure")), Timeout = () => timeout.SetResult(true) };
        }
        private static string[] Describe(CloudServices.AccountService.IdentityReadState state, bool pending,
            bool gameCenter, bool apple, CloudServices.AccountService.GameCenterStatus native)
        {
            object[] args = { state, pending, gameCenter, apple, native, null, null };
            typeof(UI.AccountSettingsPanel).GetMethod("DescribeIdentity", Flags).Invoke(null, args);
            return new[] { (string)args[5], (string)args[6] };
        }

        [MenuItem("Tools/City Blocks/Tests/Account Identity Status Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run in Edit Mode.");
            SessionState.SetBool("AccountIdentityStatusTests.Passed", false);
            checks = 0;
            string[] keys = { "cityblocks_account_kind", "cityblocks_signin_choice", "cityblocks_iap_recovery_v1", "cityblocks_step35_starter_probe_v1" };
            string[] values = Array.ConvertAll(keys, key => PlayerPrefs.GetString(key, ""));
            bool[] existed = Array.ConvertAll(keys, key => PlayerPrefs.HasKey(key));
            int legacyNoAds = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            object facts = Facts("A", true, false);
            var matching = Begin("A", () => true, facts);
            object result = matching.Result();
            Check(result != null && (bool)result.GetType().GetField("GameCenterLinked", Flags).GetValue(result), "Matching Game Center fact rejected.");
            Check(matching.Reads() == 1, "Read invoked more than once.");
            Check(Begin("A", () => true, Facts("B", true, true)).Result() == null, "Wrong server player accepted.");
            var stale = Begin("A", () => false, facts);
            Check(stale.Result() == null && stale.Reads() == 0, "Stale request performed a read.");
            Check(Begin("", () => true, facts).Result() == null, "Missing owner accepted.");
            var unlinked = Begin("A", () => true, Facts("A", false, false));
            result = unlinked.Result();
            Check(result != null && !(bool)result.GetType().GetField("GameCenterLinked", Flags).GetValue(result), "Unlinked result converted into native ownership.");
            var apple = Begin("A", () => true, Facts("A", false, true));
            result = apple.Result();
            Check(result != null && (bool)result.GetType().GetField("AppleLinked", Flags).GetValue(result), "Apple fact lost.");
            int revision = 1;
            string owner = "A";
            var changed = Begin("A", () => owner == "A" && revision == 1, facts, true);
            Check(!changed.Task.IsCompleted, "Deferred server response did not wait.");
            owner = "B"; revision++; owner = "A"; revision++;
            changed.Complete(facts);
            Check(changed.Result() == null, "A-B-A response accepted.");
            string environment = "development";
            var env = Begin("A", () => environment == "development", facts, true);
            environment = "production";
            env.Complete(facts);
            Check(env.Result() == null, "Wrong-environment response accepted.");
            bool connected = true;
            var offline = Begin("A", () => connected, facts, true);
            connected = false; offline.Complete(facts);
            Check(offline.Result() == null, "Response accepted after losing availability.");
            var failed = Begin("A", () => true, facts, true);
            failed.Fail(); Check(failed.Result() == null, "Failed read accepted.");
            var timed = Begin("A", () => true, facts, true);
            timed.Timeout(); Check(timed.Result() == null, "Timed-out read accepted.");
            timed.Complete(facts); Check(timed.Result() == null && timed.Reads() == 1, "Late response applied or automatically retried.");

            foreach (var state in new[] { CloudServices.AccountService.IdentityReadState.NotChecked,
                CloudServices.AccountService.IdentityReadState.Checking, CloudServices.AccountService.IdentityReadState.Unavailable })
            {
                var labels = Describe(state, false, false, false, CloudServices.AccountService.GameCenterStatus.Authenticated);
                Check(!labels[0].Contains("Guest") && !labels[0].Contains("link verified"), "Unresolved identity presented as Guest or verified.");
                Check(labels[1].Contains("Device Game Center is authenticated"), "Native authentication omitted or mistaken for Unity link proof.");
            }
            Check(Describe(CloudServices.AccountService.IdentityReadState.NotChecked, true, false, false,
                CloudServices.AccountService.GameCenterStatus.Pending)[0].Contains("pending"), "Pending status missing.");
            Check(Describe(CloudServices.AccountService.IdentityReadState.Verified, false, true, false,
                CloudServices.AccountService.GameCenterStatus.Failed)[0] == "Game Center link verified", "Server link incorrectly depends on native banner.");
            Check(Describe(CloudServices.AccountService.IdentityReadState.Verified, false, false, false,
                CloudServices.AccountService.GameCenterStatus.Authenticated)[0] == "No Apple/Game Center link", "Native sign-in converted into server link proof.");
            Check(Describe(CloudServices.AccountService.IdentityReadState.Verified, false, false, true,
                CloudServices.AccountService.GameCenterStatus.Authenticated)[0] == "Apple link verified", "Apple-only result incorrect.");

            var reconnectPolicy = typeof(UI.AccountSettingsPanel).GetMethod("ShouldRefreshAfterReconnect", Flags);
            int eligibleStates = 0;
            for (int mask = 0; mask < 64; mask++)
            {
                bool wasOnline = (mask & 1) != 0;
                bool online = (mask & 2) != 0;
                bool panelOpen = (mask & 4) != 0;
                bool accountBusy = (mask & 8) != 0;
                bool refreshBusy = (mask & 16) != 0;
                bool canRead = (mask & 32) != 0;
                bool expected = !wasOnline && online && panelOpen && !accountBusy && !refreshBusy && canRead;
                bool actual = (bool)reconnectPolicy.Invoke(null, new object[] { wasOnline, online, panelOpen, accountBusy, refreshBusy, canRead });
                Check(actual == expected, "Reconnect refresh gate mismatch: " + mask);
                if (actual) eligibleStates++;
            }
            Check(eligibleStates == 1, "Reconnect refresh accepts more than the single eligible state.");
            bool observedOnline = true;
            int reconnectReads = 0;
            foreach (bool nextOnline in new[] { false, false, true, true, true })
            {
                if ((bool)reconnectPolicy.Invoke(null, new object[] { observedOnline, nextOnline, true, false, false, true })) reconnectReads++;
                observedOnline = nextOnline;
            }
            Check(reconnectReads == 1, "Repeated online/offline notifications permit duplicate automatic reads.");
            string panelSource = File.ReadAllText("Assets/Scripts/UI/AccountSettingsPanel.cs");
            int reconnectStart = panelSource.IndexOf("private void OnConnectivityChanged(bool online)", StringComparison.Ordinal);
            int reconnectEnd = panelSource.IndexOf("private void OnSessionChanged", reconnectStart, StringComparison.Ordinal);
            string reconnectBody = panelSource.Substring(reconnectStart, reconnectEnd - reconnectStart);
            Check(reconnectBody.Contains("lastKnownOnline = online;") && reconnectBody.Contains("if (!open) return;"),
                "Connectivity history is not tracked while Settings is closed.");
            Check(reconnectBody.Contains("ShouldRefreshAfterReconnect(") && reconnectBody.Contains("AccountService.CanRefreshAccountStatus") &&
                reconnectBody.Split(new[] { "OnRefreshStatusClicked()" }, StringSplitOptions.None).Length == 2,
                "Reconnect does not reuse exactly one guarded manual refresh entry point.");
            foreach (string forbidden in new[] { "SignIn", "Authenticate", "LinkWith", "SwitchAsync", "SignOut", "PlayerWallet", "PurchaseRecovery", "GetPlayerInfoAsync", "Task.Delay", "while (" })
                Check(!reconnectBody.Contains(forbidden), "Reconnect handler adds an unauthorized operation or retry: " + forbidden);

            var busyField = typeof(CloudServices.AccountService).GetField("identityReadBusy", Flags);
            bool savedBusy = (bool)busyField.GetValue(null);
            try
            {
                busyField.SetValue(null, true);
                Check(CloudServices.AccountService.RefreshAccountStatusAsync().GetAwaiter().GetResult() ==
                    CloudServices.AccountService.IdentityReadState.Checking, "Concurrent refresh initiated another request.");
            }
            finally { busyField.SetValue(null, savedBusy); }
            string source = File.ReadAllText("Assets/Scripts/Services/AccountService.cs");
            int start = source.IndexOf("public static async Task<IdentityReadState> RefreshAccountStatusAsync()", StringComparison.Ordinal);
            int end = source.IndexOf("private static void NotifyIdentityReadChanged()", start, StringComparison.Ordinal);
            string readBody = source.Substring(start, end - start);
            foreach (string forbidden in new[] { "SignInAnonymouslyAsync(", "SignInWithApple", ".SignOut(", "ClearSessionToken(",
                "StartGameCenter(", "LinkWith", "SwitchAsync(", "SetKind(", "PlayerPrefs.", "PlayerWallet.", "ApplePurchaseRecovery.", "ConfirmPurchase(" })
                Check(!readBody.Contains(forbidden), "Read-only action contains mutation: " + forbidden);
            Check(readBody.Contains("GetPlayerInfoAsync()") && readBody.Contains("session == SessionRevision") &&
                readBody.Contains("environment == CloudBootstrap.EnvironmentName"), "Read lacks current-owner/session/environment guard.");
            for (int i = 0; i < keys.Length; i++) Check(PlayerPrefs.HasKey(keys[i]) == existed[i] && PlayerPrefs.GetString(keys[i], "") == values[i], "Persistent account/journal data changed.");
            Check(PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacyNoAds, "Legacy entitlement changed.");
            SessionState.SetBool("AccountIdentityStatusTests.Passed", true);
            Debug.Log("[AccountIdentityStatusTests] PASSED " + checks + " synthetic checks. No live sign-in, native authentication, links, switches, purchases or grants.");
        }
    }
}
