using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Unity.Services.DeploymentApi.Editor;

namespace CityBlocks.EditorTools
{
    internal static class CityBlocksDeletionDevelopment
    {
        internal const string ProjectId = "59df1639-a463-491f-8463-f5c8050ff1a0";
        internal static string DevelopmentId { get; private set; }
        internal static Unity.Services.Apis.IAdminClient Admin { get; private set; }
        [MenuItem("Tools/City Blocks/Cloud/Deletion Development Preflight")]
        public static async void Preflight()
        {
            SessionState.SetString("CityBlocks.DeletionDev.Result", "RUNNING preflight");
            try
            {
                await InspectAsync();
                string result = "PASS development preflight; project=" + ProjectId + "; environment=" + DevelopmentId +
                    "; Editor deployment target verified; no game sign-in or data write.";
                SessionState.SetString("CityBlocks.DeletionDev.Result", result);
                Debug.Log("[Deletion Dev] " + result);
            }
            catch (Exception exception)
            {
                SessionState.SetString("CityBlocks.DeletionDev.Result", "BLOCKED " + exception.Message);
                Debug.LogWarning("[Deletion Dev] " + exception.Message);
            }
        }
        internal const string ModuleName = "CityBlocksDeletionDev";
        internal const string ReferencePath = "Assets/CloudCode/CityBlocksDeletionDev.ccmr";
        private const string QueueId = "cityblocks_deletion_requests";
        private const string QueueKey = "requests";
        private const string Prefix = "CityBlocks.DeletionDev.";

        [MenuItem("Tools/City Blocks/Cloud/Provision Deletion Development Queue")]
        public static async void Provision()
        {
            SessionState.SetString(Prefix + "Result", "RUNNING queue provisioning");
            try
            {
                await InspectAsync();
                var queue = await ReadQueueAsync();
                if (queue == null)
                {
                    var body = new Unity.Services.Apis.Admin.CloudSave.SetItemBody(QueueKey,
                        new System.Collections.Generic.Dictionary<string, object> { { "Version", 1 }, { "Requests", new object[0] } });
                    var write = await Admin.CloudSaveData.SetPrivateCustomItem(ProjectId, DevelopmentId, QueueId, body);
                    if (!write.IsSuccessful) throw new InvalidOperationException("Development queue creation failed: HTTP " + write.StatusCode);
                    queue = await ReadQueueAsync();
                    if (queue == null) throw new InvalidOperationException("Queue creation was not confirmed by read-back.");
                    SessionState.SetBool(Prefix + "QueueCreated", true);
                }
                RequireQueue(queue);
                Finish("PASS development queue ready; existing requests preserved; count=" + ((JArray)queue["Requests"]).Count);
            }
            catch (Exception e) { Finish("BLOCKED " + e.Message); }
        }

