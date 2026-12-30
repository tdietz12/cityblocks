using System;
using System.Collections.Generic;
using System.Globalization;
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
        [SerializeField] private TMPro.TMP_Text feedback;
        [SerializeField] private TMPro.TMP_Text coinReward;
        [SerializeField] private TMPro.TMP_Text levelUpReward;
        [SerializeField] private DailyLoginStreakUI dailyReward;
        [SerializeField] private SignInPanel signIn;
        [SerializeField] private StoreScreen store;

        private bool hasLevelWin, needsCheck, checking, eligible, opened, dismissed, busy, confirmed;
        private int generation, offerRevision;
        private float priorityUntil;
        private double offerDeadline;

        internal bool BlocksDaily => (panel != null && panel.activeInHierarchy) ||
            (!dismissed && hasLevelWin && PowerUpStore.CanAccessStore && !(signIn != null && signIn.IsShowing) &&
                (eligible || ((needsCheck || checking) && Time.unscaledTime < priorityUntil)));

        internal double OfferSecondsRemaining => isActiveAndEnabled && PowerUpStore.CanAccessStore
            ? Math.Max(0, offerDeadline - Time.realtimeSinceStartupAsDouble) : 0;

        private void Awake()
        {
            if (panel != null) panel.SetActive(false);
            if (claimButton != null) claimButton.onClick.AddListener(Claim);
        }

        private void OnDestroy()
        {
            if (claimButton != null) claimButton.onClick.RemoveListener(Claim);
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
            QueueCheck();
        }

        private void QueueCheck()
        {
            needsCheck = true;
            priorityUntil = Time.unscaledTime + 2f;
        }

        internal void RefreshOfferOnStoreEntry() => QueueCheck();

        private void InvalidateOffer()
        {
            ++offerRevision;
            offerDeadline = 0;
        }

        private void SessionChanged(string _)
        {
            ++generation;
            InvalidateOffer();
            eligible = opened = dismissed = busy = confirmed = checking = false;
            if (panel != null) UIPanelAnimator.SetAnimatedActive(panel, false);
            QueueCheck();
        }

        private void OnlineChanged(bool online)
        {
            if (online) QueueCheck();
            else InvalidateOffer();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) InvalidateOffer();
            else QueueCheck();
        }

        private void LevelRewardReported(int level, LevelWinRewardResult result)
        {
            if (level == LevelId && IsConfirmed(result?.Status)) QueueCheck();
        }

        private void Update()
        {
            if (needsCheck && !checking && !busy && !opened && (hasLevelWin || dismissed || (store != null && store.IsShowing)) &&
                PowerUpStore.CanAccessStore) CheckStatus();
            if (panel == null || dismissed) return;
            if (opened)
            {
                SetButtons();
                return;
            }
            if (!hasLevelWin || !eligible || !PowerUpStore.CanAccessStore || (signIn != null && signIn.IsShowing) ||
                (dailyReward != null && dailyReward.IsShowingOrPending) || (store != null && store.IsShowing)) return;
            opened = true;
            SetButtons();
            UIPanelAnimator.SetAnimatedActive(panel, true);
            if (claimButton != null && UnityEngine.EventSystems.EventSystem.current != null)
            {
                claimButton.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
                UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(claimButton.gameObject);
            }
        }

        private async void CheckStatus()
        {
            checking = true;
            needsCheck = false;
            int request = generation, sample = offerRevision;
            double sentAt = Time.realtimeSinceStartupAsDouble;
            string owner = AccountService.PlayerId, environment = CloudBootstrap.EnvironmentName;
            long session = AccountService.SessionRevision;
            try
            {
                var response = await CloudFunctions.WelcomeRewardAsync(false, owner, session, environment);
                if (!IsCurrent(request, owner, session, environment) || sample != offerRevision) return;
                offerDeadline = ReadOfferDeadline(response, sentAt);
                eligible = response?.Status == "eligible";
                if (eligible) ShowRewardOffer(response.Granted);
                SetFeedback(string.Empty);
            }
            catch (Exception exception)
            {
                if (IsCurrent(request, owner, session, environment) && sample == offerRevision) InvalidateOffer();
                Debug.LogWarning("[WelcomeReward] Status unavailable: " + exception.Message);
            }
            finally { if (this != null && request == generation) checking = false; }
        }

        internal static double ReadOfferDeadline(LevelWinRewardResult response, double sentAt)
        {
            const DateTimeStyles utc = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
            if (!IsConfirmed(response?.Status) ||
                !DateTimeOffset.TryParse(response.ServerTimeUtc, CultureInfo.InvariantCulture, utc, out var serverTime) ||
                !DateTimeOffset.TryParse(response.WelcomeOfferExpiresUtc, CultureInfo.InvariantCulture, utc, out var expiry)) return 0;
            double seconds = (expiry - serverTime).TotalSeconds;
            // Anchor to request start so network delay cannot extend the window.
            return seconds > 0 && seconds <= TimeSpan.FromHours(24).TotalSeconds ? sentAt + seconds : 0;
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

        private async void Claim()
        {
            if (!opened || busy || !PowerUpStore.CanAccessStore) return;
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
                    int sample = offerRevision;
                    double sentAt = Time.realtimeSinceStartupAsDouble;
                    var response = await CloudFunctions.WelcomeRewardAsync(true, owner, session, environment);
                    if (!IsCurrent(request, owner, session, environment)) return;
                    if (!IsConfirmed(response?.Status))
                    {
                        SetFeedback(response?.Status == "pending" ? "Reward is processing. Try again later." :
                            "Reward not confirmed. Please try again.");
                        return;
                    }
                    confirmed = true;
                    if (sample == offerRevision) offerDeadline = ReadOfferDeadline(response, sentAt);
                    LogConfirmedReward(response);
                }
                bool refreshed = await PlayerWallet.RefreshAfterMutationAsync(owner, session, environment);
                if (!IsCurrent(request, owner, session, environment)) return;
                if (!refreshed) { SetFeedback("Reward claimed. Reconnect to refresh."); return; }
                if (store == null || !store.TryOpenFromReward())
                {
                    SetFeedback("Reward claimed. Store unavailable. Try again.");
                    return;
                }
                Close();
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[WelcomeReward] Claim unavailable: " + exception.Message);
                if (IsCurrent(request, owner, session, environment)) SetFeedback(confirmed ? "Reward claimed. Try again to refresh." : "Reward not confirmed. Please try again.");
            }
            finally
            {
                if (this != null && request == generation) { busy = false; SetButtons(); }
            }
        }

        private void SetButtons()
        {
            bool online = PowerUpStore.CanAccessStore;
            if (claimButton != null) claimButton.interactable = !busy && online;
            if (!busy && !online) SetFeedback(confirmed ? "Reward claimed. Reconnect to refresh." : "Reconnect to claim your reward.");
        }

        private void SetFeedback(string text) { if (feedback != null) feedback.text = text; }
        private void Close()
        {
            dismissed = true;
            opened = false;
            UIPanelAnimator.SetAnimatedActive(panel, false);
        }
    }
}
