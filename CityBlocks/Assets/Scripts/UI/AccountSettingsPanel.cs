using System;
using CloudServices;
using TMPro;
using UnityEngine;

namespace UI
{
    /// <summary>
    /// Settings screen (opened by StartPanel ▸ TopBar ▸ Settings) with the Account section: shows how the player is
    /// signed in, links Sign in with Apple, and offers "Switch to that account?" when the Apple ID or this device's
    /// Game Center account already belongs to a different player. Never force-links.
    /// </summary>
    public class AccountSettingsPanel : MonoBehaviour
    {
        [Header("Panel")]
        [SerializeField] private GameObject panel;
        [SerializeField] private UnityEngine.UI.Button closeButton;
        [Tooltip("Card that resizes to fit the visible account rows.")]
        [SerializeField] private RectTransform card;
        [Tooltip("Vertical Layout Group holding the account rows (anchored to the card's top).")]
        [SerializeField] private RectTransform content;
        [Tooltip("Space below the last visible row.")]
        [SerializeField, Min(0f)] private float bottomPadding = 24f;

        [Header("Account section")]
        [SerializeField] private TMP_Text statusLabel;
        [SerializeField] private TMP_Text detailLabel;
        [SerializeField] private UnityEngine.UI.Button appleButton;
        [Tooltip("Shown only when this device's Game Center account belongs to a different player.")]
        [SerializeField] private UnityEngine.UI.Button gameCenterButton;
        [SerializeField] private TMP_Text feedbackLabel;
        [SerializeField] private TMP_Text playerIdLabel;
        [Tooltip("Reads linked identities for the current Unity player only. Never signs in, links, or switches.")]
        [SerializeField] private UnityEngine.UI.Button refreshStatusButton;
        [Tooltip("Development builds only: sanitized routing metadata and observed startup/link stages.")]
        [SerializeField] private TMP_Text connectionDiagnosticsLabel;

        [Header("Purchases section")]
        [Tooltip("Apple-required Restore Purchases. Never purchases or grants; the result modal shows the outcome.")]
        [SerializeField] private UnityEngine.UI.Button restorePurchasesButton;

        [Header("Privacy section")]
        [SerializeField] private UnityEngine.UI.Button analyticsConsentButton;
        private TMP_Text analyticsConsentLabel;

        [Header("Switch account dialog")]
[SerializeField] private GameObject confirmDialog;
        [SerializeField] private TMP_Text confirmMessage;
        [SerializeField] private UnityEngine.UI.Button confirmButton;
        [SerializeField] private UnityEngine.UI.Button cancelButton;

        [Header("Delete Account")]
        [SerializeField] private UnityEngine.UI.Button deleteAccountButton;
        [SerializeField] private GameObject deleteDialog;
        [SerializeField] private TMP_Text deleteMessage;
        [SerializeField] private UnityEngine.UI.Button deleteConfirmButton;
        [SerializeField] private UnityEngine.UI.Button deleteCancelButton;
        private TMP_Text deleteConfirmLabel;
        private string deleteOwner;
        private string deleteEnvironment;
        private long deleteSession;

        private static GameObject visiblePanel;
        /// <summary>Includes the exit animation, until the modal is actually inactive.</summary>
        public static bool IsVisible => visiblePanel != null && visiblePanel.activeInHierarchy;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetVisibility() => visiblePanel = null;

        private bool open;
        private bool busy;
        private bool statusRefreshBusy;
        private bool lastKnownOnline;
        private Func<System.Threading.Tasks.Task<bool>> pendingSwitch;
        private string switchOwner;
        private string switchEnvironment;
        private long switchSession;
        private UnityEngine.UI.Button playerIdCopyButton;

