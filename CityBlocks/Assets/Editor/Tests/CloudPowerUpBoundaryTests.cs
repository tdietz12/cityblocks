using System;
using System.Reflection;
using CloudServices;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class CloudPowerUpBoundaryTests
    {
        [MenuItem("Tools/City Blocks/Tests/Cloud Power Up Boundary Checks")]
        private static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("Run these checks in Edit Mode."); return; }
            const string cacheKey = "cityblocks_wallet_cache";
            bool hadCache = PlayerPrefs.HasKey(cacheKey);
            string oldCache = PlayerPrefs.GetString(cacheKey, "");
            var current = typeof(PlayerWallet).GetField("current", BindingFlags.NonPublic | BindingFlags.Static);
            var loaded = typeof(PlayerWallet).GetField("cacheLoaded", BindingFlags.NonPublic | BindingFlags.Static);
            object oldCurrent = current.GetValue(null), oldLoaded = loaded.GetValue(null);
            int purchaseRequests = 0;
            Action<string> onPurchase = id => purchaseRequests++;
            PowerUpStore.PurchaseRequested += onPurchase;
            try
            {
                PlayerPrefs.SetString(cacheKey, "{\"playerId\":\"boundary-test\",\"coins\":500,\"powerUps\":[{\"name\":\"delete\",\"count\":3},{\"name\":\"lookAhead\",\"count\":2}]}" );
                current.SetValue(null, null); loaded.SetValue(null, false);
                Check(PowerUpStore.Uses(GameController.PowerUpType.delete) == 3, "Uses must read the cloud cache.");
                Check(PowerUpStore.Uses(GameController.PowerUpType.lookAhead) == 2, "Look Ahead cloud mapping failed.");
                Check(!PowerUpStore.TryUse(GameController.PowerUpType.delete) && PowerUpStore.Uses(GameController.PowerUpType.delete) == 3, "Local debit must not occur.");
                Check(!PowerUpStore.CanUse && !PowerUpStore.CanAccessStore, "Signed-out player must not access power-ups or store.");
                PowerUpStore.RequestPurchase("test-product");
                Check(purchaseRequests == 0, "Blocked store must not initiate purchases.");
                SessionState.SetBool("CloudPowerUpBoundaryTests.Passed", true);
                Debug.Log("[CloudPowerUpBoundaryTests] 5 checks passed. No backend calls, purchases or real inventory changes made.");
            }
            finally
            {
                PowerUpStore.PurchaseRequested -= onPurchase;
                if (hadCache) PlayerPrefs.SetString(cacheKey, oldCache); else PlayerPrefs.DeleteKey(cacheKey);
                PlayerPrefs.Save();
                current.SetValue(null, oldCurrent); loaded.SetValue(null, oldLoaded);
            }
        }
        // Unlike the legacy fixture above, this checkpoint does not touch PlayerPrefs, wallet state or telemetry.
        internal static int RunRetainedRequests()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new Exception("Run retained-request checks in Edit Mode.");
            int checks = 0;
            var eligibility = typeof(PowerUpStore).GetMethod("CanRequestUse", BindingFlags.NonPublic | BindingFlags.Static);
            Check(eligibility != null, "Retained-use policy missing."); checks++;
            Func<bool, int, string, GameController.PowerUpType, bool> allowed = (ready, balance, saved, type) =>
                (bool)eligibility.Invoke(null, new object[] { ready, balance, saved, type });
            var types = new[] { GameController.PowerUpType.delete, GameController.PowerUpType.levelUp,
                GameController.PowerUpType.lookAhead, GameController.PowerUpType.extraTurns };
            foreach (var type in types)
            {
                string saved = "{\"useId\":\"123:retained\",\"type\":\"" + type + "\",\"context\":\"original-attempt\"}";
                Check(allowed(true, 0, saved, type), "Last-use retry locked: " + type); checks++;
                Check(!allowed(false, 0, saved, type), "Offline/busy/signed-out gate bypass: " + type); checks++;
                Check(!allowed(false, 3, saved, type), "Positive balance bypassed readiness: " + type); checks++;
                Check(!allowed(true, 0, "", type), "Zero balance without retained intent allowed: " + type); checks++;
                Check(allowed(true, 1, "", type), "Normal use blocked: " + type); checks++;
                Check(!allowed(true, -1, "", type), "Negative balance allowed: " + type); checks++;
                foreach (var other in types)
                {
                    if (other == type) continue;
                    Check(!allowed(true, 0, saved, other), "Retained request unlocked another empty power-up."); checks++;
                }
                // Completion removes the intent; at zero the button must immediately lock again.
                Check(!allowed(true, 0, null, type), "Completed last use remained eligible."); checks++;
            }
            foreach (string bad in new[] { "garbage", "{}", "null", "{\"type\":\"delete\",\"context\":\"attempt\"}",
                "{\"useId\":\"id\",\"type\":\"delete\"}" })
            {
                Check(!allowed(true, 0, bad, GameController.PowerUpType.delete), "Invalid saved intent unlocked an empty use."); checks++;
            }

            string store = System.IO.File.ReadAllText("Assets/Scripts/Gameplay/PowerUpStore.cs");
            string game = System.IO.File.ReadAllText("Assets/Scripts/Gameplay/GameController.cs");
            string rules = System.IO.File.ReadAllText("Assets/Scripts/UI/LevelRulesUI.cs");
            Check(store.Contains("if (!CanUse) { Feedback") && store.IndexOf("cloudUseBusy = true;") < store.IndexOf("await CloudServices.ConnectivityService.EnsureOnlineAsync"), "Request reentry lock must precede awaits."); checks++;
            Check(store.Contains("if (!string.IsNullOrEmpty(saved)) pending = JsonUtility.FromJson<PendingUse>(saved);") && store.Contains("if (pending == null)"), "Retry must reuse saved intent, not create another ID."); checks++;
            Check(store.Contains("if (Uses(type) <= 0) { Feedback = \"No uses available.\"; return false; }"), "Fresh zero-balance request must remain blocked inside the transport."); checks++;
            Check(store.Contains("UsePowerUpAsync(pending.type, pending.useId, owner)"), "Transport must use retained type/ID/owner."); checks++;
            Check(store.Contains("PlayerPrefs.Save(); // Persist completion before the caller activates an effect."), "Completion must remain durable before effect."); checks++;
            Check(store.Contains("if (pending.context != contextId || pending.type != type.ToString())"), "Old attempt/type must not receive a new effect."); checks++;
            Check(store.Contains("if (response.Status == \"insufficient\"){ Feedback = \"No uses available.\"; return false; }") && store.Contains("finally { cloudUseBusy = false; }"), "Insufficient and unlock guards missing."); checks++;
            Check(game.Contains("if (powerUpRequestPending) return;") && game.Contains("if (powerUpRequestPending || grid.towersInPlay.Count > 0) return;"), "Duplicate board/target taps must be blocked."); checks++;
            Check(game.Contains("if (!await PowerUpStore.TryUseAsync(PowerUpType.lookAhead, requestContext)) return;") && game.Contains("if (!await PowerUpStore.TryUseAsync(selected, requestContext))"), "Effects must wait for confirmed use."); checks++;
            Check(game.Contains("if (this == null || state != GameState.play || PowerUpContextId != requestContext) return;") && game.Contains("if (this == null || state != GameState.powerUp || powerUp != selected || PowerUpContextId != requestContext) return;"), "Stale effect guards missing."); checks++;
            Check(game.Contains("lookAheadTurnsRemaining = 3;") && game.Contains("queue.visibleCount = 3;") && game.Contains("case PowerUpType.delete: ApplyDeletePowerUp(col, row); break;") && game.Contains("case PowerUpType.levelUp: ApplyLevelUpPowerUp(col, row); break;"), "Existing effect routing changed."); checks++;
            Check(!game.Contains("|| PowerUpStore.Uses(type) <= 0") && !game.Contains("if (PowerUpStore.Uses(PowerUpType.lookAhead) <= 0) return false;"), "Gameplay still has a stale zero-balance entry gate."); checks++;
            Check(rules.Contains("pauseButton.interactable = !game.IsPowerUpRequestPending"), "Pause during request must remain locked."); checks++;
            foreach (var type in new[] { GameController.PowerUpType.delete, GameController.PowerUpType.levelUp, GameController.PowerUpType.lookAhead })
            {
                Check(rules.Contains("game.CanRequestPowerUp(GameController.PowerUpType." + type + ")"), "HUD lacks retained-use eligibility: " + type); checks++;
            }
            foreach (string file in new[] { "DeleteButton_PlayPanel", "LevelUpButton_PlayPanel", "LookAheadButton_PlayPanel" })
            {
                string source = System.IO.File.ReadAllText("Assets/Scripts/UI/" + file + ".cs");
                Check(source.Contains("game.CanRequestPowerUp(") && !source.Contains("&& uses > 0") && source.Contains("!game.IsPowerUpRequestPending"), "Button overwrites retry eligibility: " + file); checks++;
            }
            return checks;
        }

        [MenuItem("Tools/City Blocks/Tests/Cloud Power Up Retained Request Checks")]
        private static void RunRetainedRequestsMenu()
        {
            int checks = RunRetainedRequests();
            Debug.Log("[CloudPowerUpRetainedRequests] " + checks + " checks passed (pure eligibility and source wiring only). No cloud calls or preference changes.");
        }

        private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    }
}
