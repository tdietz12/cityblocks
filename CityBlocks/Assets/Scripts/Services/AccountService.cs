using System;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Core;
using UnityEngine;

namespace CloudServices
{
    /// <summary>
    /// Decides how the player signs in and which account type they have.
    /// Order: cached session (instant, any linked account) → Game Center (silent when the device is signed in;
    /// iOS shows its own "Welcome back" banner) → anonymous fallback. When the player ends up anonymous or on a
    /// cached session without Game Center, Game Center is linked in the background as soon as it authenticates,
    /// so a reinstall on the same Apple ID restores the same PlayerId.
    /// Game Center is only used on iOS devices (never in the Editor).
    /// </summary>
    public static class AccountService
    {
        public const string KindGameCenter = "gamecenter";
        public const string KindApple = "apple";
        public const string KindAnonymous = "anonymous";
        public const string KindGuest = "guest";
        public const string KindSignedOut = "signed_out";

        public enum GameCenterStatus { Unsupported, Pending, Authenticated, Failed }
        public enum AppleSignInResult { Success, Cancelled, Unsupported, Failed }
        public enum LinkResult { Linked, AlreadyLinked, Cancelled, Unsupported, Failed }

        // Game Center's sign-in sheet can stay open indefinitely, so sign-in only waits this long before falling back.
        private const int GameCenterWaitMilliseconds = 6000;
        private const string KindPrefsKey = "cityblocks_account_kind";
        // Set once the player picks Apple or Guest on the sign-in panel; the panel never shows again after that.
        private const string ChoicePrefsKey = "cityblocks_signin_choice";

        private static Task<global::Apple.GameKit.GKLocalPlayer> gameCenterAuth;
        private static string cachedKind;
        private static global::AppleAuth.AppleAuthManager appleAuth;
        private static bool appleLinked;
        private static bool gameCenterLinked;
        // Game Center is signed in on the device but already belongs to a different player (never force-linked).
        private static bool gameCenterConflict;
        // Apple identity token kept after an AccountAlreadyLinked result so the player can choose to switch.
        private static string pendingAppleToken;
        private static bool identityVerified;
        private static bool identityVerificationPending;
        private static bool gameCenterRecoveryBusy;
        private static int identityGeneration;
        private static string lastSessionOwner;
        private static bool identityReadBusy;
        private static IdentityReadState identityReadState;
        private static string identityReadOwner;
        private static long identityReadSession;
        private static string identityReadEnvironment;
        private static bool identityReadGameCenter;
        private static bool identityReadApple;

        public enum IdentityReadState { NotChecked, Checking, Verified, Unavailable }
        public static event Action IdentityReadChanged;
        public static bool AccountStatusRefreshBusy => identityReadBusy;
        public static bool CanRefreshAccountStatus => !identityReadBusy && CloudBootstrap.IsSignedIn &&
            Unity.Services.Authentication.AuthenticationService.Instance.IsAuthorized &&
            Application.internetReachability != NetworkReachability.NotReachable;
        private static bool IdentityReadOwnerMatches => !string.IsNullOrEmpty(identityReadOwner) &&
            identityReadOwner == PlayerId && identityReadSession == SessionRevision && identityReadEnvironment == CloudBootstrap.EnvironmentName;
        public static IdentityReadState AccountIdentityStatus => !CloudBootstrap.IsSignedIn ||
            Application.internetReachability == NetworkReachability.NotReachable ||
            !Unity.Services.Authentication.AuthenticationService.Instance.IsAuthorized ? IdentityReadState.Unavailable :
            !IdentityReadOwnerMatches ? IdentityReadState.NotChecked : identityReadState;
        public static bool VerifiedGameCenterLink => AccountIdentityStatus == IdentityReadState.Verified && identityReadGameCenter;
        public static bool VerifiedAppleLink => AccountIdentityStatus == IdentityReadState.Verified && identityReadApple;

        internal readonly struct IdentityFacts
        {
            internal readonly string Owner;
            internal readonly bool GameCenterLinked;
            internal readonly bool AppleLinked;
            internal IdentityFacts(string owner, bool gameCenter, bool apple)
            { Owner = owner; GameCenterLinked = gameCenter; AppleLinked = apple; }
        }

        public enum GameCenterRecoveryResult { Recovered, Offline, Unavailable, Pending, DifferentAccount, Failed }
        public static bool IdentityVerificationPending => identityVerificationPending || gameCenterRecoveryBusy;

        /// <summary>Recovery is for retained credentials only; it never creates or switches a player.</summary>
        public static bool ShouldOfferGameCenterRecovery => GameCenterSupported && !IdentityVerificationPending &&
            ((!identityVerified && CloudBootstrap.IsSignedIn) ||
             (!CloudBootstrap.IsSignedIn && PlayerPrefs.GetString(KindPrefsKey, "") == KindGameCenter));

        internal static bool CanOfferAccountChoice(bool signedIn, bool verified, bool pending, string kind,
            bool choiceMade, GameCenterStatus gameCenter) => signedIn && verified && !pending &&
            kind == KindAnonymous && !choiceMade &&
            (gameCenter == GameCenterStatus.Failed || gameCenter == GameCenterStatus.Unsupported);

        internal static bool RecoveryIdentityMatches(string expectedOwner, string owner, string linkedGameCenter, string nativeGameCenter) =>
            !string.IsNullOrEmpty(owner) && (string.IsNullOrEmpty(expectedOwner) || expectedOwner == owner) &&
            !string.IsNullOrEmpty(linkedGameCenter) && linkedGameCenter == nativeGameCenter;