        private void Awake()
        {
            if (playerIdLabel != null)
            {
                playerIdCopyButton = playerIdLabel.GetComponent<UnityEngine.UI.Button>();
                if (playerIdCopyButton == null) playerIdCopyButton = playerIdLabel.gameObject.AddComponent<UnityEngine.UI.Button>();
                playerIdCopyButton.transition = UnityEngine.UI.Selectable.Transition.None;
                playerIdCopyButton.targetGraphic = playerIdLabel;
                playerIdLabel.raycastTarget = true;
                playerIdCopyButton.interactable = !string.IsNullOrEmpty(AccountService.PlayerId);
                playerIdCopyButton.onClick.AddListener(OnCopyPlayerIdClicked);
            }
            if (analyticsConsentButton != null)
            {
                analyticsConsentLabel = analyticsConsentButton.GetComponentInChildren<TMP_Text>(true);
                analyticsConsentButton.onClick.AddListener(OnAnalyticsConsentClicked);
            }
            AnalyticsSink.ConsentChanged += OnAnalyticsConsentChanged;
            RefreshAnalyticsConsent();
            lastKnownOnline = ConnectivityService.IsOnline;
            if (refreshStatusButton != null) refreshStatusButton.onClick.AddListener(OnRefreshStatusClicked);
            if (restorePurchasesButton != null) restorePurchasesButton.onClick.AddListener(OnRestorePurchasesClicked);
            AccountService.IdentityReadChanged += OnIdentityReadChanged;
            AccountConnectionDiagnostics.Changed += OnConnectionDiagnosticsChanged;
            AccountService.SessionChanged += OnSessionChanged;
            ConnectivityService.OnlineChanged += OnConnectivityChanged;
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (appleButton != null) appleButton.onClick.AddListener(OnAppleClicked);
            if (gameCenterButton != null) gameCenterButton.onClick.AddListener(OnGameCenterClicked);
            if (confirmButton != null) confirmButton.onClick.AddListener(OnConfirmSwitch);
            if (cancelButton != null) cancelButton.onClick.AddListener(HideConfirm);
            if (deleteAccountButton != null) deleteAccountButton.onClick.AddListener(OnDeleteAccountClicked);
            if (deleteConfirmButton != null)
            {
                deleteConfirmLabel = deleteConfirmButton.GetComponentInChildren<TMP_Text>(true);
                deleteConfirmButton.onClick.AddListener(OnConfirmDelete);
            }
            if (deleteCancelButton != null) deleteCancelButton.onClick.AddListener(HideDeleteDialog);
            AccountDeletionService.Changed += OnDeletionChanged;
            if (deleteDialog != null) deleteDialog.SetActive(false);
            if (panel != null) panel.SetActive(false);
            if (connectionDiagnosticsLabel != null) connectionDiagnosticsLabel.gameObject.SetActive(AccountConnectionDiagnostics.Enabled);
            if (confirmDialog != null) confirmDialog.SetActive(false);
            AccountService.KindChanged += OnKindChanged;
        }

        private void OnConnectionDiagnosticsChanged()
        {
            if (!open) return;
            UpdateConnectionDiagnostics();
            FitCard();
        }

        private void UpdateConnectionDiagnostics()
        {
            if (connectionDiagnosticsLabel == null) return;
            bool enabled = AccountConnectionDiagnostics.Enabled;
            connectionDiagnosticsLabel.gameObject.SetActive(enabled);
            if (!enabled) return;
            string text = AccountConnectionDiagnostics.Summary();
            connectionDiagnosticsLabel.text = text;
            connectionDiagnosticsLabel.rectTransform.sizeDelta = new Vector2(connectionDiagnosticsLabel.rectTransform.sizeDelta.x,
                connectionDiagnosticsLabel.GetPreferredValues(text, connectionDiagnosticsLabel.rectTransform.rect.width, float.PositiveInfinity).y);
        }

        private void OnIdentityReadChanged() { if (open) Refresh(); }

        internal static bool ShouldRefreshAfterReconnect(bool wasOnline, bool online, bool panelOpen,
            bool accountBusy, bool refreshBusy, bool canRead) =>
            !wasOnline && online && panelOpen && !accountBusy && !refreshBusy && canRead;

        private void OnConnectivityChanged(bool online)
        {
            bool wasOnline = lastKnownOnline;
            lastKnownOnline = online;
            if (!open) return;
            Refresh();
            if (ShouldRefreshAfterReconnect(wasOnline, online, open, busy, statusRefreshBusy,
                AccountService.CanRefreshAccountStatus)) OnRefreshStatusClicked();
        }

        private void OnSessionChanged(string player)
        {
            pendingSwitch = null;
            if (!open) return;
            if (!busy) { HideConfirm(); HideDeleteDialog(); }
Refresh();
        }

        private async void OnRefreshStatusClicked()
        {
            if (busy || statusRefreshBusy || !open || !AccountService.CanRefreshAccountStatus) return;
            statusRefreshBusy = true;
            SetFeedback("");
            Refresh();
            await AccountService.RefreshAccountStatusAsync();
            if (this == null) return;
            statusRefreshBusy = false;
            if (open) Refresh();
        }

        private bool restoreBusy;

