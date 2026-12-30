using System;
using System.IO;
using System.Reflection;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace EditorTests
{
    internal static class OfflineCampaignRewardTests
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Type Service = typeof(CloudServices.LevelWinRewardQueue).Assembly.GetType("CloudServices.OfflineCampaignRewards", true);
        private static readonly Type Ledger = Service.GetNestedType("Ledger", BindingFlags.NonPublic);
        private static readonly Type Currency = Service.GetNestedType("Currency", BindingFlags.NonPublic);
        private static readonly Type State = Service.GetNestedType("PaymentState", BindingFlags.NonPublic);

        [MenuItem("Tools/City Blocks/Tests/Offline Campaign Reward Ledger")]
        private static void Run()
        {
            string directory = Path.Combine(Path.GetTempPath(), "cityblocks-reward-ledger-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, "ledger.json");
            const string dev = "development", prod = "production", owner = "guest-a";
            string a = Guid.NewGuid().ToString("N"), b = Guid.NewGuid().ToString("N"), run = Guid.NewGuid().ToString("N");
            object coin = Enum.Parse(Currency, "Coins"), levelUp = Enum.Parse(Currency, "LevelUp");
            object available = Enum.Parse(State, "Available"), frozen = Enum.Parse(State, "Frozen");
            object confirmed = Enum.Parse(State, "Confirmed"), settled = Enum.Parse(State, "Settled");
            int checks = 0;
            try
            {
                object ledger = Open();
                var gross = new RewardAmounts { coins = 20, levelUpUses = 1 };
                Check(Call(ledger, "Award", dev, "", 6, a, gross).ToString() == "Recorded", "Fresh offline win persisted");
                gross.coins = 50;
                Check(Call(ledger, "Award", dev, "", 6, a, gross).ToString() == "AlreadyRecorded", "Same attempt cannot award twice");
                Check(Call(ledger, "Award", dev, "", 6, b, gross).ToString() == "Recorded", "A second win on the same level earns the full bundle");
                Check(Balance(ledger, dev, "", coin) == 70 && Balance(ledger, prod, "", coin) == 0, "Authored amounts survive and are environment-scoped");
                Check(!(bool)Call(ledger, "ReserveSpend", dev, "", run, "too-high", coin, 71), "Cannot borrow from a cloud wallet");
                Check((bool)Call(ledger, "ReserveSpend", dev, "", run, "continue:1", coin, 32), "Reserve a debit across two wins");
                ledger = Open();
                Check(Balance(ledger, dev, "", coin) == 0 && Call(ledger, "NextToSettle", dev, "", MatchAll()) == null,
                    "Unresolved write-ahead debit cannot spend or settle");
                Check(!(bool)Call(ledger, "RecoverSpend", Proof(null)), "Unreadable save does not resolve the debit");
                Check((bool)Call(ledger, "RecoverSpend", Proof(false)) && Balance(ledger, dev, "", coin) == 70, "Crash before run write restores all allocations");
                Check((bool)Call(ledger, "ReserveSpend", dev, "", run, "continue:1", coin, 32), "Reserve again after rollback");
                Check((bool)Call(ledger, "BindFirstOwner", dev, owner), "Initial guest sign-in adopts its offline awards and debit");
                ledger = Open();
                Check((bool)Call(ledger, "RecoverSpend", Proof(true)), "Crash after the run write keeps the debit");
                Check(Balance(ledger, dev, owner, coin) == 38 && Balance(ledger, dev, "other-owner", coin) == 0 && Balance(ledger, dev, "", coin) == 0,
                    "Exactly 38 unspent coins belong to the original guest");
                Check((bool)Call(ledger, "ReserveSpend", dev, owner, run, "boost:1", levelUp, 1) &&
                    (bool)Call(ledger, "FinishSpend", "boost:1", true), "Finalize an earned booster use");
                Check((bool)Call(ledger, "Transition", dev, owner, a, available, frozen), "Persist immutable settlement payload before sending");
                ledger = Open();
                object reward = Call(ledger, "Find", dev, owner, a);
                Check((RewardAmounts)reward.GetType().GetField("spent").GetValue(reward) is RewardAmounts spent && spent.coins == 20 && spent.levelUpUses == 1,
                    "Frozen net grant reflects both spends after reload");
                Check(Balance(ledger, dev, owner, levelUp) == 1 && !(bool)Call(ledger, "Transition", dev, owner, a, available, frozen),
                    "Frozen reward is not spendable or frozen twice");
                Check((bool)Call(ledger, "Transition", dev, owner, a, frozen, confirmed), "Persist cloud confirmation before refreshing the wallet");
                ledger = Open();
                reward = Call(ledger, "Find", dev, owner, a);
                Check(reward.GetType().GetField("state").GetValue(reward).Equals(confirmed), "Wallet refresh failure survives relaunch without sending settlement again");
                Check((bool)Call(ledger, "Transition", dev, owner, a, confirmed, settled), "Complete wallet handoff");
                Check(Call(ledger, "Award", dev, owner, 6, a, gross).ToString() == "AlreadyRecorded", "Settled tombstone prevents crash-time regrant");
                Check((bool)Call(ledger, "ForgetOwner", dev, "other-owner") && Balance(ledger, dev, owner, coin) == 38, "Foreign closure leaves guest rewards alone");
                Check((bool)Call(ledger, "ForgetOwner", dev, owner) && Balance(Open(), dev, owner, coin) == 0, "Owner closure removes its on-device records");
                VerifyCampaignWiring(directory, Open(), Check);
                Debug.Log("Offline Campaign Reward Ledger: " + checks + " checks passed.");
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }

            object Open() => Activator.CreateInstance(Ledger, Instance, null, new object[] { path }, null);
            void Check(bool passed, string label)
            {
                if (!passed) throw new InvalidOperationException("Offline reward ledger failed: " + label);
                checks++;
            }
        }

        private static void VerifyCampaignWiring(string directory, object ledger, Action<bool, string> check)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            const string env = "development", guest = "isolated-offline-guest", ownerKey = "cityblocks_offline_reward_owner_development";
            var ledgerField = Service.GetField("ledger", all);
            var pathProperty = typeof(LevelProgressStore).GetProperty("EditorFixturePath", all);
            var cacheField = typeof(LevelProgressStore).GetField("cachedHighestUnlockedLevel", all);
            var savedField = typeof(LevelProgressStore).GetField("Saved", all);
            var rewardQueueField = typeof(CloudServices.LevelWinRewardQueue).GetField("pending", all);
            var sessionField = typeof(LevelFlow).GetField("<ActiveSession>k__BackingField", all);
            object previousLedger = ledgerField.GetValue(null), previousPath = pathProperty.GetValue(null), previousCache = cacheField.GetValue(null);
            object previousSession = sessionField.GetValue(null), previousQueue = rewardQueueField.GetValue(null), previousSaved = savedField.GetValue(null);
            bool hadOwner = PlayerPrefs.HasKey(ownerKey);
            string previousOwner = PlayerPrefs.GetString(ownerKey);
            var preview = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            var root = new GameObject("Offline campaign fixture");
            root.SetActive(false);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, preview);
            try
            {
                ledgerField.SetValue(null, ledger);
                pathProperty.SetValue(null, Path.Combine(directory, "progress.json"));
                savedField.SetValue(null, null);
                rewardQueueField.SetValue(null, Activator.CreateInstance(rewardQueueField.FieldType, true));
                PlayerPrefs.SetString(ownerKey, guest);
                var game = root.AddComponent<GameController>();
                var session = root.AddComponent<LevelSession>();
                var queue = root.AddComponent<QueueController>();
                var grid = root.AddComponent<GridController>();
                game.queue = queue;
                game.grid = grid;
                var queued = (System.Collections.IList)typeof(QueueController).GetField("towerQueue", all).GetValue(queue);
                queued.Add(root);
                queued.Add(root);
                var gridType = typeof(GridController);
                gridType.GetField("grid", all).SetValue(grid, new GameObject[
                    (int)gridType.GetField("totalColumns", all).GetValue(grid), (int)gridType.GetField("totalRows", all).GetValue(grid)]);
                const int rewardLevelId = 103; // Authored Level 6; Level 5 is now a coins-only milestone.
                var definition = LevelCatalog.GetById(rewardLevelId);
                string first = Guid.NewGuid().ToString("N"), second = Guid.NewGuid().ToString("N");
                object coins = Enum.Parse(Currency, "Coins"), levelUp = Enum.Parse(Currency, "LevelUp");
                sessionField.SetValue(null, session);
                var sessionType = typeof(LevelSession);
                sessionType.GetField("game", all).SetValue(session, game);
                sessionType.GetProperty("Definition", all).SetValue(session, definition);
                sessionType.GetField("initialized", all).SetValue(session, true);
                var progress = new LevelProgressData();
                var gross = definition.ExportFirstWinRewards();
                BindAttempt(first);
                session.Complete();
                session.Complete();
                check(game.state == GameController.GameState.win && LevelProgressStore.Load().completedLevels.Contains(rewardLevelId) &&
                    Balance(ledger, env, guest, coins) == gross.coins, "Real completion records the authored bundle before saving progression, once per attempt");
                BindAttempt(second);
                session.Complete();
                check(Balance(ledger, env, guest, coins) == 2 * gross.coins, "A completed level pays again under a new attempt ID");

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/LevelRulesUI.prefab");
                var hud = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
                var ui = hud.GetComponent<global::UI.LevelRulesUI>();
                var uiType = ui.GetType();
                uiType.GetField("session", all).SetValue(ui, session);
                uiType.GetMethod("RefreshWinRewards", all).Invoke(ui, null);
                var status = (TMPro.TMP_Text)uiType.GetField("offlineWinStatus", all).GetValue(ui);
                var tiles = (TMPro.TMP_Text[])uiType.GetField("_winRewardTiles", all).GetValue(ui);
                var rewardGrid = (RectTransform)uiType.GetField("_winRewardGrid", all).GetValue(ui);
                var button = (UnityEngine.UI.Button)uiType.GetField("nextLevelButton", all).GetValue(ui);
                check(status != null && status.text.Contains("Available offline") && tiles[0].text == "+" + gross.coins.ToString("N0"),
                    "Offline win shows the original bundle in the existing tiles");
                var rewardCard = (RectTransform)status.transform.parent;
                var winPanel = (GameObject)uiType.GetField("winPanel", all).GetValue(ui);
                winPanel.SetActive(true);
                Canvas.ForceUpdateCanvases();
                check(status.preferredWidth <= status.rectTransform.rect.width + 1 && !status.raycastTarget &&
                    status.rectTransform.anchoredPosition.y + status.rectTransform.rect.height * 0.5f <
                    rewardGrid.anchoredPosition.y - rewardGrid.rect.height * 0.5f &&
                    status.rectTransform.anchoredPosition.y - status.rectTransform.rect.height * 0.5f >=
                    ((RectTransform)button.transform).anchoredPosition.y + ((RectTransform)button.transform).rect.height * 0.5f - 1,
                    "Sync label fits between the portrait win tiles and Continue without intercepting taps");

                BindAttempt(Guid.NewGuid().ToString("N"));
                check(gross.levelUpUses > 0 && game.CanRequestPowerUp(GameController.PowerUpType.levelUp), "Earned Level Up is actionable offline through gameplay eligibility");
                var reserve = sessionType.GetMethod("ReserveOfflinePowerUp", all);
                var commit = sessionType.GetMethod("CommitOfflinePowerUp", all);
                check((bool)reserve.Invoke(session, new[] { levelUp, "fixture-booster" }), "A targeted booster reserves earned inventory before effect");
                game.score = 200;
                check((bool)commit.Invoke(session, new object[] { "fixture-booster" }) &&
                    LevelProgressStore.Load().activeRun.offlineRewardOperationId == "fixture-booster" &&
                    LevelProgressStore.Load().activeRun.score == 200 && Balance(ledger, env, guest, levelUp) == 2 * gross.levelUpUses - 1,
                    "Settled gameplay effect and operation marker are persisted together");

                sessionType.GetField("awaitingFailureDecision", all).SetValue(session, true);
                sessionType.GetField("pendingFailedObjective", all).SetValue(session, "moves_limit");
                check(!session.CanRequestCoinContinue, "No offline continue without a full earned balance");
                var extra = new RewardAmounts { coins = 500 };
                Call(ledger, "Award", env, guest, 6, Guid.NewGuid().ToString("N"), extra);
                check(session.CanRequestCoinContinue && session.BuyCoinContinueAsync().GetAwaiter().GetResult(), "Existing continue action spends offline-earned coins");
                var final = LevelProgressStore.Load().activeRun;
                check(final.movesRemaining == LevelSession.CoinContinueMoves && !final.failurePending && final.continuesUsed == 1 &&
                    final.offlineRewardOperationId == "continue:1" && Balance(ledger, env, guest, coins) == 2 * gross.coins &&
                    !session.BuyCoinContinueAsync().GetAwaiter().GetResult(), "Coin continue saves its effect exactly once and spends no cloud coins");

                void BindAttempt(string attempt)
                {
                    progress.activeRun = new LevelRunData { attemptId = attempt, levelNumber = rewardLevelId };
                    sessionType.GetProperty("AttemptId", all).SetValue(session, attempt);
                    sessionType.GetProperty("Progress", all).SetValue(session, progress);
                    sessionType.GetField("finished", all).SetValue(session, false);
                    LevelProgressStore.TrySave(progress);
                }
            }
            finally
            {
                if (hadOwner) PlayerPrefs.SetString(ownerKey, previousOwner); else PlayerPrefs.DeleteKey(ownerKey);
                sessionField.SetValue(null, previousSession);
                rewardQueueField.SetValue(null, previousQueue);
                pathProperty.SetValue(null, previousPath);
                ledgerField.SetValue(null, previousLedger);
                savedField.SetValue(null, previousSaved);
                cacheField.SetValue(null, previousCache);
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        private static object Call(object target, string name, params object[] args) => Ledger.GetMethod(name, Instance).Invoke(target, args);
        private static long Balance(object target, string environment, string owner, object currency) => (long)Call(target, "Available", environment, owner, currency);
        private static Func<string, string, bool?> Proof(bool? result) => (attempt, operation) => result;
        private static bool AcceptAll<T>(T reward) => true;
        private static Delegate MatchAll()
        {
            var reward = Service.GetNestedType("Reward", BindingFlags.NonPublic);
            return typeof(OfflineCampaignRewardTests).GetMethod(nameof(AcceptAll), BindingFlags.NonPublic | BindingFlags.Static)
                .MakeGenericMethod(reward).CreateDelegate(typeof(Predicate<>).MakeGenericType(reward));
        }
    }
}
