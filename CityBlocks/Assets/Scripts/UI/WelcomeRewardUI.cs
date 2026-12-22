using System;
using System.Collections.Generic;
using CloudServices;
using Gameplay;
using UnityEngine;

namespace UI
{
    public sealed class WelcomeRewardUI : MonoBehaviour
    {
        internal const int LevelId = 6; // Stable catalog ID for player-facing Level 5.
        private const string CoinsId = "COINS";
        private const string LevelUpId = "PU_LEVELUP";
        [SerializeField] private GameObject panel;
        [SerializeField] private UnityEngine.UI.Button claimButton;
        [SerializeField] private UnityEngine.UI.Button getMoreButton;
        [SerializeField] private UnityEngine.UI.Button closeButton;
        [SerializeField] private TMPro.TMP_Text feedback;
        [SerializeField] private TMPro.TMP_Text coinReward;
        [SerializeField] private TMPro.TMP_Text levelUpReward;
        [SerializeField] private DailyLoginStreakUI dailyReward;
        [SerializeField] private SignInPanel signIn;
        [SerializeField] private StoreScreen store;

        private bool hasLevelWin, needsCheck, checking, eligible, opened, dismissed, busy, confirmed;
        private int generation;
        private float priorityUntil;

        internal bool BlocksDaily => (panel != null && panel.activeInHierarchy) ||
            (!dismissed && hasLevelWin && PowerUpStore.CanAccessStore && !(signIn != null && signIn.IsShowing) &&
                (eligible || ((needsCheck || checking) && Time.unscaledTime < priorityUntil)));

        private void Awake()
        {
            if (panel != null) panel.SetActive(false);
            if (claimButton != null) claimButton.onClick.AddListener(Claim);
            if (getMoreButton != null) getMoreButton.onClick.AddListener(GetMore);
            if (closeButton != null) closeButton.onClick.AddListener(Dismiss);
        }

        private void OnEnable()
        {
            LevelProgressStore.Saved += ProgressChanged;
            LevelWinRewardQueue.ClaimReported += LevelRewardReported;
            AccountService.SessionChanged += SessionChanged;
            ConnectivityService.OnlineChanged += OnlineChanged;
            ProgressChanged();
        }

        private void OnDisable()
        {
            LevelProgressStore.Saved -= ProgressChanged;
            LevelWinRewardQueue.ClaimReported -= LevelRewardReported;
            AccountService.SessionChanged -= SessionChanged;
            ConnectivityService.OnlineChanged -= OnlineChanged;
            SessionChanged(null);
        }

        private void ProgressChanged()
        {
            hasLevelWin = LevelProgressStore.Load().completedLevels.Contains(LevelId);
            if (hasLevelWin) QueueCheck();
        }

        private void QueueCheck()
        {
            needsCheck = true;
            priorityUntil = Time.unscaledTime + 2f;
        }

        private void SessionChanged(string _)
        {
            ++generation;
            eligible = opened = dismissed = busy = confirmed = checking = false;
            if (panel != null) UIPanelAnimator.SetAnimatedActive(panel, false);
            QueueCheck();
        }

        private void OnlineChanged(bool online) { if (online) QueueCheck(); }
        private void OnApplicationPause(bool paused) { if (!paused) QueueCheck(); }
        private void LevelRewardReported(int level, LevelWinRewardResult result)
        {
            if (level == LevelId && IsConfirmed(result?.Status)) QueueCheck();
        }

        private void Update()
        {
            if (panel == null || dismissed) return;
            if (opened)
            {
                SetButtons();
                if (Input.GetKeyDown(KeyCode.Escape)) Dismiss();
                return;
            }
            if (needsCheck && !checking && hasLevelWin && PowerUpStore.CanAccessStore) CheckStatus();
            if (!eligible || !PowerUpStore.CanAccessStore || (signIn != null && signIn.IsShowing) ||
                (dailyReward != null && dailyReward.IsShowingOrPending) || (store != null && store.IsShowing)) return;
            opened = true;
            SetButtons();
            UIPanelAnimator.SetAnimatedActive(panel, true);
        }

        private async void CheckStatus()
        {
            checking = true;
            needsCheck = false;
            int request = generation;
            string owner = AccountService.PlayerId, environment = CloudBootstrap.EnvironmentName;
            long session = AccountService.SessionRevision;
            try
            {
                var response = await CloudFunctions.WelcomeRewardAsync(false, owner, session, environment);
                if (!IsCurrent(request, owner, session, environment)) return;
                eligible = response?.Status == "eligible";
                if (eligible) ShowRewardOffer(response.Granted);
                SetFeedback("You completed Level 5!");
            }
            catch (Exception exception) { Debug.LogWarning("[WelcomeReward] Status unavailable: " + exception.Message); }
            finally { if (this != null && request == generation) checking = false; }
        }

