using System.Collections.Generic;
using Data_Persistence;
using UI;
using UnityEngine;

namespace Gameplay
{
    public partial class LevelSession : MonoBehaviour
    {
        public LevelDefinition Definition { get; private set; }
        public int StableId => LevelCatalog.GetId(Definition);
        public int CampaignPosition => LevelCatalog.GetPosition(Definition);
        public LevelProgressData Progress { get; private set; }
        public int MovesRemaining { get; private set; }
        public int AttemptNumber { get; private set; }
        /// <summary>Unique id of the current attempt (stable across app relaunch while the run is resumed).</summary>
        public string AttemptId { get; private set; }
        public int ContinuesUsed { get; private set; }
        private GameController game;
        private LevelRulesUI rulesUI;
        private bool finished;
        private bool initialized;
        private bool awaitingFailureDecision;
        private bool discardRunOnExit;
        private bool winNavigationStarted;
        private string pendingFailedObjective;

        public bool AwaitingFailureDecision => awaitingFailureDecision;
        public string PendingFailedObjective => pendingFailedObjective;

        // continue_index of the continue currently shown on the loss screen (0 = none shown).
        private int offeredContinueIndex;

        /// <summary>Called by the loss screen when it shows a continue option for the current failure.</summary>
        public void NoteContinueOffered(int movesOffered)
        {
            if (!awaitingFailureDecision || finished || Definition == null) return;
            int index = ContinuesUsed + 1;
            if (offeredContinueIndex == index) return; // already reported for this failure
            offeredContinueIndex = index;
            LevelAnalytics.ContinueOffered(StableId, AttemptNumber, AttemptId, index, movesOffered, CloudServices.PlayerWallet.Coins);
        }

        private void ReportContinueDeclined(string choice)
        {
            if (!awaitingFailureDecision || offeredContinueIndex <= 0 || Definition == null) return;
            LevelAnalytics.ContinueDeclined(StableId, AttemptNumber, AttemptId, offeredContinueIndex, choice, CloudServices.PlayerWallet.Coins);
            offeredContinueIndex = 0;
        }

