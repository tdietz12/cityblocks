using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class CoinContinueClientTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        [MenuItem("Tools/City Blocks/Tests/Coin Continue Client Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Use Edit Mode.");
            SessionState.SetBool("CoinContinueClientTests.Passed", false);
            int checks = 0;
            void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
            var type = typeof(Gameplay.LevelSession);
            var match = type.GetMethod("ContinueProofMatches", Flags);
            var apply = type.GetMethod("TryApplyCoinContinueProof", Flags);
            const string attempt = "11111111111111111111111111111111";
            var run = new Gameplay.LevelRunData
            {
                attemptId = attempt, levelNumber = 1, pendingContinueIndex = 1,
                pendingContinueOwner = "fixture-owner", pendingContinueEnvironment = "development", failurePending = true,
                failedObjective = "moves_limit", movesRemaining = 0,
                board = new List<Vector3> { new Vector3(1, 2, 3) }, score = 500, queueIndex = 7
            };
            var proof = new CloudServices.CloudFunctions.CoinContinueResponse
            { Status = "applied", AttemptId = attempt, ContinueIndex = 1, Cost = 500, MovesGranted = 10, BalanceAfter = 9500 };
            foreach (var pair in new[] { new[] { 1, 500 }, new[] { 2, 1000 }, new[] { 3, 1500 }, new[] { 4, 1500 } })
                Check(Gameplay.LevelSession.CoinContinueCost(pair[0]) == pair[1], "Wrong coin schedule.");
            Check((bool)match.Invoke(null, new object[] { proof, attempt, 1 }), "Exact proof rejected.");
            foreach (var status in new[] { "pending", "insufficient", "not_found", "invalid", null })
            { proof.Status = status; Check(!(bool)apply.Invoke(null, new object[] { run, proof }), "Non-applied response granted moves."); }
            proof.Status = "applied"; proof.Cost = 1000;
            Check(!(bool)apply.Invoke(null, new object[] { run, proof }), "Wrong cost accepted."); proof.Cost = 500;
            proof.MovesGranted = 5; Check(!(bool)apply.Invoke(null, new object[] { run, proof }), "Old five-move response accepted on the new contract."); proof.MovesGranted = 10;
            proof.AttemptId = "other"; Check(!(bool)apply.Invoke(null, new object[] { run, proof }), "Foreign attempt accepted."); proof.AttemptId = attempt;
            Check((bool)apply.Invoke(null, new object[] { run, proof }), "Confirmed continue not applied.");
            Check(run.movesRemaining == 10 && run.continuesUsed == 1 && run.pendingContinueIndex == 0 && !run.failurePending, "Move/count/intent not updated together.");
            Check(run.score == 500 && run.queueIndex == 7 && run.board.Count == 1 && run.board[0] == new Vector3(1, 2, 3), "Continue changed board, queue or score.");
            Check(!(bool)apply.Invoke(null, new object[] { run, proof }) && run.movesRemaining == 10, "Duplicate proof applied moves twice.");
            var restored = JsonUtility.FromJson<Gameplay.LevelRunData>(JsonUtility.ToJson(run));
            Check(restored.continuesUsed == 1 && restored.movesRemaining == 10 && restored.pendingContinueIndex == 0, "Persisted continue state lost.");
            var legacy = JsonUtility.FromJson<Gameplay.LevelRunData>("{\"levelNumber\":1,\"movesRemaining\":3}");
            Check(legacy.pendingContinueIndex == 0 && legacy.continuesUsed == 0 && legacy.movesRemaining == 3, "Legacy run compatibility broken.");
            string source = File.ReadAllText("Assets/Scripts/Gameplay/LevelSession.CoinContinue.cs");
            int intentSave = source.IndexOf("if (!LevelProgressStore.TrySave(Progress))", StringComparison.Ordinal);
            int network = source.IndexOf("await CloudServices.CloudFunctions.ContinueRequestAsync", StringComparison.Ordinal);
            int wallet = source.IndexOf("await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync", StringComparison.Ordinal);
            int applied = source.IndexOf("if (!TryApplyCoinContinueProof(run, response))", StringComparison.Ordinal);
            int gamePlay = applied < 0 ? -1 : source.IndexOf("game.state = GameController.GameState.play", applied, StringComparison.Ordinal);
            Check(intentSave >= 0 && network > intentSave && wallet > network && applied > wallet && gamePlay > applied, "Continue sequencing unsafe.");
            Check(source.Contains("ContinueRequestAsync(checking") && source.Contains("run.pendingContinueOwner != owner"), "Pending recovery or owner gate missing.");
            string uiSource = File.ReadAllText("Assets/Scripts/UI/LevelRulesUI.cs");
            int buy = uiSource.IndexOf("private async void BuyExtraMoves()", StringComparison.Ordinal);
            int end = uiSource.IndexOf("public void ActivateLookAhead()", buy, StringComparison.Ordinal);
            string handler = uiSource.Substring(buy, end - buy);
            Check(!handler.Contains("RequestPurchase") && !handler.Contains("CheckoutStarted"), "Fail CTA still starts paid moves.");

            var original = EditorSceneManager.GetActiveScene();
            var fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixture);
            try
            {
                var sessionObject = new GameObject("CoinContinueNavigationFixture");
                var session = sessionObject.AddComponent<Gameplay.LevelSession>();
                session.enabled = false;
                var pendingRun = new Gameplay.LevelRunData
                {
                    attemptId = attempt, pendingContinueIndex = 1,
                    pendingContinueOwner = "fixture-owner", pendingContinueEnvironment = "development",
                    failurePending = true, failedObjective = "moves_limit"
                };
                var progress = new Gameplay.LevelProgressData { activeRun = pendingRun };
                type.GetProperty("Progress", Flags).SetValue(session, progress);
                type.GetField("awaitingFailureDecision", Flags).SetValue(session, true);
                var activeSession = typeof(Gameplay.LevelFlow).GetField("<ActiveSession>k__BackingField", Flags);
                var previousSession = activeSession.GetValue(null);
                try
                {
                    activeSession.SetValue(null, session);
                    session.ExitToMenu();
                    Check(progress.activeRun == pendingRun && session.AwaitingFailureDecision, "Direct exit discarded pending continue.");
                    Check(!(bool)type.GetField("discardRunOnExit", Flags).GetValue(session), "Pending exit marked run for discard.");
                    Gameplay.LevelFlow.GoToMenu();
                    Check(Gameplay.LevelFlow.ActiveSession == session && EditorSceneManager.GetActiveScene() == fixture,
                        "Alternate menu navigation escaped pending continue guard.");
                    pendingRun.pendingContinueIndex = 0;
                    type.GetField("continueBusy", Flags).SetValue(session, true);
                    session.ExitToMenu();
                    Gameplay.LevelFlow.GoToMenu();
                    Check(progress.activeRun == pendingRun && session.AwaitingFailureDecision && Gameplay.LevelFlow.ActiveSession == session &&
                        EditorSceneManager.GetActiveScene() == fixture, "In-flight continue was discarded by navigation.");
                }
                finally { activeSession.SetValue(null, previousSession); }

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/LevelRulesUI.prefab");
                var root = UnityEngine.Object.Instantiate(prefab); root.SetActive(false); root.transform.localScale = Vector3.one;
                foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true)) behaviour.enabled = false;
                var ui = root.GetComponent<global::UI.LevelRulesUI>(); var so = new SerializedObject(ui);
                var button = (UnityEngine.UI.Button)so.FindProperty("buyExtraMovesButton").objectReferenceValue;
                var label = button.GetComponentInChildren<TMPro.TMP_Text>(true);
                var status = (TMPro.TMP_Text)so.FindProperty("continueStatusLabel").objectReferenceValue;
                Check(so.FindProperty("continueStorePrefab").objectReferenceValue != null && status != null, "Continue Store/status references unwired.");
                root.SetActive(true); var loss = (GameObject)so.FindProperty("lossPanel").objectReferenceValue;
                loss.SetActive(true); var animator = loss.GetComponent<global::UI.UIPanelAnimator>();
                animator.Advance(animator.EntranceDuration + .2f);
                Canvas.ForceUpdateCanvases();
                Check(label.text == "+10 MOVES — 500 COINS", "Continue prefab default is out of sync.");
                foreach (var text in new[] { "+10 MOVES — 500 COINS", "+10 MOVES — 1,000 COINS", "+10 MOVES — 1,500 COINS", "CHECK CONTINUE", "PLEASE WAIT..." })
                {
                    label.text = text; label.ForceMeshUpdate(true);
                    Check(label.preferredHeight <= label.rectTransform.rect.height + 2 && label.preferredWidth <= label.rectTransform.rect.width + 2, "Continue label clipped: " + text);
                }
                foreach (var text in new[] { "Offline — connect to use coins.", "Not confirmed. CHECK CONTINUE only reads status.", "Not enough coins. Open Store, then choose Continue again." })
                {
                    status.text = text; status.ForceMeshUpdate(true);
                    Check(status.GetPreferredValues(text, status.rectTransform.rect.width, float.PositiveInfinity).y <= status.rectTransform.rect.height + 2, "Continue status clipped.");
                }
                Check(((RectTransform)button.transform).sizeDelta == new Vector2(280, 36), "Existing continue button geometry changed.");
            }
            finally { EditorSceneManager.SetActiveScene(original); EditorSceneManager.CloseScene(fixture, true); }
            SessionState.SetBool("CoinContinueClientTests.Passed", true);
            Debug.Log("[Coin Continue Client] " + checks + " checks passed. No coin spending, network calls or progress-file edits.");
        }
    }
}