        [MenuItem("Tools/City Blocks/Cloud/Create Isolated Deletion Development Accounts")]
        public static async void CreateAccounts()
        {
            SessionState.SetString(Prefix + "Result", "RUNNING isolated account creation");
            try
            {
                await InspectAsync();
                RequireQueue(await ReadQueueAsync());
                SessionState.SetString(Prefix + "SafetySnapshot", SafetySnapshot());
                await CreateAccountAsync("A");
                await CreateAccountAsync("B");
                if (SafetySnapshot() != SessionState.GetString(Prefix + "SafetySnapshot", ""))
                    throw new InvalidOperationException("Current game state or save files changed unexpectedly; further testing stopped.");
                Finish("PASS isolated development accounts created; allowed=" + SessionState.GetString(Prefix + "A.Id", "") +
                    "; denied=" + SessionState.GetString(Prefix + "B.Id", "") + "; current runtime login/saves unchanged.");
            }
            catch (Exception e) { Finish("BLOCKED " + e.Message); }
        }
        private static async Task CreateAccountAsync(string label)
        {
            if (!string.IsNullOrEmpty(SessionState.GetString(Prefix + label + ".Token", ""))) return;
            var game = Unity.Services.Apis.ApiService.CreateGameClient();
            var response = await game.SignUpAnonymously(ProjectId, "development");
            if (!response.IsSuccessful) throw new InvalidOperationException("Disposable development signup failed: HTTP " + response.StatusCode);
            var data = JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(response.Data));
            string token = (string)(data["idToken"] ?? data["id_token"] ?? data["IdToken"]);
            string id = (string)(data["userId"] ?? data["user_id"] ?? data["UserId"]);
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(id)) throw new InvalidOperationException("Disposable signup returned no identity.");
            string payload = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
            var claims = JObject.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            if ((string)claims["project_id"] != ProjectId || !(claims["aud"] is JArray audiences) ||
                !audiences.Any(a => (string)a == "envId:" + DevelopmentId))
                throw new InvalidOperationException("Disposable identity did not authorize the approved development environment; no module calls permitted.");
            // SessionState survives assembly reload but is not a player preference/client asset. Never log these tokens.
            SessionState.SetString(Prefix + label + ".Token", token);
            SessionState.SetString(Prefix + label + ".Id", id);
        }
        internal static async Task<JObject> ReadQueueAsync()
        {
            var response = await Admin.CloudSaveData.GetPrivateCustomItems(ProjectId, DevelopmentId, QueueId,
                new System.Collections.Generic.List<string> { QueueKey });
            if (!response.IsSuccessful)
            {
                if (response.StatusCode == 404) return null;
                throw new InvalidOperationException("Development queue read failed: HTTP " + response.StatusCode);
            }
            var item = response.Data.Results.SingleOrDefault(i => i.Key == QueueKey);
            if (item == null) return null;
            string json = item.Value is string value ? value : item.Value is JToken token
                ? token.Type == JTokenType.String ? (string)token : token.ToString(Newtonsoft.Json.Formatting.None)
                : Newtonsoft.Json.JsonConvert.SerializeObject(item.Value);
            return JObject.Parse(json);
        }
        internal static void RequireQueue(JObject queue)
        {
            if (queue == null || (int?)queue["Version"] != 1 || !(queue["Requests"] is JArray rows) || rows.Count > 256)
                throw new InvalidOperationException("A valid existing development queue is required; it will not be overwritten.");
        }
        internal static string SafetySnapshot()
        {
            var text = new System.Text.StringBuilder();
            text.Append(Unity.Services.Core.UnityServices.State);
            if (Unity.Services.Core.UnityServices.State == Unity.Services.Core.ServicesInitializationState.Initialized)
            {
                var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                text.Append('|').Append(auth.Profile).Append('|').Append(auth.PlayerId).Append('|').Append(auth.IsSignedIn).Append('|').Append(auth.SessionTokenExists);
            }
            using (var sha = System.Security.Cryptography.SHA256.Create())
                foreach (string name in new[] { "level-progress.json", "level-progress.json.tmp", "SaveGameData", "SaveGameData.tmp", "ProgressionData", "ProgressionData.tmp" })
                {
                    string path = System.IO.Path.Combine(Application.persistentDataPath, name);
                    text.Append('|').Append(name).Append(':').Append(System.IO.File.Exists(path)
                        ? Convert.ToBase64String(sha.ComputeHash(System.IO.File.ReadAllBytes(path))) : "missing");
                }
            return text.ToString();
        }
        private static void Finish(string result)
        {
            SessionState.SetString(Prefix + "Result", result);
            if (result.StartsWith("BLOCKED")) Debug.LogWarning("[Deletion Dev] " + result);
            else Debug.Log("[Deletion Dev] " + result);
        }

        private sealed class FrozenEnvironment : Unity.Services.DeploymentApi.Editor.IEnvironmentProvider
        {
            private readonly string id;
            public FrozenEnvironment(string id) { this.id = id; }
            public string Current => id;
        }
        private sealed class FrozenProject : Unity.Services.DeploymentApi.Editor.IProjectIdentifierProvider
        { public string ProjectId => CityBlocksDeletionDevelopment.ProjectId; }

        [MenuItem("Tools/City Blocks/Cloud/Deploy Isolated Deletion Development Module")]
        public static async void DeployIsolated()
        {
            SessionState.SetString(Prefix + "Result", "RUNNING isolated development deployment");
            var deployments = Unity.Services.DeploymentApi.Editor.Deployments.Instance;
            Unity.Services.DeploymentApi.Editor.IEnvironmentProvider priorEnvironment = null;
            Unity.Services.DeploymentApi.Editor.IProjectIdentifierProvider priorProject = null;
            try
            {
                await InspectAsync();
                RequireQueue(await ReadQueueAsync());
                if (DevelopmentId != "d2bd855b-8d2a-415c-85cc-ce00b5220dd9") throw new InvalidOperationException("Development target changed; upload refused.");
                if (string.IsNullOrEmpty(SessionState.GetString(Prefix + "A.Id", ""))) throw new InvalidOperationException("Disposable test identity is missing.");
                priorEnvironment = deployments.EnvironmentProvider;
                priorProject = deployments.ProjectIdProvider;
                // Installed Cloud Code providers read these public interfaces for each request. Freeze both during the whole upload.
                deployments.EnvironmentProvider = new FrozenEnvironment(DevelopmentId);
                deployments.ProjectIdProvider = new FrozenProject();
                var deployed = await deployments.DeploymentWindow.Deploy(new[] { ReferencePath });
                if (deployed.Deployed.Count != 1 || !deployed.Deployed[0].Path.EndsWith("CityBlocksDeletionDev.ccmr", StringComparison.Ordinal))
                    throw new InvalidOperationException("The isolated module was not the sole confirmed deployment item.");
                var metadata = await Admin.CloudCodeModules.GetModule(ProjectId, DevelopmentId, ModuleName);
                if (!metadata.IsSuccessful) throw new InvalidOperationException("Development module read-back failed: HTTP " + metadata.StatusCode);
                SessionState.SetBool(Prefix + "Deployed", true);
                Finish("PASS isolated module deployed and read back in development: " + ModuleName + "; existing CityBlocks module not selected; production untouched.");
            }
            catch (Exception e) { Finish("BLOCKED " + e.Message); }
            finally
            {
                if (priorEnvironment != null) deployments.EnvironmentProvider = priorEnvironment;
                if (priorProject != null) deployments.ProjectIdProvider = priorProject;
            }
        }
        [Serializable] private sealed class RemoteCase
        {
            public string ProjectId;
            public string EnvironmentId;
            public string PlayerId;
            public string OperationId;
            public string RequestedAtUtc;
            public string DueAtUtc;
        }
        [Serializable] private sealed class RemoteReply
        { public string Status; public RemoteCase Request; }

        [MenuItem("Tools/City Blocks/Cloud/Verify Isolated Deletion Development Requests")]
        public static async void VerifyRequests()
        {
            SessionState.SetString(Prefix + "Result", "RUNNING live development request verification");
            try
            {
                await InspectAsync();
                if (!SessionState.GetBool(Prefix + "Deployed", false)) throw new InvalidOperationException("Isolated deployment is not confirmed.");
                string safety = SessionState.GetString(Prefix + "SafetySnapshot", "");
                if (string.IsNullOrEmpty(safety) || SafetySnapshot() != safety) throw new InvalidOperationException("Current login/save isolation no longer matches; test stopped.");
                var before = await ReadQueueAsync(); RequireQueue(before);
                int count = ((JArray)before["Requests"]).Count;
                var allowed = TestClient("A"); var denied = TestClient("B");
                string operation = SessionState.GetString(Prefix + "Operation", "");
                if (string.IsNullOrEmpty(operation)) { operation = Guid.NewGuid().ToString("N"); SessionState.SetString(Prefix + "Operation", operation); }
                var first = await Call(allowed, "RequestDeletionTest", operation);
                string owner = SessionState.GetString(Prefix + "A.Id", "");
                if (first.Status != "received" || first.Request == null || first.Request.PlayerId != owner || first.Request.ProjectId != ProjectId ||
                    first.Request.EnvironmentId != DevelopmentId || first.Request.OperationId != operation ||
                    DateTimeOffset.Parse(first.Request.DueAtUtc) != DateTimeOffset.Parse(first.Request.RequestedAtUtc).AddDays(3))
                    throw new InvalidOperationException("Live request did not return the exact owner/environment/reference and three-day receipt.");
                var repeat = await Call(allowed, "RequestDeletionTest", operation);
                var status = await Call(allowed, "ReadDeletionTest", operation);
                if (repeat.Status != "received" || status.Status != "received" || repeat.Request.OperationId != operation ||
                    repeat.Request.DueAtUtc != first.Request.DueAtUtc || status.Request.DueAtUtc != first.Request.DueAtUtc)
                    throw new InvalidOperationException("Live replay/status did not preserve the original reference/deadline.");
                var rejected = await Call(denied, "RequestDeletionTest", Guid.NewGuid().ToString("N"));
                var hidden = await Call(denied, "ReadDeletionTest", operation);
                var disabled = await Call(allowed, "RequestAccountDeletion", operation);
                if (rejected.Status != "unavailable" || rejected.Request != null || hidden.Status != "unavailable" || hidden.Request != null || disabled.Status != "unavailable")
                    throw new InvalidOperationException("Unlisted identity or globally disabled endpoint was not refused.");
                var after = await ReadQueueAsync(); RequireQueue(after);
                var cases = (JArray)after["Requests"];
                if (cases.Count != count + 1 || cases.OfType<JObject>().Count(o => (string)o["OperationId"] == operation && (string)o["PlayerId"] == owner) != 1)
                    throw new InvalidOperationException("Live queue did not contain exactly one new case after replay/denial checks.");
                if (SafetySnapshot() != safety) throw new InvalidOperationException("Current game login or save data changed; further testing stopped.");
                SessionState.SetBool(Prefix + "BackendVerified", true);
                SessionState.EraseString(Prefix + "A.Token"); SessionState.EraseString(Prefix + "B.Token");
                Finish("PASS live development receipt, exact 72-hour target, idempotency, status, unlisted-owner denial, global-off gate and queue read-back; current login/saves unchanged; disposable credentials cleared. Request=" + operation);
            }
            catch (Exception e) { Finish("BLOCKED " + e.Message); }
        }
        private static Unity.Services.Apis.IGameClient TestClient(string label)
        {
            string token = SessionState.GetString(Prefix + label + ".Token", "");
            if (string.IsNullOrEmpty(token)) throw new InvalidOperationException("Disposable credentials are no longer in Editor memory; no current-account fallback is permitted.");
            var client = Unity.Services.Apis.ApiService.CreateGameClient();
            client.SetAccessToken(token);
            client.CloudCode.Configuration.Timeout = 60; // First module call may cold-start; set once before the first test, never escalate retries.
            return client;
        }
        private static async Task<RemoteReply> Call(Unity.Services.Apis.IGameClient client, string function, string operation)
        {
            var args = new System.Collections.Generic.Dictionary<string, object> { { "operationId", operation } };
            if (function != "ReadDeletionTest") args["analyticsUserId"] = "";
            var response = await client.CloudCode.RunModule(ProjectId, ModuleName, function, new Unity.Services.Apis.CloudCode.RunModuleArguments(args));
            if (!response.IsSuccessful) throw new InvalidOperationException("Development function " + function + " failed: HTTP " + response.StatusCode);
            var reply = response.Data.Output.GetAs<RemoteReply>();
            if (reply == null) throw new InvalidOperationException("Development response was empty.");
            return reply;
        }

        internal static async Task InspectAsync()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Development preflight requires Edit Mode.");
            if (CloudProjectSettings.projectId != ProjectId) throw new InvalidOperationException("Linked project does not match approved CityBlocks project.");
            if (string.IsNullOrEmpty(CloudProjectSettings.accessToken)) throw new InvalidOperationException("Sign in to the Unity Editor before deployment.");
            var environments = Unity.Services.Core.Editor.Environments.EnvironmentsApi.Instance;
            await environments.RefreshAsync();
            environments.SetActiveEnvironment("development");
            if (environments.ActiveEnvironmentName != "development" || !environments.ActiveEnvironmentId.HasValue)
                throw new InvalidOperationException("A verified development environment is required; production is forbidden.");
            DevelopmentId = environments.ActiveEnvironmentId.Value.ToString();
            SessionState.SetString("CityBlocks.DeletionDev.EnvironmentId", DevelopmentId);
            string token = await new Unity.Services.Core.Editor.AccessTokens().GetServicesGatewayTokenAsync();
            if (string.IsNullOrEmpty(token)) throw new InvalidOperationException("Editor service authorization is unavailable.");
            Admin = Unity.Services.Apis.ApiService.CreateAdminClient();
            Admin.Environment.Configuration.DefaultHeaders["Authorization"] = "Bearer " + token;
            Admin.CloudSaveData.Configuration.DefaultHeaders["Authorization"] = "Bearer " + token;
            Admin.CloudCodeModules.Configuration.DefaultHeaders["Authorization"] = "Bearer " + token;
            var response = await Admin.Environment.GetEnvironment(ProjectId, DevelopmentId);
            if (!response.IsSuccessful) throw new InvalidOperationException("Environment authorization/read failed: HTTP " + response.StatusCode + ". No cloud state changed.");
            var json = JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(response.Data));
            var matches = json.DescendantsAndSelf().OfType<JObject>().Where(o => (string)o["name"] == "development").ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("Development environment identity was not confirmed by the admin API.");
            string id = (string)matches[0]["id"];
            if (id != DevelopmentId) throw new InvalidOperationException("Environment ID mismatch; deployment forbidden.");
            var deployments = Unity.Services.DeploymentApi.Editor.Deployments.Instance;
            if (deployments.DeploymentWindow == null) EditorApplication.ExecuteMenuItem("Services/Deployment");
            else deployments.DeploymentWindow.OpenWindow();
            await Task.Yield();
            if (deployments.EnvironmentProvider == null || deployments.EnvironmentProvider.Current != DevelopmentId ||
                deployments.ProjectIdProvider == null || deployments.ProjectIdProvider.ProjectId != ProjectId)
                throw new InvalidOperationException("Native Deployment Window target is not the approved development project/environment.");
        }
    }
}