        /// <summary>Single tap = explicit user request. Close-only modal reports the sanitized result.</summary>
        private async void OnRestorePurchasesClicked()
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (busy || restoreBusy || !open || provider == null) return;
            if (!provider.CanRestoreFromSettings || !ConnectivityService.IsOnline || !CloudBootstrap.IsSignedIn)
            { SetFeedback(RestoreUnavailableMessage(ConnectivityService.IsOnline && CloudBootstrap.IsSignedIn)); return; }
            restoreBusy = true;
            SetFeedback("Restoring purchases...");
            RefreshRestoreButton();
            try { await provider.RestoreFromSettingsAsync(); }
            finally
            {
                restoreBusy = false;
                if (this != null) { SetFeedback(""); RefreshRestoreButton(); }
            }
        }

        internal static string RestoreUnavailableMessage(bool onlineSignedIn) => onlineSignedIn
            ? "Restore isn't available right now. Restart the app and try Restore before opening the Store."
            : "Connect to the internet and sign in to restore purchases.";

        private void RefreshRestoreButton()
        {
            if (restorePurchasesButton == null) return;
            restorePurchasesButton.gameObject.SetActive(true);
            // Stays tappable so an unavailable state explains itself instead of silently doing nothing.
            restorePurchasesButton.interactable = !busy && !restoreBusy;
        }

        private void OnAnalyticsConsentClicked()
        {
            if (!open || busy) return;
            AnalyticsSink.SetAnalyticsEnabled(!AnalyticsSink.AnalyticsEnabled);
        }

        private void OnAnalyticsConsentChanged(bool enabled) => RefreshAnalyticsConsent();

        private void RefreshAnalyticsConsent()
        {
            if (analyticsConsentButton == null) return;
            analyticsConsentButton.interactable = !busy;
            if (analyticsConsentLabel != null)
                analyticsConsentLabel.text = AnalyticsSink.AnalyticsEnabled ? "Analytics: ON" : "Analytics: OFF";
        }

        internal static bool CopyPlayerId(string playerId)
        {
            if (string.IsNullOrWhiteSpace(playerId)) return false;
            GUIUtility.systemCopyBuffer = playerId;
            return true;
        }

        private void OnCopyPlayerIdClicked()
        {
            if (!open || !CopyPlayerId(AccountService.PlayerId)) return;
            SetFeedback("Player ID copied.");
        }

        private void OnDestroy()
        {
            if (playerIdCopyButton != null) playerIdCopyButton.onClick.RemoveListener(OnCopyPlayerIdClicked);
            AnalyticsSink.ConsentChanged -= OnAnalyticsConsentChanged;
            if (analyticsConsentButton != null) analyticsConsentButton.onClick.RemoveListener(OnAnalyticsConsentClicked);
            if (visiblePanel == panel) visiblePanel = null;
            if (restorePurchasesButton != null) restorePurchasesButton.onClick.RemoveListener(OnRestorePurchasesClicked);
            if (refreshStatusButton != null) refreshStatusButton.onClick.RemoveListener(OnRefreshStatusClicked);
            AccountService.IdentityReadChanged -= OnIdentityReadChanged;
            AccountConnectionDiagnostics.Changed -= OnConnectionDiagnosticsChanged;
            AccountService.SessionChanged -= OnSessionChanged;
            ConnectivityService.OnlineChanged -= OnConnectivityChanged;
            AccountService.KindChanged -= OnKindChanged;
            if (closeButton != null) closeButton.onClick.RemoveListener(Close);
            if (appleButton != null) appleButton.onClick.RemoveListener(OnAppleClicked);
            if (gameCenterButton != null) gameCenterButton.onClick.RemoveListener(OnGameCenterClicked);
            if (confirmButton != null) confirmButton.onClick.RemoveListener(OnConfirmSwitch);
            if (cancelButton != null) cancelButton.onClick.RemoveListener(HideConfirm);
            if (deleteAccountButton != null) deleteAccountButton.onClick.RemoveListener(OnDeleteAccountClicked);
            if (deleteConfirmButton != null) deleteConfirmButton.onClick.RemoveListener(OnConfirmDelete);
            if (deleteCancelButton != null) deleteCancelButton.onClick.RemoveListener(HideDeleteDialog);
            AccountDeletionService.Changed -= OnDeletionChanged;
        }