        public void Initialize(LevelDefinition definition, GameController gameController)
        {
            if (definition == null) return;
            int stableId = LevelCatalog.GetId(definition);
            if (stableId <= 0 || LevelCatalog.GetPosition(definition) <= 0)
                throw new System.InvalidOperationException("Add this level asset to the Level Catalog before starting it.");
            Definition = definition;
            game = gameController;
            Progress = LevelProgressStore.Load();

            LevelRunData run = Progress.activeRun;
            bool resume = run != null && run.levelNumber == stableId;
            if (resume) GridController.PrepareRezoneRun(definition, run, true);
            if (!resume)
            {
                run = new LevelRunData
                {
                    levelNumber = stableId,
                    attemptNumber = Progress.BeginAttempt(stableId),
                    attemptId = System.Guid.NewGuid().ToString("N"),
                    movesRemaining = definition.moveLimit,
                    board = new List<Vector3>(),
                    obstacleStateInitialized = true,
                    obstacles = new List<ObstacleSaveData>()
                };
                if (definition.UsesPrefabDefinition)
                {
                    PrefabRunPersistence.InitializeStartingBoard(definition, run);
                }
                else
                {
                    foreach (StartingBlock block in definition.startingBlocks)
                    {
                        run.board.Add(new Vector3(block.column, block.row, block.towerLevel));
                        run.highestTowerLevel = Mathf.Max(run.highestTowerLevel, block.towerLevel);
                    }
                    if (definition.obstacles != null) foreach (LevelObstacle obstacle in definition.obstacles)
                        run.obstacles.Add(new ObstacleSaveData
                        {
                            type = obstacle.type, column = obstacle.column, row = obstacle.row,
                            durability = obstacle.type == BoardObstacleType.Breakable ? obstacle.durability : 0
                        });
                }
                GridController.PrepareRezoneRun(definition, run, false);
                Progress.activeRun = run;
                LevelProgressStore.Save(Progress);
            }
            if (run.attemptNumber <= 0)
            {
                run.attemptNumber = Progress.BeginAttempt(StableId);
                LevelProgressStore.Save(Progress);
            }
            if (string.IsNullOrEmpty(run.attemptId))
            {
                // Runs saved before attempt ids existed get one on resume.
                run.attemptId = System.Guid.NewGuid().ToString("N");
                LevelProgressStore.Save(Progress);
            }
            AttemptNumber = run.attemptNumber;
            AttemptId = run.attemptId;
            ContinuesUsed = run.continuesUsed;

            MovesRemaining = run.movesRemaining;
            game.grid.Configure(definition);
            game.grid.BindRezoneRun(run);
            game.grid.RezoneInitialSettlementPending = game.grid.HasLockedZones && !run.failurePending;
            GameSaveData save = new GameSaveData
            {
                score = run.score,
                level = run.highestTowerLevel,
                boardState = run.board,
                firstInQueue = run.firstInQueue,
                nextInQueue = run.nextInQueue
            };
            if (definition.UsesPrefabDefinition) game.ConfigurePrefabRun(definition, run);
            else game.ConfigureLevel(definition, run.queueIndex, run.thirdInQueue, run.lookAheadTurnsRemaining, run.lookAheadUsed);
            game.Load(save, new ProgressionData());
            if (definition.UsesPrefabDefinition)
            {
                game.grid.LoadPrefabBoard(run);
                game.RebuildQueueFromSaved();
            }
            else
            {
                game.grid.Load(save, new ProgressionData());
                if (!run.obstacleStateInitialized)
                {
                    run.obstacles = new List<ObstacleSaveData>();
                    if (definition.obstacles != null) foreach (LevelObstacle obstacle in definition.obstacles)
                        run.obstacles.Add(new ObstacleSaveData
                        {
                            type = obstacle.type, column = obstacle.column, row = obstacle.row,
                            durability = obstacle.type == BoardObstacleType.Breakable ? obstacle.durability : 0
                        });
                    run.obstacleStateInitialized = true;
                }
                game.grid.LoadObstacles(run.obstacles);
            }
            BoardCameraFitter.Fit(Camera.main, definition.columns, definition.rows, game.grid.WorldOffset, game.grid.PieceScale.x);
            // Analytics before binding the HUD: binding can auto-start the tutorial, whose events should follow level_start.
            if (resume) LevelAnalytics.LevelResumed(StableId, AttemptNumber, AttemptId, MovesRemaining);
            else LevelAnalytics.LevelStarted(StableId, AttemptNumber, AttemptId);
            rulesUI = FindAnyObjectByType<LevelRulesUI>(FindObjectsInactive.Include);
            if (rulesUI != null) rulesUI.Bind(this, game);
            initialized = true;
            if (resume && !run.failurePending && !string.IsNullOrEmpty(run.offlineRewardOperationId))
            {
                StartCoroutine(ResolveResumedOfflineEffect());
                return;
            }
            if (definition.UsesPrefabDefinition) StartCoroutine(SaveAfterInitialSettlement());
            if (run.failurePending) Fail(run.failedObjective);
            else if (Definition.moveLimit > 0 && MovesRemaining <= 0) Fail("moves_limit");
        }

        private System.Collections.IEnumerator ResolveResumedOfflineEffect()
        {
            yield return SettleCompletedRezones();
            game.grid.RezoneInitialSettlementPending = false;
            if (ObjectivesMet()) Complete();
            else if (Definition.moveLimit > 0 && MovesRemaining <= 0) Fail("moves_limit");
            else SaveRun();
            if (rulesUI != null) rulesUI.Refresh();
        }

        public void RecordMove()
        {
            if (Definition.moveLimit > 0) MovesRemaining = Mathf.Max(0, MovesRemaining - 1);
        }

        public void GrantExtraTurns(int amount)
        {
            if (finished || Definition == null || Definition.moveLimit <= 0) return;
            MovesRemaining += Mathf.Max(0, amount);
            SaveRun();
            if (rulesUI != null) rulesUI.Refresh();
        }

        public void SaveRun() => TrySaveRun();

