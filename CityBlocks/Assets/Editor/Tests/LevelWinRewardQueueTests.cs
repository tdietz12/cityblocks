using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class LevelWinRewardQueueTests
    {
        [MenuItem("Tools/City Blocks/Tests/Level Win Reward Queue Checks")]
        private static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Run queue persistence checks in Edit Mode.");
                return;
            }
            const string queueKey = "cityblocks_level_reward_queue";
            const string walletKey = "cityblocks_wallet_cache";
            bool hadQueue = PlayerPrefs.HasKey(queueKey), hadWallet = PlayerPrefs.HasKey(walletKey);
            string oldQueue = PlayerPrefs.GetString(queueKey, ""), oldWallet = PlayerPrefs.GetString(walletKey, "");
            var field = typeof(CloudServices.LevelWinRewardQueue).GetField("pending", BindingFlags.NonPublic | BindingFlags.Static);
            object oldPending = field.GetValue(null);
            try
            {
                PlayerPrefs.DeleteKey(queueKey);
                PlayerPrefs.SetString(walletKey, "{\"playerId\":\"queue-test-A\"}");
                field.SetValue(null, null);
                CloudServices.LevelWinRewardQueue.Enqueue(10);
                CloudServices.LevelWinRewardQueue.Enqueue(10);
                CloudServices.LevelWinRewardQueue.Enqueue(11);
                var first = JObject.Parse(PlayerPrefs.GetString(queueKey));
                Check(((JArray)first["entries"]).Count == 2, "Repeated wins must deduplicate per player/level.");
                Check((string)first["entries"][0]["playerId"] == "queue-test-A", "Offline wins must retain their last known player ID.");
                var select = typeof(CloudServices.LevelWinRewardQueue).GetMethod("FindReadyClaim", BindingFlags.Static | BindingFlags.NonPublic);
                object firstClaim = select.Invoke(null, new object[] { "queue-test-A", 0f });
                var retryAt = firstClaim.GetType().GetField("retryAt");
                var level = firstClaim.GetType().GetField("level");
                retryAt.SetValue(firstClaim, 30f);
                object nextClaim = select.Invoke(null, new object[] { "queue-test-A", 1f });
                Check(nextClaim != null && (int)level.GetValue(nextClaim) == 11, "A backed-off claim must not block the next level.");
                Check(ReferenceEquals(select.Invoke(null, new object[] { "queue-test-A", 30f }), firstClaim), "A backed-off claim must remain eligible to retry.");
                field.SetValue(null, null); // Simulate restart reading the persisted queue.
                PlayerPrefs.SetString(walletKey, "{\"playerId\":\"queue-test-B\"}");
                CloudServices.LevelWinRewardQueue.Enqueue(10);
                var second = JObject.Parse(PlayerPrefs.GetString(queueKey));
                Check(((JArray)second["entries"]).Count == 3, "Different accounts must have separate level claims.");
                Check((string)second["entries"][2]["playerId"] == "queue-test-B", "Queued claims must stay bound to the earning account.");
                CloudServices.LevelWinRewardQueue.Enqueue(0);
                Check(((JArray)JObject.Parse(PlayerPrefs.GetString(queueKey))["entries"]).Count == 3, "Invalid levels must not enqueue.");
                PlayerPrefs.SetString(queueKey, "{\"entries\":[{\"playerId\":\"queue-test-B\",\"level\":10} , {\"playerId\":\"other-environment\",\"level\":10,\"environment\":\"production\"}]}");
                field.SetValue(null, null);
                string firstAttempt = Guid.NewGuid().ToString("N"), nextAttempt = Guid.NewGuid().ToString("N");
                CloudServices.LevelWinRewardQueue.Enqueue(10, firstAttempt);
                CloudServices.LevelWinRewardQueue.Enqueue(10, firstAttempt.ToUpperInvariant());
                CloudServices.LevelWinRewardQueue.Enqueue(10, nextAttempt);
                field.SetValue(null, null);
                CloudServices.LevelWinRewardQueue.Enqueue(10, nextAttempt);
                var migrated = (JArray)JObject.Parse(PlayerPrefs.GetString(queueKey))["entries"];
                Check(migrated.Count == 4 && string.IsNullOrEmpty((string)migrated[0]["attemptId"]) &&
                    (string)migrated[0]["environment"] == "development", "Legacy queue migration does not invent a new payout identity.");
                Check((string)migrated[2]["attemptId"] == firstAttempt && (string)migrated[3]["attemptId"] == nextAttempt,
                    "Two distinct attempts survive queue reload independently; a duplicate attempt does not enqueue again.");
                Check(select.Invoke(null, new object[] { "other-environment", 0f }) == null, "Other-environment entry is never selected.");
                CheckWinModalAttempt(firstAttempt, nextAttempt);
                SessionState.SetBool("LevelWinRewardQueueTests.Passed", true);
                Debug.Log("[LevelWinRewardQueueTests] 13 queue and win-modal checks passed; no cloud calls made.");
            }
            finally
            {
                if (hadQueue) PlayerPrefs.SetString(queueKey, oldQueue); else PlayerPrefs.DeleteKey(queueKey);
                if (hadWallet) PlayerPrefs.SetString(walletKey, oldWallet); else PlayerPrefs.DeleteKey(walletKey);
                PlayerPrefs.Save();
                field.SetValue(null, oldPending);
            }
        }
        private static void CheckWinModalAttempt(string older, string current)
        {
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var root = new GameObject("Attempt Reward Test");
            root.SetActive(false);
            try
            {
                var game = root.AddComponent<Gameplay.GameController>();
                var session = root.AddComponent<Gameplay.LevelSession>();
                var ui = root.AddComponent<global::UI.LevelRulesUI>();
                game.state = Gameplay.GameController.GameState.win;
                typeof(Gameplay.LevelSession).GetProperty("Definition", members).SetValue(session, Gameplay.LevelCatalog.GetByPosition(1));
                typeof(Gameplay.LevelSession).GetProperty("AttemptId", members).SetValue(session, current);
                var type = typeof(global::UI.LevelRulesUI);
                type.GetField("game", members).SetValue(ui, game);
                type.GetField("session", members).SetValue(ui, session);
                var report = type.GetMethod("OnWinRewardReported", members);
                var stored = type.GetField("_winReward", members);
                var result = new CloudServices.LevelWinRewardResult { Status = "applied" };
                var attempt = result.GetType().GetProperty("AttemptId", members);
                report.Invoke(ui, new object[] { session.StableId, result });
                Check(stored.GetValue(ui) == null, "Legacy report must not populate a new attempt's modal.");
                attempt.SetValue(result, older);
                report.Invoke(ui, new object[] { session.StableId, result });
                Check(stored.GetValue(ui) == null, "Earlier attempt must not populate the current modal.");
                attempt.SetValue(result, current);
                report.Invoke(ui, new object[] { session.StableId, result });
                Check(ReferenceEquals(stored.GetValue(ui), result), "Current attempt must receive its own reward report.");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