        private void Update()
        {
            if (!open || busy || !Input.GetKeyDown(KeyCode.Escape)) return;
            if (deleteDialog != null && deleteDialog.activeSelf) HideDeleteDialog();
            else if (confirmDialog != null && confirmDialog.activeSelf) HideConfirm();
            else Close();
        }

        /// <summary>Wired to the Settings button.</summary>
        public void Open()
        {
            if (panel == null || open) return;
            visiblePanel = panel;
            open = true;
            SetFeedback("");
            HideConfirm();
            HideDeleteDialog();
            // Activate first: layout (FitCard) reports zero height for inactive objects.
            UIPanelAnimator.SetAnimatedActive(panel, true);
            Refresh();
        }

        public void Close()
        {
            if (!open || busy) return;
            HideDeleteDialog();
            open = false;
            UIPanelAnimator.SetAnimatedActive(panel, false);
        }

        private void OnKindChanged(string kind)
        {
            if (open) Refresh();
        }

        internal static void DescribeIdentity(AccountService.IdentityReadState state, bool backgroundPending,
            bool gameCenterLinked, bool appleLinked, AccountService.GameCenterStatus native,
            out string status, out string detail)
        {
            string device = native == AccountService.GameCenterStatus.Authenticated ? "Device Game Center is authenticated." :
                native == AccountService.GameCenterStatus.Pending ? "Device Game Center is pending." :
                native == AccountService.GameCenterStatus.Failed ? "Device Game Center is not authenticated." : "Game Center is unavailable on this platform.";
            if (state == AccountService.IdentityReadState.Checking)
            {
                status = "Checking account links...";
                detail = "Reading the current Unity player only. No account will be linked or switched. " + device;
            }
            else if (state == AccountService.IdentityReadState.Unavailable)
            {
                status = "Account status unavailable";
                detail = "Linked accounts could not be verified. Keep this session and refresh when connected. " + device;
            }
            else if (state != AccountService.IdentityReadState.Verified)
            {
                status = backgroundPending ? "Account verification pending" : "Account status not verified";
                detail = "Refresh account status to check this Unity player's links. A native Game Center sign-in alone is not link proof. " + device;
            }
            else if (gameCenterLinked)
            {
                status = "Game Center link verified";
                detail = "Unity confirmed a Game Center link for the current player. " + device;
            }
            else if (appleLinked)
            {
                status = "Apple link verified";
                detail = "Unity confirmed an Apple link for this player; no Game Center link was returned. " + device;
            }
            else
            {
                status = "No Apple/Game Center link";
                detail = "Unity returned neither link for the current player. No account has been linked or switched. " + device;
            }
        }

        private void Refresh()
        {
            AccountService.IdentityReadState state = AccountService.AccountIdentityStatus;
            DescribeIdentity(state, AccountService.IdentityVerificationPending,
                AccountService.VerifiedGameCenterLink, AccountService.VerifiedAppleLink, AccountService.GameCenter,
                out string status, out string detail);
            if (statusLabel != null)
            {
                statusLabel.text = status;
                statusLabel.rectTransform.sizeDelta = new Vector2(statusLabel.rectTransform.sizeDelta.x,
                    statusLabel.GetPreferredValues(status, statusLabel.rectTransform.rect.width, float.PositiveInfinity).y);
            }
            if (detailLabel != null)
            {
                detailLabel.text = detail;
                detailLabel.rectTransform.sizeDelta = new Vector2(detailLabel.rectTransform.sizeDelta.x,
                    detailLabel.GetPreferredValues(detail, detailLabel.rectTransform.rect.width, float.PositiveInfinity).y);
            }
            bool verified = state == AccountService.IdentityReadState.Verified && !statusRefreshBusy;
            if (appleButton != null) appleButton.gameObject.SetActive(verified && !AccountService.VerifiedAppleLink);
            if (gameCenterButton != null) gameCenterButton.gameObject.SetActive(verified && !AccountService.VerifiedGameCenterLink && AccountService.HasGameCenterConflict);
            if (refreshStatusButton != null) refreshStatusButton.gameObject.SetActive(true);
            if (playerIdLabel != null) playerIdLabel.text = CloudBootstrap.IsSignedIn ? "Player ID: " + AccountService.PlayerId : "";
            if (playerIdCopyButton != null) playerIdCopyButton.interactable = !string.IsNullOrEmpty(AccountService.PlayerId);
            SetButtonsInteractable(!busy);
            UpdateConnectionDiagnostics();
            FitCard();
        }