        private bool TrySaveRun()
        {
            if (discardRunOnExit || !initialized || finished || game == null || game.grid == null ||
                !game.QueueReady || game.IsResolvingMove || game.grid.RezoneInitialSettlementPending || !game.grid.IsSettled()) return false;
            LevelRunData run = Progress.activeRun;
            if (run == null) return false;
            bool usesPrefabDefinition = Definition.UsesPrefabDefinition;
            List<QueuePieceSaveData> queuePieces = null;
            if (usesPrefabDefinition)
            {
                queuePieces = game.CaptureQueuePieces();
                // OnDisable can run after previews are destroyed. Keep the last complete run.
                if (queuePieces == null) return false;
            }

            run.score = game.score;
            run.highestTowerLevel = game.level;
            run.movesRemaining = MovesRemaining;
            run.failurePending = awaitingFailureDecision;
            run.failedObjective = pendingFailedObjective;
            run.queueIndex = game.QueueIndex;
            game.GetQueueLevels(out run.firstInQueue, out run.nextInQueue, out run.thirdInQueue);
            run.lookAheadTurnsRemaining = game.LookAheadTurnsRemaining;
            run.lookAheadUsed = game.LookAheadUsed;
            run.board = game.grid.CaptureBoardState();
            run.obstacles = game.grid.CaptureObstacles();
            game.grid.CaptureRezoneRun(run);
            if (usesPrefabDefinition)
            {
                run.queuePieces = queuePieces;
                run.towerPieces = game.grid.CapturePrefabTowerState();
                run.pieceSaveVersion = PrefabRunPersistence.CurrentVersion;
            }
            run.obstacleStateInitialized = true;
            return LevelProgressStore.TrySave(Progress);
        }

        internal bool ReserveOfflinePowerUp(CloudServices.OfflineCampaignRewards.Currency currency, string operation)
        {
            var rewards = CloudServices.OfflineCampaignRewards.Current;
            var run = ActiveRun;
            if (run == null || !CloudServices.OfflineCampaignRewards.CanSpendLocally ||
                !CloudServices.OfflineCampaignRewards.TryGetOwner(out string owner) || !TrySaveRun() ||
                !CloudServices.OfflineCampaignRewards.RecoverSpend() ||
                !rewards.ReserveSpend(CloudServices.CloudBootstrap.EnvironmentName, owner, run.attemptId, operation, currency, 1)) return false;
            run.offlineRewardOperationId = operation;
            return true;
        }

        internal bool CommitOfflinePowerUp(string operation)
        {
            if (ActiveRun?.offlineRewardOperationId != operation || !TrySaveRun()) return false;
            return CloudServices.OfflineCampaignRewards.RecoverSpend();
        }

        public void Retry()
        {
            if (finished || ContinueBusy || HasPendingCoinContinue || Definition == null) return;
            if (!Progress.IsUnlocked(CampaignPosition))
            {
                Debug.LogWarning("This level moved beyond your unlocked campaign position. Return to the menu instead of starting a new attempt.");
                return;
            }
            string fromState = awaitingFailureDecision ? "fail" : "playing";
            ReportContinueDeclined("retry");
            if (awaitingFailureDecision) FinalizeFailure();
            LevelAnalytics.LevelRestarted(StableId, AttemptNumber, AttemptId, fromState);
            Progress.activeRun = null;
            LevelProgressStore.Save(Progress);
            finished = true;
            LevelFlow.StartById(StableId);
        }

        /// <param name="currency">How the continue was paid for: "iap" today; "coins" once coin continues exist.</param>
        public bool ContinueAfterExtraMoves(int extraMoves, string currency = "iap")
        {
            if (!awaitingFailureDecision || finished || extraMoves <= 0) return false;
            Progress = LevelProgressStore.Load();
            game.grid.BindObstacleProgress(Progress.activeRun);
            MovesRemaining += extraMoves;
            ContinuesUsed++;
            if (Progress.activeRun != null) Progress.activeRun.continuesUsed = ContinuesUsed;
            LevelAnalytics.ContinuePurchased(StableId, AttemptNumber, AttemptId, ContinuesUsed, currency, extraMoves);
            offeredContinueIndex = 0;
            awaitingFailureDecision = false;
            pendingFailedObjective = null;
            game.state = GameController.GameState.play;
            if (rulesUI != null)
            {
                rulesUI.HideLoss();
                rulesUI.Refresh();
            }
            SaveRun();
            return true;
        }

        public void CompleteLevelTutorial()
        {
            if (Progress == null || Progress.levelTutorialComplete) return;
            Progress.levelTutorialComplete = true;
            LevelProgressStore.Save(Progress);
        }

