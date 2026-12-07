using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Unity.Services.DeploymentApi.Editor;

namespace CityBlocks.EditorTools
{
    internal static class CityBlocksAccountProductionActivation
    {
        internal const string ProjectId = "59df1639-a463-491f-8463-f5c8050ff1a0";
        internal static string ProductionId { get; private set; }
        private static Unity.Services.Apis.IAdminClient admin;
        [MenuItem("Tools/City Blocks/Cloud/Account Production Activation Preflight")]
        public static async void Preflight()
        {
            SessionState.SetString("CityBlocks.AccountProduction.Result", "RUNNING production preflight");
            try
            {
                await AuthorizeAsync();
                SessionState.SetString("CityBlocks.AccountProduction.EnvironmentId", ProductionId);
                Finish("PASS production target verified; project=" + ProjectId + "; environment=" + ProductionId + "; no data write or account operation.");
            }
            catch (Exception e) { Finish("BLOCKED " + e.Message); }
        }
        private sealed class ProductionEnvironment : Unity.Services.DeploymentApi.Editor.IEnvironmentProvider
        { public string Current => "1d180f4b-47aa-4b56-b5ce-92ac83466f57"; }
        private sealed class ProductionProject : Unity.Services.DeploymentApi.Editor.IProjectIdentifierProvider
        { public string ProjectId => CityBlocksAccountProductionActivation.ProjectId; }

        [MenuItem("Tools/City Blocks/Cloud/Activate Minimal Production Account Requests")]
        public static async void Activate()
        {
            SessionState.SetString("CityBlocks.AccountProduction.Result", "RUNNING approved production activation");
            var deployments = Unity.Services.DeploymentApi.Editor.Deployments.Instance;
            Unity.Services.DeploymentApi.Editor.IEnvironmentProvider priorEnvironment = null;
            Unity.Services.DeploymentApi.Editor.IProjectIdentifierProvider priorProject = null;
            try
            {
                await AuthorizeAsync();
                if (ProductionId != "1d180f4b-47aa-4b56-b5ce-92ac83466f57") throw new InvalidOperationException("Approved production ID changed.");
                var queue = await ReadQueueAsync();
                if (queue == null)
                {
                    var value = new System.Collections.Generic.Dictionary<string, object> { { "Version", 1 }, { "Requests", new object[0] } };
                    var written = await admin.CloudSaveData.SetPrivateCustomItem(ProjectId, ProductionId, "cityblocks_deletion_requests",
                        new Unity.Services.Apis.Admin.CloudSave.SetItemBody("requests", value));
                    if (!written.IsSuccessful) throw new InvalidOperationException("Production queue creation failed: HTTP " + written.StatusCode);
                    queue = await ReadQueueAsync();
                    SessionState.SetBool("CityBlocks.AccountProduction.QueueCreated", true);
                }
                if (queue == null || (int?)queue["Version"] != 1 || !(queue["Requests"] is JArray rows))
                    throw new InvalidOperationException("Production queue is not valid; existing contents were not overwritten.");
                int count = rows.Count;
                if (deployments.DeploymentWindow == null) EditorApplication.ExecuteMenuItem("Services/Deployment");
                else deployments.DeploymentWindow.OpenWindow();
                await Task.Yield();
                if (deployments.DeploymentWindow == null) throw new InvalidOperationException("Deployment Window is unavailable.");
                priorEnvironment = deployments.EnvironmentProvider; priorProject = deployments.ProjectIdProvider;
                deployments.EnvironmentProvider = new ProductionEnvironment();
                deployments.ProjectIdProvider = new ProductionProject();
                var deployed = await deployments.DeploymentWindow.Deploy(new[] { "Assets/CloudCode/CityBlocksAccounts.ccmr" });
                if (deployed.Deployed.Count != 1 || !deployed.Deployed[0].Path.EndsWith("CityBlocksAccounts.ccmr", StringComparison.Ordinal))
                    throw new InvalidOperationException("Account-only production deployment was not confirmed.");
                var metadata = await admin.CloudCodeModules.GetModule(ProjectId, ProductionId, "CityBlocksAccounts");
                if (!metadata.IsSuccessful) throw new InvalidOperationException("Account module read-back failed: HTTP " + metadata.StatusCode);
                var after = await ReadQueueAsync();
                if (after == null || ((JArray)after["Requests"]).Count != count)
                    throw new InvalidOperationException("Queue contents changed during activation; no request was submitted by this operation.");
                SessionState.SetBool("CityBlocks.AccountProduction.Deployed", true);
                Finish("PASS production account-request queue/module activated and read back; requests=" + count +
                    "; gameplay module not redeployed; no accounts deleted, requests submitted or purchase/coin operations.");
            }
            catch (Exception e) { Finish("BLOCKED " + e.Message); }
            finally
            {
                if (priorEnvironment != null) deployments.EnvironmentProvider = priorEnvironment;
                if (priorProject != null) deployments.ProjectIdProvider = priorProject;
            }
        }
        private static async Task<JObject> ReadQueueAsync()
        {
            var response = await admin.CloudSaveData.GetPrivateCustomItems(ProjectId, ProductionId, "cityblocks_deletion_requests",
                new System.Collections.Generic.List<string> { "requests" });
            if (!response.IsSuccessful)
            {
                if (response.StatusCode == 404) return null;
                throw new InvalidOperationException("Production queue read failed: HTTP " + response.StatusCode);
            }
            var item = response.Data.Results.SingleOrDefault(i => i.Key == "requests");
            if (item == null) return null;
            string json = item.Value is string value ? value : item.Value is JToken token
                ? token.Type == JTokenType.String ? (string)token : token.ToString(Newtonsoft.Json.Formatting.None)
                : Newtonsoft.Json.JsonConvert.SerializeObject(item.Value);
            return JObject.Parse(json);
        }