        /// <summary>Resizes the card so hidden rows (e.g. the Game Center switch button) don't leave a gap.</summary>
        private void FitCard()
        {
            if (card == null || content == null) return;
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            float rows = UnityEngine.UI.LayoutUtility.GetPreferredHeight(content);
            float top = -content.anchoredPosition.y;
            card.sizeDelta = new Vector2(card.sizeDelta.x, top + rows + bottomPadding);
        }

        private bool AccountActionContextMatches(string owner, long session, string environment) => open &&
            AccountDeletionService.CanMutate && CloudBootstrap.IsSignedIn &&
            AccountService.LinkContextMatches(owner, session, environment, AccountService.PlayerId,
                AccountService.SessionRevision, CloudBootstrap.EnvironmentName);

        private async void OnAppleClicked()
        {
            if (busy || statusRefreshBusy || !open || AccountService.AccountIdentityStatus != AccountService.IdentityReadState.Verified) return;
            string owner = AccountService.PlayerId;
            long session = AccountService.SessionRevision;
            string environment = CloudBootstrap.EnvironmentName;
            SetBusy(true, "Signing in...");
            AccountService.LinkResult result = await AccountService.LinkAppleAsync();
            if (this == null) return;
            SetBusy(false, "");
            if (!AccountActionContextMatches(owner, session, environment))
            {
                if (open) Refresh();
                return;
            }

            switch (result)
            {
                case AccountService.LinkResult.Linked:
                    SetFeedback("Apple ID linked.");
                    break;
                case AccountService.LinkResult.AlreadyLinked:
                    ShowConfirm("This Apple ID already has a City Blocks player. Switch to that player?", AccountService.SwitchToAppleAccountAsync);
                    break;
                case AccountService.LinkResult.Unsupported:
                    SetFeedback("Sign in with Apple is only available on iPhone and iPad.");
                    break;
                case AccountService.LinkResult.Failed:
                    SetFeedback("Couldn't sign in. Check your connection and try again.");
                    break;
            }
            Refresh();
        }

        private void OnGameCenterClicked()
        {
            if (busy || statusRefreshBusy || !open || AccountService.AccountIdentityStatus != AccountService.IdentityReadState.Verified) return;
            ShowConfirm("Your Game Center account already has a City Blocks player. Switch to that player?", AccountService.SwitchToGameCenterAccountAsync);
        }

        private void ShowConfirm(string question, Func<System.Threading.Tasks.Task<bool>> switchAction)
        {
            switchOwner = AccountService.PlayerId;
            switchSession = AccountService.SessionRevision;
            switchEnvironment = CloudBootstrap.EnvironmentName;
            pendingSwitch = switchAction;
            bool recoverable = AccountService.IsAppleLinked || AccountService.IsGameCenterLinked;
            string warning = recoverable
                ? "You'll be signed out of your current account."
                : "Your current guest account can't be recovered after switching.";
            if (confirmMessage != null) confirmMessage.text = question + "\n\n" + warning + " Levels and power-ups on this device stay as they are.";
            if (confirmDialog != null) UIPanelAnimator.SetAnimatedActive(confirmDialog, true);
        }

        private void HideConfirm()
        {
            if (busy) return;
            pendingSwitch = null;
            if (confirmDialog != null && confirmDialog.activeSelf) UIPanelAnimator.SetAnimatedActive(confirmDialog, false);
        }

        private async void OnConfirmSwitch()
        {
            if (busy || statusRefreshBusy || pendingSwitch == null || AccountService.AccountIdentityStatus != AccountService.IdentityReadState.Verified) return;
            if (!AccountActionContextMatches(switchOwner, switchSession, switchEnvironment)) { HideConfirm(); return; }
            Func<System.Threading.Tasks.Task<bool>> action = pendingSwitch;
            pendingSwitch = null;
            if (confirmDialog != null) UIPanelAnimator.SetAnimatedActive(confirmDialog, false);

            SetBusy(true, "Switching account...");
            bool switched = await action();
            SetBusy(false, switched ? "Switched account." : "Couldn't switch account. Try again later.");
            if (this == null) return;
            Refresh();
        }

        private void SetBusy(bool value, string message)
        {
            busy = value;
            SetFeedback(message);
            SetButtonsInteractable(!value);
        }

