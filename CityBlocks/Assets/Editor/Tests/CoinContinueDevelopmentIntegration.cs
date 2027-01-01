using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class CoinContinueDevelopmentIntegration
    {
        private const string Project = "59df1639-a463-491f-8463-f5c8050ff1a0";
        private const string Environment = "d2bd855b-8d2a-415c-85cc-ce00b5220dd9";
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
        private static bool busy;
        private static string ReportKey = "CityBlocks.ContinueDevelopment.Result";

        [Serializable]
        private sealed class Intent
        {
            public string owner;
            public string environment;
            public string attempt;
            public int applied;
            public int pending;
        }

        [MenuItem("Tools/City Blocks/Tests/Continue Development Module Readback")]
        public static async void Audit()
        {
            if (busy) return;
            busy = true;
            SessionState.SetString(ReportKey, "RUNNING module readback");
            try
            {
                var deploymentType = Type.GetType("Unity.Services.DeploymentApi.Editor.Deployments, Unity.Services.DeploymentApi", true);
                var deployments = deploymentType.GetProperty("Instance").GetValue(null);
                var projectProvider = deploymentType.GetProperty("ProjectIdProvider").GetValue(deployments);
                var environmentProvider = deploymentType.GetProperty("EnvironmentProvider").GetValue(deployments);
                Require((string)projectProvider.GetType().GetProperty("ProjectId").GetValue(projectProvider) == Project &&
                    (string)environmentProvider.GetType().GetProperty("Current").GetValue(environmentProvider) == Environment,
                    "Deployment target is not CityBlocks development.");
                object client = null;
                foreach (var provider in (IEnumerable)deployments.GetType().GetProperty("DeploymentProviders").GetValue(deployments))
                {
                    if (!provider.GetType().Name.Contains("ModuleReference")) continue;
                    var command = provider.GetType().GetProperty("DeployCommand").GetValue(provider);
                    var handler = command.GetType().GetField("m_CloudCodeDeploymentHandler", Flags).GetValue(command);
                    client = handler.GetType().GetField("m_Client", Flags).GetValue(handler);
                }
                Require(client != null, "Module admin client unavailable.");
                await (Task)client.GetType().GetMethod("UpdateToken", Flags).Invoke(client, null);
                var low = client.GetType().GetField("m_Client", Flags).GetValue(client);
                var get = low.GetType().GetMethod("GetModuleAsync");
                var request = Activator.CreateInstance(get.GetParameters()[0].ParameterType, new object[] { Project, Environment, "CityBlocks" });
                var task = (Task)get.Invoke(low, new object[] { request, null });
                await task;
                var response = task.GetType().GetProperty("Result").GetValue(task);
                Require(Convert.ToInt32(response.GetType().GetProperty("Status").GetValue(response)) == 200, "Module readback did not return HTTP 200.");
                var model = response.GetType().GetProperty("Result").GetValue(response);
                var url = (string)model.GetType().GetProperty("SignedDownloadURL").GetValue(model);
                using (var web = UnityEngine.Networking.UnityWebRequest.Get(url))
                {
                    web.timeout = 30;
                    var operation = web.SendWebRequest();
                    while (!operation.isDone) await Task.Yield();
                    Require(web.result == UnityEngine.Networking.UnityWebRequest.Result.Success, "Remote module download failed.");
                    using (var stream = new MemoryStream(web.downloadHandler.data))
                    using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                    {
                        var entry = zip.Entries.SingleOrDefault(e => Path.GetFileName(e.FullName) == "CityBlocks.dll");
                        Require(entry != null, "Remote archive does not contain CityBlocks.dll.");
                        byte[] remote;
                        using (var source = entry.Open()) using (var buffer = new MemoryStream()) { source.CopyTo(buffer); remote = buffer.ToArray(); }
                        string local = Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                            "CityBlocksCCM/CityBlocks/bin/Release/net9.0/linux-x64/CityBlocks.dll");
                        Require(File.Exists(local), "Local deployment assembly missing.");
                        using (var sha = SHA256.Create())
                            Require(sha.ComputeHash(remote).SequenceEqual(sha.ComputeHash(File.ReadAllBytes(local))), "Remote assembly differs from the last local deployment build.");
                        SessionState.SetBool("CityBlocks.ContinueDevelopment.ModuleMatched", true);
                        SessionState.SetString(ReportKey, "PASS: HTTP 200; deployed CityBlocks.dll SHA-256 matches local linux-x64 deployment assembly. No redeployment needed.");
                    }
                }
            }
            catch (Exception exception) { SessionState.SetBool("CityBlocks.ContinueDevelopment.ModuleMatched", false); Fail(exception); }
            finally { busy = false; }
        }

        [MenuItem("Tools/City Blocks/Tests/Continue Development Player Checks (Spends Coins)")]
        public static async void Run()
        {
            if (busy) return;
            busy = true;
            SessionState.SetString(ReportKey, "RUNNING player checks");
            string report = "";
            try
            {
                Require(EditorApplication.isPlaying, "Press Play in MainMenu before running player checks. No SDK initialization or spend was attempted.");
                Require(SessionState.GetBool("CityBlocks.ContinueDevelopment.ModuleMatched", false), "Read back the deployed module first.");
                Require(CloudServices.CloudBootstrap.EnvironmentName == "development", "Development only.");
                if (Unity.Services.Core.UnityServices.State == Unity.Services.Core.ServicesInitializationState.Uninitialized)
                {
                    var options = new Unity.Services.Core.InitializationOptions();
                    Unity.Services.Core.Environments.EnvironmentsOptionsExtensions.SetEnvironmentName(options, "development");
                    Unity.Services.Authentication.AuthenticationExtensions.SetProfile(options, "development");
                    await Unity.Services.Core.UnityServices.InitializeAsync(options);
                }
                var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                Require(auth.Profile == "development", "Existing SDK profile is not development; no switch performed.");
                if (!auth.IsSignedIn)
                {
                    Require(auth.SessionTokenExists, "No retained development session. Test refuses to create an account.");
                    await CloudServices.AccountService.SignInAsync();
                }
                Require(CloudServices.CloudBootstrap.IsSignedIn, "Retained session could not be restored.");
                string payload = auth.AccessToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
                payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
                var claims = Newtonsoft.Json.Linq.JObject.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
                var audiences = (claims["aud"] as Newtonsoft.Json.Linq.JArray)?.Select(a => (string)a).Where(a => a != null && a.StartsWith("envId:")).ToArray();
                Require(auth.Profile == "development" && (string)claims["project_id"] == Project && audiences != null && audiences.Length == 1 && audiences[0] == "envId:" + Environment,
                    "Actual authentication routing is not development.");
                string owner = CloudServices.AccountService.PlayerId;
                long revision = CloudServices.AccountService.SessionRevision;
                void Current() => Require(CloudServices.AccountService.PlayerId == owner && CloudServices.AccountService.SessionRevision == revision && CloudServices.CloudBootstrap.IsSignedIn,
                    "Session changed; test stopped without retrying spends.");
                var call = typeof(CloudServices.CloudFunctions).GetMethod("ContinueRequestAsync", Flags);
                async Task<CloudServices.CloudFunctions.CoinContinueResponse> Request(bool status, string attempt, int index)
                {
                    Current();
                    var answer = await (Task<CloudServices.CloudFunctions.CoinContinueResponse>)call.Invoke(null, new object[] { status, attempt, index, owner, revision, "development" });
                    Current();
                    Require(answer != null, "Endpoint result unavailable. Pending test intent retained; no automatic spend retry.");
                    return answer;
                }
                string path = Path.Combine(Application.persistentDataPath, "cityblocks_development_continue_test_v1.json");
                var intent = File.Exists(path) ? JsonUtility.FromJson<Intent>(File.ReadAllText(path)) : new Intent { owner = owner, environment = "development", attempt = Guid.NewGuid().ToString("N") };
                Require(intent != null && intent.owner == owner && intent.environment == "development", "Test intent belongs to a different account; preserved unchanged.");
                void Save()
                {
                    string temp = path + ".tmp";
                    File.WriteAllText(temp, JsonUtility.ToJson(intent, true));
                    if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
                }
                Save();
                var invalid = await Request(false, "invalid-development-test", 1);
                Require(invalid.Status == "invalid", "BuyContinue invalid-input guard failed.");
                report += "PASS actual development routing; BuyContinue endpoint/invalid-input guard.\n";
                var before = await CloudServices.CloudFunctions.BootstrapAsync(); Current();
                Require(before != null, "Could not read current wallet.");
                long balance = before.Coins;
                report += "Starting development coins=" + balance + ". No top-ups or migration payload submitted.\n";
                var match = typeof(Gameplay.LevelSession).GetMethod("ContinueProofMatches", Flags);
                var apply = typeof(Gameplay.LevelSession).GetMethod("TryApplyCoinContinueProof", Flags);
                for (int index = intent.applied + 1; index <= 3; index++)
                {
                    bool recovering = intent.pending > 0;
                    Require(!recovering || intent.pending == index, "Unexpected pending test index; retained.");
                    CloudServices.CloudFunctions.CoinContinueResponse proof;
                    if (recovering) proof = await Request(true, intent.attempt, index);
                    else
                    {
                        var missing = await Request(true, intent.attempt, index);
                        Require(missing.Status == "not_found", "Unexpected existing server receipt; no spend submitted.");
                        intent.pending = index; Save(); // Durable test intent before any real debit.
                        proof = await Request(false, intent.attempt, index);
                    }
                    if (proof.Status == "insufficient")
                    {
                        Require(proof.AttemptId == intent.attempt && proof.ContinueIndex == index && proof.Cost == Gameplay.LevelSession.CoinContinueCost(index) && proof.BalanceAfter < proof.Cost,
                            "Insufficient-funds response mismatch.");
                        intent.pending = 0; Save();
                        var afterInsufficient = await CloudServices.CloudFunctions.BootstrapAsync(); Current();
                        Require(afterInsufficient != null && afterInsufficient.Coins == balance, "Insufficient request changed wallet.");
                        report += "PASS insufficient-funds at index " + index + "; balance unchanged. Higher-cost spends not run without funds.\n";
                        break;
                    }
                    Require((bool)match.Invoke(null, new object[] { proof, intent.attempt, index }), "Continue not applied/validated; pending intent retained. No blind retry.");
                    // Discard the successful return value and recover from a separate status request, simulating response loss.
                    var statusProof = await Request(true, intent.attempt, index);
                    Require((bool)match.Invoke(null, new object[] { statusProof, intent.attempt, index }), "Read-only recovery did not return applied proof.");
                    var after = await CloudServices.CloudFunctions.BootstrapAsync(); Current();
                    Require(after != null && (recovering || after.Coins == balance - proof.Cost), "Wallet delta does not match one debit.");
                    var run = new Gameplay.LevelRunData
                    {
                        attemptId = intent.attempt, pendingContinueIndex = index, continuesUsed = index - 1, movesRemaining = 0,
                        pendingContinueOwner = owner, pendingContinueEnvironment = "development", failurePending = true,
                        failedObjective = "moves_limit", board = new System.Collections.Generic.List<Vector3> { new Vector3(1, 2, 3) }, score = 500, queueIndex = 7
                    };
                    Require((bool)apply.Invoke(null, new object[] { run, statusProof }) && run.movesRemaining == 10 && run.continuesUsed == index && !run.failurePending,
                        "Server proof did not grant ten fixture moves.");
                    Require(!(bool)apply.Invoke(null, new object[] { run, statusProof }) && run.movesRemaining == 10 && run.score == 500 && run.queueIndex == 7 && run.board[0] == new Vector3(1, 2, 3),
                        "Duplicate proof or board preservation failed.");
                    intent.applied = index; intent.pending = 0; Save();
                    balance = after.Coins;
                    report += "PASS index=" + index + " cost=" + proof.Cost + " balance=" + balance + "; status-only response-loss recovery, +10 fixture moves, duplicate rejection, same board/score/queue.\n";
                }
                SessionState.SetString(ReportKey, report + "DONE. Actual gameplay save untouched. UI interaction, real offline interruption and relaunch remain separate runtime checks.");
            }
            catch (Exception exception) { SessionState.SetString(ReportKey, report + "STOPPED: " + exception.GetBaseException().Message); }
            finally
            {
                Debug.Log("[Continue Development] " + SessionState.GetString(ReportKey, "No result"));
                busy = false;
            }
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        private static void Fail(Exception exception) => SessionState.SetString(ReportKey, "FAILED: " + exception.GetBaseException().Message);
    }
}
