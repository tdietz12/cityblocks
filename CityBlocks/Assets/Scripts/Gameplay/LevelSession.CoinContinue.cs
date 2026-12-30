using System.Threading.Tasks;
using UnityEngine;

namespace Gameplay
{
    public partial class LevelSession
    {
        public const int CoinContinueMoves = 5;
        public static int CoinContinueCost(int index) => index <= 0 ? 0 : index == 1 ? 500 : index == 2 ? 1000 : 1500;
        private bool continueBusy;
        public bool ContinueBusy => continueBusy;
        public bool HasPendingCoinContinue => Progress?.activeRun != null && Progress.activeRun.pendingContinueIndex > 0;
        public string ContinueFeedback { get; private set; }
        public bool ContinueInsufficient { get; private set; }
        public long ContinueShortfall { get; private set; }
public bool CanOfferCoinContinue => initialized && !finished && awaitingFailureDecision &&
            Definition != null && Definition.moveLimit > 0 && pendingFailedObjective == "moves_limit" &&
            game != null && game.QueueReady && !game.IsResolvingMove;
        internal bool UsesOfflineContinueCoins => CloudServices.OfflineCampaignRewards.CanSpendLocally;
        internal long OfflineContinueCoins => CloudServices.OfflineCampaignRewards.Available(CloudServices.OfflineCampaignRewards.Currency.Coins);
        public bool CanRequestCoinContinue => CanOfferCoinContinue && !continueBusy && CloudServices.AccountDeletionService.CanMutate &&
            (UsesOfflineContinueCoins ? !HasPendingCoinContinue && OfflineContinueCoins >= CoinContinueCost(ContinuesUsed + 1) :
                CloudServices.CloudBootstrap.IsSignedIn && CloudServices.PlayerWallet.HasValue);

        internal static bool ContinueProofMatches(CloudServices.CloudFunctions.CoinContinueResponse result, string attemptId, int index) =>
            result != null && result.Status == "applied" && result.AttemptId == attemptId && result.ContinueIndex == index &&
            result.Cost == CoinContinueCost(index) && result.MovesGranted == CoinContinueMoves && result.BalanceAfter >= 0;

        internal static bool TryApplyCoinContinueProof(LevelRunData run, CloudServices.CloudFunctions.CoinContinueResponse result)
        {
            if (run == null || result == null || !ContinueProofMatches(result, run.attemptId, run.pendingContinueIndex) ||
                run.pendingContinueIndex != run.continuesUsed + 1) return false;
            run.movesRemaining += CoinContinueMoves;
            run.continuesUsed = run.pendingContinueIndex;
            run.pendingContinueIndex = 0; run.pendingContinueOwner = null; run.pendingContinueEnvironment = null;
            run.failurePending = false; run.failedObjective = null;
            return true;
        }

        private bool BuyOfflineCoinContinue()
        {
            if (!TrySaveRun()) return false;
            var run = ActiveRun;
            if (run == null || run.attemptId != AttemptId || run.pendingContinueIndex != 0) return false;
            int index = ContinuesUsed + 1;
            int cost = CoinContinueCost(index);
            string operation = "continue:" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            ContinueInsufficient = false;
            ContinueShortfall = 0;
            bool saved = CloudServices.OfflineCampaignRewards.TrySpend(run, operation,
                CloudServices.OfflineCampaignRewards.Currency.Coins, cost, () =>
                {
                    run.movesRemaining = MovesRemaining + CoinContinueMoves;
                    run.continuesUsed = index;
                    run.failurePending = false;
                    run.failedObjective = null;
                    if (LevelProgressStore.TrySave(Progress)) return true;
                    run.movesRemaining = MovesRemaining;
                    run.continuesUsed = ContinuesUsed;
                    run.failurePending = true;
                    run.failedObjective = pendingFailedObjective;
                    return false;
                });
            if (!saved) { ContinueFeedback = "Could not save the offline continue."; return false; }
            MovesRemaining = run.movesRemaining;
            ContinuesUsed = index;
            offeredContinueIndex = 0;
            awaitingFailureDecision = false;
            pendingFailedObjective = null;
            ContinueFeedback = null;
            game.state = GameController.GameState.play;
            long balance = OfflineContinueCoins;
            LevelAnalytics.ContinuePurchased(StableId, AttemptNumber, AttemptId, index, "coins", CoinContinueMoves, balance);
            LevelAnalytics.CoinsSpent(cost, "continue", balance);
            if (rulesUI != null) { rulesUI.HideLoss(); rulesUI.Refresh(); }
            return true;
        }