        private LevelDefinition NextUncompletedLevel()
        {
            LevelDefinition next = LevelCatalog.NextInOrder(Definition);
            while (next != null && Progress.completedLevels.Contains(LevelCatalog.GetId(next)))
                next = LevelCatalog.NextInOrder(next);
            return next;
        }

        private bool retryingWinRecord;

        public void Complete()
        {
            if (finished || !initialized || awaitingFailureDecision) return;
            if (!TryRecordCompletionReward() || !TryPersistCompletedRun())
            {
                game.state = GameController.GameState.win;
                if (!retryingWinRecord) StartCoroutine(RetryWinRecord());
                return;
            }
            finished = true;
            LevelAnalytics.LevelCompleted(StableId, AttemptNumber, AttemptId, MovesRemaining, game.score, ContinuesUsed);
            game.state = GameController.GameState.win;
            if (rulesUI != null) rulesUI.ShowWin();
        }

        private bool TryPersistCompletedRun()
        {
            int stableId = StableId;
            var run = Progress.activeRun;
            int frontier = Progress.highestUnlockedLevel;
            bool alreadyCompleted = Progress.completedLevels.Contains(stableId);
            Progress.Complete(stableId, LevelCatalog.GetPosition(NextUncompletedLevel()));
            if (LevelProgressStore.TrySave(Progress)) return true;
            if (!alreadyCompleted) Progress.completedLevels.Remove(stableId);
            Progress.highestUnlockedLevel = frontier;
            Progress.activeRun = run;
            return false;
        }

        private bool TryRecordCompletionReward()
        {
#if UNITY_EDITOR
            if (CityBlocks.Testing.SyntheticLevelTestIsolation.IsActive) return true;
#endif
            if (!CloudServices.OfflineCampaignRewards.TryGetOwner(out _)) return true;
            if (!CloudServices.OfflineCampaignRewards.RecoverSpend()) return false;
            if (CloudServices.OfflineCampaignRewards.HasWinRoute(AttemptId) ||
                CloudServices.LevelWinRewardQueue.HasOnlineRoute(StableId, AttemptId)) return true;
            if (CloudServices.OfflineCampaignRewards.CanSpendLocally)
                return CloudServices.OfflineCampaignRewards.Record(StableId, AttemptId, Definition.ExportFirstWinRewards()) !=
                    CloudServices.OfflineCampaignRewards.AwardResult.Failed;
            try { CloudServices.LevelWinRewardQueue.Enqueue(StableId, AttemptId); return true; }
            catch (System.Exception error) { Debug.LogWarning("Could not save campaign reward: " + error.Message); return false; }
        }

        private System.Collections.IEnumerator RetryWinRecord()
        {
            retryingWinRecord = true;
            while (!finished)
            {
                yield return new WaitForSecondsRealtime(1f);
                Complete();
            }
            retryingWinRecord = false;
        }

        public void Fail(string failedObjective = null)
        {
            if (finished || awaitingFailureDecision) return;
            awaitingFailureDecision = true;
            pendingFailedObjective = string.IsNullOrEmpty(failedObjective) ? FindFailedObjective() : failedObjective;
            game.state = GameController.GameState.lose;
            SaveRun();
            if (rulesUI != null) rulesUI.ShowLoss();
        }

        private void FinalizeFailure()
        {
            if (!awaitingFailureDecision || finished) return;
            LevelAnalytics.LevelFailed(StableId, AttemptNumber, AttemptId,
                string.IsNullOrEmpty(pendingFailedObjective) ? "unknown" : pendingFailedObjective,
                game != null ? game.score : 0, ContinuesUsed);
            awaitingFailureDecision = false;
            finished = true;
            Progress.activeRun = null;
            LevelProgressStore.Save(Progress);
            game.state = GameController.GameState.lose;
        }

        public void NextLevel()
        {
            if (winNavigationStarted || ContinueBusy || HasPendingCoinContinue || Definition == null ||
                game == null || game.state != GameController.GameState.win) return;
            LevelDefinition next = NextUncompletedLevel();
            if (Definition.returnToMainMenuAfterCompletion || next == null)
            {
                ReturnToMenu();
                return;
            }
            NavigateAfterWin(() => LevelFlow.StartById(LevelCatalog.GetId(next)), false);
        }