        private void ShowRewardOffer(Dictionary<string, long> grants)
        {
            // Older deployments returned an empty offer for their 500-coin reward.
            bool legacyOffer = grants == null || grants.Count == 0;
            SetRewardTile(coinReward, legacyOffer ? 500 : GetAmount(grants, CoinsId), "Coins");
            SetRewardTile(levelUpReward, GetAmount(grants, LevelUpId), "Level Up");
        }

        private static long GetAmount(Dictionary<string, long> values, string id) =>
            values != null && values.TryGetValue(id, out long amount) ? amount : 0;

        private static void SetRewardTile(TMPro.TMP_Text label, long amount, string name)
        {
            if (label == null) return;
            label.transform.parent.gameObject.SetActive(amount > 0);
            if (amount > 0) label.text = $"<size=23>+{amount:N0}</size>\n{name}";
        }

        private static void LogConfirmedReward(LevelWinRewardResult response)
        {
            if (response.Status != "applied" || response.Granted == null || response.BalancesAfter == null) return;
            if (response.Granted.TryGetValue(CoinsId, out long coins) && response.BalancesAfter.TryGetValue(CoinsId, out long coinBalance))
                LevelAnalytics.CoinsEarned((int)Math.Min(int.MaxValue, coins), "welcome_reward", (int)Math.Min(int.MaxValue, coinBalance));
            if (response.Granted.TryGetValue(LevelUpId, out long boosts) && response.BalancesAfter.TryGetValue(LevelUpId, out long boostBalance))
                LevelAnalytics.PowerUpGranted(GameController.PowerUpType.levelUp, (int)Math.Min(int.MaxValue, boosts),
                    "welcome_reward", (int)Math.Min(int.MaxValue, boostBalance));
        }

        internal static bool IsConfirmed(string status) => status == "applied" || status == "already_claimed";

        private bool IsCurrent(int request, string owner, long session, string environment) =>
            this != null && isActiveAndEnabled && request == generation && ApplePurchaseRecovery.SessionMatches(owner, session, environment);

        private void Claim() => ClaimAsync(false);
        private void GetMore() => ClaimAsync(true);

        private async void ClaimAsync(bool openStore)
        {
            if (!opened || busy || !PowerUpStore.CanAccessStore || (openStore && (store == null || !store.CanOpenFromReward))) return;
            busy = true;
            SetButtons();
            SetFeedback(confirmed ? "Refreshing your wallet…" : "Claiming your reward…");
            int request = generation;
            string owner = AccountService.PlayerId, environment = CloudBootstrap.EnvironmentName;
            long session = AccountService.SessionRevision;
            try
            {
                if (!confirmed)
                {
                    var response = await CloudFunctions.WelcomeRewardAsync(true, owner, session, environment);
                    if (!IsCurrent(request, owner, session, environment)) return;
                    if (!IsConfirmed(response?.Status))
                    {
                        SetFeedback(response?.Status == "pending" ? "Your reward is processing. Please check again later." :
                            "Reward not confirmed. Please try again.");
                        return;
                    }
                    confirmed = true;
                    LogConfirmedReward(response);
                }
                bool refreshed = await PlayerWallet.RefreshAfterMutationAsync(owner, session, environment);
                if (!IsCurrent(request, owner, session, environment)) return;
                if (!refreshed) { SetFeedback("Reward claimed. Reconnect to refresh your wallet."); return; }
                if (openStore && (store == null || !store.TryOpenFromReward()))
                {
                    SetFeedback("Reward claimed. The Store is unavailable right now.");
                    return;
                }
                Close();
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[WelcomeReward] Claim unavailable: " + exception.Message);
                if (IsCurrent(request, owner, session, environment)) SetFeedback(confirmed ? "Reward claimed. Try again to refresh your wallet." : "Reward not confirmed. Please try again.");
            }
            finally
            {
                if (this != null && request == generation) { busy = false; SetButtons(); }
            }
        }

        private void SetButtons()
        {
            bool ready = !busy && PowerUpStore.CanAccessStore;
            if (claimButton != null) claimButton.interactable = ready;
            if (getMoreButton != null) getMoreButton.interactable = ready && store != null && store.CanOpenFromReward;
            if (closeButton != null) closeButton.interactable = !busy;
        }

        private void SetFeedback(string text) { if (feedback != null) feedback.text = text; }
        private void Dismiss() { if (opened && !busy) Close(); }
        private void Close()
        {
            dismissed = true;
            opened = false;
            UIPanelAnimator.SetAnimatedActive(panel, false);
        }
    }
}