        /// <summary>Only an explicit player click enters here. Pending requests use read-only status, never another debit.</summary>
        public async Task<bool> BuyCoinContinueAsync()
        {
            if (!CanRequestCoinContinue) return false;
            if (UsesOfflineContinueCoins) return BuyOfflineCoinContinue();
            string owner = CloudServices.AccountService.PlayerId;
            long sessionRevision = CloudServices.AccountService.SessionRevision;
            string environment = CloudServices.CloudBootstrap.EnvironmentName;
            string attempt = AttemptId;
            SaveRun();
            var run = Progress.activeRun;
            if (run == null || run.attemptId != attempt) return false;
            bool checking = run.pendingContinueIndex > 0;
            int index = checking ? run.pendingContinueIndex : ContinuesUsed + 1;
            if (checking && (run.pendingContinueOwner != owner || run.pendingContinueEnvironment != environment))
            { ContinueFeedback = "Continue belongs to another account. Nothing spent."; return false; }
            continueBusy = true;
            ContinueInsufficient = false;
            ContinueShortfall = 0;
            ContinueFeedback = checking ? "Checking continue..." : "Purchasing continue...";
            try
            {
                if (!checking)
                {
                    run.pendingContinueIndex = index; run.pendingContinueOwner = owner; run.pendingContinueEnvironment = environment;
                    if (!LevelProgressStore.TrySave(Progress))
                    {
                        run.pendingContinueIndex = 0; run.pendingContinueOwner = null; run.pendingContinueEnvironment = null;
                        ContinueFeedback = "Could not save. No coins spent.";
                        return false;
                    } // Durable intent BEFORE network submission.
                }
                var response = await CloudServices.CloudFunctions.ContinueRequestAsync(checking, attempt, index, owner, sessionRevision, environment);
                if (this == null || !ContinueContextMatches(owner, sessionRevision, environment, attempt, run)) return false;
                if (response != null && response.AttemptId == attempt && response.ContinueIndex == index && response.Status == "insufficient")
                {
                    run.pendingContinueIndex = 0; run.pendingContinueOwner = null; run.pendingContinueEnvironment = null;
                    LevelProgressStore.Save(Progress);
                    ContinueInsufficient = true;
                    ContinueShortfall = System.Math.Max(0, response.Cost - response.BalanceAfter);
                    ContinueFeedback = "Not enough coins. Open Store, then choose Continue again.";
                    return false;
                }
                if (!ContinueProofMatches(response, attempt, index))
                { ContinueFeedback = "Not confirmed. CHECK CONTINUE only reads status."; return false; }
                if (!await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(owner, sessionRevision) ||
                    this == null || !ContinueContextMatches(owner, sessionRevision, environment, attempt, run))
                { ContinueFeedback = "Continue validated; reconnect and CHECK CONTINUE to finish."; return false; }
                // The server receipt is applied, but local application is guarded independently across relaunch.
                if (!TryApplyCoinContinueProof(run, response))
                { ContinueFeedback = "Continue already applied or no longer matches."; return false; }
                int moves = run.movesRemaining;
                if (!LevelProgressStore.TrySave(Progress))
                {
                    run.movesRemaining = MovesRemaining; run.continuesUsed = ContinuesUsed;
                    run.pendingContinueIndex = index; run.pendingContinueOwner = owner; run.pendingContinueEnvironment = environment;
                    run.failurePending = true; run.failedObjective = pendingFailedObjective;
                    ContinueFeedback = "Could not save moves. CHECK CONTINUE to finish.";
                    return false;
                } // Moves + count + intent clear persisted together BEFORE resuming play.
                MovesRemaining = moves; ContinuesUsed = index;
                offeredContinueIndex = 0; awaitingFailureDecision = false; pendingFailedObjective = null;
                game.state = GameController.GameState.play;
                ContinueFeedback = null;
                LevelAnalytics.ContinuePurchased(StableId, AttemptNumber, AttemptId, index, "coins", CoinContinueMoves, response.BalanceAfter);
                LevelAnalytics.CoinsSpent((int)response.Cost, "continue", response.BalanceAfter);
                if (rulesUI != null) { rulesUI.HideLoss(); rulesUI.Refresh(); }
                return true;
            }
            catch (System.Exception)
            {
                ContinueFeedback = "Continue not confirmed. No automatic retry.";
                return false;
            }
            finally { continueBusy = false; }
        }

        private bool ContinueContextMatches(string owner, long revision, string environment, string attempt, LevelRunData run) =>
            CloudServices.AccountDeletionService.CanMutate && CloudServices.AccountService.PlayerId == owner && CloudServices.AccountService.SessionRevision == revision &&
            CloudServices.CloudBootstrap.EnvironmentName == environment && AttemptId == attempt && Progress?.activeRun == run &&
            awaitingFailureDecision && !finished;
    }
}