        private void NavigateAfterWin(System.Action continuation, bool returningToMenu)
        {
            bool eligibleExit = returningToMenu || (game != null && game.state == GameController.GameState.win);
            bool showAd = eligibleExit && Definition != null && Definition.showAdAfterWin;
            if (!showAd && CloudServices.NoAdsDiagnostics.Enabled)
            {
                _ = PowerUpStore.AdsRemoved; // Observe cached sources only; never request ads for an unflagged level.
                CloudServices.NoAdsDiagnostics.RecordDecision(returningToMenu ?
                    CloudServices.NoAdsDiagnostics.Placement.ReturnToMenu : CloudServices.NoAdsDiagnostics.Placement.AfterWin,
                    eligibleExit ? CloudServices.NoAdsDiagnostics.Decision.LevelPolicyDisabled : CloudServices.NoAdsDiagnostics.Decision.NotWinning);
            }
            TryNavigateAfterWin(ref winNavigationStarted, showAd, StableId,
                returningToMenu, continuation, UnityAdsProvider.ShowAfterWin);
        }

        // Shared by menu exits and Next Level. Injected callbacks also allow verification without native ads or scene loads.
        internal static bool TryNavigateAfterWin(ref bool started, bool showAd, int levelNumber, bool returningToMenu,
            System.Action continuation, System.Action<int, System.Action, bool> requestAd)
        {
            if (started || continuation == null) return false;
            started = true; // Set before any ad callback can reenter Next/Menu.
            bool completed = false;
            System.Action finish = () =>
            {
                if (completed) return;
                completed = true;
                continuation();
            };
            if (!showAd) finish();
            else
            {
                try { requestAd(levelNumber, finish, returningToMenu); }
                catch (System.Exception exception)
                {
                    Debug.LogWarning("After-win ad request failed; continuing without an ad: " + exception.GetType().Name);
                    finish();
                }
            }
            return true;
        }

        public void ReturnToMenu()
        {
            if (winNavigationStarted || retryingWinRecord || game != null && game.IsPowerUpRequestPending ||
                ContinueBusy || HasPendingCoinContinue) return;
            discardRunOnExit = true;
            ReportContinueDeclined("menu");
            if (awaitingFailureDecision) FinalizeFailure();
            if (Progress != null && Progress.activeRun != null)
            {
                Progress.activeRun = null;
                LevelProgressStore.Save(Progress);
            }

            NavigateAfterWin(LevelFlow.GoToMenu, true);
        }

        public void ExitToMenu()
        {
            if (ContinueBusy || HasPendingCoinContinue) return;
            discardRunOnExit = true;
            if (awaitingFailureDecision)
            {
                ReportContinueDeclined("menu");
                FinalizeFailure();
                return;
            }
            if (!initialized || finished) return;
            LevelAnalytics.LevelQuit(StableId, AttemptNumber, AttemptId, MovesRemaining);

            // User requirement: if exiting from a level back to main menu, do not save progress in the level.
            if (Progress != null && Progress.activeRun != null)
            {
                Progress.activeRun = null;
                LevelProgressStore.Save(Progress);
            }
        }

        public bool ObjectivesMet()
        {
            if (Definition.objectives == null || Definition.objectives.Count == 0) return false;
            foreach (LevelObjective objective in Definition.objectives)
            {
                if (!IsObjectiveMet(objective)) return false;
            }
            return true;
        }

        public void ResolveMove(bool boardFull)
        {
            if (finished) return;
            if (ObjectivesMet()) Complete();
            else if ((Definition.moveLimit > 0 && MovesRemaining <= 0) || boardFull)
                Fail(boardFull ? "board_full" : "moves_limit");
            else SaveRun();
            if (rulesUI != null) rulesUI.Refresh();
        }

        private string FindFailedObjective()
        {
            if (Definition.objectives == null) return "unknown";
            foreach (LevelObjective objective in Definition.objectives)
            {
                if (!IsObjectiveMet(objective)) return objective.type.ToString().ToLowerInvariant() + "_" + ObjectiveTarget(objective);
            }
            return "unknown";
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) SaveRun();
        }

        private void OnApplicationQuit() { SaveRun(); }
        private void OnDisable()
        {
            if (!discardRunOnExit && !finished)
            {
                SaveRun();
            }
            LevelFlow.ClearSession(this);
        }
    }
}