        private void SetButtonsInteractable(bool interactable)
        {
            bool verified = AccountDeletionService.CanMutate && AccountService.AccountIdentityStatus == AccountService.IdentityReadState.Verified && !statusRefreshBusy;
            if (deleteAccountButton != null) deleteAccountButton.interactable = interactable && !restoreBusy && !statusRefreshBusy;
            if (deleteConfirmButton != null) deleteConfirmButton.interactable = interactable && !restoreBusy;
            if (deleteCancelButton != null) deleteCancelButton.interactable = interactable;
            if (appleButton != null)appleButton.interactable = interactable && verified;
            if (gameCenterButton != null) gameCenterButton.interactable = interactable && verified;
            if (refreshStatusButton != null) refreshStatusButton.interactable = interactable && !statusRefreshBusy && AccountService.CanRefreshAccountStatus;
            if (closeButton != null) closeButton.interactable = interactable;
            if (confirmButton != null) confirmButton.interactable = interactable;
            if (cancelButton != null) cancelButton.interactable = interactable;
            RefreshRestoreButton();
            RefreshAnalyticsConsent();
        }

        private void RefreshDeletePresentation()
        {
            deleteOwner = AccountService.PlayerId;
            deleteEnvironment = CloudBootstrap.EnvironmentName;
            deleteSession = AccountService.SessionRevision;
            if (deleteMessage != null)
            {
                deleteMessage.text = AccountDeletionService.HasManualRequestReceipt || AccountDeletionService.HasUnconfirmedManualRequest
                    ? AccountDeletionService.LocalReceiptMessage
                    : AccountDeletionService.ConfirmationMessage;
            }
            if (deleteConfirmLabel != null)
                deleteConfirmLabel.text = AccountDeletionService.AwaitingFreshStart ? "Start fresh" :
                    AccountDeletionService.NeedsLocalClosure ? "Finish reset" :
                    AccountDeletionService.HasManualRequestReceipt ? "View request" :
                    AccountDeletionService.HasUnconfirmedManualRequest ? "Retry request" : "Request deletion";
        }

        private void OnDeleteAccountClicked()
        {
            if (!open || busy || restoreBusy || statusRefreshBusy || deleteDialog == null) return;
            HideConfirm();
            RefreshDeletePresentation();
            UIPanelAnimator.SetAnimatedActive(deleteDialog, true);
        }

        private void HideDeleteDialog()
        {
            if (busy) return;
            deleteOwner = null;
            deleteEnvironment = null;
            if (deleteDialog != null && deleteDialog.activeSelf) UIPanelAnimator.SetAnimatedActive(deleteDialog, false);
        }

        private async void OnConfirmDelete()
        {
            if (!open || busy || deleteDialog == null || !deleteDialog.activeSelf) return;
            // This batch is preparation only, including programmatically invoked Button events.
            if (!AccountDeletionService.LiveEnabled)
            {
                SetFeedback(AccountDeletionService.UnavailableMessage);
                if (deleteMessage != null) deleteMessage.text = AccountDeletionService.UnavailableMessage;
                return;
            }
            if (AccountDeletionService.AwaitingFreshStart)
            {
                SetBusy(true, "Starting a fresh guest game...");
                string fresh = await AccountDeletionService.StartFreshAsync();
                if (this == null) return;
                SetBusy(false, fresh);
                HideDeleteDialog();
                Refresh();
                return;
            }
            if (deleteOwner != AccountService.PlayerId || deleteSession != AccountService.SessionRevision ||
                deleteEnvironment != CloudBootstrap.EnvironmentName ||
                !AccountDeletionService.HasManualRequestReceipt &&
                    (!ConnectivityService.IsOnline || !CloudBootstrap.IsSignedIn && !AccountDeletionService.HasUnconfirmedManualRequest))
            { SetFeedback("Account or connection changed. No new request or device reset was started."); return; }
            SetBusy(true, AccountDeletionService.NeedsLocalClosure ? "Clearing this account from the device..." :
                AccountDeletionService.HasManualRequestReceipt ? "Reading deletion request..." : "Requesting account deletion...");
            string result = AccountDeletionService.HasManualRequestReceipt
                ? await AccountDeletionService.CheckStatusAsync()
                : await AccountDeletionService.ConfirmAsync();
            if (this == null) return;
            SetBusy(false, result);
            RefreshDeletePresentation();
            Refresh();
        }

        private void OnDeletionChanged()
        {
            if (!open) return;
            Refresh();
            if (!busy && deleteDialog != null && deleteDialog.activeSelf) RefreshDeletePresentation();
        }

        private void SetFeedback(string message)
        {
            if (feedbackLabel != null) feedbackLabel.text = message;
        }
    }
}