        private static async Task AuthorizeAsync()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || CloudProjectSettings.projectId != ProjectId)
                throw new InvalidOperationException("Approved project and Edit Mode are required.");
            var environments = Unity.Services.Core.Editor.Environments.EnvironmentsApi.Instance;
            await environments.RefreshAsync();
            environments.SetActiveEnvironment("production");
            if (environments.ActiveEnvironmentName != "production" || !environments.ActiveEnvironmentId.HasValue)
                throw new InvalidOperationException("Production environment could not be verified.");
            ProductionId = environments.ActiveEnvironmentId.Value.ToString();
            string token = await new Unity.Services.Core.Editor.AccessTokens().GetServicesGatewayTokenAsync();
            if (string.IsNullOrEmpty(token)) throw new InvalidOperationException("Editor authorization unavailable.");
            admin = Unity.Services.Apis.ApiService.CreateAdminClient();
            admin.Environment.Configuration.DefaultHeaders["Authorization"] = "Bearer " + token;
            admin.CloudSaveData.Configuration.DefaultHeaders["Authorization"] = "Bearer " + token;
            admin.CloudCodeModules.Configuration.DefaultHeaders["Authorization"] = "Bearer " + token;
            var response = await admin.Environment.GetEnvironment(ProjectId, ProductionId);
            if (!response.IsSuccessful) throw new InvalidOperationException("Production environment read failed: HTTP " + response.StatusCode);
            var data = JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(response.Data));
            var matches = data.DescendantsAndSelf().OfType<JObject>().Where(o => (string)o["name"] == "production" && (string)o["id"] == ProductionId).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("Production ID/name was not confirmed by the API.");
        }
        private static void Finish(string text)
        {
            SessionState.SetString("CityBlocks.AccountProduction.Result", text);
            if (text.StartsWith("BLOCKED")) Debug.LogWarning("[Account Activation] " + text); else Debug.Log("[Account Activation] " + text);
        }
    }
}
