using CloudServices;
using TMPro;
using UnityEngine;

namespace UI
{
    /// <summary>Verified first-run choices or retained-account recovery; waits behind the daily popup.</summary>
    public class SignInPanel : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private GameObject panel;
        [SerializeField] private UnityEngine.UI.Button appleButton;
        [SerializeField] private UnityEngine.UI.Button guestButton;
        [SerializeField] private UnityEngine.UI.Button gameCenterButton;
        [SerializeField] private TMP_Text feedbackLabel;
        [SerializeField] private TMP_Text titleLabel;
        [SerializeField] private TMP_Text bodyLabel;
        [Tooltip("Daily reward popup on the same menu; this panel waits until it has closed.")]
        [SerializeField] private DailyLoginStreakUI dailyReward;

        [Header("Timing")]
        [SerializeField, Min(0.1f)] private float checkInterval = 0.5f;
        [SerializeField, Min(0f)] private float openDelay = 0.6f;

        private bool open;
        private bool busy;
        private bool recoveryDismissed;
        private float nextCheckAt;
        private float eligibleSince = -1f;
        private TMP_Text guestLabel;
        private string originalTitle;
        private string originalBody;
        private string originalGuest;

        private void Awake()
        {
            if (appleButton != null) appleButton.onClick.AddListener(OnAppleClicked);
            if (guestButton != null)
            {
                guestButton.onClick.AddListener(OnGuestClicked);
                guestLabel = guestButton.GetComponentInChildren<TMP_Text>(true);
                originalGuest = guestLabel != null ? guestLabel.text : "Play as Guest";
            }
            if (gameCenterButton != null) gameCenterButton.onClick.AddListener(OnGameCenterClicked);
            originalTitle = titleLabel != null ? titleLabel.text : "";
            originalBody = bodyLabel != null ? bodyLabel.text : "";
            if (panel != null) panel.SetActive(false);
        }

        private void OnDestroy()
        {
            if (appleButton != null) appleButton.onClick.RemoveListener(OnAppleClicked);
            if (guestButton != null) guestButton.onClick.RemoveListener(OnGuestClicked);
            if (gameCenterButton != null) gameCenterButton.onClick.RemoveListener(OnGameCenterClicked);
        }

        internal static bool ShouldClosePrompt(bool choiceEligible, bool recoveryEligible, bool verifying) =>
            !choiceEligible && !recoveryEligible && !verifying;

        internal static bool ShouldCloseOfflineRecovery(bool choiceEligible, bool networkAvailable, bool actionBusy) =>
            !choiceEligible && !networkAvailable && !actionBusy;

        internal bool IsShowing => panel != null && panel.activeInHierarchy;

        private void Update()
        {
            if (panel == null || Time.unscaledTime < nextCheckAt) return;
            nextCheckAt = Time.unscaledTime + checkInterval;
            bool networkAvailable = Application.internetReachability != NetworkReachability.NotReachable;
            bool choice = AccountService.ShouldOfferSignIn;
            bool recovery = AccountService.ShouldOfferGameCenterRecovery && networkAvailable;
            if (open)
            {
                if (ShouldCloseOfflineRecovery(choice, networkAvailable, busy) ||
                    (!busy && ShouldClosePrompt(choice, recovery, AccountService.IdentityVerificationPending))) Close();
                else RefreshControls();
                return;
            }
            bool eligible = (choice || (recovery && !recoveryDismissed)) &&
                (dailyReward == null || !dailyReward.BlocksSignIn);
            if (!eligible) { eligibleSince = -1f; return; }
            if (eligibleSince < 0f) eligibleSince = Time.unscaledTime;
            if (Time.unscaledTime - eligibleSince >= openDelay) Open();
        }

        private void Open()
        {
            open = true;
            SetFeedback("");
            RefreshControls();
            UIPanelAnimator.SetAnimatedActive(panel, true);
        }

        private void Close()
        {
            open = false;
            eligibleSince = -1f;
            UIPanelAnimator.SetAnimatedActive(panel, false);
        }

        private void RefreshControls()
        {
            bool choice = AccountService.ShouldOfferSignIn;
            bool ready = !busy && !AccountService.IdentityVerificationPending;
            if (appleButton != null)
            {
                appleButton.gameObject.SetActive(choice);
                appleButton.interactable = ready && choice;
            }
            if (guestButton != null) guestButton.interactable = !busy;
            if (guestLabel != null) guestLabel.text = choice ? originalGuest : "NOT NOW";
            if (gameCenterButton != null)
            {
                gameCenterButton.gameObject.SetActive(AccountService.GameCenterSupported);
                gameCenterButton.interactable = ready && Application.internetReachability != NetworkReachability.NotReachable;
            }
            if (titleLabel != null) titleLabel.text = choice ? originalTitle : "GAME CENTER RECOVERY";
            if (bodyLabel != null) bodyLabel.text = choice ? originalBody :
                "Retry your retained Game Center account. Your current account and progress will not be replaced.";
        }

        private async void OnGameCenterClicked()
        {
            if (busy || !open || !AccountService.GameCenterSupported || AccountService.IdentityVerificationPending) return;
            busy = true;
            RefreshControls();
            SetFeedback("Verifying your retained account...");
            var result = await AccountService.RecoverGameCenterAsync();
            if (this == null) return;
            busy = false;
            if (result == AccountService.GameCenterRecoveryResult.Recovered) { Close(); return; }
            switch (result)
            {
                case AccountService.GameCenterRecoveryResult.Offline:
                    SetFeedback("Connect to the internet, then retry Game Center."); break;
                case AccountService.GameCenterRecoveryResult.Pending:
                    SetFeedback("Game Center is still waiting. Finish its sign-in sheet, then retry."); break;
                case AccountService.GameCenterRecoveryResult.DifferentAccount:
                    SetFeedback("Game Center does not match this retained player. Nothing switched. Check Account Settings after closing this panel."); break;
                case AccountService.GameCenterRecoveryResult.Unavailable:
                    SetFeedback("No retained session is available for safe recovery. No new account was created."); break;
                default:
                    SetFeedback("Could not verify Game Center. Check your connection and retry. Credentials kept."); break;
            }
            RefreshControls();
        }

        private async void OnAppleClicked()
        {
            if (busy || !open || !AccountService.ShouldOfferSignIn) return;
            busy = true;
            RefreshControls();
            SetFeedback("Signing in...");
            var result = await AccountService.SignInWithAppleAsync();
            if (this == null) return;
            busy = false;
            if (result == AccountService.AppleSignInResult.Success) { Close(); return; }
            SetFeedback(result == AccountService.AppleSignInResult.Cancelled ? "" :
                "Couldn't sign in. Check your connection and try again.");
            RefreshControls();
        }

        private void OnGuestClicked()
        {
            if (busy || !open) return;
            if (AccountService.ShouldOfferSignIn) AccountService.ContinueAsGuest();
            else recoveryDismissed = true; // NOT NOW is dismissal only, never a persisted Guest choice.
            Close();
        }

        private void SetFeedback(string message)
        {
            if (feedbackLabel != null) feedbackLabel.text = message;
        }
    }
}
