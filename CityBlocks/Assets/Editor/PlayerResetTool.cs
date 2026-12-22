using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CloudServices;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTools
{
    /// <summary>
    /// One action: start over as a brand-new development player, earn the real server rewards for every
    /// earlier campaign level, then start the selected level as a first attempt.
    /// </summary>
    public sealed class PlayerResetToolWindow : EditorWindow
    {
        private int position = 1;

        [MenuItem("Tools/Player Test Tool", false, 10)]
        [MenuItem("Tools/City Blocks/Player Test Tool", false, 10)]
        private static void Open() => GetWindow<PlayerResetToolWindow>("Player Test Tool").minSize = new Vector2(320, 300);

        private void OnEnable() => titleContent = new GUIContent("Player Test Tool");

        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            bool blocked = PlayerResetTool.Busy || PowerUpTestGrant.Busy || EditorApplication.isPlayingOrWillChangePlaymode && !Application.isPlaying || EditorApplication.isCompiling;
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Reset Player", EditorStyles.boldLabel);
            if (!LevelCatalog.IsReady(out string error))
                EditorGUILayout.HelpBox(error, MessageType.Error);
            else
            {
                var catalog = LevelCatalog.Definition;
                position = Mathf.Clamp(position, 1, catalog.Count);
                position = EditorGUILayout.IntSlider("Level", position, 1, catalog.Count);
                EditorGUILayout.LabelField(" ", catalog.GetByPosition(position).name, EditorStyles.miniLabel);
                EditorGUILayout.Space(4);
                using (new EditorGUI.DisabledScope(blocked))
                {
                    if (GUILayout.Button($"Reset to New Player and Play Level {position}", GUILayout.Height(36)))
                    {
                        try { PlayerResetTool.Start(position); }
                        catch (Exception exception) { EditorUtility.DisplayDialog("Player Test Tool", exception.Message, "OK"); }
                        GUIUtility.ExitGUI();
                    }
                }
                string status = PlayerResetTool.Status;
                if (!string.IsNullOrEmpty(status))
                    EditorGUILayout.HelpBox(status, status.StartsWith("Failed", StringComparison.Ordinal) ? MessageType.Error : MessageType.Info);
            }

            EditorGUILayout.Space(12);
            EditorGUILayout.LabelField("Power-Ups", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(blocked))
            {
                if (GUILayout.Button(PowerUpTestGrant.Busy ? "Granting…" : "Give 10 of Every Power-Up", GUILayout.Height(32)))
                    PowerUpTestGrant.Start();
            }
            string grantStatus = PowerUpTestGrant.Status;
            if (!string.IsNullOrEmpty(grantStatus))
                EditorGUILayout.HelpBox(grantStatus, grantStatus.StartsWith("Failed", StringComparison.Ordinal) ? MessageType.Error : MessageType.Info);
        }
    }

    /// <summary>One-click +10 of each power-up for the signed-in development player (server refuses other environments).</summary>
    public static class PowerUpTestGrant
    {
        private const string PendingKey = "CityBlocks.PowerUpGrant.Pending";
        private const string StatusKey = "CityBlocks.PowerUpGrant.Status";

        public static bool Busy => SessionState.GetBool(PendingKey, false);
        public static string Status => SessionState.GetString(StatusKey, "");
        private static void Report(string message) { SessionState.SetString(StatusKey, message); Debug.Log("[PowerUpGrant] " + message); }

        public static void Start()
        {
            SessionState.SetBool(PendingKey, true);
            if (Application.isPlaying) { Grant(); return; }
            Report("Entering Play Mode to sign in…");
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        private static void Register()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (!Busy) return;
            if (change == PlayModeStateChange.EnteredPlayMode) Grant();
            else if (change == PlayModeStateChange.EnteredEditMode) { SessionState.EraseBool(PendingKey); Report("Failed: Play Mode stopped before the grant finished."); }
        }

        private static async void Grant()
        {
            try
            {
                Report("Granting +10 of every power-up…");
                for (float until = Time.realtimeSinceStartup + 60f; !CloudBootstrap.IsSignedIn; await Task.Delay(250))
                    if (!Application.isPlaying || Time.realtimeSinceStartup > until) throw new InvalidOperationException("Sign-in did not finish. Check your connection.");
                if (CloudBootstrap.EnvironmentName != "development") throw new InvalidOperationException("The Editor must use the development environment.");
                if (!await PlayerWallet.RefreshAsync()) throw new InvalidOperationException("Could not read the player's wallet.");
                Dictionary<string, long> balances = null;
                for (int attempt = 0; attempt < 10 && balances == null; attempt++)
                {
                    if (!Application.isPlaying) throw new InvalidOperationException("Play Mode stopped.");
                    var result = await Unity.Services.CloudCode.CloudCodeService.Instance.CallModuleEndpointAsync<GrantResult>(
                        CloudFunctions.ModuleName, "GrantTestPowerUps");
                    if (result?.Status == "applied") balances = result.BalancesAfter;
                    else if (result?.Status == "unavailable") throw new InvalidOperationException("The server only allows this in development.");
                    else if (result?.Status == "pending") throw new InvalidOperationException("The grant is uncertain; it was not retried. Reset to a new player to continue testing.");
                    else await Task.Delay(1500); // Busy: another reward is finishing.
                }
                if (balances == null) throw new InvalidOperationException("The server did not confirm the grant.");
                await PlayerWallet.RefreshAsync();
                foreach (var ui in UnityEngine.Object.FindObjectsByType<UI.LevelRulesUI>(FindObjectsInactive.Exclude)) ui.Refresh();
                Report("Added 10 of each: " + string.Join(", ", balances.Select(pair => pair.Key + " " + pair.Value)));
            }
            catch (Unity.Services.CloudCode.CloudCodeException exception) { Report("Failed: deploy the latest CityBlocks module to development (" + exception.Reason + ")."); }
            catch (Exception exception) { Report("Failed: " + exception.Message); }
            finally { SessionState.EraseBool(PendingKey); }
        }

        private sealed class GrantResult
        {
            public string Status;
            public Dictionary<string, long> BalancesAfter;
        }
    }

    public static class PlayerResetTool
    {
        private const string MainMenuScene = "Assets/Scenes/MainMenu.unity";
        private const string PendingKey = "CityBlocks.PlayerReset.Position";
        private const string StatusKey = "CityBlocks.PlayerReset.Status";
        private const string Environment = "development";
        private const int WelcomeLevelId = 6;

        // Player-specific or development-only keys. Consent, purchase evidence and deletion receipts are preserved.
        private static readonly string[] PrefsToDelete =
        {
            "cityblocks_account_kind", "cityblocks_signin_choice", "cityblocks_wallet_cache", "cityblocks_no_ads_cloud_v1_development",
            "cityblocks_daily_server_cache", "cityblocks_daily_legacy_owner", "cityblocks_level_reward_queue",
            "cityblocks_progress_owner_development", "cityblocks_progress_journal_development", "cityblocks_endless_attempt",
            "cityblocks_powerup_legacy_owner"
        };
        private static readonly string[] AuthPrefs = { "session_token", "player_id", "player_name", "access_token" };
        private static readonly string[] SaveFiles = { "level-progress.json", "level-progress.json.tmp", "SaveGameData", "ProgressionData", "daily-login-streak.json" };

        public static bool Busy => SessionState.GetInt(PendingKey, 0) > 0;
        public static string Status => SessionState.GetString(StatusKey, "");
        private static void Report(string message) { SessionState.SetString(StatusKey, message); Debug.Log("[PlayerReset] " + message); }

        public static string AuthKey(string projectId, string name) => projectId + ".development.unity.services.authentication." + name;

        /// <summary>Local campaign state for a first attempt at the selected position.</summary>
        public static LevelProgressData BuildProgress(LevelCatalogDefinition catalog, int position)
        {
            if (catalog == null || !catalog.IsValid(out _) || position < 1 || position > catalog.Count)
                throw new InvalidOperationException("Select a valid campaign level.");
            var progress = new LevelProgressData { highestUnlockedLevel = position, levelTutorialComplete = position > 1 };
            progress.completedLevels.AddRange(PriorIds(catalog, position));
            return progress;
        }

        public static int[] PriorIds(LevelCatalogDefinition catalog, int position) =>
            Enumerable.Range(1, position - 1).Select(p => catalog.GetId(catalog.GetByPosition(p))).ToArray();

        public static void Start(int position)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Stop Play Mode and wait for compilation first.");
            if (!LevelCatalog.IsReady(out string error)) throw new InvalidOperationException(error);
            if (string.IsNullOrEmpty(CloudProjectSettings.projectId)) throw new InvalidOperationException("Link the project to Unity Services first.");
            var progress = BuildProgress(LevelCatalog.Definition, position);
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != MainMenuScene)
                UnityEditor.SceneManagement.EditorSceneManager.OpenScene(MainMenuScene);

            foreach (string name in SaveFiles)
            {
                string path = Path.Combine(Application.persistentDataPath, name);
                if (File.Exists(path)) File.Delete(path);
            }
            foreach (string key in PrefsToDelete) PlayerPrefs.DeleteKey(key);
            foreach (string name in AuthPrefs) PlayerPrefs.DeleteKey(AuthKey(CloudProjectSettings.projectId, name));
            PlayerPrefs.Save();
            if (!LevelProgressStore.TrySave(progress)) throw new IOException("Could not save the new player's progress.");
            CloudProgressSync.EndEditorLocalTest();

            SessionState.SetInt(PendingKey, position);
            Report($"Starting a new development player for Level {position}…");
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        private static void Register()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            int position = SessionState.GetInt(PendingKey, 0);
            if (position <= 0) return;
            if (change == PlayModeStateChange.EnteredPlayMode) Prepare(position);
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.EraseInt(PendingKey);
                if (!Status.StartsWith("Ready", StringComparison.Ordinal) && !Status.StartsWith("Failed", StringComparison.Ordinal))
                    Report("Failed: Play Mode stopped before setup finished. Press the button again.");
            }
        }

        private static async void Prepare(int position)
        {
            try
            {
                Report("Signing in a new development player…");
                for (float until = Time.realtimeSinceStartup + 60f; !CloudBootstrap.IsSignedIn; await Task.Delay(250))
                    if (!Application.isPlaying || Time.realtimeSinceStartup > until) throw new InvalidOperationException("Sign-in did not finish. Check your connection.");
                string owner = AccountService.PlayerId, environment = CloudBootstrap.EnvironmentName;
                long session = AccountService.SessionRevision;
                if (environment != Environment) throw new InvalidOperationException("The Editor must use the development environment.");
                if (!await PlayerWallet.RefreshAsync()) throw new InvalidOperationException("Could not create the new player's wallet.");

                var ids = PriorIds(LevelCatalog.Definition, position);
                foreach (int id in ids)
                {
                    Report($"Granting first-win rewards for earlier levels ({Array.IndexOf(ids, id) + 1}/{ids.Length})…");
                    await Retry(() => CloudFunctions.AwardLevelRewardsAsync(id, null, owner, session, environment), "level reward " + id);
                }
                if (ids.Contains(WelcomeLevelId))
                {
                    Report("Claiming the Welcome Reward…");
                    await Retry(() => CloudFunctions.WelcomeRewardAsync(true, owner, session, environment), "Welcome Reward");
                }
                if (!await PlayerWallet.RefreshAsync())
                    throw new InvalidOperationException("Rewards were granted, but the wallet could not refresh.");
                if (!Application.isPlaying || AccountService.PlayerId != owner) throw new InvalidOperationException("Play Mode or the player changed during setup.");
                if (!LevelFlow.IsLevelMode && !LevelFlow.StartAtPosition(position))
                    throw new InvalidOperationException("Could not start Level " + position + ": " + LevelFlow.LastError);
                Report($"Ready: new player {owner} is on Level {position} for the first time.");
            }
            catch (Exception exception) { Report("Failed: " + exception.Message); }
            finally { SessionState.EraseInt(PendingKey); }
        }

        // Daily Login can briefly hold the reward journal; waiting is safe because each claim is idempotent.
        private static async Task Retry(Func<Task<LevelWinRewardResult>> claim, string label)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                if (!Application.isPlaying) throw new InvalidOperationException("Play Mode stopped.");
                var result = await claim();
                if (result?.Status == "applied" || result?.Status == "already_claimed") return;
                await Task.Delay(1500);
            }
            throw new InvalidOperationException("The server did not confirm the " + label + ".");
        }
    }
}