        /// <summary>Fires when the account kind changes (e.g. Game Center linked in the background).</summary>
        public static event Action<string> KindChanged;

        // A PlayerId alone is insufficient: A -> B -> A must invalidate the first A request.
        public static long SessionRevision { get; private set; }
        public static event Action<string> SessionChanged;
        private static Unity.Services.Authentication.IAuthenticationService observedAuth;

        internal static void ObserveAuthentication()
        {
            if (observedAuth != null) return;
            observedAuth = Unity.Services.Authentication.AuthenticationService.Instance;
            observedAuth.SignedIn += OnSessionSignedIn;
            observedAuth.SignedOut += OnSessionSignedOut;
        }

        private static void OnSessionSignedIn() => PublishSession(observedAuth.PlayerId);
        private static void OnSessionSignedOut() => PublishSession(null);
        private static void PublishSession(string playerId)
        {
            SessionRevision++;
            identityGeneration++;
            identityVerified = false;
            identityVerificationPending = !string.IsNullOrEmpty(playerId);
            appleLinked = false;
            gameCenterLinked = false;
            gameCenterConflict = false;
            pendingAppleToken = null;
            if (!string.IsNullOrEmpty(playerId)) lastSessionOwner = playerId;
try { SessionChanged?.Invoke(playerId); }
            catch (Exception exception) { Debug.LogException(exception); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            if (observedAuth != null)
            {
                observedAuth.SignedIn -= OnSessionSignedIn;
                observedAuth.SignedOut -= OnSessionSignedOut;
                observedAuth = null;
            }
            SessionRevision++;
            SessionChanged = null;
            gameCenterAuth = null;
            cachedKind = null;
            appleAuth = null;
            appleLinked = false;
            gameCenterLinked = false;
            gameCenterConflict = false;
            pendingAppleToken = null;
            identityVerified = false;
            identityVerificationPending = false;
            gameCenterRecoveryBusy = false;
            identityGeneration = 0;
            lastSessionOwner = null;
            identityReadBusy = false;
            identityReadState = IdentityReadState.NotChecked;
            identityReadOwner = null;
            identityReadSession = 0;
            identityReadEnvironment = null;
            identityReadGameCenter = false;
            identityReadApple = false;
            IdentityReadChanged = null;
            KindChanged = null;
        }

        public static bool GameCenterSupported => Application.platform == RuntimePlatform.IPhonePlayer;

        public static GameCenterStatus GameCenter
        {
            get
            {
                if (!GameCenterSupported) return GameCenterStatus.Unsupported;
                if (gameCenterAuth == null || !gameCenterAuth.IsCompleted) return GameCenterStatus.Pending;
                return gameCenterAuth.Status == TaskStatus.RanToCompletion && gameCenterAuth.Result != null &&
                       gameCenterAuth.Result.IsAuthenticated ? GameCenterStatus.Authenticated : GameCenterStatus.Failed;
            }
        }

        public static bool HasMadeSignInChoice => PlayerPrefs.HasKey(ChoicePrefsKey);

        public static bool IsAppleLinked => appleLinked;
        public static bool IsGameCenterLinked => gameCenterLinked;
        /// <summary>True when Game Center is signed in on this device but its account belongs to another player.</summary>
        public static bool HasGameCenterConflict => gameCenterConflict && !gameCenterLinked;
        public static string PlayerId => CloudBootstrap.IsSignedIn ? AuthenticationService.Instance.PlayerId : null;

        /// <summary>The Game Center nickname when Game Center is signed in on this device, otherwise null.</summary>
        public static string GameCenterAlias =>
            GameCenter == GameCenterStatus.Authenticated ? gameCenterAuth.Result.Alias : null;

        /// <summary>
        /// True when the sign-in panel should be offered: signed in with no linked account, no earlier Apple/Guest
        /// choice, and Game Center has finished without signing in (cancelled / signed out on this device).
        /// </summary>
        public static bool ShouldOfferSignIn => AccountDeletionService.CanMutate && CanOfferAccountChoice(CloudBootstrap.IsSignedIn,
            identityVerified, IdentityVerificationPending, Kind, HasMadeSignInChoice, GameCenter);


        /// <summary>Drives Sign in with Apple callbacks; call every frame (CloudBootstrap does).</summary>
        public static void Tick() => appleAuth?.Update();

        /// <summary>Account type for analytics/crash metadata: gamecenter, apple, anonymous or signed_out.</summary>
        public static string Kind
        {
            get
            {
                if (!CloudBootstrap.IsSignedIn) return KindSignedOut;
                if (cachedKind == null) cachedKind = PlayerPrefs.GetString(KindPrefsKey, KindAnonymous);
                return cachedKind;
            }
        }

        /// <summary>
        /// Signs in after UnityServices is initialized. Throws like the Authentication SDK on failure
        /// (CloudBootstrap handles offline/failure fallback).
        /// </summary>
        public static async Task SignInAsync()
        {
            if (!AccountDeletionService.CanMutate) throw new InvalidOperationException("Account deletion is pending; retained credentials were not changed.");
            int diagnosticAttempt = AccountConnectionDiagnostics.Begin(AccountConnectionDiagnostics.Lane.Startup, AccountConnectionDiagnostics.Stage.WaitForGameCenter);
            ObserveAuthentication();
            if (AccountDeletionService.FreshStartWasRequested ||
                AccountDeletionService.HasClosedReceiptHistory && !AuthenticationService.Instance.SessionTokenExists)
            {
                bool restoring = AuthenticationService.Instance.SessionTokenExists;
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
                if (AccountDeletionService.WasOwnerLocallyClosed(AuthenticationService.Instance.PlayerId, CloudBootstrap.EnvironmentName))
                {
                    AuthenticationService.Instance.SignOut(true);
                    throw new InvalidOperationException("Closed account credentials were refused; no old progress was restored.");
                }
                SaveChoice(KindGuest);
                SetKind(KindGuest);
                identityVerified = true;
                identityVerificationPending = false;
                AccountDeletionService.FinishFreshStart(AuthenticationService.Instance.PlayerId);
                LogSignedIn(KindGuest, !restoring);
                return;
            }
            StartGameCenter(diagnosticAttempt);

            if (AuthenticationService.Instance.SessionTokenExists)
            {
                AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.Startup, diagnosticAttempt, AccountConnectionDiagnostics.Stage.CachedSessionRestore, AccountConnectionDiagnostics.Outcome.Started);
                // Restores the same player silently, whatever accounts are linked to it.
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
                if (AccountDeletionService.WasOwnerLocallyClosed(AuthenticationService.Instance.PlayerId, CloudBootstrap.EnvironmentName))
                {
                    AuthenticationService.Instance.SignOut(true);
                    throw new InvalidOperationException("This account was closed on the device; its saved progress will not be restored.");
                }
                AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.Startup, diagnosticAttempt, AccountConnectionDiagnostics.Stage.CachedSessionRestored, AccountConnectionDiagnostics.Outcome.Succeeded);
                LogSignedIn("session", false);
                _ = RefreshKindAndLinkGameCenterAsync();
                return;
            }

            global::Apple.GameKit.GKLocalPlayer localPlayer = await WaitForGameCenterAsync(GameCenterWaitMilliseconds, diagnosticAttempt);
            if (localPlayer != null)
            {
                try
                {
                    await SignInWithGameCenterAsync(localPlayer, diagnosticAttempt);
                    bool isNew = await IsNewPlayerAsync();
                    SetKind(KindGameCenter);
                    gameCenterLinked = true;
                    identityVerified = true;
                    identityVerificationPending = false;
                    AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.Startup, diagnosticAttempt, AccountConnectionDiagnostics.Stage.GameCenterSignedIn, AccountConnectionDiagnostics.Outcome.Succeeded);
                    LogSignedIn(KindGameCenter, isNew);
                    return;
                }
                catch (Exception exception) when (!(exception is RequestFailedException) || exception is AuthenticationException)
                {
                    AccountConnectionDiagnostics.Failure(AccountConnectionDiagnostics.Lane.Startup, diagnosticAttempt, exception);
                    Debug.LogWarning("[AccountService] Game Center sign-in failed, falling back to anonymous: " + exception.Message);
                }
            }

            AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.Startup, diagnosticAttempt, AccountConnectionDiagnostics.Stage.AnonymousFallback, AccountConnectionDiagnostics.Outcome.Started);
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
            SetKind(KindAnonymous);
            AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.Startup, diagnosticAttempt, AccountConnectionDiagnostics.Stage.AnonymousSignedIn, AccountConnectionDiagnostics.Outcome.Succeeded);
            LogSignedIn(KindAnonymous, true);
            _ = RefreshKindAndLinkGameCenterAsync();
        }

        private static void StartGameCenter(int diagnosticAttempt = 0)
        {
            if (!GameCenterSupported || gameCenterAuth != null) return;
            try { gameCenterAuth = global::Apple.GameKit.GKLocalPlayer.Authenticate(); }
            catch (Exception exception)
            {
                gameCenterAuth = Task.FromException<global::Apple.GameKit.GKLocalPlayer>(exception);
                AccountConnectionDiagnostics.Failure(AccountConnectionDiagnostics.Lane.Startup, diagnosticAttempt, exception);
                Debug.LogWarning("[AccountService] Game Center unavailable: " + exception.GetType().Name);
            }
        }

        /// <summary>Returns the authenticated local player, or null if Game Center failed, was cancelled or is still pending.</summary>
        private static async Task<global::Apple.GameKit.GKLocalPlayer> WaitForGameCenterAsync(int timeoutMilliseconds, int diagnosticAttempt = 0,
            AccountConnectionDiagnostics.Lane diagnosticLane = AccountConnectionDiagnostics.Lane.Startup)
        {
            if (gameCenterAuth == null) return null;
            if (timeoutMilliseconds > 0 && await Task.WhenAny(gameCenterAuth, Task.Delay(timeoutMilliseconds)) != gameCenterAuth) return null;
            try
            {
                global::Apple.GameKit.GKLocalPlayer player = await gameCenterAuth;
                return player != null && player.IsAuthenticated ? player : null;
            }
            catch (Exception exception)
            {
                AccountConnectionDiagnostics.Failure(diagnosticLane, diagnosticAttempt, exception);
                Debug.Log("[AccountService] Game Center not signed in: " + exception.Message);
                return null;
            }
        }

        private static async Task SignInWithGameCenterAsync(global::Apple.GameKit.GKLocalPlayer player, int diagnosticAttempt = 0)
        {
            AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.Startup, diagnosticAttempt, AccountConnectionDiagnostics.Stage.SignatureRead, AccountConnectionDiagnostics.Outcome.Started);
            global::Apple.GameKit.Players.GKIdentityVerificationResponse items = await player.FetchItems();
            AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.Startup, diagnosticAttempt, AccountConnectionDiagnostics.Stage.GameCenterSignIn, AccountConnectionDiagnostics.Outcome.Started);
            await AuthenticationService.Instance.SignInWithAppleGameCenterAsync(
                Convert.ToBase64String(items.GetSignature()), player.TeamPlayerId, items.PublicKeyUrl,
                Convert.ToBase64String(items.GetSalt()), items.Timestamp);
        }

        /// <summary>
        /// Reads the linked identities to set the account kind, then links Game Center if it authenticates
        /// (no timeout: the player may finish Apple's sign-in sheet later) and isn't linked yet.
        /// </summary>
        private static async Task RefreshKindAndLinkGameCenterAsync()
        {
            string owner = PlayerId;
            long session = SessionRevision;
            int generation = ++identityGeneration;
            int diagnosticAttempt = AccountConnectionDiagnostics.Begin(AccountConnectionDiagnostics.Lane.BackgroundLink, AccountConnectionDiagnostics.Stage.IdentityRead);
            identityVerificationPending = true;
            bool current() => AccountDeletionService.CanMutate && !string.IsNullOrEmpty(owner) && owner == PlayerId && session == SessionRevision && generation == identityGeneration;
            try
            {
                Unity.Services.Authentication.PlayerInfo info = await AuthenticationService.Instance.GetPlayerInfoAsync();
                if (!current() || info == null || info.Id != owner)
                {
                    AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt,
                        !current() ? AccountConnectionDiagnostics.Stage.StaleSession : AccountConnectionDiagnostics.Stage.IdentityReadMismatch, AccountConnectionDiagnostics.Outcome.Skipped);
                    return;
                }
                AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt, AccountConnectionDiagnostics.Stage.IdentityReadMatched, AccountConnectionDiagnostics.Outcome.Succeeded);
                bool hasGameCenter = !string.IsNullOrEmpty(info.GetAppleGameCenterId());
                gameCenterLinked = hasGameCenter;
                appleLinked = !string.IsNullOrEmpty(info.GetAppleId());
                identityVerified = true;
                identityVerificationPending = false;
                SetKind(KindFrom(info));
                if (hasGameCenter)
                {
                    AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt, AccountConnectionDiagnostics.Stage.LinkAlreadyPresent, AccountConnectionDiagnostics.Outcome.Succeeded);
                    return;
                }

                var authentication = gameCenterAuth;
                AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt, AccountConnectionDiagnostics.Stage.WaitForGameCenter, AccountConnectionDiagnostics.Outcome.Started);
                global::Apple.GameKit.GKLocalPlayer player = await WaitForGameCenterAsync(0, diagnosticAttempt, AccountConnectionDiagnostics.Lane.BackgroundLink);
                if (player == null || !current() || authentication != gameCenterAuth || gameCenterRecoveryBusy)
                {
                    AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt,
                        player == null ? AccountConnectionDiagnostics.Stage.NativeUnavailable : !current() ? AccountConnectionDiagnostics.Stage.StaleSession :
                        authentication != gameCenterAuth ? AccountConnectionDiagnostics.Stage.AuthenticationChanged : AccountConnectionDiagnostics.Stage.RecoveryBusy, AccountConnectionDiagnostics.Outcome.Skipped);
                    return;
                }

                AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt, AccountConnectionDiagnostics.Stage.SignatureRead, AccountConnectionDiagnostics.Outcome.Started);
                global::Apple.GameKit.Players.GKIdentityVerificationResponse items = await player.FetchItems();
                if (!current() || authentication != gameCenterAuth || gameCenterRecoveryBusy)
                {
                    AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt,
                        !current() ? AccountConnectionDiagnostics.Stage.StaleSession : authentication != gameCenterAuth ? AccountConnectionDiagnostics.Stage.AuthenticationChanged : AccountConnectionDiagnostics.Stage.RecoveryBusy,
                        AccountConnectionDiagnostics.Outcome.Skipped);
                    return;
                }
                AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt, AccountConnectionDiagnostics.Stage.LinkRequest, AccountConnectionDiagnostics.Outcome.Started);
                await AuthenticationService.Instance.LinkWithAppleGameCenterAsync(
                    Convert.ToBase64String(items.GetSignature()), player.TeamPlayerId, items.PublicKeyUrl,
                    Convert.ToBase64String(items.GetSalt()), items.Timestamp);
                if (!current())
                {
                    AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt, AccountConnectionDiagnostics.Stage.StaleSession, AccountConnectionDiagnostics.Outcome.Skipped);
                    return;
                }
                gameCenterLinked = true;
                gameCenterConflict = false;
                SetKind(KindGameCenter);
                AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt, AccountConnectionDiagnostics.Stage.Linked, AccountConnectionDiagnostics.Outcome.Succeeded);
                Gameplay.LevelAnalytics.AccountLinked(KindGameCenter, "background");
                Debug.Log("[AccountService] Linked Game Center to current player.");
            }
            catch (AuthenticationException exception) when (exception.ErrorCode == AuthenticationErrorCodes.AccountAlreadyLinked)
            {
                if (!current()) return;
                AccountConnectionDiagnostics.Failure(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt, exception);
                AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt, AccountConnectionDiagnostics.Stage.Conflict, AccountConnectionDiagnostics.Outcome.Failed);
                gameCenterConflict = true;
                Debug.LogWarning("[AccountService] Game Center is already linked to a different player; not linking.");
            }
            catch (Exception exception)
            {
                if (current())
                {
                    AccountConnectionDiagnostics.Failure(AccountConnectionDiagnostics.Lane.BackgroundLink, diagnosticAttempt, exception);
                    Debug.LogWarning("[AccountService] Could not verify account / link Game Center: " + exception.GetType().Name);
                }
            }
            finally
            {
                if (current()) identityVerificationPending = false;
            }
        }

        internal static async Task<IdentityFacts?> ReadIdentityGuardedAsync(string owner, Func<bool> current,
            Func<Task<IdentityFacts>> read, Task timeout)
        {
            if (string.IsNullOrEmpty(owner) || !current()) return null;
            try
            {
                Task<IdentityFacts> request = read();
                if (await Task.WhenAny(request, timeout) != request)
                {
                    // Observe a late failure, but never apply a result after timeout.
                    _ = request.ContinueWith(completed => { var ignored = completed.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                    return null;
                }
                IdentityFacts facts = await request;
                return current() && facts.Owner == owner ? facts : (IdentityFacts?)null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>Manual current-player identity read only. Does not sign in, authenticate Apple, link, switch,
        /// refresh a wallet, write account-kind preferences, or perform purchase recovery.</summary>
        public static async Task<IdentityReadState> RefreshAccountStatusAsync()
        {
            if (identityReadBusy) return IdentityReadState.Checking;
            if (!CanRefreshAccountStatus) return IdentityReadState.Unavailable;
            string owner = PlayerId;
            long session = SessionRevision;
            string environment = CloudBootstrap.EnvironmentName;
            int diagnosticAttempt = AccountConnectionDiagnostics.Begin(AccountConnectionDiagnostics.Lane.StatusRead, AccountConnectionDiagnostics.Stage.IdentityRead);
            bool current() => CloudBootstrap.IsSignedIn && owner == PlayerId && session == SessionRevision &&
                environment == CloudBootstrap.EnvironmentName &&
                Unity.Services.Authentication.AuthenticationService.Instance.IsAuthorized &&
                Application.internetReachability != NetworkReachability.NotReachable;
            identityReadOwner = owner;
            identityReadSession = session;
            identityReadEnvironment = environment;
            identityReadBusy = true;
            identityReadState = IdentityReadState.Checking;
            NotifyIdentityReadChanged();
            try
            {
                async Task<IdentityFacts> read()
                {
                    try
                    {
                        Unity.Services.Authentication.PlayerInfo info = await Unity.Services.Authentication.AuthenticationService.Instance.GetPlayerInfoAsync();
                        if (current() && identityReadBusy) AccountConnectionDiagnostics.ReturnedId(diagnosticAttempt, info != null, info != null && info.Id == owner);
                        return info == null ? default : new IdentityFacts(info.Id,
                            !string.IsNullOrEmpty(info.GetAppleGameCenterId()), !string.IsNullOrEmpty(info.GetAppleId()));
                    }
                    catch (Exception exception)
                    {
                        if (current() && identityReadBusy) AccountConnectionDiagnostics.Failure(AccountConnectionDiagnostics.Lane.StatusRead, diagnosticAttempt, exception);
                        throw;
                    }
                }
                IdentityFacts? result = await ReadIdentityGuardedAsync(owner, current, read, Task.Delay(GameCenterWaitMilliseconds));
                if (!current())
                {
                    AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.StatusRead, diagnosticAttempt, AccountConnectionDiagnostics.Stage.StaleSession, AccountConnectionDiagnostics.Outcome.Skipped);
                    identityReadState = IdentityReadState.Unavailable;
                    return IdentityReadState.Unavailable;
                }
                if (!result.HasValue)
                {
                    AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.StatusRead, diagnosticAttempt, AccountConnectionDiagnostics.Stage.ReadUnavailable, AccountConnectionDiagnostics.Outcome.Failed);
                    identityReadState = IdentityReadState.Unavailable;
                    return identityReadState;
                }
                identityReadGameCenter = result.Value.GameCenterLinked;
                identityReadApple = result.Value.AppleLinked;
                identityReadState = IdentityReadState.Verified;
                AccountConnectionDiagnostics.Record(AccountConnectionDiagnostics.Lane.StatusRead, diagnosticAttempt, AccountConnectionDiagnostics.Stage.ReadVerified, AccountConnectionDiagnostics.Outcome.Succeeded);
                return identityReadState;
            }
            finally
            {
                identityReadBusy = false;
                NotifyIdentityReadChanged();
            }
        }

        private static void NotifyIdentityReadChanged()
        {
            try { IdentityReadChanged?.Invoke(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }

        internal static async Task<GameCenterRecoveryResult> VerifyRecoveryIdentityAsync(string expectedOwner, string owner,
            Func<bool> isCurrent, Func<Task<string>> readLinkedIdentity, Func<Task<string>> readNativeIdentity)
        {
            if (!isCurrent()) return GameCenterRecoveryResult.Failed;
            if (string.IsNullOrEmpty(owner) || (!string.IsNullOrEmpty(expectedOwner) && expectedOwner != owner))
                return GameCenterRecoveryResult.DifferentAccount;
            string linked = await readLinkedIdentity();
            if (!isCurrent()) return GameCenterRecoveryResult.Failed;
            if (string.IsNullOrEmpty(linked)) return GameCenterRecoveryResult.DifferentAccount;
            string native = await readNativeIdentity();
            if (!isCurrent()) return GameCenterRecoveryResult.Failed;
            if (string.IsNullOrEmpty(native)) return GameCenterRecoveryResult.Failed;
            return RecoveryIdentityMatches(expectedOwner, owner, linked, native)
                ? GameCenterRecoveryResult.Recovered : GameCenterRecoveryResult.DifferentAccount;
        }

        /// <summary>
        /// Explicit recovery uses only the current player or a retained SDK session.No sign-out, link, switch,
        /// purchase recovery, wallet write, or new-account fallback. A mismatched Game Center identity fails closed.
        /// </summary>
        public static async Task<GameCenterRecoveryResult> RecoverGameCenterAsync()
        {
            if (!AccountDeletionService.CanMutate) return GameCenterRecoveryResult.Pending;
            if (!GameCenterSupported|| Unity.Services.Core.UnityServices.State != Unity.Services.Core.ServicesInitializationState.Initialized)
                return GameCenterRecoveryResult.Unavailable;
            if (gameCenterRecoveryBusy) return GameCenterRecoveryResult.Pending;
            if (Application.internetReachability == NetworkReachability.NotReachable) return GameCenterRecoveryResult.Offline;
            var auth = Unity.Services.Authentication.AuthenticationService.Instance;
            if (!auth.IsSignedIn && !auth.SessionTokenExists) return GameCenterRecoveryResult.Unavailable;
            string expectedOwner = auth.IsSignedIn ? auth.PlayerId : lastSessionOwner;
            gameCenterRecoveryBusy = true;
            int generation = ++identityGeneration;
            try
            {
                // With a retained token this API restores that player; without one it would create a guest, so refuse above.
                if (!auth.IsSignedIn)
                {
                    ObserveAuthentication();
                    long beforeSignIn = SessionRevision;
                    await auth.SignInAnonymouslyAsync();
                    if (SessionRevision != beforeSignIn + 1) return GameCenterRecoveryResult.Failed;
                    generation = ++identityGeneration;
                }
                string owner = PlayerId;
                long session = SessionRevision;
                bool current() => auth.IsSignedIn && owner == PlayerId && session == SessionRevision && generation == identityGeneration;
                if (string.IsNullOrEmpty(owner) || (!string.IsNullOrEmpty(expectedOwner) && expectedOwner != owner))
                    return GameCenterRecoveryResult.DifferentAccount;
                identityVerified = false;
                identityVerificationPending = true;
                Unity.Services.Authentication.PlayerInfo info = null;
                async Task<string> readLinked()
                {
                    var infoTask = auth.GetPlayerInfoAsync();
                    if (await Task.WhenAny(infoTask, Task.Delay(GameCenterWaitMilliseconds)) != infoTask)
                        throw new TimeoutException("Account identity verification timed out.");
                    info = await infoTask;
                    return current() && info != null && info.Id == owner ? info.GetAppleGameCenterId() : null;
                }
                async Task<string> readNative()
                {
                    // Never replace an authentication sheet still in progress. Only retry a completed failure.
                    if (gameCenterAuth != null && gameCenterAuth.IsCompleted && GameCenter != GameCenterStatus.Authenticated)
                        gameCenterAuth = null;
                    StartGameCenter();
                    var player = await WaitForGameCenterAsync(GameCenterWaitMilliseconds);
                    return player != null ? player.TeamPlayerId : null;
                }
                var result = await VerifyRecoveryIdentityAsync(expectedOwner, owner, current, readLinked, readNative);
                if (result != GameCenterRecoveryResult.Recovered)
                    return result == GameCenterRecoveryResult.Failed && current() && GameCenter == GameCenterStatus.Pending
                        ? GameCenterRecoveryResult.Pending : result;
                if (!current()) return GameCenterRecoveryResult.Failed;
                gameCenterLinked = true;
                appleLinked = !string.IsNullOrEmpty(info.GetAppleId());
                gameCenterConflict = false;
                identityVerified = true;
                SetKind(KindGameCenter);
                return GameCenterRecoveryResult.Recovered;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[AccountService] Game Center recovery retained current credentials: " + exception.GetType().Name);
                return GameCenterRecoveryResult.Failed;
            }
            finally
            {
                if (generation == identityGeneration) identityVerificationPending = false;
                gameCenterRecoveryBusy = false;
            }
        }

        /// <summary>
        /// Shows Apple's sign-in sheet, then links the Apple ID to the current player (keeps PlayerId and progress).
        /// If that Apple ID already belongs to another player, switches to that player instead: the anonymous player
        /// created this launch has no linked account to lose yet, and local progress stays on the device.
        /// </summary>
        public static async Task<AppleSignInResult> SignInWithAppleAsync()
        {
            if (!ShouldOfferSignIn) return AppleSignInResult.Failed;
            string choiceOwner = PlayerId;
            long choiceSession = SessionRevision;
            string idToken;
            try { idToken = await RequestAppleIdTokenAsync(); }
            catch (TaskCanceledException) { return AppleSignInResult.Cancelled; }
            catch (Exception exception)
            {
                Debug.LogWarning("[AccountService] Sign in with Apple failed: " + exception.Message);
                return AppleSignInResult.Failed;
            }
            if (idToken == null) return AppleSignInResult.Unsupported;
            if (!ShouldOfferSignIn || choiceOwner != PlayerId || choiceSession != SessionRevision) return AppleSignInResult.Failed;

            try
            {
                ObserveAuthentication();
                bool isNewPlayer = false;
                if (CloudBootstrap.IsSignedIn)
                {
                    try
                    {
                        await AuthenticationService.Instance.LinkWithAppleAsync(idToken);
                        appleLinked = true;
                        Gameplay.LevelAnalytics.AccountLinked(KindApple, "signin_panel");
                        Debug.Log("[AccountService] Linked Apple ID to PlayerId=" + AuthenticationService.Instance.PlayerId);
                    }
                    catch (AuthenticationException exception) when (exception.ErrorCode == AuthenticationErrorCodes.AccountAlreadyLinked)
                    {
                        Debug.Log("[AccountService] Apple ID already has a player; switching to it.");
                        AuthenticationService.Instance.SignOut(true);
                        await AuthenticationService.Instance.SignInWithAppleAsync(idToken);
                    }
                }
                else
                {
                    await AuthenticationService.Instance.SignInWithAppleAsync(idToken);
                    isNewPlayer = await IsNewPlayerAsync();
                }

                SaveChoice(KindApple);
                SetKind(KindApple);
                identityGeneration++;
                identityVerified = true;
                identityVerificationPending = false;
                appleLinked = true;
                LogSignedIn(KindApple, isNewPlayer);
                return AppleSignInResult.Success;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[AccountService] Could not sign in with the Apple ID: " + exception.Message);
                return AppleSignInResult.Failed;
            }
        }

        /// <summary>
        /// Account Settings: links Sign in with Apple to the current player. Unlike the first-run panel this never
        /// switches automatically; if the Apple ID already belongs to another player it returns AlreadyLinked and keeps
        /// the token so SwitchToAppleAccountAsync can be offered.
        /// </summary>
        internal static bool LinkContextMatches(string owner, long session, string environment,
            string currentOwner, long currentSession, string currentEnvironment) =>
            !string.IsNullOrEmpty(owner) && !string.IsNullOrEmpty(environment) && owner == currentOwner &&
            session == currentSession && environment == currentEnvironment;

        public static async Task<LinkResult> LinkAppleAsync()
        {
            if (!AccountDeletionService.CanMutate || !CloudBootstrap.IsSignedIn) return LinkResult.Failed;
            string owner = PlayerId;
            long session = SessionRevision;
            string environment = CloudBootstrap.EnvironmentName;
            bool current() => AccountDeletionService.CanMutate && CloudBootstrap.IsSignedIn &&
                LinkContextMatches(owner, session, environment, PlayerId, SessionRevision, CloudBootstrap.EnvironmentName);
            string idToken;
            try { idToken = await RequestAppleIdTokenAsync(); }
            catch (TaskCanceledException) { return current() ? LinkResult.Cancelled : LinkResult.Failed; }
            catch (Exception exception)
            {
                Debug.LogWarning("[AccountService] Sign in with Apple failed: " + exception.Message);
                return LinkResult.Failed;
            }
            if (!current()) return LinkResult.Failed;
            if (idToken == null) return LinkResult.Unsupported;

            try
            {
                await AuthenticationService.Instance.LinkWithAppleAsync(idToken);
                if (!current()) return LinkResult.Failed;
                appleLinked = true;
                pendingAppleToken = null;
                SaveChoice(KindApple);
                SetKind(gameCenterLinked ? KindGameCenter : KindApple);
                Gameplay.LevelAnalytics.AccountLinked(KindApple, "settings");
                Debug.Log("[AccountService] Linked Apple ID to PlayerId=" + AuthenticationService.Instance.PlayerId);
                return LinkResult.Linked;
            }
            catch (AuthenticationException exception) when (exception.ErrorCode == AuthenticationErrorCodes.AccountAlreadyLinked)
            {
                if (!current()) return LinkResult.Failed;
                pendingAppleToken = idToken;
                return LinkResult.AlreadyLinked;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[AccountService] Could not link the Apple ID: " + exception.Message);
                return LinkResult.Failed;
            }
        }

        /// <summary>Signs out of the current player and into the player that owns the Apple ID from LinkAppleAsync.</summary>
        public static Task<bool> SwitchToAppleAccountAsync()
        {
            string token = pendingAppleToken;
            if (string.IsNullOrEmpty(token)) return Task.FromResult(false);
            return SwitchAsync(KindApple, () => AuthenticationService.Instance.SignInWithAppleAsync(token));
        }

        /// <summary>Signs out of the current player and into the player that owns this device's Game Center account.</summary>
        public static async Task<bool> SwitchToGameCenterAccountAsync()
        {
            global::Apple.GameKit.GKLocalPlayer player = await WaitForGameCenterAsync(0);
            if (player == null) return false;
            return await SwitchAsync(KindGameCenter, () => SignInWithGameCenterAsync(player));
        }

        /// <summary>
        /// Replaces the current player with another existing one. The current player's credentials are cleared, so a
        /// guest account is left behind; local progress stays on the device. If signing in to the other player fails,
        /// falls back to the normal sign-in so the game is never left signed out.
        /// </summary>
        private static async Task<bool> SwitchAsync(string kind, Func<Task> signIn)
        {
            if (!AccountDeletionService.CanMutate) return false;
            ObserveAuthentication();
            string previousPlayer = PlayerId;
            try
            {
                AuthenticationService.Instance.SignOut(true);
                await signIn();
                if (AccountDeletionService.WasOwnerLocallyClosed(AuthenticationService.Instance.PlayerId, CloudBootstrap.EnvironmentName))
                {
                    AuthenticationService.Instance.SignOut(true);
                    throw new InvalidOperationException("This account has a deletion request and cannot be restored on this device.");
                }
                pendingAppleToken = null;
                if (kind == KindGameCenter) { gameCenterConflict = false; gameCenterLinked = true; }
                if (kind == KindApple) appleLinked = true;
                SaveChoice(kind);
                SetKind(kind);
                Debug.Log("[AccountService] Switched from PlayerId=" + previousPlayer + " to " + AuthenticationService.Instance.PlayerId + " via " + kind);
                LogSignedIn(kind, false);
                _ = RefreshKindAndLinkGameCenterAsync();
                _ = PlayerWallet.RefreshAsync();
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[AccountService] Could not switch account: " + exception.Message);
                if (!CloudBootstrap.IsSignedIn) await CloudBootstrap.EnsureSignedInAsync();
                return false;
            }
        }

        internal static bool SignOutForManualLocalClosure(AccountDeletionCheckpoint checkpoint)
        {
            if (checkpoint == null || !checkpoint.IsValid || !checkpoint.localDeviceOwned ||
                checkpoint.stage != AccountDeletionStage.ManualLocalClosing || checkpoint.environment != CloudBootstrap.EnvironmentName) return false;
            var auth = AuthenticationService.Instance;
            if (auth.Profile != checkpoint.environment || !string.IsNullOrEmpty(auth.PlayerId) && auth.PlayerId != checkpoint.owner ||
                string.IsNullOrEmpty(auth.PlayerId) && auth.SessionTokenExists) return false;
            ObserveAuthentication();
            auth.SignOut(true);
            cachedKind = null;
            pendingAppleToken = null;
            appleLinked = false; gameCenterLinked = false; gameCenterConflict = false;
            identityVerified = false; identityVerificationPending = false;
            identityReadState = IdentityReadState.NotChecked;
            identityReadOwner = null; identityReadEnvironment = null;
            lastSessionOwner = null;
            KindChanged?.Invoke(KindSignedOut);
            IdentityReadChanged?.Invoke();
            return !auth.IsSignedIn && !auth.SessionTokenExists && string.IsNullOrEmpty(auth.PlayerId);
        }

        /// <summary>Keeps the current anonymous player and remembers the choice so the panel never shows again.</summary>
        public static void ContinueAsGuest()
        {
            SaveChoice(KindGuest);
            if (Kind == KindAnonymous) SetKind(KindGuest);
            LogSignedIn(KindGuest, false);
        }

        /// <summary>Returns the Apple identity token, null when Sign in with Apple isn't available, or throws/cancels.</summary>
        private static Task<string> RequestAppleIdTokenAsync()
        {
            if (!global::AppleAuth.AppleAuthManager.IsCurrentPlatformSupported) return Task.FromResult<string>(null);
            if (appleAuth == null) appleAuth = new global::AppleAuth.AppleAuthManager(new global::AppleAuth.Native.PayloadDeserializer());

            TaskCompletionSource<string> completion = new TaskCompletionSource<string>();
            // No name/email requested: Unity Authentication only needs the identity token.
            appleAuth.LoginWithAppleId(new global::AppleAuth.AppleAuthLoginArgs(global::AppleAuth.Enums.LoginOptions.None),
                credential =>
                {
                    global::AppleAuth.Interfaces.IAppleIDCredential appleId = credential as global::AppleAuth.Interfaces.IAppleIDCredential;
                    if (appleId?.IdentityToken == null) completion.TrySetException(new Exception("Apple returned no identity token."));
                    else completion.TrySetResult(System.Text.Encoding.UTF8.GetString(appleId.IdentityToken));
                },
                error =>
                {
                    if (global::AppleAuth.Extensions.AppleErrorExtensions.GetAuthorizationErrorCode(error) == global::AppleAuth.Enums.AuthorizationErrorCode.Canceled)
                        completion.TrySetCanceled();
                    else completion.TrySetException(new Exception("Apple error " + error.Code + ": " + error.LocalizedDescription));
                });
            return completion.Task;
        }

        private static void SaveChoice(string choice)
        {
            PlayerPrefs.SetString(ChoicePrefsKey, choice);
            PlayerPrefs.Save();
        }

        private static string KindFrom(PlayerInfo info)
        {
            if (!string.IsNullOrEmpty(info.GetAppleGameCenterId())) return KindGameCenter;
            if (!string.IsNullOrEmpty(info.GetAppleId())) return KindApple;
            return PlayerPrefs.GetString(ChoicePrefsKey, "") == KindGuest ? KindGuest : KindAnonymous;
        }

        /// <summary>A player created within the last few minutes counts as new (Game Center may create or restore).</summary>
        private static async Task<bool> IsNewPlayerAsync()
        {
            try
            {
                PlayerInfo info = await AuthenticationService.Instance.GetPlayerInfoAsync();
                return info.CreatedAt.HasValue && (DateTime.UtcNow - info.CreatedAt.Value.ToUniversalTime()).TotalMinutes < 5;
            }
            catch (Exception) { return false; }
        }

        private static void SetKind(string kind)
        {
            if (kind == cachedKind) return;
            cachedKind = kind;
            PlayerPrefs.SetString(KindPrefsKey, kind);
            PlayerPrefs.Save();
            try { KindChanged?.Invoke(kind); }
            catch (Exception exception) { Debug.LogException(exception); }
        }

        private static void LogSignedIn(string method, bool isNewPlayer)
        {
            Debug.Log("[AccountService] Signed in via " + method + ". PlayerId=" + AuthenticationService.Instance.PlayerId +
                      (isNewPlayer ? " (new player)" : ""));
            Gameplay.LevelAnalytics.SignIn(method, isNewPlayer);
        }
    }
}
