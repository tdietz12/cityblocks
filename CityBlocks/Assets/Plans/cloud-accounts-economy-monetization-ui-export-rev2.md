# Cloud Accounts, Economy, Retention Analytics, Monetization & UI Export — rev. 2

> **This file replaces `cloud-accounts-economy-monetization-ui-export.md`.** That file's first 16 KB were corrupted (zeroed) during editing and it should be deleted once this plan is approved. Everything below is the full plan with the rev. 2 changes applied.
>
> Scope: (A) Player tracking on Unity Gaming Services (UGS), (B) Monetization rework (coins, bundles, no-ads, fail-screen continues), (C) Editor tool that exports every UI screen/modal/button to the Desktop as PNG + Figma-ready SVG package.
>
> **Rev. 2:** reordered so **player tracking comes first** (Milestones A–H, Steps 1–39); monetization UI, compliance, UI export and launch follow (Milestones I–L).
>
> **Decisions confirmed by user**
> | Topic | Decision |
> |---|---|
> | Wallet authority | **UGS Economy + Cloud Code** (server-authoritative grants, Apple receipt redemption, Access Control) |
> | Sign-in | **Silent Game Center** on launch → fallback one-time screen (Sign in with Apple / Continue as Guest) → Sign in with Apple linkable from Settings |
> | Analytics | **Migrate to UGS Analytics**; **remove Firebase entirely (Analytics + Crashlytics)** — rev. 2, user decision. No crash reporter for now |
> | Coins | **Earned + purchased** |
> | Offline | Levels & Endless **playable offline**; power-ups, coins, continues, store **locked offline** |
> | UI export | **PNG screenshots + Figma-ready package** (SVG per screen + component PNGs + manifest) |
> | **Order (rev. 2)** | **Player tracking first.** Analytics → retention events → accounts → cloud inventory + connectivity/offline lock (no heartbeat — option B) → cloud progress → cloud-validated purchases. Store UI / coin continues and the UI export come afterwards |
> | **First-launch sign-in (rev. 2)** | Confirmed: silent Game Center → one-time Sign in with Apple / Continue as Guest screen → link later in Settings. The account (Game Center or Apple) carries progress, coins and power-ups across devices |
> | **Retention event scope (rev. 2)** | Level lifecycle (start / win / lose / restart / quit / resume) + power-up use + extra-move continues, **plus** all four groups: Session & funnel, Economy flow, Store & ads, Daily & re-engagement |
>
> **Approved purchase revision (Step 33 review; supersedes original Rescue design):** Six new products only: No Ads and Starter/Small/Medium/Large/Mega. No Rescue IAP, no RMP_RESCUE, and no real-money purchase automatically applies extra moves. Continues spend in-game coins through the later server-confirmed continue flow. Existing continue defaults are provisional until reviewed; no new coin cost was approved in this conversation.
>
> **Deferred legacy coin packs:** The live app has four Approved consumables: CityBlocks400Gems, CityBlocks1000Gems, CityBlocks3000Gems, CityBlocks10000Gems. User deferred their rework into coin-only packs. Preserve IDs, prices, metadata, availability and Apple purchase records; do not add new Economy mappings or client offers for them in Step 34. Inspect live prices/quantities and old-client compatibility before a separately approved future rework. Any cityblocks.bundle.rescue draft, if created, stays unsubmitted; do not delete it automatically.
>
> **Step 33 manual evidence (user-confirmed; screenshots not required):** No Ads ($4.99, non-consumable), Starter ($4.99), Small ($9.99), Medium ($19.99), Large ($49.99), Mega ($99.99) consumable drafts have saved English (US) localization and US prices. Paid Apps Agreement, banking and tax setup are complete; Sandbox tester ready. Review screenshots/submission remain pending, so these are not claimed Ready to Submit or native-tested.
>
> **Apple receipt review:** Unity IAP 5.4.3 exposes Apple.AppReceipt and Apple.jwsRepresentation; Info.Receipt wraps AppReceipt in Unity JSON. Economy 3.5.4's Apple request expects base64 app-receipt data, not that JSON wrapper or JWS. No verified API-key/shared-secret Dashboard integration requirement was found; inspected Integrations menus are notifications. Do not generate credentials based on the old instruction. Step 35 must test real Sandbox app-receipt availability/redemption; JWS fallback remains a decision, not implemented. Step 34 development definitions are published; Step 35 native checks are deferred by user; Step 36 data-only store preview is implemented with checkout hard-disabled. Step 37 onward need separate approval and native purchase validation remains an open release gate.

---

# Project Overview
- **Game Title:** CityBlocks
- **High-Level Concept:** A merge-and-stack city tower puzzle. Players drop towers into columns, merge equal levels into taller buildings, and complete objective-driven levels (Leveling mode) or chase high scores (Endless mode).
- **Players:** Single player (cloud-synced account across devices)
- **Inspiration / Reference Games:** Royal Match, Candy Crush Saga (continue/booster economy), 2048 / Merge Towers (core merge loop)
- **Tone / Art Direction:** Clean stylized low-poly city (Environment_4 / City packs), gold accent (#D4A424) on slate UI (#B8C4D0), TMP typography
- **Target Platform:** iOS (Apple App Store). Code stays platform-guarded so Android can be added later.
- **Screen Orientation / Resolution:** Portrait. Canvas reference 393x852 (iPhone logical points); export target 1290x2796 (iPhone 15/16 Pro Max @3x)
- **Render Pipeline:** URP (URP-HighFidelity)

---

# Game Mechanics

## Core Gameplay Loop
1. **Play** – Start a level (or Endless run), drop/merge towers within a move limit to meet objectives.
2. **Outcome** – Win → coins reward + next level unlocked. Lose → **Continue decision** (spend coins for +5 moves, open Store if short, or Retry/Quit). No IAP automatically grants moves; legacy coin-pack rework is deferred.
3. **Progress & Reward** – Coins accumulate from wins, first-try clears, daily login streak, and Endless milestones. Power-ups make hard levels possible.
4. **Return** – Daily login streak (existing `DailyLoginStreakService`), local notifications (existing `DailyLoginNotification`), and cross-device cloud progress bring players back.

**Why it works (MDA / SDT):**
- *Competence* – power-ups and continues turn a near-miss loss into a recoverable moment ("so close" effect) instead of churn.
- *Autonomy* – silent sign-in, no forced login wall, guest option; players choose when to spend.
- *Relatedness/Ownership* – cloud account carries progress across devices, raising switching cost and long-term retention.
- Coin sink (continues/boosters) ↔ coin faucet (wins/daily) creates an economy where purchases accelerate, not gate, progression.
- *Measurement* – every step of this loop (start → outcome → continue decision → return) emits a retention event, so D1/D7 retention, per-level difficulty and continue conversion can be read directly from UGS Analytics.

### Economy design (defaults — all tunable via Remote Config)
| Faucet | Coins |
|---|---|
| First clear of a level | 50 (+25 if attempt #1) |
| Replay win | 10 |
| Daily login streak (existing table) | 100 / 150 / 200 / 250 / 300 / 400 / 500 |
| Endless milestone (every 5 tower levels reached, new record only) | 25 |
| New-account welcome grant | 500 coins + 1 of each power-up |

| Sink | Cost |
|---|---|
| Continue #1 (+5 moves) in same attempt | 900 coins |
| Continue #2 | 1,500 coins |
| Continue #3+ | 2,500 coins |
| (Optional later) Buy single power-up with coins | 400–600 coins |

### IAP catalog (Apple price tiers; Economy Real-Money Purchases)
| Product ID | Type | Price | Contents |
|---|---|---|---|
| `cityblocks.noads` | Non-consumable | $4.99 | Remove interstitial ads forever (existing `NoAdsOffer`) |
| `cityblocks.bundle.starter` | Consumable, once per account | $4.99 | 1,000 coins + 2× each power-up ("Best Value" badge) |
| `cityblocks.bundle.small` | Consumable | $9.99 | 2,500 coins + 3× each power-up |
| `cityblocks.bundle.medium` | Consumable | $19.99 | 6,000 coins + 5× each power-up ("Popular") |
| `cityblocks.bundle.large` | Consumable | $49.99 | 16,000 coins + 12× each power-up |
| `cityblocks.bundle.mega` | Consumable | $99.99 | 35,000 coins + 25× each power-up |

Power-ups (existing `GameController.PowerUpType`): `delete`, `lookAhead` (stored as `deleteRowUses`), `levelUp`, `extraTurns`.

> Current checkout: the three existing `Assets/Resources/StoreOffers/*.asset` have empty product IDs and cannot initiate configured purchases. This does NOT mean the released app has no live IAP: its four Approved gem consumables remain available and are deferred from this rework. Keep new client product IDs empty until the server-validated switch-over; do not infer released-app behavior from this checkout.

## Controls and Input Methods
- Touch only (existing tap-to-drop on `Cell`, legacy Input Manager / uGUI `EventSystem`). **No input changes.**
- New UI uses standard uGUI `Button`s with existing `UIButtonAnimator` press feedback and `UIPanelAnimator` open/close.
- Buttons ≥ 44pt tap target, primary CTA in the thumb zone (bottom 40% of screen).
- Purchase / coin-spend buttons show a busy spinner and are non-interactable while a server call is in flight (prevents double-taps).

---

# UI

All new UI is **uGUI** under the existing `LevelRulesUI` canvas (EndlessMode scene) or MainMenu canvas, follows `UIPanelAnimator` patterns, and reuses existing fonts/colors.

### 1. Sign-in fallback (only if Game Center unavailable/cancelled, first launch only)
```
┌──────────────────────────────┐
│          CITYBLOCKS logo         │
│                                  │
│   Save your city across devices  │
│                                  │
│  [  Sign in with Apple  ]   │ ← Apple HIG black button
│                                  │
│      Continue as Guest           │ ← text button
│  (You can link later in Settings)│
└──────────────────────────────┘
```

### 2. Main Menu additions
```
┌──────────────────────────────┐
│ [⚙]          [🪙 2,450 +]  [☁︎✓] │ ← settings, coin chip (opens store), sync/offline icon
│                                  │
│          LEVEL 23  [PLAY]        │
│          [ENDLESS]               │
│   [STORE]   [DAILY]   [NO ADS]   │
└──────────────────────────────┘
```

### 3. Store screen (replaces combined `StoreOffersWindow` content)
```
┌──────────────────────────────┐
│  STORE             🪙 2,450  [X] │
│ ┌──────────────────────────┐ │
│ │ REMOVE ADS          $4.99    │ │ (hidden when owned)
│ └──────────────────────────┘ │
│ ┌──────────────────────────┐ │
│ │ ★ STARTER PACK  BEST VALUE   │ │
│ │ 🪙1,000  🗑2 ⬆2 👁2 +3 2    │ │
│ │                    [$4.99]   │ │
│ └──────────────────────────┘ │
│  … Small / Medium(POPULAR) /     │
│    Large / Mega  (ScrollRect)    │
│  [Restore Purchases]             │ ← required by App Review
└──────────────────────────────┘
```
Prices use `Product.metadata.localizedPriceString` from Unity IAP (never hard-coded).

### 4. Level fail / Continue modal (rework of `LevelLossPanel`)
```
┌──────────────────────────────┐
│        OUT OF MOVES!             │
│   Objective: Reach Tower 8 (7/8) │
│                                  │
│ [ +5 MOVES   🪙 900 ]            │ ← primary; provisional cost, later review
│ [ STORE — if short on coins ]    │ ← purchase only credits wallet; player separately confirms coin continue
│                                  │
│   Retry          Main Menu       │
│ ⚠ Connect to the internet to    │ ← offline banner (replaces both CTAs)
│   continue                       │
└──────────────────────────────┘
```

### 5. Play HUD additions
- Coin chip (top-right) and offline icon.
- Power-up buttons show lock badge + toast "Power-ups need an internet connection" when offline.

### 6. Settings → Account panel (new)
- Signed in as: Game Center alias / Apple / Guest.
- [Link Sign in with Apple] (if not linked), Game Center status.
- [Restore Purchases].
- [Delete Account] → confirmation modal (App Store guideline 5.1.1(v) requirement).
- Privacy/analytics consent toggle (UGS Analytics data collection).

### 7. Global toasts / modals
- "Purchase complete" reward reveal (coins + power-up icons fly to HUD chip).
- "Purchase failed / pending" modal.
- "You're offline" toast; "Syncing…" indicator.

---

# Key Asset & Context

## Existing code that will be modified (verified in project)
| File | Current role | Change |
|---|---|---|
| `Assets/Scripts/Gameplay/PowerUpStore.cs` | Static inventory backed by local `level-progress.json`; `FulfillPurchase`, `TryUse`, `AdsRemoved` | Step 9: retention events. Step 26: becomes a façade over new `PlayerWallet` (server-backed cache); `TryUse` → async server-confirmed `UsePowerUpAsync`. Step 37: local fulfilment removed (Economy grants). |
| `Assets/Scripts/Gameplay/UnityIapProvider.cs` | Unity IAP 5 `StoreController`; grants locally then `ConfirmPurchase` | On `OnPurchasePending` → `EconomyService.Instance.Purchases.RedeemAppleAppStorePurchaseAsync(...)` → only on success refresh wallet + `ConfirmPurchase`. `RestoreEntitlements` → redeem no-ads via Economy. Add public `RestorePurchases()` + a pending-transaction check run on resume / back online (Step 37). |
| `Assets/Scripts/Gameplay/StoreOfferDefinition.cs` | ScriptableObject offer | Add `economyPurchaseId`, `coins`, `oneTimePerAccount`, `badge`, `sortOrder`, `showInStore`, `showOnFailScreen`; remove/obsolete `priceInPowerUpUses`. |
| `Assets/Scripts/Gameplay/LevelAnalytics.cs` | Firebase event façade (`Record`, typed helpers, `EventRecorded` hook) | Keep public API (all call sites keep working); swap backend to UGS Analytics via new `AnalyticsSink`; central common params; new typed events (Milestone B). |
| `Assets/Scripts/Gameplay/FirebaseBootstrap.cs` | Firebase App + Analytics + Crashlytics | **Deleted** (Step 5, done). |
| `Assets/Scripts/Gameplay/LevelSession.cs` | Level lifecycle: `Initialize`, `Retry`, `ContinueAfterExtraMoves`, `Complete`, `Fail`/`FinalizeFailure`, `ExitToMenu` | Step 7: `attemptId` (GUID), `continuesUsed`, `level_restart`, `level_resume`, richer complete/fail/quit params. Step 29: queue results to `CloudProgressService`. |
| `Assets/Scripts/Gameplay/GameController.cs` | Power-up use via `PowerUpStore.TryUse` (lines ~389–553), Endless start/fail (~185, ~922), `BoosterUsed` (~945) | Step 8: `endless_new_record`. Step 9: `booster_used` params + `insufficient_funds`. Step 26: power-ups gated by `ConnectivityService.IsOnline`; async confirm. Step 30: Endless results → `CloudProgressService`. |
| `Assets/Scripts/Gameplay/LevelProgressData.cs` / `LevelProgressStore.cs` | Local JSON progress | Remains the **offline cache**; add `LevelRunData.attemptId/continuesUsed` (Step 7), `pendingResults`, `lastSyncUtc` (Step 27). Wallet fields become cache-only (never authoritative). |
| `Assets/Scripts/Gameplay/DailyLoginStreakService.cs` | Local clock streak, raw `LevelAnalytics.Record` call | Step 10: typed `daily_reward_claimed` + `daily_streak_broken`. Step 32: claims move server-side (`ClaimDailyReward` Cloud Code, server time) and grant **coins**. |
| `Assets/Scripts/Gameplay/DailyLoginNotification.cs` | Schedules the daily local notification | Step 10: `notification_opened` on launch. |
| `Assets/Scripts/UI/LevelTutorialController.cs`, `TutorialStep.cs` | Tutorial flow | Step 8: `tutorial_step`, `tutorial_complete`. |
| `Assets/Scripts/UI/PlayButton_MainMenu.cs`, `LevelButton_MainMenu.cs` | Menu level entry | Step 8: `level_select`. |
| `Assets/Scripts/Data Persistence/ProgressionData.cs` | `recordScore`, `recordLevel`, `softCurrency`, `hardCurrency` | Endless records synced to cloud; `softCurrency/hardCurrency` deprecated (wallet lives in Economy). |
| `Assets/Scripts/UI/LevelRulesUI.cs` | HUD, `ShowLoss()`, `BuyExtraMoves()` | Step 9 retention events; later explicit coin continues, insufficient-funds → Store, coin chip and offline/power-up locks. No Rescue/direct IAP moves. |
| `Assets/Scripts/UI/StoreOfferWindow.cs` | Combined daily special + no-ads panel | Step 11 audit; later replaced by `StoreScreen` (list of `StoreOfferCard`s). |
| `Assets/Scripts/Gameplay/UnityAdsProvider.cs` | Interstitials, checks `PowerUpStore.AdsRemoved` | Reads entitlement from `PlayerWallet.AdsRemoved` (server-backed, cached). |
| `Assets/Resources/StoreOffers/*.asset` | `DailySpecialOffer`, `NoAdsOffer`, `ExtraMovesOffer` (all with empty `productId`) | Replace/rebind with six approved catalog offers in Step 36 after dependency inspection. No Rescue or deferred legacy coin-pack offers. |
| `Packages/manifest.json` | Has `com.unity.purchasing` 5.4.3, `com.unity.ads` 4.19.0, `com.unity.mobile.notifications` 2.4.2; **no UGS packages yet** | Add UGS packages (below). |

## New runtime scripts (`Assets/Scripts/Services/`)
```csharp
// Boot order: UnityServices → Auth → Remote Config → Economy config sync → Bootstrap snapshot
public sealed class CloudBootstrap : MonoBehaviour            // RuntimeInitializeOnLoad, DontDestroyOnLoad
{
    public static Task Ready { get; }                          // completes when online-ready or offline fallback decided
    public static event Action<CloudState> StateChanged;       // Offline, SigningIn, Online, Syncing
}

public sealed class SessionTracker : MonoBehaviour             // rev. 2 — session_start / session_end, session_number (UGS sessionID covers ids)
{
    public static int SessionNumber { get; }
    public static bool IsFirstLaunch { get; }
}

public static class AccountService
{
    Task<bool> TrySilentGameCenterAsync();                     // Apple.GameKit → GKLocalPlayer.Authenticate + FetchItems
    Task SignInWithAppleAsync(bool link);                      // native Sign in with Apple → idToken → Sign/Link
    Task ContinueAsGuestAsync();                               // SignInAnonymouslyAsync
    AccountKind Current { get; }                               // GameCenter | Apple | Guest
    Task DeleteAccountAsync();                                 // CloudCode DeleteMyData → AuthenticationService.DeleteAccountAsync
}

public static class ConnectivityService                        // online state owner (event-driven checks, no heartbeat — option B)
{
    bool IsOnline { get; }                                     // authorized && last cloud call OK && reachability != NotReachable
    event Action<bool> OnlineChanged;
    // 60 s while foregrounded, immediately on OnApplicationPause(false), on network change
}

public static class PlayerWallet                               // server snapshot cache
{
    int Coins { get; } int PowerUps(GameController.PowerUpType t); bool AdsRemoved { get; }
    event Action Changed;
    Task<bool> UsePowerUpAsync(GameController.PowerUpType t, string attemptId);
    Task<ContinueResult> BuyContinueAsync(int level, string attemptId, int continueIndex);
    void ApplySnapshot(PlayerSnapshot s);
}

public static class CloudProgressService
{
    void QueueLevelResult(LevelResult r);                      // persisted in LevelProgressData.pendingResults; flushed when online
    void QueueEndlessResult(EndlessResult r);
    Task FlushAsync();
}

public static class AnalyticsSink                              // UGS Analytics wrapper used by LevelAnalytics.Record
{
    void Record(string name, IDictionary<string, object> p);   // AnalyticsService.Instance.RecordEvent(new CustomEvent(name){...})
}
```

## Cloud Code C# module (project root, per UGS module layout)
```
CityBlocksCCM/
  .gitignore                (!*.sln !*.csproj !Properties/PublishProfiles/*.pubxml)
  CityBlocks.sln
  CityBlocks/CityBlocks.csproj (net9.0, Com.Unity.Services.CloudCode.Apis, .Core)
  CityBlocks/ModuleSetup.cs
  CityBlocks/PlayerModule.cs
  CityBlocks/Properties/PublishProfiles/FolderProfile.pubxml (linux-x64)
  CityBlocks.Tests/…        (IsPublishable=false)
Assets/CloudCode/CityBlocks.ccmr   → { "modulePath": "../../CityBlocksCCM/CityBlocks.sln" }
```
Endpoints (`[CloudCodeFunction]`):
| Endpoint | Purpose | Writes |
|---|---|---|
| `Bootstrap(clientVersion, legacyPayload?)` | First call after sign-in. Creates welcome grant once, one-time capped legacy migration, returns `PlayerSnapshot` | Protected Cloud Save `profile`, Economy grants |
| ~~`Heartbeat(sessionId)`~~ | Dropped (option B). `Bootstrap` returns the snapshot on launch / resume; `GetServerTime` gives server time | — |
| `SubmitLevelResult(level, attemptId, outcome, score, movesRemaining, continuesUsed)` | Idempotent by `attemptId`; max-merges progress; grants win coins | Protected `level_progress`, Economy COINS |
| `SubmitEndlessResult(runId, score, levelReached)` | Max-merges records; milestone coins | Protected `endless_progress` |
| `UsePowerUp(type, attemptId, useId)` | Idempotent decrement | Economy PU_* |
| `BuyContinue(level, attemptId, continueIndex)` | Debit escalating coin cost (Remote Config), returns `movesGranted` | Economy COINS |
| `ClaimDailyReward()` | Server-time streak, grants coins | Protected `daily_streak`, Economy COINS |
| `DeleteMyData()` | Wipes Cloud Save + Economy balances before auth deletion | all |

## Cloud resources (`Assets/CloudServices/`, deployed via Services > Deployment)
- `Economy`: currencies `COINS`, `PU_DELETE`, `PU_LOOKAHEAD`, `PU_LEVELUP`, `PU_EXTRATURNS`; inventory item `NO_ADS`; Real-Money Purchases `RMP_NOADS`, `RMP_STARTER`, `RMP_SMALL`, `RMP_MEDIUM`, `RMP_LARGE`, `RMP_MEGA` mapped to Apple product IDs. No Rescue or deferred legacy coin-pack resources.
- ~~`CityBlocks.rc` Remote Config~~ — dropped (option B): `coin_rewards`, `continue_costs` `[900,1500,2500]`, `continue_moves` 5 and `welcome_grant` are constants in the Cloud Code module; `store_layout` lives in the store offer assets.
- `CityBlocks.ac` Access Control: deny-all-then-allow template; **players can only**: sign in/link, read Economy config/currencies/inventory, `purchases/appleappstore` (receipt redemption), call Cloud Code modules, read own Protected Cloud Save. **Denied:** direct currency/inventory writes, virtual purchases (not used), Cloud Save writes, unlink, player-auth users write (deletion goes through our flow — allow `users**` Write only if `DeleteAccountAsync` requires it; verify in Step 21).

## Packages to add
| Package | Version (min) |
|---|---|
| `com.unity.services.core` | 1.16.0 |
| `com.unity.services.authentication` | 3.6.1 |
| `com.unity.services.cloudcode` | 2.10.3 |
| `com.unity.services.cloudsave` | 3.4.0 |
| `com.unity.services.economy` | latest verified for 6000.4 (check Package Manager) |
| `com.unity.services.analytics` | latest verified for 6000.4 |
| `com.unity.remote-config` | 4.2.5 |
| `com.unity.services.deployment` | 1.7.2 |
| `com.unity.services.tooling` | 1.4.1 |
| Apple Unity Plugins: `com.apple.unityplugin.core` + `com.apple.unityplugin.gamekit` | built from github.com/apple/unityplugins (tarballs in `Packages/Apple/`) |
| Sign in with Apple native bridge | e.g. `com.lupidan.apple-signin-unity` (returns identityToken) |

Removed (Step 5, done): the whole Firebase SDK (`Assets/Firebase`, `Assets/Plugins/iOS|tvOS/Firebase`, `GoogleService-Info.plist`, `google-services-desktop.json`, editor icons) and Firebase's EDM4U copy (`Assets/ExternalDependencyManager`). Unity IAP re-installs its own resolver at `Assets/MobileDependencyResolver` — keep it.

## Editor tooling (new)
- `Assets/Editor/UIExport/UIExportManifest.cs` (ScriptableObject listing every screen state: scene, root object path, objects to enable/disable, setup hook name, mock data).
- `Assets/Editor/UIExport/UIExportRunner.cs` (menu **Tools ▸ CityBlocks ▸ Export UI to Desktop**).
- `Assets/Editor/UIExport/UguiSvgWriter.cs` (RectTransform/Image/TMP → SVG).
- `Assets/Editor/UIExport/UIExportMockState.cs` (fake wallet/progress so screens render populated without network).

---

## Analytics event taxonomy (target state)
All events include `player_level_max`, `session_number`, `is_online`, `account_kind` — plus UGS's own standard `sessionID`/`userID`/`playerID`, which the SDK stamps automatically, so there is no custom `session_id` (added centrallyin `LevelAnalytics.Record`, so call sites stay one-liners; `is_online` is reachability-only until ConnectivityService lands in Step 24, and `account_kind` is `anonymous` until Step 15). All level events (`level_start/complete/fail/restart/quit/resume`, `continue_*`, `booster_used`) also carry `attempt_id`, so one attempt's whole story can be joined in the Data Explorer. UGS rejects unregistered events, so each step that adds events also lists what to register in Dashboard ▸ Analytics ▸ Event Manager.

| Event | Params | Fired from | Step |
|---|---|---|---|
| `session_start` **(new)** | `session_number`, `is_first_launch`, `days_since_install`, `days_since_last_session` | SessionTracker (cold start + resume after > 5 min in background) | 6 |
| `session_end` **(new)** | `duration_s`, `levels_played`, `screen`(menu/level/endless) | SessionTracker (`OnApplicationPause(true)`) | 6 |
| `level_start` | `level_number`, `attempt_number`, `attempt_id` | LevelSession.Initialize (exists) | 7 |
| `level_resume` **(new)** | `level_number`, `attempt_number`, `attempt_id`, `moves_remaining` | LevelSession.Initialize (saved run resumed) | 7 |
| `level_complete` | + `moves_remaining`, `score`, `continues_used` | LevelSession.Complete (exists) | 7 |
| `level_fail` | + `failed_objective`, `score`, `continues_used` | FinalizeFailure (exists) | 7 |
| `level_restart` **(new)** | `level_number`, `attempt_number`, `attempt_id`, `from_state`(playing/fail) | LevelSession.Retry | 7 |
| `level_quit` | existing + `attempt_id`, `moves_remaining` | ExitToMenu | 7 |
| `level_select` **(new)** | `level_number`, `highest_unlocked`, `source`(play_button/level_list) | PlayButton_MainMenu / LevelButton_MainMenu | 8 |
| `tutorial_step` **(new)** | `step_id` | LevelTutorialController | 8 |
| `tutorial_complete` **(new)** | `duration_s` | LevelTutorialController / `LevelSession.CompleteLevelTutorial` | 8 |
| `endless_level_start/fail/quit` | existing | GameController/LevelFlow | — |
| `endless_new_record` **(new)** | `score`, `level_reached` | Endless fail | 8 |
| `booster_used` | existing + `attempt_id`, `balance_after`, `is_online` | GameController.RecordBoosterUse | 9 |
| `insufficient_funds` | existing (now also fired when a power-up has 0 uses) | GameController / LevelRulesUI | 9 |
| `continue_offered` **(new)** | `level_number`, `continue_index` (+ `coin_cost`, `coins_balance` from Step 43) | ShowLoss | 9 |
| `continue_purchased` **(new)** | + `currency`(iap historically → coins from Step 43), `moves_granted` | Historical Extra Moves offer → server-confirmed BuyContinue only; IAP wallet credits are not continues | 9 / 43 |
| `continue_declined` **(new)** | `level_number`, `choice`(retry/menu) | Loss buttons | 9 |
| `powerup_granted` **(new)** | `booster_id`, `amount`, `source`(welcome/purchase/daily/migration), `balance_after` | PowerUpStore → later PlayerWallet | 9 |
| `daily_reward_claimed` | existing + `coins` | DailyLoginStreakService | 10 |
| `daily_streak_broken` **(new)** | `previous_streak`, `days_missed` | DailyLoginStreakService | 10 |
| `notification_opened` **(new)** | `notification_id`, `hours_since_scheduled` | DailyLoginNotification (on launch) | 10 |
| `store_open`, `view_item_list`, `view_item`, `begin_checkout` | existing | StoreOfferWindow → StoreScreen | 11 |
| `adImpression` (UGS built-in, replaces `ad_impression`; no common params, nothing to register), `ad_load_failed` (`error_code` prefixed `load:`/`show:`) | existing | UnityAdsProvider | 11 ✅ |
| `sign_in` | `method`(gamecenter/apple/guest/session), `is_new_player` | AccountService | 15–16 |
| `account_linked` | `provider` | AccountService | 17 |
| `coins_earned` / `coins_spent` **(new)** | `amount`, `source`/`sink`, `balance_after` | PlayerWallet (from server response) | 22+ |
| `offline_mode_changed` **(new)** | `is_online`, `duration_s` | ConnectivityService | 24 |
| `booster_blocked_offline` **(new)** | `booster_id` | GameController | 26 |
| `purchase` → UGS `transaction` standard event | `productID`, `transactionID`, `realCurrency`, items | UnityIapProvider after Economy redemption | 37 |
| `purchase_failed` | existing + `reason` | UnityIapProvider | 37 |
| `purchase_restored` **(new)** | `product_id`, `trigger`(resume/back_online/restore_button) | ConnectivityService purchase refresh | 38 |

---

# Implementation Steps

## Approved continuation order — supersedes older continuation/test instructions
- Read `Assets/Plans/cityblocks-current-handoff.md` first. Its minimum manual-deletion policy supersedes the historical Step-45 automation/capability gates below.
- **Batch 1 — Local deletion-only cleanup (approved to start):** remove abandoned automated-deletion coordinator/cleanup prototypes, their obsolete tests, and isolated deletion-development tooling/project/reference. Preserve the production manual request/status module and linked source, owner-scoped local closure/sign-out, explicit Start fresh, receipt/recovery evidence, consent preferences, and saved checkpoint numeric compatibility. Retain the manual operator procedure and focused manual-flow tests. No deployed module, account, queue or other cloud resource removal.
- **Batch 2 — Restoration/account-recovery gap review:** inspect the existing lanes and completed evidence; identify only genuinely unfinished release-relevant work and propose a meaningful implementation batch for separate approval. Preserve native purchase/restore lanes and store shapes/styles. No automatic account switching, reinstall, purchases or repeated tests.
- **Batch 3 — Close Steps 42/43:** preserve +5 moves at 500 / 1000 / 1500 coins (third onward), server-confirmed debit, same-board continuation, and wallet-only IAP grants. The completed live 500-coin check is not repeated. Decide with the user whether remaining fail-screen/offline/relaunch cases warrant a scoped checkpoint; no automatic spending or stalled Play Mode retries.
- **Batch 4 — Close Step 46:** existing consent code/UI is implemented. Retain an accessible opt-out; review existing evidence and, only if still needed and approved, perform one ordinary iOS consent checkpoint. No new consent/backend platform.
- **Then Step 52 — Full-app dead-code cleanup:** separately approved, reference-aware cleanup after the functional gaps above are closed or explicitly deferred. Remove unused code/tooling without changing core behavior, purchase history or scene references; one consolidated verification and review stop.
- Step 44 Rescue IAP remains cancelled; legacy coin-pack rework is deferred. Steps 47–51 UI export remain held until redefined and are not prerequisites silently blocking Step 52. UI/UX and first-50-level design follow restoration/recovery/deletion priorities as separate work.
- Each batch is meaningful implementation work followed by one consolidated verification and a review stop. Approval of this order is not standing approval for later implementation, production changes, cloud deletion/revocation, purchases/spending, account switching, reinstall, package/settings changes or builds. Never repeat completed tests without a relevant change; no new deletion test platforms/simulator setup.

## Batch 2 follow-up — approved local Restore/account-callback implementation · completed
- **Implemented files:** `ApplePurchaseRecovery.cs`, `UnityIapProvider.NoAdsRestore.cs`, `UnityIapProvider.cs`, `AccountService.cs`, `AccountSettingsPanel.cs`; extended existing `NoAdsValidatedRestoreTests.cs` and `GameCenterRecoveryTests.cs`.
- **Release Restore:** explicit Settings action can now select the ordinary native iOS production lane. Separate read-only routing requires release build, correct bundle/project, authorized Authentication production profile, the single exact production token audience, connectivity and unchanged owner/session/store revision. General NativeSessionMatches/redemption remains development-only; all checkout gates and fenced backend migration remain closed. The selected restore lane alone can initialize the native store.
- **Authority boundary:** release Restore requires fresh existing same-account cloud No Ads BEFORE native restore and again after a uniquely matching already-confirmed native No Ads order. It never adopts development journal proof, redeems/grants, refreshes receipts, sets an account token or confirms a pending order. Development saved-proof/cloud-owned lanes and purchase/recovery evidence remain intact. Native/cloud observations do not establish transaction-to-Unity-owner binding.
- **Legacy standalone No Ads scope — closed as not applicable:** user confirmed No Ads never existed as its own purchase before. Do NOT build a no-proof/no-cloud migration or reconciliation lane for hypothetical historical standalone No Ads sales; this is no longer an outstanding implementation/release gate. This is a scope decision based on user-confirmed product history, NOT a successful restore test. Preserve existing device-local No Ads flags, cloud entitlements, validated purchase proof, pending transactions and native development/Sandbox lanes. It does not authorize removing benefits from any historical bundle or treating confirmed consumables as restorable; four legacy coin-product mappings remain separately deferred. Future new No Ads purchase/restore behavior and ordinary-release device verification remain relevant.
- **Account callbacks:** Settings Apple-link snapshots owner/session/environment before native token request; checks exact context before linking and after successful/conflict callbacks before saving presentation/preferences/switch intent. Session transitions clear saved switch token. Settings UI rejects stale link results and binds/invalidates switch prompts by initiating context. No real linking/switching performed during verification.
- **Single local verification:** compilation successful; 340 No Ads Restore + 120 Game Center/account callback + 81 existing Apple purchase boundary checks = **541 passed**. Existing real preferences and three save-file hashes unchanged; MainMenu/Settings bindings intact, missing scripts=0, scene clean/outside Play Mode. Expected warnings from tests rejecting local grant/restore APIs and existing compiler warnings; console errors=0. First command wrapper was rejected before execution for a restricted reflection import; corrected wrapper ran the suites once, no fixture rerun or Play Mode retries.
- **Device result supplied by user:** current iPhone DEVELOPMENT build/account has NO_ADS in the development Dashboard inventory. User supplied Restore result screenshot: RESTORE COMPLETE / Your No Ads purchase was found and your cloud account confirms it / No Ads restored; diagnostics show auth profile development. Mark this specific development native/cloud Restore check passed; do not repeat it. Separate link-status not verified is not a Restore failure. Production release lane and live Apple callback race remain unverified; no reinstall, new purchase or account changes authorized.
- **Not performed in the local implementation batch:** native release/device Restore, live Apple callback race, purchases/spending, account switch/reinstall/deletion, cloud calls/deployment, new build/archive/submission, package/settings changes or UI styling/layout changes. The earlier release Xcode export predates these edits. User later built/installed a development build; no new assistant build or production verification is claimed. Production device verification needs separate scope; completed device tests are not repeated.
- **Review stop / next:** hypothetical historical standalone No Ads migration is closed as not applicable, without new code or test work. Continue Steps 42/43 local/evidence closure with production Restore explicitly pending, then Step 46. Do not silently mark production Restore complete or authorize more builds. Full-app Step 52 remains separately approved later work; no extra backend platform is implied.

## Batch 2 — Historical restoration/account-recovery gap review (superseded by implementation and scope decision above)
- **Review scope:** current AccountService/SignInPanel/AccountSettingsPanel, UnityIapProvider and NoAdsRestore, ApplePurchaseRecovery, wallet cache/progress-sync ownership, offer gates, existing relevant fixture source and account/purchase plan checkpoints. Unity IAP 5.4.3 is installed; no package migration or new billing backend is proposed. No SDK/native actions or completed test reruns.
- **Already present:** cached-session restoration, Game Center/Apple sign-in and explicit retained Game Center recovery; read-only Settings identity refresh; owner/session-bound progress and No Ads cache; Settings Restore button and existing saved-proof/cloud-owned No Ads native restore lane. Legacy same-install No Ads ownership is still honoured; native development/Sandbox purchase/restore lanes remain intact. Existing fixtures cover recovery identity/stale-session checks and saved-proof/cloud-only restore ordering. These are not proof of device behavior.
- **Confirmed release blocker — Restore unavailable:** `StoreOfferDefinition.CheckoutEnabled` is hard false, so ordinary launch leaves the provider unconnected and GeneralRestoreAvailable false. CanStartValidatedRestore uses PreflightContextAllowed (native development build + development environment); NativeSessionMatches also requires development. Therefore Settings Restore cannot start in an ordinary production/release build, even with an existing signed-in cloud No Ads entitlement. Restarting does not fix this build/environment gate. Button wiring is present; absence of a button is NOT the problem.
- **Restore coverage boundary:** current cloud-owned recovery only refreshes already-existing same-account cloud ownership and accepts confirmed native No Ads orders. It cannot establish a new cloud entitlement for an old Apple purchase with no cloud ownership/local validated proof. Uncertain/pending orders remain retained, not blindly re-redeemed/confirmed. Legacy no-proof reinstall recovery is an unresolved purchase scope, not permission for an automatic backend migration.
- **Account callback risk:** Settings LinkAppleAsync does not snapshot the initiating owner/session/environment before awaiting Apple's token, and does not recheck that exact context after linking before publishing cached link/choice state. AccountSettingsPanel similarly does not bind the awaited link result/switch prompt to the originating session. This is a source-level stale-callback gap, not a reproduced live account switch or device failure. Existing sign-in/recovery identity guards should be reused rather than redesigning accounts.
- **Proposed next meaningful batch — local release Restore + account callback guards:** add an explicit ordinary-release Restore path for already-existing same-account cloud No Ads ownership, using native restore/order read-back and exact production project/profile/environment/session checks, without opening checkout, redeeming/granting or confirming unproven pending orders. Preserve current development saved-proof/Sandbox lanes and store styling. Add owner/session/environment checks around Settings Apple-link service/UI callbacks so stale results cannot change current account presentation/preferences or offer a switch. Reuse existing focused fixtures; one consolidated local verification, then review stop.
- **Not included:** new backend reconciliation/deletion platform, production deploy/resource changes, Starter eligibility implementation, legacy product remapping, general checkout enablement, account switching, reinstall, purchases/spending, builds or device tests. RetainedAccountLifecycle/ServerMutationPreparation purchase migration stays closed. No installed package compatibility guards or generated symbols are changed.
- **Evidence/release follow-up:** prior master Step-35/37 preparation text is historical and does not capture all later native lanes; do not restart those spikes. Reviewed source/compact handoff do not establish completion of native release Restore, legacy no-proof reinstall, all interrupted purchase or cross-device checkpoints. Reuse user-confirmed existing device results where available; only remaining checkpoints need separate scoped approval. An absent Editor SessionState pass flag is not evidence of a failed test.
- **Approval gate:** next batch above is a proposal only. Review approval does not authorize implementation, production enablement/deployment, new device tests or builds. Keep Steps 42/43 and 46 in the agreed order after restoration/recovery closure or explicit deferral.
- **Single review verification:** confirmed the hard checkout/development-only Restore gates from current source; existing Settings Restore/link/status/switch references present; MainMenu missing scripts=0, scene clean, Editor idle/outside Play Mode; both plan files nonempty/no null bytes. No runtime/SDK/device tests or existing fixture reruns. Review stopped for approval of the proposed local implementation batch.

## How we'll work through these
- Every step is **small and self-contained** and ends at a **🔍 Review checkpoint**. I execute **one step per request**, then stop and report: files changed, how to verify, and any open questions. You review and leave feedback, we adjust the plan if needed, and then you tell me to run the next step.
- **🧑 You** marks manual work I can't do from the Editor (Unity Dashboard, App Store Connect, device/TestFlight testing, building Apple plugin tarballs). For those I give you exact click-by-click instructions.
- Order is chosen so the **game stays shippable after every step**: new systems are added next to the existing ones first, and a separate **switch-over** step moves gameplay onto them.
- Size: **S** ≈ 1–3 files, about one sitting · **M** ≈ 4–8 files.
- **Player-tracking scope = Milestones A–H (Steps 1–39).** Milestones I–L are the monetization UI, compliance, UI export and launch.
- **Step 0 (housekeeping, first thing after approval):** delete the corrupted `Assets/Plans/cloud-accounts-economy-monetization-ui-export.md` (+ `.meta`).

---

## Milestone A — Foundations (no gameplay change)

#### Step 1 — Link UGS project & environments · 🧑 You · S
- **Do:** Project Settings ▸ Services → link to a Unity Cloud project; in the Dashboard create `development` and `production` environments; enable Analytics.
- **🔍 Checkpoint:** Project ID shows in Project Settings ▸ Services.
- **Depends on:** —

#### Step 2 — Add UGS packages · S
- **Files:** `Packages/manifest.json` (core, authentication, cloudcode, cloudsave, economy, analytics, remote-config, deployment, tooling).
- **🔍 Checkpoint:** Project compiles, console clean, existing EditMode tests in `Assets/Editor/Tests/` still pass.
- **Depends on:** 1

#### Step 3 — `CloudBootstrap` (init + temporary anonymous session) · S
- **Files:** new `Assets/Scripts/Services/CloudBootstrap.cs`.
- **Behavior:** `UnityServices.InitializeAsync()` with environment set by build type → restores the cached session or signs in anonymously → logs `PlayerId`. Replaced by real sign-in in Step 15.
- **🔍 Checkpoint:** Entering Play Mode twice logs the **same** PlayerId.
- **Depends on:** 2

#### Step 4 — Send analytics to UGS (alongside Firebase for now) · S
- **Files:** new `Assets/Scripts/Services/AnalyticsSink.cs`; `LevelAnalytics.cs` (`Record` sends to both backends; `EventRecorded` hook stays; common params `session_number`, `player_level_max`, `is_online`, `account_kind` added centrally).
- **Note:** UGS Analytics doesn't collect anything until data collection is started explicitly after consent. Use the consent API of the installed Analytics version (`StartDataCollection()` or the newer end-user-consent API); the in-app toggle comes in Step 46. Events recorded before init/sign-in are buffered by `AnalyticsSink` and flushed once `CloudBootstrap.Ready` completes (offline events are cached by the SDK and uploaded later).
- **🧑 You:** register the existing events in Event Manager (I'll give you the list).
- **🔍 Checkpoint:** `level_start` / `level_complete` / `booster_used` show up in the UGS Event Browser (dev).
- **Depends on:** 3

#### Step 5 — Remove Firebase entirely (Analytics + Crashlytics) · S · ✅ done (rev. 2: user chose to drop Crashlytics too, and to run this before finishing Step 4's dashboard checkpoint)
- **Files:** `FirebaseBootstrap.cs` deleted; `LevelAnalytics.cs` (UGS only); deleted the Firebase SDK, native plugins, config files and Firebase's EDM4U copy.
- **🔍 Checkpoint:** Compiles with no errors/warnings; no `Firebase` references anywhere in `Assets`; an iOS build no longer pulls Firebase pods (verify on the next device build).
- **Depends on:** 4 + your confirmation that UGS events are arriving

#### Step 5b — ~~Unity Cloud crash & exception reporting~~ · historical only; out of current scope
- Earlier plan recorded an Editor test exception and metadata integration. This is historical context, not a renewed implementation or verification claim.
- **Current decision:** No crash reporter work, forced-crash tests, symbol-upload or crash-dashboard release gates. Do not enable/remove/modify existing reporting code as part of this task.
- **Depends on:** — (no active work)

---

## Milestone B — Retention tracking(client-only, works with today's game) · *added in rev. 2*
> These steps need only Steps 1–5. They instrument the game as it is today, so you start getting retention data (D1/D7 funnels, level difficulty, restart loops, power-up use, continue conversion) **before** the accounts and cloud-inventory work. Later steps only add or adjust parameters (for example `currency=coins` on continues once coin continues exist).

#### Step 6 — Session & first-launch funnel · S · ✅ code done (also: `account_kind` is now resolved when an event is sent, so events buffered before sign-in report the real account; register session_start/session_end in Event Manager)
- **Files:** new `Assets/Scripts/Services/SessionTracker.cs` (`RuntimeInitializeOnLoad`, DontDestroyOnLoad; install date, session counter and last-session time kept in PlayerPrefs); `LevelAnalytics.cs` (`SessionStarted`, `SessionEnded`).
- **Behavior:** `session_start` on cold start and on resume after more than 5 min in the background; `session_end` on `OnApplicationPause(true)` with duration and levels played. `session_number` feeds the common params from Step 4 (UGS's standard `sessionID` already covers session grouping).
- **🔍 Checkpoint:** Background the app for more than 5 min and come back → a second `session_start` with `session_number` + 1; the first ever launch has `is_first_launch=1`.
- **Depends on:** 4

#### Step 7 — Level lifecycle completeness (start / win / lose / restart / quit / resume) · M · ✅ code done (update level_* schemas + register level_resume/level_restart in Event Manager)
- **Files:** `LevelProgressData.cs` (`LevelRunData.attemptId`, `LevelRunData.continuesUsed`), `LevelSession.cs`, `LevelAnalytics.cs`.
- **Behavior:**
  - `Initialize`: a new run gets a GUID `attemptId`; a resumed saved run fires `level_resume` instead of a second `level_start` (today a resume double-counts starts).
  - `Retry()`: fires `level_restart` with `from_state` = `fail` (when `awaitingFailureDecision`) or `playing`, **before** the new `level_start`.
  - `Complete` / `FinalizeFailure`: add `score`, `continues_used`, `attempt_id`; `ExitToMenu`: add `attempt_id` and `moves_remaining` to `level_quit`.
  - `ContinueAfterExtraMoves`: increments `continuesUsed` (stored on the run so it survives relaunch).
- **🔍 Checkpoint:** Play → restart mid-level → fail → retry → win: the event log (EventRecorded hook / Console) shows `start, restart(playing), start, fail, restart(fail), start, complete`, all with the right `attempt_id`s; killing and relaunching mid-level shows `level_resume`.
- **Depends on:** 4

#### Step 8 — Menu & tutorial funnel + Endless records · M · ✅ code done (register level_select, tutorial_step, tutorial_complete, endless_new_record)
- **Files:** `PlayButton_MainMenu.cs`, `LevelButton_MainMenu.cs` (`level_select`), `LevelTutorialController.cs` / `TutorialStep.cs` (`tutorial_step`, `tutorial_complete`), `GameController.cs` (Endless fail at ~line 922 → `endless_new_record` when `ProgressionData.recordScore`/`recordLevel` is beaten), `LevelAnalytics.cs`.
- **🔍 Checkpoint:** On a fresh install, finishing the tutorial logs every step in order followed by `tutorial_complete`; beating the Endless record logs `endless_new_record` once per run.
- **Depends on:** 4

#### Step 9 — Power-up & continue flow (today's inventory and Extra Moves offer) · M · ✅ code done (`insufficient_funds` moved to Step 43: power-up buttons are disabled at 0 uses, so a 0-use tap can't happen until the 'not enough → Store' UI exists)
- **Files:** `GameController.cs` (`booster_used` + `attempt_id`, `balance_after`; `insufficient_funds` when a power-up has 0 uses), `LevelRulesUI.cs` (`continue_offered` in `ShowLoss`, `continue_declined` on Retry / Main Menu with `choice`), `PowerUpStore.cs` (`continue_purchased` with `currency=iap` after the Extra Moves offer is fulfilled; `powerup_granted` in `ConfirmBundlePurchase`), `LevelAnalytics.cs`.
- **🔍 Checkpoint:** Fail a level → `continue_offered`; choose Retry → `continue_declined(choice=retry)`; use each power-up → `booster_used` with the right `balance_after`; tapping a power-up with 0 uses → `insufficient_funds`.
- **Depends on:** 7

#### Step 10 — Daily & re-engagement · S · ✅ code done (notification_opened counts cold starts from a reminder tap; register daily_streak_broken, notification_opened, add reward_amount to daily_reward_claimed)
- **Files:** `DailyLoginStreakService.cs` (move its raw `Record` call to a typed `DailyRewardClaimed`; add `daily_streak_broken` with previous streak and days missed), `DailyLoginNotification.cs` (`notification_opened` via `iOSNotificationCenter.GetLastRespondedNotification()` on launch), `LevelAnalytics.cs`.
- **🔍 Checkpoint:** Opening the app from the daily notification logs `notification_opened`; skipping a day (simulated in the Editor by moving the stored last-claim date) logs `daily_streak_broken`.
- **Depends on:** 4

#### Step 11 — Store & ads audit, event tests, Event Manager registration · S (🧑 partly you) · ✅ code done (audit fixes: combined store panel also logs view_item for no_ads; ad_load_failed error_code prefixed load:/show:; booster_id null guard. ad_impression → UGS built-in `adImpression` via `AnalyticsSink.RecordStandard`, sent once per ad when it closes, with completion/click/watch time and placement `return_to_menu`/`after_win`. StoreProviderBridge deleted (unused, would double-send purchase). Tools ▸ City Blocks ▸ Tests ▸ Level Analytics Checks passes 1177 checks. Device session confirmed events arrive valid. Ads, notifications and store aren't set up yet, so `adImpression`/`ad_load_failed`, `notification_opened` and store events get re-checked when those features are configured) · ✅ done
- **Files:** `StoreOfferWindow.cs`, `UnityAdsProvider.cs`, `StoreProviderBridge.cs` (check that every existing store/ad event goes through `LevelAnalytics` with consistent params; nothing calls a backend directly); new `Assets/Editor/Tests/LevelAnalyticsTests.cs` (every public `LevelAnalytics` method → expected name + params via `EventRecorded`).
- **🧑 You:** register all Milestone B events + parameters in Dashboard ▸ Analytics ▸ Event Manager (I'll give you a copy-paste table of event names, parameter names and types).
- **🔍 Checkpoint:** Tests pass; after a 10-minute play session on device, every event from Steps 6–10 appears in the UGS Event Browser with no "invalid event" entries.
- **Depends on:** 6, 7, 8, 9, 10

---

## Milestone C — Accounts

#### Step 12 — Apple account setup · 🧑 You · S · ✅ done (App ID has Game Center, Sign in with Apple, In-App Purchase; Dashboard providers Apple + Apple Game Center enabled; iOS Team ID 93582Q8CCM, automatic signing, build 1)
- **Bundle ID:** keep `com.Unity-Technologies.com.unity.template.CityBlocks`. The app is already live on the App Store under it, so changing it would make a separate app. Every build is an update: its version/build must be higher than the live release.
- **Do:** App Store Connect: enable the Game Center and Sign in with Apple capabilities for the bundle ID. Unity Dashboard ▸ Authentication ▸ Identity Providers: add **Apple** and **Apple Game Center**.
- **🔍 Checkpoint:** Both providers show as enabled in the Dashboard.
- **Depends on:** 1

#### Step 13 — Import Apple plugins · S (🧑 partly you) · ✅ done (Packages/Apple: com.apple.unityplugin.core 3.3.0 + gamekit 4.1.0 as file: tarballs; com.lupidan.apple-signin-unity 1.5.0 via git, pinned by packages-lock; Editor compiles clean; test iOS build succeeded, Xcode project links GameKit + AuthenticationServices)
- **Files:** `Packages/manifest.json`, `Packages/Apple/*.tgz` (Apple.Core + Apple.GameKit, built on your Mac with Apple's build script; I'll provide the commands), Sign in with Apple plugin.
- **🔍 Checkpoint:** Compiles in the Editor and an iOS build succeeds.
- **Depends on:** 2

#### Step 14 — iOS capabilities post-process · S · ✅ done (`Assets/Editor/iOSCapabilitiesPostProcess.cs`, callbackOrder 100: Game Center + Sign in with Apple (lupidan compatibility helper, AuthenticationServices optional) + In-App Purchase, reusing the existing CODE_SIGN_ENTITLEMENTS = CityBlocks.entitlements. Apple.Core Security build step `AppSandboxEntitlement` turned off (macOS-only key). Test build: entitlements = applesignin + game-center; GameKit/StoreKit/AuthenticationServices linked; Info.plist ITSAppUsesNonExemptEncryption = false via the Apple build profile)
- **Files:** new `Assets/Editor/iOSCapabilitiesPostProcess.cs` (Game Center, Sign in with Apple and In-App Purchase entitlements via `ProjectCapabilityManager`).
- **🔍 Checkpoint:** The generated Xcode project lists all 3 capabilities.
- **Depends on:** 13

#### Step 15 — Silent Game Center sign-in · M · ✅ done (TestFlight verified) (AccountService: cached session → Game Center (6 s wait; Apple shows its own "Welcome back" banner, or its sign-in sheet if the device isn't signed in) → anonymous; Game Center linked in the background when it finishes, never force-linked; account_kind = gamecenter/apple/anonymous/signed_out; `sign_in` (method, is_new_player). Editor Play Mode: session restore OK; iOS build OK. Left: 🧑 register `sign_in` + params; device checkpoint)
- **Files:** new `Assets/Scripts/Services/AccountService.cs`; `CloudBootstrap.cs` (cached session → Game Center → anonymous fallback for now); `LevelAnalytics.cs` (`sign_in` with `method`, `is_new_player`; `account_kind` common param becomes real).
- **🔍 Checkpoint (device):** Fresh install with Game Center signed in → only the system banner appears; `PlayerInfo` shows a Game Center identity; reinstalling keeps the same PlayerId; `sign_in(method=gamecenter)` logged.
- **Depends on:** 3, 12, 14

#### Step 16 — Sign in with Apple + Guest fallback screen (option A) · M · ✅ done (TestFlight verified. Briefly switched to option B (Game Center + Guest only), then reverted to A. SignInPanel on MainMenu, sort 6, waits behind the daily reward popup; offered when signed in + anonymous + no earlier choice + Game Center finished without signing in. Apple: links the Apple ID (same PlayerId); if that Apple ID already has a player, switches to it. Guest: keeps the anonymous player, account_kind=guest. Choice in PlayerPrefs `cityblocks_signin_choice`. Sign in with Apple plugin pinned to commit 017ba04 in manifest. Left: 🧑 Apple's official logo in AppleButton/AppleLogo before App Store submission)
- **Files:** `AccountService.cs`; new `Assets/Scripts/UI/SignInPanel.cs`, `Assets/Prefabs/UI/SignInPanel.prefab`; `MainMenu.unity`.
- **🔍 Checkpoint (device):** With Game Center signed out the panel appears once; Apple and Guest both work; the panel never shows again after a choice is made; `sign_in(method=apple|guest)` logged.
- **⚠ Release gate:** Apple requires in-app account deletion once the app lets players create an account, so **no App Store submission may include this step until Step 45 (Delete Account) is done.** TestFlight is fine.
- **Depends on:** 15

#### Step 17 — Account Settings panel (status + linking) · M · ✅ code done (AccountSettingsPanel prefab, opened by StartPanel ▸ TopBar ▸ Settings; sort 7. Shows Game Center (with alias) / Apple / Guest status, Sign in with Apple link button (hidden once linked), 'Switch to Game Center account' only on a Game Center conflict, feedback line, Player ID; card fits visible rows. Settings links never auto-switch: AccountAlreadyLinked → 'Switch account?' dialog (warns a guest account can't be recovered). `account_linked` (provider, source = settings / signin_panel / background); switching logs `sign_in`. Editor tests: status, Apple → 'only on iPhone', dialog open/cancel, close; analytics checks pass; iOS build OK. Left: 🧑 register `account_linked` + params; device checkpoint)
- **Files:** new `AccountSettingsPanel.cs` + prefab; settings button on MainMenu; `LevelAnalytics.cs` (`account_linked`).
- **Behavior:** Shows the current account type; links Sign in with Apple / Game Center; on `AccountAlreadyLinked` shows a "Switch to that account?" dialog (never force-links).
- **🔍 Checkpoint:** A guest who links Apple keeps the same PlayerId and progress; linking an Apple ID that belongs to another player shows the dialog.
- **Depends on:** 16

---

## Milestone D — Cloud backend skeleton (option B: no heartbeat)
> **Decision (backend option B):** single-player game, so no periodic Heartbeat. Player data lives in **Cloud Save** (progress, written by the client) and **Economy** (coins, power-ups, no-ads — **only Cloud Code can change them**, enforced by Access Control). A few small Cloud Code functions do the trusted work: welcome grant, use a power-up, level coin rewards, daily reward (server clock). Purchases are validated by Economy. Online state is checked on events (launch, resume, connection change, before store / power-up use), not by polling.

#### Step 18 — Cloud Code module scaffold + `GetServerTime` · M · ✅ code done (CityBlocksCCM/: net9.0 module `CityBlocks` with PlayerModule.GetServerTime (ISO 8601 UTC), ModuleSetup, linux-x64 FolderProfile, NUnit tests (RollForward=Major so they run on the installed .NET 10), .gitignore; Assets/CloudCode/CityBlocks.ccmr; client `CloudServices.CloudFunctions.GetServerTimeAsync()`; Tools ▸ City Blocks ▸ Cloud ▸ Log Server Time. Deployed to development; Play Mode GetServerTime verified) · ✅ done
- **Files:** `CityBlocksCCM/**` (sln, csproj, ModuleSetup, PlayerModule with `GetServerTime`, FolderProfile.pubxml, .gitignore, tests), `Assets/CloudCode/CityBlocks.ccmr`, generated bindings.
- **🧑 You:** install the .NET SDK if missing; press Deploy in Services ▸ Deployment.
- **🔍 Checkpoint:** Deployment goes green; a Play Mode call logs the server time.
- **Depends on:** 3

#### Step 19 — Economy currencies & entitlement · S · ✅ code done (Assets/CloudServices/Economy/: COINS, PU_DELETE, PU_LOOKAHEAD, PU_LEVELUP, PU_EXTRATURNS (.ecc, initial 0, customData.powerUp = game enum name) + NO_ADS (.eci, customData.entitlement = no_ads). Deployed; visible in Dashboard ▸ Economy) · ✅ done
- **Files:** `Assets/CloudServices/Economy/` → `COINS`, `PU_DELETE`, `PU_LOOKAHEAD`, `PU_LEVELUP`, `PU_EXTRATURNS`, inventory item `NO_ADS`.
- **🔍 Checkpoint:** Deployed; visible in the Dashboard ▸ Economy.
- **Depends on:** 18

#### Step 20 — ~~Remote Config tuning values~~ · dropped (option B)
- Tuning values (coin rewards, continue costs, welcome grant) are constants in the Cloud Code module. Remote Config can be added later if live tuning is wanted.

#### Step 21 — Access Control policy · S · ✅ code done (Assets/CloudServices/CityBlocks.ac — targeted, not deny-all, so Analytics / crash reporting / sign-in are untouched: Player Write denied on `urn:ugs:economy:/**/currencies**` and `/**/inventory**`; reads, Apple purchase redemption, Cloud Save and Cloud Code allowed. ⚠ Cloud Code functions must write Economy with `context.ServiceToken` (player-token writes are refused). Debug: Tools ▸ City Blocks ▸ Cloud ▸ Log Economy Balances / Try Client Coin Increment. Deployed; Editor check: balances read OK (all 0), client COINS increment refused with Forbidden) · ✅ done
- **Files:** `Assets/CloudServices/CityBlocks.ac` — players may read Economy and read/write their own Cloud Save progress; **Economy writes are denied to clients** (only Cloud Code can change balances).
- **🔍 Checkpoint:** A debug call where the client tries to increment a balance itself is **refused**; sign-in, Cloud Save and Cloud Code calls still work.
- **Depends on:** 19

#### Step 22 — `Bootstrap` endpoint (welcome grant + legacy migration + snapshot) · M · ✅ code done (Welcome bundle = **500 coins only** — power-ups come from level-up rewards. Legacy migration capped at 20 per power-up; server-side ready, the client starts sending local counts in Step 26 to avoid double counting before the switch-over. One-time flags in Protected Cloud Save keys `welcome_granted` / `legacy_migrated`; all Economy writes use the service token. Module: Rules.cs (+ RulesTests), BootstrapResult.cs, PlayerModule.Bootstrap. Client: PlayerSnapshot, CloudFunctions.BootstrapAsync (logs `coins_earned(source=welcome)` / `powerup_granted(source=migration)`), Tools ▸ City Blocks ▸ Cloud ▸ Run Bootstrap. New event `coins_earned`. Deployed; Editor: 1st call coins=500 welcomeGranted=500, 2nd call welcomeGranted=0; first call after deploy ~14 s (Cloud Code cold start)) · ✅ done
- **Files:** `PlayerModule.cs` + tests; client `PlayerSnapshot` DTO.
- **Behavior:** First call per player grants the welcome bundle once and, for players updating from the live version, migrates their local power-up counts (capped) into Economy once. Returns coins, power-ups, no-ads and server time.
- **🔍 Checkpoint:** A new player receives the welcome bundle exactly once; an existing install keeps its local power-ups (now in the cloud); `powerup_granted(source=welcome|migration)` / `coins_earned(source=welcome)` logged from the response.
- **Depends on:** 19, 21

---

## Milestone E — Cloud wallet & connectivity (display only)

#### Step 23 — `PlayerWallet` cache + coin chip · M · ✅ code done (PlayerWallet: last Bootstrap snapshot, cached per player in PlayerPrefs `cityblocks_wallet_cache`, `Changed` event; refreshed once after sign-in and after an account switch (Step 24 moves this to ConnectivityService). CoinChipUI on MainMenu StartPanel ▸ TopBar ▸ Coins (replaces the static "1,250"; dash until known). In-level PlayPanel chip deferred to Milestone I (no coin use in levels until coin continues). Editor: chip shows 500 after sign-in; cache saved)
- **Files:** new `PlayerWallet.cs`, `CoinChipUI.cs`; coin chip on the MainMenu and the `LevelRulesUI.prefab` PlayPanel. Power-ups still use the local inventory at this point.
- **🔍 Checkpoint:** The chip shows the cloud balance after launch and the last cached value when offline.
- **Depends on:** 22

#### Step 24 — `ConnectivityService` + offline indicator · M · ✅ user confirmed working
- **Implementation status:** ConnectivityService probes Bootstrap on launch/resume/reachability change and retries every 30 seconds while offline; no periodic online heartbeat. OfflineIndicator prefab is wired in MainMenu TopBar. Currently optimistic until the first completed cloud check. Step 26 wires power-up/store restrictions; they are not locked by this step.
- **Verified:** previous Play Mode check showed cached coins=500, simulated failure showed the badge and offline_mode_changed(state=offline, is_online=0); badge screenshot checked. Latest analytics checks: 1299 passed; iOS export succeeded with 0 errors.
- **Remaining verification:** real airplane-mode/reconnect and resume wallet refresh on device; automatic retry was not reliably verified because the previous test was interrupted. Existing AnalyticsSink service-shutdown warning also appears during Edit Mode analytics checks; event payload checks pass, but that warning is not fixed here.
- **Files:** new `ConnectivityService.cs`, `OfflineIndicatorUI.cs`; `LevelAnalytics.cs` (`offline_mode_changed`; the `is_online` common param now comes from `ConnectivityService`).
- **Behavior:** Online = device reachable + signed in + last cloud call succeeded. Re-checked on launch, on resume, when reachability changes and right before store / power-up use; while offline, retries every 30 s. Each successful check on launch / resume refreshes `PlayerWallet` (calls `Bootstrap`). No periodic polling while online.
- **🔍 Checkpoint:** Airplane mode → offline badge appears within a few seconds (or at the next action) and clears after reconnecting; `offline_mode_changed` logged; a Dashboard balance change shows up after backgrounding and resuming the app.
- **Depends on:** 18, 23

---

## Milestone F — Power-ups move to the server + offline lock (switch-over)

#### Step 25 — `UsePowerUp` endpoint · S · 🟡 code verified; deployment pending
- **Files implemented:** CityBlocksCCM/CityBlocks/PowerUpUse.cs, PowerUpModule.cs; CityBlocks.Tests/PowerUpUseTests.cs. Existing RulesTests NUnit 4 assertion fixed.
- **Contract:** module CityBlocks endpoint UsePowerUp(powerUp, useId). powerUp = delete/lookAhead/levelUp/extraTurns; useId = unixMilliseconds:GUID-N, valid for 24 hours (5-minute future tolerance). Client must persist/reuse IDs and activate once, only for status applied. Results: applied/insufficient/pending/invalid/not_initialized, BalanceAfter, Replay.
- **Fail-safe:** Protected welcome_granted marker is upgraded to a JSON-string journal preserving WelcomeGrantedAt; the existing key provides a CAS anchor (avoids racing creation of a lock key). Bootstrap still checks key existence, so no welcome re-grant. All debits use ServiceToken. A pending receipt blocks further uses until verified recovery; never retry a debit whose outcome is uncertain. Completed receipts older than 48 hours are pruned; expired IDs rejected before lookup. 4096 retained receipts is a fail-closed storage guard.
- **Verified locally:** actual dotnet test passed all 16 tests; Linux publish succeeded with no warnings/errors. Tests include replay, concurrent duplicate reservation, insufficient funds, invalid/expired IDs, reservation failure, lost debit response, lost commit response, and bootstrap prerequisite.
- **User checkpoint:** Deploy CityBlocks module to development. Backend adapter behavior still needs deployed verification. Step 26 wires gameplay, offline lock, pending-use UI/recovery, and persistent client operation IDs. No scene or gameplay changes in Step 25.
- **Files:** `PlayerModule.cs` + tests (idempotent by `useId`).
- **🔍 Checkpoint:** Tests pass; deployed.
- **Depends on:** 22

#### Step 25b — Reward authoring · ✅ configuration implemented
- **Decision:** per-level rewards are first-win-only per player. Each LevelDefinition exposes firstWinRewards (coins + four power-up amounts). Daily rewards can contain coins and/or power-ups per streak day. Welcome remains 500 coins only.
- **Files:** RewardAmounts.cs, DailyRewardSchedule.cs, LevelDefinition.cs and its existing custom Inspector, Assets/Gameplay/Rewards/DailyRewardSchedule.asset, RewardConfigurationExport.cs.
- **Authoring:** all level first-win amounts default to zero (no invented reward schedule). Daily schedule seeded from the current service's 7-day power-up and display-coin arrays. Tools > City Blocks > Cloud > Export Reward Configuration writes CityBlocksCCM/CityBlocks/RewardConfiguration.json, refuses invalid/duplicate level entries or invalid daily schedule.
- **Verified:** C# compilation, existing level reward property, 7 valid daily rows, power-up mapping, negative validation, successful export. Gameplay grants remain unchanged in this slice.

#### Step 25c — Server reward catalog and claim endpoints · in progress
- **Slice 1 — Server catalog: ✅ code verified.** RewardCatalog.cs validates and loads embedded RewardConfiguration.json; csproj packages JSON into the assembly for deployment. Rejects missing/duplicate levels, negative rewards, wrong schema, non-first-win policy, invalid daily count/day. Lookups return copies and map amounts to Economy IDs. Read-only GetRewardCatalogStatus endpoint reports schema/first-win policy/level count/daily count. Actual .NET test suite: 24 passed; Linux publish clean. Export and redeploy after reward edits. Gameplay rewards are not wired yet.
- **Slice 2 — First-win claims: ✅ code verified; user confirmed deployed.** LevelRewardsModule.AwardLevelRewards(context, levelNumber) reads the deployed catalog, reserves a level receipt with a Protected Cloud Save write lock, credits the configured Economy currencies using ServiceToken, and records applied. Returns applied/already_claimed/pending/invalid/not_initialized plus newly Granted and affected BalancesAfter. Shared welcome_granted journal now retains LevelClaims; both rewards and power-up debits block on any unresolved operation. First-win history is not pruned; replays grant nothing even after reward edits. An empty bundle still marks a completed claim. Client reports a win; server validates the reward/claim, not board simulation. Actual dotnet tests: 34 passed; Linux publish clean. No gameplay/UI changes yet.
- **Slice 3 — Target reward reset: ✅ user confirmed working.** Progression Options in Player Reset Tool has unchecked Reset Target Level Reward. Uses Services APIs 1.1.1 IAdminClient to resolve development by name and edit only the selected LevelClaims receipt with a write lock, preserving unknown fields/welcome/use history; never changes Economy balances. No player-callable reset endpoint. Reads current signed-in PlayerId or the last wallet cache ID (shown in tool). Key ID/secret entered in memory only; secret cleared after attempt. Cloud failure cancels local level setup; pending operations refused. Existing independent local reset options retain behavior. Six deterministic checks passed; iOS export succeeded with 0 errors. User must create authorized service-account key with Cloud Save player-data read/write and environment-read access; live reset unverified without credentials.
- **Slice 4 — Daily backend: ✅ code verified; user confirmed deployed.** DailyRewardsModule.GetDailyRewardStatus (read-only) and ClaimDailyReward take only the caller context; date, streak and reward amounts come from server UTC and RewardCatalog. One claim per UTC date, resets at 00:00 UTC; consecutive days advance to day 7 and remain at 7 (matches existing capped streak behavior); missing a day resets to 1 and returns previousStreak/daysMissed. Shared Protected journal reserves DailyClaims before credits, commits streak only after successful completion, prunes only old completed daily receipts while retaining last completed day/streak. Pending daily/level/debit operations block new Economy operations, including Editor reward reset. Actual .NET suite 46 passed; Linux publish clean. Editor reset checks 7 passed. Gameplay/UI still uses existing local claim flow until 25d.
- **Next:** client wiring (25d), including migration from local daily state, configured popup displays and server reward claims; then 26 inventory switch/offline lock. Backend live daily behavior still needs deployed verification.
- Package/load the exported catalog in Cloud Code. Expand Step 28 to AwardLevelRewards (coins and/or power-ups, first-clear-once per player/level, not only per attempt). Advance the server portion of Step 32 to mixed ClaimDailyReward using server time. Never accept reward amounts from the client. Include concurrency/interruption protection and tests.
- **Player Reset Tool requirement (confirmed):** add an unchecked-by-default `Reset Target Level Reward` option under Progression Options in `SaveDataManagerWindow`. When setting a level, reset only that selected level's server-side first-win reward eligibility for the current player. Preserve all existing coins/power-ups and every other level's claim history. Do not reset eligibility merely by changing local completedLevels. Implement alongside the server claim ledger, using an authorized development-only reset path (not an unrestricted player-callable production endpoint). Surface reset success/failure in the tool; do not report success when offline or when the backend reset fails. Do not clear unresolved partial/pending grants to enable duplicate payment; refuse until resolved. Verify resetting Level 10 makes only Level 10 claimable and leaves balances unchanged.

#### Step 25d — Wire configured level/daily claims · in progress
- **Editor test reset addition: ✅ user approved working.** Player Reset Tool Full Reset has an opt-in Include Development Cloud checkbox. FullPlayerTestReset uses admin environment/Cloud Save APIs and trusted service-account Economy APIs, resolves development only, reserves a pending reset marker, sets all returned currencies to 0, removes all returned inventory including NO_ADS, deletes default/public/protected player data (reward history last), then clears known local save files and PlayerPrefs while preserving current project's development auth session/player/name keys. Does not delete Authentication account/provider links or Apple purchase records. Requires stopped Play Mode/all test clients, explicit confirmation and service account permissions for Economy player writes/deletes as well as Cloud Save/environment. No player-callable reset endpoint. Remote reset is not a transaction: failures can be partial; local clearing waits for cloud success, retry sets-to-zero safely; prior pending reward/use operations refused. 100-resource guard refuses oversized accounts before mutation. Six non-destructive safety checks passed; iOS export succeeded with zero errors. Local-only full reset keeps existing behavior when the checkbox is off.
- **Slice 1 — Level win claims: ✅ code verified; live gameplay check pending.** LevelSession.Complete queues the level number after local progression saves. Persistent LevelWinRewardQueue uses cityblocks_level_reward_queue, deduplicates per player/level, binds offline wins to signed-in/last-wallet player, and retries only pending work after connectivity/resume (30-second backoff). Anonymous first-install offline wins bind to the first account. Server determines first-win eligibility/amounts. Applied claims log coins_earned and powerup_granted(source=level_win) and refresh wallet; already_claimed never logs another grant. No local power-up copies are granted; cloud power-up consumption is still Step 26. Five queue persistence checks passed with original prefs restored; iOS export succeeded with 0 errors.
- **Slice 2 — Daily popup/server claims: ✅ code verified; user confirmed deployed/completed.** DailyLoginStreakUI uses CloudDailyRewards.CheckAndClaimAsync; no local Claim call remains in popup path. Status/migration/claims return exact deployed Schedule; rewardSchedule asset is wired as offline/editor-preview fallback. Confirmed claims update wallet and daily_reward_claimed/coins_earned/powerup_granted/daily_streak_broken analytics; no local inventory copies granted. Offline or pending display Connect to claim / Reward processing and Retry; close never fabricates a grant. DebugForceOpen is visual-only and emits no reward analytics. MigrateDailyRewardState imports local streak once, capped to seven, ignores invalid/future dates, never grants retroactively or overwrites existing server history. Local legacy import owner is installation-bound to avoid moving one account's streak into another. Backend suite 51 passed; seven client DTO/cache/preview checks passed; Linux publish and iOS export succeeded with no errors. New migration endpoint and full Schedule response require module redeployment.
- **Remaining verification:** deployed daily claim/replay/offline/reconnect and preserved legacy streak; live first-win/replay/offline queue behavior before declaring 25d complete. Daily claims use UTC midnight; local streak debug changes do not alter cloud eligibility after migration.
- Advance the relevant Step 29/32 client integrations before Step 26 so the inventory switch does not strand local grants. Display the same daily schedule asset, surface pending claims, and retain local progress while offline. Deploy after catalog changes.

#### Step 26 — Switch power-ups to the cloud wallet + offline lock · M · 🟡 code verified; device checks pending
- **Implemented:** PowerUpStore reads cloud wallet counts; PlayerWallet Bootstrap imports original local counts once (server cap 20/type) with installation-owner/per-player migration markers. Local grants/debits disabled; consumable purchase fulfillment leaves orders pending until Step 37 server redemption. UsePowerUp request has persisted owner/type/context/useId, server-derived timestamp; approved balance applies immediately and stale wallet snapshots are rejected. GameController waits for approval before effects, prevents duplicate taps/board input/pause during requests, and refuses effects after attempt changes. Pending/rejected uses are retained rather than recharged; paid uses cannot be blindly replayed into a different attempt.
- **Offline UI:** power-up buttons/store entry/purchase actions locked offline; LevelRulesUI has an in-level offline/pending notice above the button bar. booster_blocked_offline(booster_id, level_number, is_endless_level) + common params on blocked direct attempts. No new backend deployment required; client build required.
- **Verified:** five non-destructive boundary tests, analytics 1332 checks, latest iOS export succeeded with zero errors. Pending-use recovery, cloud debit/effect interaction, double-tap and hardware offline behavior remain for live testing; no real inventory was consumed by automated checks.
- **Files:** `PowerUpStore.cs` (façade over `PlayerWallet`; the local bundle-grant path is disabled — safe because every `StoreOffers/*.asset` still has an empty `productId`), `GameController.cs` (`TryBeginPowerUp`, `ActivateLookAhead`, `Apply*PowerUp` wait for server confirmation), `LevelRulesUI.cs` (lock badge + toast), power-up button scripts, `LevelAnalytics.cs` (`booster_blocked_offline`).
- **🔍 Checkpoint:** Using a booster lowers the cloud balance; offline → power-up buttons and the store are locked, toast shown, `booster_blocked_offline` logged; levels stay playable; a rapid double-tap uses only one; `booster_used.balance_after` matches the server value.
- **Testing tool addition:** Give 10 shortcut and Power-Up Manager's main +10 button use PowerUpTestGrantAdmin to add ten of each power-up both locally and to development Economy. Requires stopped Play Mode/other clients and in-memory service-account credentials. Pending target balances/local totals persisted before admin writes; retry sets those same targets and does not blindly add another ten. Shared Protected journal reserves/completes the test operation and refuses other pending grants/debits. Confirmed cloud counts update an existing matching wallet cache. Local test copies are excluded from legacy migration to avoid double granting. Other per-row/+1/+5/+50/reset controls remain explicitly local-only. Six non-destructive safety checks passed; iOS export succeeded with zero errors; actual admin grant still needs user testing.
- **Depends on:** 9, 24, 25, 25b, 25c, 25d

---

## Milestone G — Progress in the cloud (Cloud Save)

#### Step 27 — `CloudProgressService` (Cloud Save upload/download) · M
- **Files:** new `CloudProgressService.cs`; `LevelProgressStore.cs` / `DataPersistenceController.cs` (mark dirty on change); new `ProgressMergeTests.cs`.
- **Behavior:** Progress (`LevelProgressData`: levels, stars/scores, Endless record, tutorial flags) is saved to Cloud Save key `progress` when it changes (debounced) and when the app backgrounds; loaded on launch. Offline changes stay local and upload when back online. Merge = never go backwards (max per level / record).
- **🔍 Checkpoint:** Win a level → the Dashboard player view shows the updated `progress` key; offline wins upload after reconnecting; tests for the merge rules pass.
- **Depends on:** 24

#### Step 28 — `AwardLevelCoins` endpoint · S
- **Files:** `PlayerModule.cs` + tests (idempotent by `attemptId`; coins only for first clears / rules from the coin table).
- **🔍 Checkpoint:** Tests pass; deployed.
- **Depends on:** 22

#### Step 29 — Level wins pay coins through the cloud · M
- **Files:** `LevelSession.cs` (calls `AwardLevelCoins` on Complete using the `attemptId` from Step 7; queued locally and retried when back online), `LevelAnalytics.cs` (`coins_earned(source=level_win)` from the server response).
- **🔍 Checkpoint:** Winning a new level grants coins once; replaying doesn't; an offline win pays after reconnecting.
- **Depends on:** 7, 24, 27, 28

#### Step 30 — ~~Endless results to the cloud~~ · merged into Step 27
- The Endless record is part of the Cloud Save `progress` data (the `endless_new_record` event already exists from Step 8).

#### Step 31 — Merge on sign-in / account switch + legacy migration · M · 🟡 code verified; device checks pending
- **Implemented:** AccountService observes Authentication SignedIn/SignedOut separately from KindChanged and publishes a monotonic SessionRevision. Both Settings SwitchAsync (Apple/Game Center) and first-run Apple AccountAlreadyLinked sign-out/sign-in are observed; unchanged-PlayerId links do not change session identity. CloudProgressSync binds successful identities, schedules target read/max-union synchronization, and preserves permanent device progress. No target is bound merely by a failed/cancelled sign-in; a successful fallback sign-in is handled as its own identity.
- **Persistence:** new ProgressOwnerJournal in `cityblocks_progress_journal_<environment>` imports Step 27's `cityblocks_progress_owner_<environment>` and retains separate per-PlayerId progress-only snapshots/pending flags. Old-owner uncertain work is retained, never relabeled or uploaded under another owner's ID; target synchronization uses a fresh permanent-device-progress merge by policy. Local level/record files remain durable offline progress. Unknown/corrupt journal versions fail closed without overwriting checkpoints.
- **Stale responses:** transport checks SessionRevision before/after reads, writes and serialized-gate waits. Lifecycle checks request owner + generation + revision before applying/acknowledging a response; A → B → A cannot revive the first A request. Stale completion cannot impose old-account backoff on the new session. Active campaign/Endless boards, wallet/migration data, entitlements, purchase IDs and reward queues are not synchronized or reset.
- **Files:** AccountService.cs, CloudProgressService.cs, CloudProgressSync.cs; new ProgressOwnerJournal.cs and Editor/Tests/ProgressAccountTests.cs. No scenes, settings, backend resources or package changes.
- **Verified this step:** C# compilation with no errors; ProgressAccountTests 26, ProgressMergeTests 21, ProgressSyncTests 14 and ProgressLifecycleTests 14 checks passed (75 total). Fake auth events/deferred transport, owner JSON relaunch, legacy local level 20, old-owner pending retention, target max/union merge, same-kind-independent events, sign-out/no-target-on-failure boundary and stale A → B → A rejection checked. Original progress prefs restored; temporary record files only; no real cloud/account/reward mutations. Live bundle ID unchanged; Editor stopped. Existing unused `SaveDataManagerWindow.claimableDay` warning remains outside scope.
- **Not verified:** actual native Apple/Game Center link/switch/cancel/failure flows (including first-run conflict path), offline/reconnect/background termination on device, second-device/reinstall restoration, and an iOS build containing Step 31. Deterministic event-boundary tests are not device/provider tests. Known Step 27 limitation remains: concurrent first-ever progress-key creation lacks client CAS protection.
- **🔍 Checkpoint (device):** Existing local level 20 survives first sign-in and appears in Cloud Save; switch accounts with offline progress and back, restart mid-sync, verify no progress downgrade and no wallet/reward transfer; second device/reinstall restores it.
- **Next remaining plan task:** Step 32 close-out: inspect the already-implemented 25c/25d server-UTC daily claims/migration and client wiring, finish only remaining integration/verification gaps (do not rebuild rewards). Steps 25d/26/27/31 still have live/device gates. Step 33 is the subsequent manual IAP setup. Step 45 account deletion remains mandatory before App Store submission of account features.
- **Depends on:** 17, 27

#### Step 32 — Server-side daily reward (server clock) · M · 🟡 client close-out implemented; live/device verification pending
- **Existing implementation retained:** 25c/25d DailyRewardsModule, server-UTC daily journal/CAS grants, authored deployed schedule and one-time legacy migration are already present. No backend, reward catalog, wallet authority, reward queue, or notification scheduling rebuild was needed.
- **Close-out:** CloudDailyRewards and daily CloudFunctions transport now reject session changes across authentication/status/bootstrap/migration/claim awaits, including A → B → A. The popup clears prior-owner confirmation/schedule on SessionChanged, ignores stale/disabled/dismissed requests, uses the cached deployed schedule offline, and opens a retry state when the initial request throws. Confirmed UI copy states the 00:00 UTC reset. The obsolete local-clock Claim entry point now returns false without changing legacy data, inventory or analytics; legacy import/debug-preview utilities remain.
- **Notifications inspected:** existing opt-in local 10:00 calendar reminder and notification-open analytics remain unchanged. A reminder is a re-engagement hint, not server eligibility or a grant; notification timing/device clock cannot authorize ClaimDailyReward.
- **Files changed:** Assets/Scripts/Services/CloudDailyRewards.cs, CloudFunctions.cs; Assets/Scripts/UI/DailyLoginStreakUI.cs; Assets/Scripts/Gameplay/DailyLoginStreakService.cs; Assets/Editor/Tests/CloudDailyRewardTests.cs. No scene/prefab/package/settings or backend source changes. This client update needs an iOS build; no new module deployment required if the 25d migration/Schedule module is already deployed.
- **Verified:** C# edits compiled without errors. Daily display/reference/UTC/session-reset checks 11 and deferred daily workflow boundary checks 11 passed (22 total). Covered stale status/migration/claim, A → B → A, applied versus replay/pending/offline, old-owner legacy isolation, local Claim refusal, preview analytics and existing scene wiring. Original preferences/cache and buffered analytics restored; fake transports only, no real account/reward mutation. Editor stopped; live bundle ID unchanged.
- **Not verified:** no Play Mode/native notification or visual screenshot test, deployed daily claim/replay/clock manipulation, offline/reconnect, second device, uncertain-grant recovery, or iOS build this step. Existing backend tests were read, but attempts to rerun dotnet through RunCommand were blocked by execution-environment process/reference restrictions; no new backend test pass is claimed. User can run `dotnet test CityBlocksCCM/CityBlocks.Tests/CityBlocks.Tests.csproj` locally. Unresolved server pending operations remain fail-closed and require inspection/recovery, not blind retry.
- **🔍 Checkpoint (device):** Claim credits the configured Economy currencies once per UTC date; moving the device clock does not enable another claim; offline shows Connect to claim with Retry; reconnect/account switch cannot present a stale account's reward; reminder tap only launches the app.
- **Next:** stop for review; Step 33 manual IAP/Apple setup follows. 25d/26/27/31/32 live/device gates remain open; Step 45 account deletion is required before App Store submission of account features.
- **Depends on:** 10, 24

---

## Milestone H — Purchases through the cloud (validated grants)
> Purchased coins / power-ups / no-ads land in Economy like everything else. Interrupted purchases are finished by Unity IAP itself (it redelivers unfinished transactions on launch / resume); `ConnectivityService` also asks for them when coming back online. No heartbeat needed. This is the end of the **player tracking** scope.

#### Step 33 — IAP drafts & Sandbox setup · 🧑 You · S · 🟡 manual setup confirmed; native validation deferred
- **Done by user confirmation:** Six product drafts (No Ads and Starter–Mega), saved US prices/English localization, active agreements/banking/tax, Sandbox tester ready. No Rescue product required; legacy packs unchanged/deferred. Review screenshots/submission remain pending, not Ready to Submit or native-tested.
- **Correction:** General Integrations are notifications, not verified Apple receipt settings. No API-key/shared-secret setup is required without evidence; actual compatibility is Step 35.
- **Depends on:** 12

#### Step 34 — Economy Real-Money Purchases · S · ✅ authored, development deployed/published and remotely read back
- **Files:** Assets/CloudServices/Economy/{RMP_NOADS,RMP_STARTER,RMP_SMALL,RMP_MEDIUM,RMP_LARGE,RMP_MEGA}.ecr. Map exact Apple IDs and catalog rewards: NO_ADS inventory x1; bundles grant COINS and all four PU_* currencies.
- **Scope:** Development only. No RMP_RESCUE, deferred legacy mappings, backend/client implementation, purchase enabling or package/settings changes. Starter once-per-account eligibility is not enforced by an RMP definition; later server enforcement is mandatory before enabling it.
- **Verified:** 78 deterministic JSON/mapping/reward/dependency/import/plan-integrity checks passed. Deployment API selected exactly six .ecr files under CityBlocks project 59df1639-a463-491f-8463-f5c8050ff1a0, development d2bd855b-8d2a-415c-85cc-ce00b5220dd9; all six returned Deployed/Created remotely. Installed Economy deployment handler publishes after resource writes; publish completed successfully. Subsequent read-only admin resource read-back returned 12 resources: all six existing currencies/inventory retained and the six RMP Apple IDs/rewards exactly match the catalog. No Rescue/legacy RMPs present. Production untouched.
- **Limits:** No native/Sandbox receipt, purchase, restore, once-per-account, Play Mode, visual or iOS-build verification this step. Read-back is admin configuration plus successful publish, not a runtime client config/purchase test. No backend tests rerun. No runtime source, scene, wallet, access-policy or product-ID changes.
- **🔍 Checkpoint:** Stop for review. Step 35 device receipt spike needs separate approval; Steps 36–37 are not implemented.
- **Depends on:** 19, 33 manual setup

#### Step 35 — Receipt-redemption spike · S · 🟡 probe prepared; native checks deferred by user
- **Files:** temporary `Assets/Scripts/Debug/StarterReceiptSpike.cs` (remove after native test/pending-order cleanup).
- **Prepared:** Isolated diagnostic overlay; runtime purchase provider/PowerUpStore/wallet/policy/offer assets unchanged.Native iPhone Development Build only; checks project/bundle, auth profile and actual development environment ID from the SDK token audience, online/auth-session state, published Starter mapping/rewards and US $4.99 metadata before purchase. Exactly one probe purchase; durable owner/account-token/transaction/balance journal, no automatic redemption/confirmation or local grants. Explicit app-receipt refresh uses the retained IAP 5.4.3 API; never passes Unity JSON/JWS to Economy. Measures direct Economy balance deltas and server reward response; duplicate check leaves uncertain outcomes pending. Confirmation requires exact grants, unambiguous service-returned parsed receipt identity and unchanged balances/duplicate proof; an absent/unparsed service identity is unverified, not proof of incompatibility.
- **Verified:** Editor compilation succeeded. Final Play Mode probe test passed 24 checks (Editor native actions blocked even with Sandbox acknowledgement; no automatic store/journal; grant-delta/identity rejection cases; owner journal serialization; opaque overlay sizing and actual raycast interception). Portrait Game View screenshot visually checked; contrast/input shielding fixed and reverified. Verification runner/screenshot removed; Editor exited Play Mode. Plan files checked nonempty/no null bytes. No deployment rerun, production change, settings/package change or iOS build.
- **Deferred by user:** Native/Sandbox checks will be run later in an installed app build, preferably through the integrated server-validated store flow. No native product fetch, receipt availability/refresh/redemption, grants, duplicate/redelivery or confirmation is verified. The temporary probe's automatic startup is disabled (code and any journal retained); do not clear receipts/journals to bypass a blocker. Step 36 data/presentation is separately approved with checkout kept hard-disabled. Step 37 remains unapproved; receipt compatibility is still an open dependency/release gate.
- **Do:** With separate approval, buy Starter in Sandbox and redeem raw base64 Apple.AppReceipt (or Unity receipt Payload). Info.Receipt JSON and Apple.jwsRepresentation are not base64 app receipts. Observe identity, actual grants and redelivery without enabling unsafe local fulfillment.
- **🔍 Checkpoint:** Native checks deferred; user allowed Step 36 data/presentation independently while checkout stays closed. Later Sandbox test success clears the receipt-compatibility gate, not production release by itself. On failure first inspect missing/stale receipt, mappings, environment/publish and access-policy errors. Only established format/service incompatibility warrants separately agreed Step 35b JWS verification/redemption with identity/replay/grant protection. No compatibility-guard bypass or forced legacy StoreKit workaround.
- **Depends on:** 34 published development config verified

#### Step 36 — Store offer data · S · ✅ implemented; checkout remains disabled
- **Files:** `StoreOfferDefinition.cs` (Economy ID, coin reward, Starter eligibility metadata and hard-closed `CheckoutEnabled`), six `Assets/Resources/StoreOffers/{NoAds,Starter,Small,Medium,Large,Mega}Offer.asset` assets, `StoreOfferWindow.cs`, `StoreOffersWindow.prefab`, minimal `UnityIapProvider.LoadCatalog` guard. Existing NoAds asset/GUID reused; all six Apple/Economy IDs, rewards, types and user-confirmed US reference prices match Step 34. No Rescue or deferred legacy offers.
- **Integration:** Existing store panel/menu method names and close animation retained; six bound rows in a vertical masked scroll view. Prices clearly marked US reference/checkout unavailable, not native-fetched prices. Old DailySpecial/ExtraMoves assets archived with GUIDs preserved under `Assets/StoreOffers/Retired`, outside Resources; obsolete extraMovesOffer references cleared from LevelRulesUI prefab and EndlessMode scene, archived move grant zeroed. MainMenu/Endless scene changes saved. No coin-continue implementation or price changes.
- **Safety:** Authored product IDs do not connect the old local fulfillment path: provider skips offers while CheckoutEnabled is false; all six UI callbacks also fail closed. Step 35 probe auto-start disabled for the approved deferral; code/any journals retained. No native purchase/redemption/restore, Step 37 fulfillment/recovery, Starter server eligibility, cloud No Ads entitlement switch, deployment or production changes. No package/settings/bundle-ID changes.
- **Verified:** Editor compilation succeeded. 121 deterministic catalog/mapping/reward/type/price/ref/gate assertions accounted for (120 initially passed; No Ads test-only assertion corrected for its legal defaultInstanceData:null field and passed). 34 Play Mode checks passed: MainMenu inherits six bindings, closed buttons/programmatic clicks dispatch zero purchases, provider remains unconnected, deferred probe absent, scroll reaches Mega, close/reopen works without duplicate rows. Top/bottom portrait Game View screenshots visually checked. Temporary verification runner/screenshots removed; Editor exited Play Mode. No iOS build/native/Sandbox verification claimed; Step 35 device checks remain deferred and compatibility/grant/replay/restore remain open release gates.
- **🔍 Checkpoint:** Stop for review. Step 37 needs separate approval; server validation must be implemented before checkout is enabled. Deferred Step 35 checks must be completed later in the app, not marked passed by this data-only step.
- **Depends on:** 34

#### Step 37 — IAP switch-over to server-validated grants (+ interrupted purchases) · M · 🟡 guarded client preparation implemented; checkout CLOSED
- **Approval:** User separately approved the scoped preparation with checkout remaining disabled. Execute only this step, then stop for review. Native Step 35 evidence remains deferred; this is NOT purchase enablement or a completed Sandbox checkpoint.
- **Files:** `Assets/Scripts/Services/ApplePurchaseRecovery.cs` (new), `UnityIapProvider.cs`, `ConnectivityService.cs`, `PowerUpStore.cs`, `PlayerWallet.cs`, `LevelAnalytics.cs`, `Assets/Editor/Tests/ApplePurchaseRecoveryTests.cs` (new repeatable checks).
- **Implemented:** Apple Economy redemption before native confirmation; exact owner/session/store-revision guards; SDK token development-routing checks; published mapping/rewards checked before redemption; native price/currency conversion with no authored-price fallback; durable account-token/transaction journal; explicit native RestorePurchases and app-receipt refresh; resume/back-online purchase fetch; fresh post-purchase Bootstrap wallet before confirmation. Local purchase/No Ads restoration/direct-extra-move paths now fail closed; existing cached No Ads/progress/migration/processed IDs preserved. `AdsRemoved` cloud switch-over remains Step 39.
- **Recovery limits:** Unattempted owned transactions can redeem; durably validated transactions can refresh/confirm without re-redemption. A server call with an uncertain/lost response, INVALIDALREADYREDEEMED without prior proof, missing/unowned token, or ambiguous/missing service receipt identity remains pending for reconciliation. No blind server retries or clearing journals. Same-product multi-transaction app-receipt history fails closed until native evidence establishes a transaction-specific redemption identity; receipt inclusion is not sufficient proof of which transaction was granted. Reinstall/second-device owner binding and uncertain-outcome server reconciliation are NOT solved by this local journal and remain enablement gates.
- **Catalog safety:** All TEN display assets and checkout gates unchanged. Starter independently excluded until server-enforced once-per-account eligibility exists; four live legacy coin products excluded from redemption scope. Native redemption guard is DEVELOPMENT-ONLY. No production deployment, Apple edits, package/settings/guard/bundle-ID changes, backend rework, coin continues or Step 39 switch-over.
- **Analytics:** Server-returned currency rewards drive source=purchase events only after wallet refresh, once per durable entry. Validated recovery emits purchase_restored with resume/back_online/restore_button, once per entry. Compiled Unity IAP CoreAnalyticsAdapter owns the built-in transaction on native confirmation; provider does not send the historical custom purchase or a duplicate manual transaction. Native delivery/revenue counts remain unverified; at-most-once local analytics flags are not server grant authority or guaranteed telemetry delivery.
- **Verified:** Editor compilation succeeded; final 81 deterministic receipt-format/envelope, unambiguous identity, reward-proof, catalog-gate/no-legacy/no-moves/no-local-grant, serialization and journal/plan-preservation checks passed. Repeat via Tools > City Blocks > Tests > Apple Purchase Recovery Checks. Console errors absent at close-out. User-requested rerun also passed all 81; no runtime gameplay source changed during rerun.
- **Failed to run:** Original one-shot Play Mode bootstrap stayed WaitingForCompile with imported/compiled runner and no compiler errors, including one forced import/reload retry. User-requested rerun with a new compiled bootstrap and explicit entry scheduling/reload again stayed WaitingForCompile / NOT_READY (compiling=false, playing=false). No runtime assertions or screenshots claimed; runner/state cleaned up; Editor out of Play Mode. Stop unchanged repeat attempts until Editor/test-environment cause is addressed. Compact continuation: `Assets/Plans/cityblocks-step39-next-prompt.md`; Step 39 candidate still requires separate approval.
- **Unverified/deferred:** iOS build, native products/localized metadata, fresh app receipt, actual Economy redemption/identity/ownership/grants, duplicate/redelivery, relaunch/offline/reconnect/restore and analytics delivery. No backend tests or deployments run. Restore/receipt methods are not newly wired to UI in this preparation.
- **🔍 Checkpoint:** STOP for review. Do not enable checkout or treat Step 37 Sandbox exactly-once/recovery checkpoint as passed. Next work needs separate scoped approval addressing receipt identity/reconciliation and Starter eligibility, or the user-selected next isolated step. Step 39 is not automatically approved.
- **Depends on:** 26, 35 (native evidence OPEN), 36

#### Step 38 — ~~Heartbeat purchase refresh~~ · merged into Step 37
- Interrupted purchases are handled by Unity IAP redelivery + the resume / back-online check in Step 37.

#### Step 39 — No-ads from the cloud entitlement · S
- **Files:** `PowerUpStore.cs` / `PlayerWallet.cs` (`AdsRemoved`), `UnityAdsProvider.cs`, NO ADS menu button.
- **🔍 Checkpoint:** Buying no-ads stops interstitials; after reinstall + Restore ads stay off; ads stay off offline (cached).
- **Depends on:** 37

---

## Milestone I — Monetization UI (after tracking is complete)

#### Step 40 — Store screen UI · M
- **Files:** new `StoreScreen.cs`, `StoreOfferCard.cs`; rework of `StoreOffersWindow.prefab`; `StoreMenuButton.cs`; replaces `StoreOfferWindow.cs`.
- **🔍 Checkpoint:** You review a screenshot; all 6 store items can be bought in Sandbox; localized prices shown; Restore works; store events logged.
- **Depends on:** 37

#### Step 41 — Purchase result modals + reward reveal · S
- **Files:** new `PurchaseResultModal.cs` + prefab.
- **🔍 Checkpoint:** Success shows the rewards flying to the coin chip; failure and pending show clear messages.
- **Depends on:** 40

#### Step 42 — `BuyContinue` endpoint · S · implemented; development live checkpoint passed
- **Current files:** `PlayerModule.cs`, `CoinContinue.cs`, `CoinContinueTests.cs`. Approved fixed costs **500 / 1000 / 1500 coins (third onward)**, **+5 moves**. No new Remote Config/backend infrastructure needed. BuyContinue/GetContinueStatus use authenticated player-scoped stores; status uses readOnly:true. Durable CAS reservation precedes one debit; same attemptId/index replay returns the receipt without another debit. Uncertain debit/commit remains pending, never blindly retried.
- **Existing evidence:** user manually ran the approved development live fixture: 1110 → 610, one 500 debit and +5 fixture moves; replay/lost-return status and insufficient 1000 case passed. Existing backend fixtures cover sequential costs, concurrency, lost responses, insufficient funds and read-only status. Completed tests were not rerun in the current closure review. Source/static review is not new deployment/runtime evidence.
- **Current review:** server/client costs agree; no new defect found or code/deployment change needed. Production module endpoint/deployment verification was NOT performed here; do not silently treat development success as production verification or redeploy gameplay/purchase module.
- **Depends on:** 22

#### Step 43 — Coin continue on the fail screen · M · implemented/local review complete; actual fail-screen device checkpoint pending
- **Current files:** `LevelSession.CoinContinue.cs`, `LevelSession.cs`, `LevelRulesUI.cs`, `LevelRulesUI.prefab`, `CloudFunctions.cs`, existing `CoinContinueClientTests.cs`. Existing source implements +5 server-confirmed moves on the same board, pending owner/environment intent persisted before network, status-only recovery, wallet refresh and moves/count/intent persisted before resuming. Offline gates spending; insufficient funds explicitly opens the existing Store; wallet-only IAP does not automatically continue.
- **One static closure review:** confirmed cost schedule, +5 application, owner-bound durable intent, status-only routing; prefab continue/status/Store/retry/menu/loss references present, missing scripts=0, existing continue button remains 280×36. Existing local fixtures cover proof/replay/serialization/board/queue preservation, guarded navigation and label fit. No new defect found; no runtime code or prefab/style change. Completed fixture/live tests NOT rerun, MainMenu remains clean/outside Play Mode.
- **Remaining unverified:** actual iPhone move-limit fail screen → continued same board/HUD/+5 moves; offline UI gate, insufficient-funds → Store UI behavior, and interrupted/relaunch recovery. These are not proven by the earlier +5 fixture or current static review. No new spending, forced shortfall, reset, account switch/reinstall or Play Mode retry is authorized by this status.
- **Proposed next device checkpoint (fresh approval):** on the user's existing DEVELOPMENT account/install, fail a normal move-limited level; while on the fail screen toggle offline and confirm Continue is disabled/no spend; reconnect and choose ONE first Continue costing 500 coins; verify exact one 500 decrease and +5 same-board moves. If the level naturally fails again, observe the next 1000 label without purchasing. This is a real fail-screen UI check, not repetition of the completed API fixture. Do not force insufficient balance or interrupt/relaunch while a transaction is pending. Other cases stay explicitly pending until approved or deferred.
- **Depends on:** 26, 42. No Rescue CTA; deferred legacy coin-pack rework is not included.

#### Step 44 — ~~Rescue Bundle on the fail screen~~ · cancelled by user; retain numbering
- No Rescue IAP or direct paid extra-move grant. Step 43 handles explicit server-confirmed coin continues and insufficient-funds → Store. Buying an IAP never automatically spends coins or resumes the level.
- **Deferred future work (separate approval):** inspect live prices/quantities/old-client behavior before reworking CityBlocks400Gems, CityBlocks1000Gems, CityBlocks3000Gems and CityBlocks10000Gems into coin-only packs. Preserve live IDs and purchase records. Decide coin amounts/prices, mappings, rollout metadata and tests later; no automatic entitlement or balance migration is authorized.
- **Checkpoint:** No Rescue CTA/catalog/grant implementation; existing drafts remain unsubmitted. Deferred legacy work is not a prerequisite silently included in Step 34.

*(The old "Remaining retention events" step was removed in rev. 2 — its events now ship in Milestone B and in the steps that create them.)*

---

## Milestone J — Compliance

#### Step 45 — Delete Account · M · minimum manual flow ACTIVATED / release export completed
- **Current approach:** Settings submits an in-app request to production `CityBlocksAccounts`. Only after server receipt, clear the requesting owner's local progress and sign out. UI says **Deletion requested**, not Account deleted. Developer manually removes the backend account AND associated game data within 3 days; follow `CityBlocksCCM/ManualAccountDeletionOperations.md`. Fresh guest creation requires explicit Start fresh.
- **Current implementation:** production/release client enabled; Editor/development disabled. `Assets/CloudCode/CityBlocksAccounts.ccmr` references `CityBlocksAccountsCCM/CityBlocksAccounts.sln`, linking `CityBlocksCCM/CityBlocks/ManualDeletionRequests.cs`. Gameplay/purchase `CityBlocks` was NOT redeployed. Preserve request references, purchase/recovery evidence, consent preferences, and other owners/environments.
- **Completed release output:** ordinary iOS release Xcode export succeeded, 0 errors / 21 existing warnings: `Builds/CityBlocks-Minimal-Account-Deletion-20261207-012356`. NOT signed, archived or submitted. Build/activation approval is consumed, not standing permission for more builds/deployments or destructive operations.
- **Open limitations:** actual SDK local sign-out/fresh-start remains unverified; additional deletion test setup was declined. Operator monitoring/fulfilment is necessary; Apple acceptance is not guaranteed. No automatic erasure/revocation job or additional deletion infrastructure is in scope.
- **Next:** approved local deletion-only cleanup described in the continuation order above, followed by one local verification and review stop. Do not repeat completed cloud/device tests or unchanged stalled Play Mode retries.
- **Local cleanup implementation:** removed unused client automated proof/transport/coordinator, `AccountDeletionCleanup.cs` and old preparation tests; removed one-off deletion-development/production-activation Editor tooling and its asmdef, development `.ccmr`, solution/project/source/publish-profile files. Retained the historical development deployment report and generated artifacts; deployed development module/accounts/queue are unchanged. Manual request/closure/UI tests and production account module/source are retained. Legacy checkpoint enum numbers are explicitly frozen at 0–14.
- **Backend dependency exception:** `CityBlocksCCM/CityBlocks/AccountDeletion.cs` is referenced by retained account lifecycle/purchase prototypes and their tests. It and the connected backend tests were NOT removed; removing that dependency cluster belongs to separately reviewed Step 52, not this focused client/tooling cleanup. No backend source, gameplay/purchase deployment or provider state changed.
- **Cleanup verification:** completed one local post-cleanup pass: Unity compilation successful; no remaining Assets source references to removed automated types/tooling; all 15 checkpoint enum values unchanged; retained production/manual source and operator evidence present; removed files absent; MainMenu/Settings missing scripts = 0. Existing affected fixtures passed: 39 manual request/client/UI + 77 local-closure/client/UI + 14 deletion UI = **130 checks**. Temporary files/fixture scenes only; MainMenu clean, outside Play Mode, console errors = 0. No live SDK/device deletion, cloud calls, account changes, purchases/spends, deployments or builds. Review stop; restoration/recovery gap review is the next batch.

##### Historical Step-45 preparation — superseded, not current requirements
The following preparation record is historical only. Its closed-live status, automated finalization/capability gates, test-platform work and continuation prompts are superseded by the current manual policy and compact handoff. Do not execute them as outstanding work.
- **Historical approach:** In-app staged deletion with explicit confirmation, owner/session/environment-bound checkpoints, verified server cleanup, Authentication deletion, then owner-scoped local reset. No new background-job platform, service-account credentials in the client, or unrelated backend expansion.
- **First reviewable batch:** Complete guarded client preparation: Settings entry and confirmation, deletion coordinator and dependency interfaces, persistence/restart handling, mutation-blocking integration, owner-scoped reset design and fixture tests, and installed-API capability audit. Live deletion remains CLOSED during this batch. No deployment, player deletion, balance reset, provider unlink/revocation, account switching, reinstall, or iOS build is approved by this plan review.
- **Release checkpoint:** Successful end-to-end deletion must remove the account and applicable associated data; a subsequent explicit start must not re-upload deleted saves. Guarded preparation alone does not satisfy App Review.
- **⚠ Must ship before** App Store submission including account features. Final service cleanup and Apple-provider obligations remain release gates, not optional work.
- **Depends on:** 17, 31; existing session guards, owner journals, purchase recovery, and mutation routes.
- **Current implementation checkpoint:** The first guarded client batch is implemented. New `AccountDeletionService.cs` supplies the closed live facade, serializable checkpoint/proof types, injected storage/transport boundaries and staged coordinator with pending-before-mutation saves and explicit status recovery. New `AccountDeletionCleanup.cs` builds an owner-scoped cleanup specification without touching real files/preferences. No live transport or real cleanup writer is provided. Settings has a separate Delete Account row/dialog and truthful unavailable feedback; existing switch/Restore/consent bindings and shapes retained. Narrow guards added to AccountService, CloudBootstrap, progress sync/transport, daily boundary, reward queue, wallet application, power-up spend and purchase/continue session checks. No current player data, credentials, purchases, grants or balances changed.
- **Verified in this batch:** Incremental compilation; 39 deletion fixture checks; 14 deletion UI checks; 45 existing Settings UI checks; 121 identity checks; 14 progress-sync checks; 11 daily display + 11 daily boundary checks; 81 purchase-recovery checks; 36 coin-continue checks; 1,438 analytics checks. Total **1,810 deterministic checks passed**. MainMenu inherits all five new deletion bindings; prefab/scene saved. No live deletion, deployment, build, package/settings or Apple-record changes.
- **Visual/runtime limitation:** No new Play Mode attempt was made after the prior repeated entry failures. Two isolated Edit Mode render attempts did not produce a usable UI image; the first included a preview-only RenderTexture cleanup error, which was corrected on the second attempt. No screenshot or runtime visual result is claimed; temporary preview removed. Manual Play Mode Settings → Delete Account review remains open. The visible action is still preparation, not App Review-ready account deletion.
- **Capability audit / next blockers:** Installed Authentication exposes DeleteAccountAsync, which is not cross-service erasure. Cloud Save admin APIs expose Default/Public/Protected deletion; their use via the current Cloud Code service token/0.0.21 backend package is not proven. Economy's inspected game API deletes individual inventory items; full currency/player erasure and purchase-record retention/finalization are not established. Analytics exposes asynchronous RequestDataDeletion (request acceptance is not proof of completed erasure). Apple plugin exposes AuthorizationCode, but verified token exchange/revocation is not implemented. Cross-device write protection/finalization must be resolved before enabling deletion. Retained purchase journals and unattributed legacy purchase data are not swept by the cleanup specification.
- **Review stop:** No subsequent server implementation/deployment, live enablement, disposable-account deletion, provider revocation or destructive testing is automatically approved. Preserve owner-bound pending work and do not present this checkpoint as complete account deletion.

##### Project Overview / unchanged project constraints
- Game Title: CityBlocks.
- High-Level Concept: Single-player merge-and-stack city puzzle with campaign levels and Endless play, cloud progress and a server-authoritative wallet.
- Players: Single player, with account recovery across devices.
- Inspiration / Reference Games: 2048 / merge towers; existing puzzle/booster conventions remain unchanged.
- Tone / Art Direction: Existing stylized city and slate/gold uGUI theme. No store geometry or styling redesign.
- Target Platform: iOS; live bundle ID remains `com.Unity-Technologies.com.unity.template.CityBlocks`.
- Screen Orientation / Resolution: Portrait, existing 393x852 logical reference.
- Render Pipeline: URP-HighFidelity; Unity 6000.4.5f1. Installed Authentication 3.7.4, Cloud Save 3.4.2, Economy 3.5.4, Cloud Code 2.10.4; backend API package 0.0.21.

##### Game Mechanics / controls
- Core Gameplay Loop: No changes to dropping/merging, level objectives, rewards or continues. Deletion is a voluntary Settings action, not a gameplay reset or purchase-recovery shortcut.
- Controls and Input Methods: Preserve Legacy Input Manager and existing uGUI Button/UIPanelAnimator patterns. Require an explicit destructive-action confirmation. Cancellation before submission does not change local or remote data.
- A confirmed deletion intent must suspend new account mutations and account switches before any live request is permitted. Unknown outcomes retain their owner-bound checkpoint; no automatic new-account creation or blind replay.

##### UI
```
Settings / Account
  [existing identity / Refresh Status / Link / Restore rows]
  [Delete Account]

Delete Account confirmation
  Delete your CityBlocks account?
  Your cloud progress, coins and power-ups will be removed.
  Apple purchases are not refunded or cancelled by this action.
  [Cancel]  [Delete Account]

While not enabled in this preparation batch:
  Account deletion is not available yet. No data was deleted.

Interrupted / uncertain live outcome (future enabled batch):
  Deletion not confirmed. Keep this session to check its status.
  [Check status] — no success message or silent reset
```
- Add a separate deletion confirmation, not a repurposed switch-account dialog. Preserve existing close/press animations, fonts, button shapes, restore behavior and consent preference.
- The final confirmation displays the consequences clearly; only its dedicated handler may start deletion. Busy states disable conflicting actions. The preparation gate prevents any real request even through programmatic button invocation.
- Fit the existing card to its visible rows. Inspect MainMenu prefab overrides before changing bindings; do not edit recovery-copy scenes.

##### Key Asset & Context
- Existing `Assets/Scripts/UI/AccountSettingsPanel.cs`: has account-switch confirmation, Restore Purchases and analytics consent, but no deletion flow. Its prefab is `Assets/Prefabs/UI/AccountSettingsPanel.prefab`, used by `Assets/Scenes/MainMenu.unity` and historical recovery copies. Modify the prefab and only necessary MainMenu overrides; preserve existing switch dialog and store UI.
- New `Assets/Scripts/Services/AccountDeletionService.cs`: staged coordinator with injected transport/storage boundaries, owner/environment/revision checks, durable intent, explicit capability gate and a deletion-state event. Separate request acceptance, cloud cleanup, Authentication deletion and local cleanup; do not collapse them into one success boolean.
- Existing `Assets/Scripts/Services/AccountService.cs` and `CloudBootstrap.cs`: use SessionRevision for A→B→A invalidation and automatic retained-session/Game Center/guest startup. Integrate deletion-state checks so pending work cannot create a replacement account or silently switch identity.
- Existing `CloudProgressSync.cs` / `CloudProgressService.cs`: direct Default Cloud Save progress writes, owner journal prefixes `cityblocks_progress_owner_` / `cityblocks_progress_journal_`, debounce/lifecycle synchronization. Pause new writes and invalidate stale callbacks without losing unrelated owners' progress.
- Existing `CloudFunctions.cs`, `PlayerWallet.cs`, `CloudDailyRewards.cs`, `LevelWinRewardQueue.cs`, `ApplePurchaseRecovery.cs`, `PowerUpStore.cs`, and `LevelSession.CoinContinue.cs`: audit mutation entry points, queued work, refresh/recovery callbacks and bootstrap/migration side effects. Add narrowly scoped deletion guards where required. Do not erase uncertain purchase/debit intents to pass tests.
- Existing data files: `level-progress.json`, `SaveGameData`, `ProgressionData`; inspect their actual configured filenames and in-memory holders. Local cleanup must distinguish the deleted owner from unrelated owners/environment data and preserve device-level preferences such as analytics consent.
- Existing server module: `CityBlocksCCM/CityBlocks/PlayerModule.cs`, `PowerUpModule.cs`, `PowerUpUse.cs` and reward modules. Server reward/debit journals use Protected `welcome_granted`; Default `progress` is client-writable. Installed SDK deletion capabilities and cross-device write-race protection must be established before authoring/enabling a real `DeleteMyData` endpoint.
- New fixture tests: `Assets/Editor/Tests/AccountDeletionTests.cs`; UI binding/fit checks in the same suite or a focused companion file. Add backend deletion tests only with a verified backend implementation, not a speculative mock advertised as remote cleanup.
- Authentication `DeleteAccountAsync()` deletes Authentication data, not all other UGS service data. Clearing credentials or unlinking providers is not account deletion. Verify applicable Economy, Cloud Save, Analytics erasure and Sign in with Apple revocation requirements before claiming completeness.

##### Implementation Steps — first client-preparation batch
1. **Capability and ownership audit.** Inspect the installed public Authentication/Cloud Save/Economy/Analytics APIs, backend API 0.0.21, access policy, provider-token support and local owner journals. Produce a concrete inventory of applicable data and deletion permissions. Distinguish scoped data deletion from balance decrements/resets, and distinguish SDK account deletion from erasure of other service records. Identify cross-device races and any Apple authorization-code/token-revocation prerequisite. No credentials, package source, policy or settings changes. Dependencies: current project/source and installed packages.
2. **Implement the complete guarded coordinator** in `AccountDeletionService.cs`. Bind each intent to the initiating player/environment and exact session revision; persist before submission; expose progress/blocked/uncertain states and explicit status checks. Implement injected fixture transports for cloud cleanup, Authentication deletion, provider requirements and owner-scoped local cleanup. Production transport is unavailable until capability verification and separate live enablement approval. Do not delete anything on intent creation, cancel or transport failure. Dependency: Step 1 inventory.
3. **Integrate account/workflow safety** in `AccountService.cs`, `CloudBootstrap.cs` and affected mutation/sync/recovery entry points. A pending deletion blocks new mutations, identity switches and automatic replacement-account startup; invalidate stale responses, preserve credentials needed for recovery and retain uncertain journals. Rejected/cancelled preparation requests leave normal gameplay and existing queues unchanged. Reuse current session guards rather than creating a second auth stack. Dependency: Step 2.
4. **Implement owner-scoped cleanup boundary and fixture coverage.** Enumerate account-owned preferences, journal entries, files and in-memory holders; prevent deleted local progress/migration payload from being adopted by a new account. Never use `PlayerPrefs.DeleteAll()` or remove all persistent data. Preserve other owners, the other UGS environment, unrelated device settings and Apple purchase records. Real cleanup is not invoked in this batch. Dependency: Steps 1–3.
5. **Build the Settings UI and bindings** in `AccountSettingsPanel.cs` and its prefab. Add Delete Account entry and dedicated confirmation; clear warning, Cancel, disabled live transport and truthful unavailable feedback. Keep link/switch/Restore/consent handlers independent, prevent duplicate taps, handle close/reopen and session changes. Verify card fit and inherited MainMenu bindings. Dependency: Steps 2–4.
6. **One consolidated verification pass and review stop.** Compile; run deterministic coordinator, persistence, transport-ordering, owner-isolation, mutation-guard, cancellation and UI checks; rerun impacted account/recovery/wallet/continue/analytics regressions. No real deletion. Verify saved prefab/scene state and plan integrity after sequential edits. Report changed files and passed/blocked/unverified results. Dependency: Steps 1–5.

##### Verification & Testing
- Cancellation or a programmatic click with live deletion CLOSED sends zero destructive requests and preserves real player files, credentials, wallet and journals.
- Fixture ordering: durable intent → pause writes → verified provider/server cleanup → Authentication deletion → local cleanup. Authentication/local cleanup must not run after missing, partial, stale or uncertain cloud proof.
- Duplicate clicks, offline/expired authorization, A→B→A, environment mismatch, close/reopen, script reload, disk-save failure, lost responses and partial cleanup retain a recoverable state without success claims or blind mutation replay.
- Pending purchase, power-up or continue outcomes cannot be erased or assigned to a new account. Test the chosen handling explicitly before live enablement; no guessed refunds or receipt grants.
- Owner A cleanup leaves owner B entries, production/development separation, device settings, live Apple product IDs and purchase records intact. New-account bootstrap cannot import deleted A progress or migration data.
- Verify all mutating routes—including direct Cloud Save progress writes and Bootstrap's welcome/migration effects—respect the deletion state. Quiescence on this device alone is not proof of cross-device protection.
- UI: separate switch/delete confirmations, correct persistent bindings, readable warning, no overlapping rows, disabled busy actions and truthful preparation feedback; preserve existing styles. Manual Play Mode/visual review may be needed because automated entry previously stalled; do not repeat unchanged bootstrap attempts or report fixture tests as device evidence.

##### Subsequent gates — not authorized by this first batch
- Design and implement the minimal verified server cleanup/finalization mechanism, including race prevention across devices and provider obligations. If required capabilities need additional privileges or services, report the specific requirement for approval; do not silently expand scope or weaken compatibility guards.
- Obtain separate approval for development deployment, a disposable development-account destructive test, provider revocation, and any required device build. Never delete the current account implicitly.
- Before live success: verify service data removal, Authentication disappearance, provider behavior, interrupted deletion and subsequent clean startup without old-owner re-upload. Keep purchases/restore semantics accurate: deleting CityBlocks data does not delete Apple transaction history or imply a refund.
- Production enablement and App Store submission remain separate gates. The initial UI/coordinator batch is preparation, not a claim of complete account deletion or compliance.

#### Step 46 — Analytics consent toggle · S · code/UI implemented; verification closure pending
- **Files:** `AnalyticsSink.cs`, `AccountSettingsPanel.cs`, `AccountSettingsPanel.prefab`; existing `AnalyticsConsentTests.cs` checks.
- **Implemented:** Analytics ON by default; saved OFF preference persists. Settings control is wired in prefab/MainMenu. OFF rejects custom/standard events and clears the application buffer. `ENABLE_UNITY_CONSENT` uses `EndUserConsent.SetConsentState` for AnalyticsIntent only, preserving AdsIntent; Editor retains the SDK Start/Stop collection path. CloudBootstrap applies consent before SDK initialization. Keep an accessible way to withdraw consent; default ON is not an explicit player opt-in.
- **Remaining:** review existing verification evidence without repeating completed tests. If still needed, separately approve one ordinary iOS OFF → relaunch → remains OFF/collection stopped → re-enable checkpoint. Existing idle-Editor checks do not prove initialized iOS SDK behavior. No new consent UI/system or test platform unless a concrete defect requires a scoped fix.
- **🔍 Checkpoint:** Turning it off stops SDK data collection; the setting persists across launches. Report code/static verification separately from device verification.
- **Depends on:** 11, 17

---

## Milestone K — UI export to Desktop (after all screens exist)

#### Step 47 — Export mock state · S
- **Files:** new `Assets/Editor/UIExport/UIExportMockState.cs` (+ an Editor-only snapshot injection hook in `PlayerWallet`).
- **🔍 Checkpoint:** Screens render populated (2,450 coins, level 23) with no network.
- **Depends on:** 40–44

#### Step 48 — Screen-state list · S
- **Files:** new `UIExportManifest.cs` + `UIExportManifest.asset` (about 30 states: menus, store, sign-in, settings, HUD online/offline, power-up panels, win, loss variants, Endless lose, combo overlay, modals, toasts).
- **🔍 Checkpoint:** **You review the list** and add or remove states before anything is captured.
- **Depends on:** 47

#### Step 49 — Full-screen PNG export · M
- **Files:** new `UIExportRunner.cs` (menu **Tools ▸ CityBlocks ▸ Export UI to Desktop**; Play Mode runner; 1290x2796 render target; never saves scenes).
- **🔍 Checkpoint:** `~/Desktop/CityBlocks_UI_Export_<date>/Screens/PNG/` contains every state; you review the images.
- **Depends on:** 48

#### Step 50 — Component PNG export · M
- **Files:** `UIExportRunner.cs`, new `UIComponentCapture.cs` (each button in normal/disabled state, plus icons, on transparent backgrounds).
- **🔍 Checkpoint:** You review the `Components/Buttons` and `Components/Icons` folders.
- **Depends on:** 49

#### Step 51 — SVG + Figma package · M
- **Files:** new `UguiSvgWriter.cs`; `UIExportRunner.cs` (`Screens/SVG/`, `manifest.json`, `README_Figma.md`); new `UIExportSmokeTest.cs`.
- **🔍 Checkpoint:** Dragging an SVG into Figma gives named, editable layers; the smoke test passes.
- **Depends on:** 49

---

## Milestone L — Cleanup & launch

#### Step 52 — Remove dead code · approved local batch COMPLETED
- **Reviewed scope:** Full-app reference-aware review inventoried 102 runtime and 67 Editor/test scripts, checked serialized script dependencies and traced backend source outside the Unity asset index. User approved one connected prototype/tooling retirement batch; no blanket refactor or asset purge.
- **Removed:** `CityBlocksCCM/CityBlocks/AccountDeletion.cs`, `RetainedAccountLifecycle.cs`, their two obsolete backend suites (`AccountDeletionTests.cs`, `RetainedAccountLifecycleTests.cs`), and `Assets/Editor/IncrementParticleVerification.cs` plus `.meta`. Historical reports, generated artifacts and deployed development module/accounts/queue remain untouched.
- **Connected preservation edits:** `PrivateLifecycleStore.cs` now retains only the gameplay module's minimal `AccountOwner` contract and caller-compatible `AccountLifecycleGuard` forwarding to `ManualDeletionRequests.EnsureNoRequestAsync`. `PlayerModule.cs` uses the previously selected Bootstrap journal path directly and retains signed-in/unavailable `GetRetainedBootstrapStatus`. `PurchaseMutation.cs` retains purchase DTOs, closed gate and signed-in endpoint contracts returning existing unavailable/verification_unavailable responses; abandoned pre-grant verifier/redeemer and dead status-transport implementation removed.
- **Tests preserved/adapted:** `MutationFenceTests.cs` retains journal/pending/migration/replay coverage and client closed-lane source checks. Removed obsolete algorithm fixtures, added retained endpoint denial/owner/guard checks, and MOVED the active read-only store write/debit/grant rejection check out of the retired lifecycle suite rather than dropping it.
- **Retained deliberately:** `AccountMutationFence.cs`, `ServerMutationReceipt.cs`, journal fields and live bootstrap migration; production manual linked source/module/operator procedure; all client runtime source including `ServerMutationPreparation`, saved `serverOperationId` and uncertain-operation direct-redemption rejection; native development/Sandbox purchase/Restore and production existing-cloud Restore guards. Serialized `softCurrency/hardCurrency`, local No Ads flags, purchase/recovery history and fail-closed `PowerUpStore` compatibility methods remain. Existing authoring/migration/obstacle/cloud diagnostic tools are not proven obsolete. No packages/settings, imports/recovery scenes, UI styling or geometry changed.
- **One consolidated local verification:** offline `dotnet test --no-restore` compiled backend/test projects and passed **145/145**, 0 failed/skipped (TRX `/var/folders/zf/fbg8k09x2rd71m43n9k3cpdh0000gn/T/cityblocks-step52-20261207-181231/step52.trx`). One final Unity script compilation completed with 0 errors/0 warnings. Removed symbols have no remaining source consumers; all five removed sources and the Editor `.meta` are absent. All checkpoint enum values 0–14 intact. MainMenu clean/outside Play Mode/missing scripts=0; AccountSettingsPanel, StoreOffersWindow and LevelRulesUI prefabs missing scripts=0; StoreOffersWindow retains all ten offer dependencies.
- **Unchanged hashes:** entire Assets/Scripts, Assets/Scenes, Assets/Prefabs, Assets/Resources, ProjectSettings, Packages, account-only source/project tree (excluding generated bin/obj) and all 15 current persistent-data files match pre-batch baselines. Protected manual source, journals, coin continue, power-up implementation, progress mutation, operator procedure and development deployment report also unchanged. No real player preferences were written. Existing cloud/account/purchase/continue/consent behavior was not exercised or redeployed.
- **Device evidence supersedes older pending text:** user-confirmed DEVELOPMENT iPhone native/cloud No Ads Restore PASSED; move-limit fail offline lock -> reconnect -> ONE 500-coin debit/+5 moves/same board PASSED; Analytics OFF persisted after full quit/relaunch PASSED. These checks were NOT repeated. Historical standalone No Ads remains closed as NOT APPLICABLE, not a restore success.
- **Unverified/deferred:** production release Restore/continue/device endpoints and live Apple callback race; interrupted/relaunch continue recovery, actual insufficient-funds Store UI and next-price observation; Analytics ON, actual SDK stop/resume and production behavior; native tap-copy; actual SDK deletion sign-out/fresh-start and live ad delivery. No expanded deletion testing/platform or ownership removal to force ads.
- **Review stop:** approved local Step-52 batch complete. Steps 42/43 and 46 retained, Step 44 cancelled, UI export 47–51 held. Further cleanup, production deployment, iOS build/export/archive/submission, device tests, purchases/spending, account changes/deletion or provider revocation require fresh scoped approval. Step 53 is not automatically started.

#### Step 52 follow-up — remaining write-only state cleanup · PROPOSED, awaiting approval
**Project Overview:** CityBlocks; existing single-player portrait puzzle game, iOS, URP-HighFidelity, Legacy Input Manager, existing uGUI/TMP. No change to title, gameplay concept, art direction, references, platform or 393×852 logical UI reference. All overview/mechanics/UI sections of this master plan remain applicable.
**Game Mechanics / Controls / UI:** no behavior, controls, level design, ad policy, UI layout or style changes. Preserve all serialized motion fields and public properties, even when a feature is currently disabled. No wireframe change is needed.

**Key Asset & Context — one bounded cleanup batch:**
- `Assets/Scripts/Gameplay/UnityIapProvider.NoAdsRestore.cs`: `validatedRestoreBusy` has exactly three source occurrences: private declaration and two assignments. It is never read, is not serialized, and has no outside source consumers. Remove this field and its assignments only. Retain actual `restoreBusy`/`fetchBusy`, selected/attempt/confirmation flags, finally cleanup, owner/session/environment gates, production existing-cloud Restore and native development/Sandbox lanes.
- `Assets/Scripts/UI/UIButtonAnimator.cs`: `_idleTime` has exactly three source occurrences: private declaration and two zero assignments. It is never read and is not serialized. Remove this field and its assignments only. Preserve serialized `_enableIdlePulse`, `_idlePulseScale`, `_idlePulseFrequency`, `_arrowNudgeDistance`, `_arrowGraphic` and all press/release/external-scale logic and public properties; no prefab geometry or styling changes.
- `CityBlocksCCM/CityBlocks/PurchaseMutation.cs`: the compatibility module's private `api` field is assigned by its constructor but never used by the hard-closed endpoints. Remove the unused private field and assignment and unused `System.Text.Json` import; keep the public constructor parameter/type, endpoint names/signatures, signed-in checks, DTO schemas, false gate and existing unavailable/verification_unavailable results exactly. This is local source cleanup, not purchase enablement or deployment.
- Retain daily notification code: it contains permission/scheduling and runtime notification-open tracking, not a dead stub. Retain level authoring/migration/obstacle tooling and purchase/Restore/ad diagnostics and fixtures while functional release work remains open. No broad removal of apparently unreferenced scripts or generated artifacts.
- Existing `Assets/Plans/cityblocks-current-handoff.md` and this master plan receive only current cleanup results and the latest user-confirmed device evidence after implementation. No new plan file.

**Implementation Steps / Dependencies:**
1. Recheck dependency/reference results and capture unchanged baselines for level/store assets, scenes/prefabs, settings/packages, purchase/recovery/manual source, persistent data and consent/ownership preferences. Verify the three candidate fields remain write-only and no current fixtures inspect them. Dependency: approved scope and unchanged current source.
2. Apply all three narrow removals as one meaningful local batch. Make all edits to the same file sequentially. Do not refactor neighboring logic or introduce classes/settings/packages. Dependency: Step 1.
3. Run one consolidated affected local verification: Unity compilation, offline deterministic Restore boundary and UI-motion fixtures that do not initialize SDKs or modify real player data, plus filtered offline backend MutationFence/closed-endpoint tests. Inspect existing fixture safety before selecting them; do not run the old preference-mutating interstitial suite or unchanged stalled Play Mode bootstrap. No repeat of completed device checks. Dependency: Step 2.
4. Compare protected hashes/schema/public signatures, confirm removed fields/assignments absent, confirm scene/prefab references remain intact, then update existing handoff/master plan sequentially and STOP for review. Dependency: Step 3.

**Verification & Testing acceptance:** zero new compilation/test errors; actual Restore busy guards and closed purchase endpoint results unchanged; serialized UI fields/properties untouched; all ten offer assets and their contents/IDs/prices/rewards unchanged; all level flags and the now-working Next/Menu ad flow untouched; save/journal/checkpoint compatibility, ownership and consent unchanged; MainMenu clean/outside Play Mode/missing scripts=0. If an affected fixture depends on an allegedly unused field, stop and reassess instead of weakening the test. Local .NET fixture compilation is permitted as verification; no iOS export/build/sign/archive/install, cloud read/write/deploy, purchase/spend, account reset/deletion or provider revocation is included.

**Latest user evidence / exclusions:** user says the updated device Next-after-win ad flow worked. Accept this as the specific DEVELOPMENT iPhone flagged-win Next/test-ad check PASSED; do not repeat it. Do not infer ordinary-release/live-ad fill, Menu, unflagged level, ownership-race or production purchase passes beyond that report. Bundle contents will change later; do NOT change them now or open general checkout. Before launch, future bundle changes must update the relevant authored mappings/guards/tests together under separate approval, preserving live product IDs and history. First-50-level design and UI/UX rework remain later work.

#### Step 53 — Production release checklist · export-only checkpoint COMPLETED; release remains open
- **Approved action:** user chose export only: prepare current client Xcode files on this Mac, with no signing, native archive/build, installation, App Store upload, cloud deployment or account/purchase action. No standing approval for any later release work.
- **New current-client output:** `Builds/CityBlocks-Step53-Release-Export-20261207-102319` — Unity export SUCCEEDED, `BuildOptions.None` (ordinary release, no Development/AutoRun), iOS DeviceSDK, **0 errors / 12 warnings**, duration 26.239101 seconds. Includes current Restore/account-callback/tap-copy source and Step-52 client/tooling state; the older deletion export is retained unchanged and is no longer the latest client export.
- **Warnings:** existing obsolete Apple receipt-refresh APIs, unused gameplay/UI fields, and compressed AppIcon quality warning. No unrelated warning fixes or guard/package bypasses applied.
- **Output verification:** Xcode project, workspace, Info.plist, Podfile, UnityFramework privacy manifest and boot.config present. App target bundle remains `com.Unity-Technologies.com.unity.template.CityBlocks`; iOS deployment target 15.0; referenced `CityBlocks.entitlements` contains Sign in with Apple and Game Center. Version/build remain `1`/`1`; no App Store Connect build-number availability or signing/approval claim. Privacy-file presence is not SDK/privacy compliance verification.
- **Preserved:** pre/post hashes identical for runtime and Editor source, scenes, prefabs, Resources, ProjectSettings, Packages, account-only source/project tree (excluding bin/obj), and all 15 persistent-data files. Existing Editor Development toggle remains true, unchanged for the user's development lane; explicit export options were None. MainMenu clean/outside Play Mode, SDK still DeviceSDK. General checkout remains closed and Unity Ads Test Mode stays ON; all offers/styles and owner/environment/purchase history unchanged.
- **Not performed / limits:** no native Xcode build/sign/archive/upload, iPhone install/reinstall or runtime tests, production/development cloud deployment or read-back, request submission, account/provider changes, purchases/spending or repeat completed checks. Backend Step-52 changes were NOT deployed. Development passes remain development-only; production Restore/continue/live Apple callbacks, analytics SDK stop/resume, actual SDK deletion closure and other limits remain unverified. Export success is preparation, not release readiness or App Review acceptance.
- **Next:** STOP for review. Before an upload-ready release, separately decide checkout/Ads Test Mode scope and confirm App Store version/build metadata. Any device verification, configuration changes, signing/archive/submission, additional builds or genuinely required production deployment needs fresh scoped approval; never blanket-redeploy gameplay/purchase resources. Held/cancelled UI/Rescue work is not a silent prerequisite.

#### Step 53 follow-up — ads-only routing COMPLETED locally; device delivery unverified
- **User scope:** make ads work first; purchases will still be adjusted before the app goes live. This supersedes the suggested combined ads/production purchase-catalog batch: no purchase implementation or production catalog/policy inspection was performed.
- **Changed:** `UnityAdsProvider.cs` now passes `UseTestAds(settings.testMode, Application.isEditor, Debug.isDebugBuild)` to existing Unity Ads initialization. Routing is configured-test override OR Editor OR Development Build. `Assets/Resources/UnityAdsSettings.asset` now has `testMode: 0`: ordinary releases request live ads, Editor/development always request test ads. Existing asset override remains usable for an explicitly test-only release. Existing iOS/Android game and placement IDs unchanged; no LevelPlay migration, package/settings change, new ad format or placement redesign.
- **Preserved:** No Ads suppression at preload/after-win/delayed-load/return-to-menu, local/cloud entitlement sources, all purchase/recovery guards/history and ten store offers, consent preferences/AdsIntent, UI geometry and saves. General checkout remains closed. The user's real No Ads ownership was NOT disabled to force an ad.
- **One focused verification:** Unity C# edits compiled; added `RunReleaseRouting` to existing `NoAdsInterstitialTests.cs`, passed **20** mode-table/asset-ID/pure-cancellation/reentry/source-guard checks in Edit Mode. Old preference-mutating interstitial fixture suite was NOT run. No SDK initialize/load/show, native ad, cloud call, Play Mode or real preference change. Unrelated runtime source/scenes/prefabs/Resources, ProjectSettings/Packages and persistent-data hashes unchanged; ownership/purchase/analytics preferences unchanged; MainMenu clean/outside Play Mode/missing scripts=0, console errors=0.
- **Build/device limit:** no new export/build/sign/archive/install/deploy. The most recent Step-53 Xcode export PRE-DATES this ads change and still contains its old test-mode configuration; do not claim it includes release live-ad routing. Actual test/live ad fill, Dashboard eligibility and device callbacks remain unverified. Existing No Ads owner should continue seeing no interstitials; any device test must respect that entitlement and receive separate scoped approval.
- **Review stop:** local ads routing complete, not proof of delivered ads or release/privacy readiness. Purchases remain separately deferred for adjustment before launch; do not silently enable checkout, inspect/mutate production accounts or undertake more build/device work.

#### Step 53 follow-up — Next/Menu after-win ad fix COMPLETED locally
- **User requirement:** do NOT enable ads on every level. After a win, BOTH Next Level and Menu must honor the completed level's existing `showAdAfterWin` flag. User reported the fresh phone test setup worked, but Next did not show ads; this is not an ad-delivery pass. Source inspection found `LevelRulesUI.NextLevel` directly started the next level, bypassing the menu-only ad path.
- **Changed:** `LevelRulesUI.NextLevel` now delegates to `LevelSession.NextLevel`. Session checks winning state, next-level existence and pending-continue guards; both Next/Menu share `NavigateAfterWin`, using winning AND the completed Definition.showAdAfterWin. Added transient per-session transition lock and exactly-once completion to reject repeated/cross-destination taps, callback reentry and repeated completion. Request exception falls through once without blocking. Existing win rewards/progress and menu cleanup remain unchanged.
- **Provider:** new shared `UnityAdsProvider.ShowAfterWin` retains No Ads suppression, ready-ad check, safe unavailable/error continuation and existing callbacks. Old `ShowBeforeReturningToMenu` remains a compatible wrapper. Next uses after_win/AfterWin attribution; Menu retains return_to_menu/ReturnToMenu. No new ad format, placement policy or level-flag changes; release/test routing unchanged.
- **One local verification:** affected C# edits compiled; existing NoAdsInterstitialTests gained `RunWinNavigation`, passed **65** focused policy/destination/duplicate-tap/duplicate-callback/reentry/exception/source-wiring checks. Executes the real shared navigation gate and pure provider completion helper using injected synthetic callbacks; no native Ads initialize/load/show, scene loading, preferences, accounts/cloud calls or Play Mode. Two expected warning logs came from synthetic exception cases, not SDK failures; console errors=0. Did not run the old preference-mutating fixture suite or retry the stalled Play Mode bootstrap.
- **Preserved:** all level/offer/other Resources, scenes/prefabs, unrelated runtime source, ProjectSettings/Packages, all persistent-data files and ownership/purchase/analytics preferences match pre-fix baselines. MainMenu clean/outside Play Mode/missing scripts=0. Purchase implementation, bundles, product IDs, save schema, UI geometry/styling and No Ads ownership untouched.
- **Latest device result — USER-CONFIRMED DEVELOPMENT PASS:** user reports the updated Next-after-win fix worked. Mark the specific flagged-win Next/test-ad check PASSED, not ordinary-release/live-ad delivery or production checkout. No assistant build/export/deploy/install or test rerun was performed to obtain this result. Menu/unflagged-level/ownership-race checks remain unverified unless separately evidenced. User requests continuing cleanup while leaving all bundle contents unchanged for future adjustment; proposed bounded cleanup is recorded under the Step-52 follow-up above.

## Start panel objective UI overhaul — proposed local implementation batch

# Project Overview
- **Game Title:** CityBlocks.
- **High-Level Concept:** Single-player merge-and-stack city puzzle. This batch makes the level's goals readable before play, without changing objectives or gameplay rules.
- **Players:** Single player.
- **Inspiration / Reference Games:** Existing CityBlocks presentation; 2048 / merge towers and readable mobile puzzle goal screens.
- **Tone / Art Direction:** Existing stylized city UI and button shapes, with simple game-matching block symbols and prominent centered objective sentences.
- **Target Platform:** iOS; preserve the live bundle ID.
- **Screen Orientation / Resolution:** Portrait; actual EndlessMode canvas uses Scale With Screen Size, reference 393×852. The standalone LevelRulesUI prefab instead has Constant Pixel Size and an 800×600 reference; do not silently change global scaler settings.
- **Render Pipeline:** URP-HighFidelity, Unity 6000.4.5f1.

# Game Mechanics
## Core Gameplay Loop
- No changes to drop/merge play, objective completion, board settlement, level data, move limits, rewards, continues, ads or purchases. Before playing, players read their goals and tap PLAY; when paused they use the same panel and RESUME.
- Clear goal presentation supports competence (SDT); larger recognizable icons strengthen visual hierarchy without adding mechanics.
## Controls and Input Methods
- Preserve Legacy Input Manager and current uGUI buttons, handlers, press feedback and UIPanelAnimator transitions.
- A full-screen backdrop shields the underlying board while StartPanel is visible; it must not intercept PLAY/BACK or remain active after dismissal. No new control backend.

# UI
**User-selected approach:** centered sentence rows with large inline icons, rather than separate icon-above-caption stacks. The latter provides stronger standalone imagery but consumes more height for multiple goals; centered sentences best match the requested wording and scanning needs.
**User-selected obstacle style:** simple game-matching blocks, rather than simplified prefab portraits. A cracked block represents FixedBreakableCell; a solid block with a small downward arrow represents FallingUnbreakableCell.

```text
Full-screen dark backdrop, behind the start card and buttons
┌────────────────────────────────────┐
│   Existing level/start heading     │
│                                    │
│ Reach Building Level [badge icon]  │
│       Score 2500 Points            │
│      Destroy 12 [cracked block]    │
│       Clear 4 [falling block ↓]     │
│                                    │
│          [BACK]  [PLAY]             │
└────────────────────────────────────┘
```
- Show only the objectives actually configured for the level, in authored order. Center each entire text-plus-icon group, and center the group of rows in the dedicated area above buttons.
- Exact copy: `Reach Building Level [target building-level icon]`, `Score XXXX Points`, `Destroy X [FixedBreakableCell icon]`, `Clear X [FallingUnbreakableCell icon]`. XXXX and X are runtime target values, not literal placeholders. No leading score symbol is needed for the score sentence.
- The building-level icon replaces the standalone number in the sentence; include the target number within the game's numbered/color-coded badge treatment so the icon identifies the required level. Do not display a generic building silhouette with no target identity.
- Start with icon/badge boxes approximately 48–64 logical units instead of the current 14, readable text approximately 20–24, rows approximately 64–76 high and 10–16 spacing. Allow a coherent two-line building sentence if needed on narrow screens rather than shrinking all text to HUD size.
- Enlarge the start card vertically and expand the objective space according to visible rows. Preserve the existing heading and button appearance, retain bottom padding and a clear gap above buttons; account for entrance overshoot and safe-area/screen bounds. A four-objective layout should comfortably fit portrait 393×852. Final measurements are verified against the actual scene, not the stale prefab scaler reference.
- Existing combo backdrop is RGB (0.05, 0.04, 0.08), peak alpha 0.58. Add a separate stretched Image as the first child of StartPanel using that treatment; inherit the existing panel fade. Do not run the combo controller, particles or timing for a start screen. Keep card/background/button styling unchanged except requested size and positioning.
- Apply the backdrop to StartPanel's pause/RESUME use too. Endless has no campaign objective rows; retain its existing content and avoid an empty oversized goal area.

# Key Asset & Context
**Verified architecture and impact:**
- `Assets/Scripts/UI/ObjectiveCardUI.cs` is shared by start goals and the compact in-game HUD. `BindWithRemovalObjectives(...)` currently assigns a leading icon, labels non-progress tower/score goals with bare numbers, and uses small 18-unit rows. New sentence presentation must be explicitly opt-in for the start card; retain current progress labels and pulse behavior in HUD mode.
- `Assets/Scripts/UI/LevelRulesUI.cs`: `BindObjectiveCards` binds both cards; `StartGame`, `PauseGame`, and `UpdatePlayOrStartPanels` own visibility. Preserve these workflows; change only necessary presentation bindings.
- `Assets/Prefabs/UI/LevelRulesUI.prefab`: StartPanel/Panel is currently 330×220; its ObjectivesCard is 120×72, top-left anchored, with 14×14 icons and 13-unit text. PLAY/BACK are existing 130×48 buttons. Retain handlers and animator references while repositioning for the larger content region.
- `Assets/Scenes/EndlessMode.unity` has independent/local UI objects rather than a current dependency on the LevelRulesUI prefab. Update both explicitly; do not assume editing the prefab propagates to the live scene. MainMenu is not the gameplay start panel and is outside this batch.
- `Assets/Prefabs/UI/ComboCelebrationOverlay.prefab` and `Assets/Scripts/UI/ComboCelebrationController.cs`: read-only reference for backdrop color/alpha. No combo behavior changes.
- `Assets/Scripts/Gameplay/LevelSession.Objectives.cs`: read-only authority for `ObjectiveTarget`. Removal targets may be explicit or represent all required pieces, including queue entries and saved-run counts. Present the existing required total, not a guessed board count or damage/durability count. Preserve `Destroy X` / `Clear X` copy for both target modes.
- `Assets/Scripts/Gameplay/TowerController.cs`: read-only reference for existing white numbered badge and ones-digit colors. Use target-prefab badge styling when available, with existing legacy tower styling as fallback; no 3D tower/board changes.
- Existing `Assets/UI/BreakableObjectiveIcon.png` and `FallingUnbreakableObjectiveIcon.png` are shared with HUD and recovery scenes. Keep their bytes/GUIDs/bindings unchanged. Create start-specific `Assets/UI/FixedBreakableCellStartObjectiveIcon.png` and `Assets/UI/FallingUnbreakableCellStartObjectiveIcon.png`, transparent high-resolution simple symbols, with Sprite import settings suitable for uGUI. Match colors to the actual BreakableCell and FallingUnbreakableCell materials; those gameplay prefabs/materials remain unchanged.
- Extend ObjectiveCardUI's row data only as needed: explicit text/icon/badge references for sentence-mode rows, safe cloning of all references, unused suffix/badge deactivation, and legacy row compatibility. Prefer uGUI Image plus TMP text segments in a centered horizontal group rather than a new TMP sprite atlas or dynamic 3D capture pipeline. Reuse current font assets/materials; no font regeneration or package changes.
- Tests: extend relevant checks in `Assets/Editor/Tests/LevelObstacleTutorialTests.cs` and `UIMotionConsistencyTests.cs`, or add one focused `Assets/Editor/Tests/StartPanelObjectiveUITests.cs` where existing fixtures cannot safely isolate this presentation.
- Dependency/dependent queries performed with AssetDatabase.GetDependencies: shared objective scripts/icons affect both prefab and EndlessMode plus `Assets/_Recovery/0.unity`. Leave recovery files and generated lighting data untouched. Recheck affected dependencies before edits.

# Implementation Steps
1. **Baseline and exact live layout inspection.** Recheck source/dependencies, scene start heading/card/button geometry, animator references, font and target badge styling, obstacle materials and objective bindings. Record protected file/preferences baselines; do not change the loaded MainMenu. Dependency: approved scope and current project.
2. **Create the two simple start-specific obstacle icons.** Author transparent cracked-block and falling-solid-block symbols, import as sprites, inspect clarity at target sizes. Preserve original icons and gameplay obstacle assets. Dependency: Step 1 palette/reference inspection.
3. **Implement the complete opt-in sentence presentation.** Extend ObjectiveCardUI and only necessary LevelRulesUI bindings to assemble centered phrase-plus-icon rows. Use authoritative target values, target-number badge, pure text score phrase, separate start icon bindings, robust clone/rebind cleanup and width-aware height. Legacy/HUD mode remains unchanged. Rebuild on binding/layout changes, not every frame; avoid runtime AutoSize on counters and unnecessary text assignments. Dependency: Steps 1–2.
4. **Update both authored start layouts.** Modify LevelRulesUI.prefab and the local EndlessMode start panel with larger centered objective space, responsive row/card height, bottom button region and separate full-screen dim Image. Preserve heading, button shapes/labels/actions, CanvasScaler settings and existing animation parameters; update only necessary animator references if hierarchy changes. Handle zero-goal Endless/pause states. Save each asset sequentially before reload. Dependency: Step 3.
5. **One consolidated verification and review stop.** Compile; run focused isolated presentation/target/HUD compatibility checks; inspect both assets and capture representative start-panel visuals without invoking real account/cloud/store actions. Do not retry the unchanged stalled Play Mode bootstrap; if runtime capture is blocked, report the limitation and provide manual preview steps rather than inventing a pass. Record changed assets/results in this existing plan and stop for review. Dependency: Steps 2–4.
- Implement Steps 1–5 as one meaningful UI batch followed by one verification pass, not tiny per-field approval slices. This proposal does not authorize execution until approved.

# Verification & Testing
- Exact phrases and correct targets for all four types; prefab-based building level and legacy numeric level; explicit removal targets and remove-all targets including required queue pieces; score is target, not live score.
- One, two, three and four objective rows, authored order, null/unsupported entries, repeated binding and dynamic row cloning; no stale symbols, extra generic number or leftover badge on score/removal rows. Hidden/no-objective states remain usable.
- Building badge target identity readable for one-, two- and three-digit levels; sentence-plus-icon group visually centered. Icons retain aspect ratio and contrasting detail; no clipping or overlap at representative 393×852, shorter portrait and narrower/taller portrait sizes.
- Card/rows/heading/buttons and entrance overshoot fit inside screen margins; enlarging the area above buttons must not move goals behind buttons or crop content. Existing button sizes/style and PLAY/RESUME/BACK actions remain intact.
- Backdrop matches combo color/peak opacity, covers full viewport behind the UI, fades with StartPanel and disappears completely on PLAY/RESUME/navigation. It blocks underlying UI raycasts without blocking the foreground buttons; verify existing game-state guards also reject 3D board input.
- Compact in-game HUD progress labels/icons/pulses remain unchanged; original obstacle icons, actual combo sequence, tutorial, win/loss/coin continue and store styling remain intact.
- Saved scene/prefab references valid; no missing scripts; MainMenu restored/clean and Editor outside Play Mode. Protected levels, save data, account/purchase history, settings/packages, original icons and gameplay/obstacle assets unchanged.
- No simulation/catalog sweeps, real purchases/spending, cloud calls/deployment, account resets/deletion, builds/export/install or repeat of completed device tests. New visual previews are local only; native device acceptance remains separately scoped.

## Implementation result — completed local UI batch / review stop
- Implemented the selected centered sentence rows and much larger icons. Start-specific sprites are transparent 512×512 cracked orange block and blue solid block/down-arrow, matching actual obstacle colors. Original HUD obstacle sprites remain untouched.
- Changed `Assets/Scripts/UI/ObjectiveCardUI.cs`, `Assets/Prefabs/UI/LevelRulesUI.prefab` and local `Assets/Scenes/EndlessMode.unity`; added the two named start icon PNGs and `Assets/Editor/Tests/StartPanelObjectiveUITests.cs` (plus generated import metadata). Presentation/icon/card/button references live on the opt-in start ObjectiveCardUI, so no LevelRulesUI source change was necessary. Existing bind and PLAY/RESUME/BACK workflows are retained.
- Start goals use exact requested phrases, target-number colored badge replacing the building number, pure-text score row, suffix obstacle symbols, centered groups and 56-unit icon boxes. Goal/card height adapts to objective count and text wrapping; card width caps at 330 and fits narrow portrait margins including 1.04 entrance overshoot. Buttons retain existing 130×48 shape/settings. Zero-objective Endless remains a compact 220-unit card. Actual StartPanel has no existing heading text, so none was invented.
- Both authored start roots have a separate first-child full-viewport backdrop using combo RGB (0.05, 0.04, 0.08), alpha 0.58 and raycast shielding; it inherits the existing StartPanel CanvasGroup animation. Combo controller/VFX unchanged. HUD mode preserves its legacy renderer, icons, progress labels and pulse logic.
- Target-driven Refresh invalidates sentence layout only when text changes, covering authoritative totals becoming available after initial settlement. Row clones preserve named text/badge references while legacy cloning retains its old generic lookup. Badge colors reproduce existing TowerController digit palette; no tower source or gameplay assets modified.
- **Verification:** each C# edit compiled; final isolated Editor suite passed **73 checks**, including exact four phrases, canonical prefab level overriding legacy number, board-plus-queue remove-all counts, explicit targets, null entries, row counts/cloning/rebinding, target-change layout, 1/2/3-digit badges, preserved HUD labels and zero-goal state. Portrait sizing checked at 393×852, 320×568, 393×700 and 430×932. Initial 64-check pass preceded the additional canonical-target coverage and target-change layout correction; final 73-check pass is the completion evidence, not a cumulative count.
- **Visual verification:** captured and inspected a local isolated 393×852 four-goal preview; phrases/icons readable and centered, goal area clear of buttons, no card clipping. The preview was generated without gameplay/services in an Editor preview scene. PNG retained only in the system temporary folder (`CityBlocks-StartPanel-393x852.png`); temporary imported preview asset removed. No Play Mode bootstrap retries or native device check.
- **Asset checks:** live EndlessMode start references/backdrop order, existing single EventSystem and GraphicRaycaster verified; scene clean/missing scripts=0. LevelRulesUI and StoreOffersWindow prefabs missing scripts=0. MainMenu remains loaded, clean and outside Play Mode; original canvas scalers unchanged. Existing GameController.GetCellHit accepts only play/powerUp, not start, verified from source; actual touch/button/close-animation runtime behavior remains unverified.
- **Preservation:** SHA-256 comparison found exactly the three intended existing files changed; **3,843** baseline files unchanged, including **9** actual persistent-data files, levels, store offers, original icons, gameplay/obstacle assets, recovery scenes, ProjectSettings and Packages. First baseline comparison stopped on an automatically removed assistant temporary image; corrected comparison excluded 51 disposable `Assets/AI Toolkit/Temp` references and passed without rerunning UI fixtures. No unexpected authored change or player-data mutation was found.
- **Limits / review:** native iPhone appearance, pause/RESUME/PLAY/BACK callbacks and dim fade/input shielding through actual game transitions are not claimed tested. No account/cloud actions, simulations, purchases/spends, builds, exports, deployments or installs. Local implementation complete; stop for user review.

## Win celebration, result backdrops and objective-first test launch — proposed batch

# Project Overview
- **Game Title:** CityBlocks.
- **High-Level Concept:** Existing merge-and-stack city puzzle; celebrate campaign victories with a prominent white square-ring sweep and make test launches show their goals first.
- **Players:** Single player.
- **Inspiration / Reference Games:** Existing CityBlocks combo celebration and mobile puzzle victory feedback.
- **Tone / Art Direction:** Existing slate/gold UI; white square rings matching the current combo effect. User explicitly selected this over colorful confetti.
- **Target Platform:** iOS, live bundle ID unchanged. Test This Level remains Editor tooling.
- **Screen Orientation / Resolution:** Portrait, actual gameplay canvas 393×852 reference; preserve existing prefab/scene CanvasScaler differences.
- **Render Pipeline:** URP-HighFidelity, Unity 6000.4.5f1.

# Game Mechanics
## Core Gameplay Loop
- Preserve placement/merge rules, objectives, settlement, score feedback, move limits, reward/account logic and ad policy. Victory feedback celebrates competence (SDT) and strengthens the reward aesthetic (MDA), without another reward grant or a new gameplay phase.
- Start the visual celebration when the win screen actually opens, after existing pending score/combo feedback has finished. Do not run it during loss screens or trigger it repeatedly from HUD refresh.
- Test This Level continues preparing a fresh run using its existing local-only test progress policy, but pauses at the objective start screen until PLAY. No automatic test launch, progression reset, reward claim or cloud call is part of implementation verification.
## Controls and Input Methods
- Preserve Legacy Input Manager, uGUI buttons and existing panel/button animation.
- Win VFX are decorative, non-interactive and do not impose a new input lock. NEXT/MENU stay available under existing guards; leaving the screen immediately clears all effects. Continue/retry/menu flows and same-board coin continuation remain unchanged.
- On an objective-first test launch, PLAY starts the existing tutorial if required; viewing objectives must not mark the tutorial complete or advance a queue/move.

# UI
```text
Win screen
┌─────────────────────────────────────┐
│        ↓  white square rings  ↓      │
│ → rings    [existing WIN card] rings ←│
│               [NEXT] [MENU]          │
│        ↑  white square rings  ↑      │
└─────────────────────────────────────┘
Layers: board → full-screen dim → ring sweep → existing card/buttons

Loss screens
board → full-screen dim → existing loss/continue/retry/menu interface

Test This Level
existing test preparation → objective START panel → explicit PLAY → tutorial/gameplay
```
- Four balanced edge emitters: top, bottom, left and right. Start large white hollow square rings just outside the viewport and move inward toward a perimeter framing the win card. Add smaller rotating square rings to make the celebration feel big and screen-wide, not merely a center pop or upward-only stream.
- Initial tuning: approximately 2 seconds, staggered edge waves, bounded pool around 32–48 smaller rings and 8–12 larger rings, ease-out movement, modest rotation and alpha fade. Tune against portrait previews; no indefinite loop or continuous particle allocation. White hollow centers and rear layering keep labels/buttons readable.
- Reuse the actual square ring texture `Assets/Prefabs/Cell/Square.png` referenced by the combo controller/LevelUpEffect, not confetti, unrelated art or a second celebration headline. Size/speed/spawn origins derive from the viewport, not hard-coded 1080-pixel distances on a 393-unit canvas.
- Add the same full-screen subtle dim treatment as combo/start: RGB (0.05, 0.04, 0.08), alpha 0.58, stretched first-child Image under each result root; fade with its existing CanvasGroup. Cover campaign `LevelWinPanel`, `LevelLossPanel`, and legacy Endless `LosePanel`, even if that last root is currently hidden by ShowLoss. Do not silently redesign result cards/buttons. `LevelUpPanel` is a milestone, not a win/loss screen, and is outside this requested backdrop scope.
- No duplicate dim layers on a single result root, no darkening of the foreground card by a frontmost overlay, and no residual dim/VFX after close, retry, Next/Menu or paid continue. Preserve the start objective badge Image.Type.Sliced and pixelsPerUnitMultiplier=8 follow-up.

# Key Asset & Context
- `Assets/Scripts/UI/LevelRulesUI.cs`: `ShowWin` and `ShowLoss` defer result presentation through `_deferredResult` while `game.HasPendingScoreFeedback`; current ShowWin opens `winPanel`, while ShowLoss hides `endlessLossPanel` and opens `lossPanel`. Integrate VFX at actual win presentation or through the win root's lifecycle, not before the deferred gate. Repeated ShowWin on an already-open screen must not restart it.
- New `Assets/Scripts/UI/WinCelebrationController.cs`: isolated, pooled uGUI ring sweep attached to the win root with explicit viewport/VFX container/ring texture references. Expose deterministic Trigger/Advance/Clear boundaries for isolated checks; use unscaled time, one trigger per opening, clean disable/destroy/close behavior. No score/combo game-event subscription, board effect instantiation or new audio.
- `Assets/Scripts/UI/ComboCelebrationController.cs` and `Assets/Prefabs/UI/ComboCelebrationOverlay.prefab`: read-only visual reference. Actual current effect uses white square rings, not the historical rubble/confetti plan. Reusing its whole controller would introduce headline, combo events, input blocking and board VFX, so use the same art/motion vocabulary in a win-specific presentation instead. Existing combo behavior remains intact.
- `Assets/Prefabs/UI/LevelRulesUI.prefab` and `Assets/Scenes/EndlessMode.unity`: update both explicitly because the live scene has local UI objects, not a current dependency on the standalone prefab. Add result backdrops and a win VFX container between backdrop and card. Preserve all serialized result/continue/menu/button bindings, card dimensions/styles and CanvasScaler configuration. Recovery copies and lighting data are untouched.
- `Assets/Scripts/UI/UIPanelAnimator.cs`: current lifecycle/fade/close reference; `SetAnimatedActive` does not re-enable an already-active root, except cancelling a closing animation. No global animator refactor. Stop VFX on dismissal request as well as disable, so a fast Next/Menu/close cannot leak a burst during exit.
- `Assets/Editor/SaveDataManagerWindow.cs`: contains `EditorTools.SaveDataEditorMenu.TestLevel`, not a separate SaveDataEditorMenu.cs. It validates and saves the definition, opens MainMenu, uses existing ResetPlayerToLevel, stores TestLevelOnPlayKey in SessionState and enters Play Mode. Its delayed EnteredPlayMode hook currently skips StartLevel if LevelFlow.IsLevelMode is already true; Level 1 may already have auto-entered the tutorial. Objective-first intent must be applied before initial session/UI binding or deliberately applied to that already-created matching session; do not depend on a late sceneLoaded subscriber running first.
- `Assets/Editor/LevelDefinitionEditor.cs`: Test This Level button calls the above helper; update only its explanatory copy if necessary.
- `Assets/Scripts/Gameplay/LevelFlow.cs`, `LevelSession.cs`, and `Assets/Scripts/UI/LevelRulesUI.cs`: introduce a narrowly scoped, one-shot objective-first launch option consumed by the test route. Preserve existing StartLevel(int), Initialize and Bind callers with compatible overloads/default behavior. Explicitly put the requested test session into start state before objective binding and defer automatic tutorial entry until PLAY. Do not change every normal launch, retry or Next to a new start-screen policy.
- Test-launch intent must survive existing reload settings through Editor SessionState, be tied to the exact selected level, be cleared after use/cancel/return to Edit Mode, and not bleed into ordinary play. Keep Editor-only intent wiring in Editor tooling or existing Editor-guarded sections; no package/platform define additions or new production test preferences.
- Existing focused checks: `Assets/Editor/Tests/StartPanelObjectiveUITests.cs`, `ComboCelebrationTests.cs`, `UIMotionConsistencyTests.cs`, `LevelObstacleTutorialTests.cs`. Add a bounded `WinCelebrationTests.cs` and focused launch-intent/tutorial checks where existing fixtures lack safe isolation. Do not run unrelated backend/purchase or real-save-mutating reset fixtures.
- Discovery used source reads and AssetDatabase dependencies: result/script changes affect the prefab, live scene and recovery references. Before implementation recheck dependencies for every changed asset and capture protected baselines. No changes yet beyond this plan.

# Implementation Steps
1. **Confirm exact current roots and test startup ordering.** Recheck actual live scene result roots, CanvasGroup/fade references, combo sprite import, editor TestLevel call chain and MainMenu first-tutorial auto-entry. Identify the earliest reliable one-shot intent handoff for both domain/scene reload settings without changing ordinary launch semantics. Capture protected baseline hashes and existing loaded-scene/dirty state. Dependencies: approval and current project.
2. **Implement the full win-only ring sweep.** Create WinCelebrationController with bounded pools, four edge origins and viewport-relative inward trajectories, large/small hollow rings, stagger/fade and explicit cleanup. Reuse existing ring texture. Ensure rendering behind card/buttons, no raycast targets and no second dim/headline or board gameplay effects. Dependencies: Step 1 visual/lifecycle inspection.
3. **Wire victory and defeat presentation in both assets.** Add one matching dim Image to each campaign win/loss and legacy Endless loss root; add/wire win VFX container/controller. If needed, integrate ShowWin/close cleanup in LevelRulesUI without bypassing result deferral or existing navigation/continue guards. Save scene/prefab edits sequentially before reload. Dependencies: Steps 1–2.
4. **Implement objective-first Test This Level launch.** Add scoped intent propagation across Editor tooling, LevelFlow/session initialization and LevelRulesUI start/tutorial decisions. Cover Level 1's already-auto-entered path and reload-off behavior; keep selected level identity, fresh-run policy and progression-sync pause intact. PLAY starts deferred tutorial/gameplay; cancellation clears intent. Keep all normal callers unchanged. Dependencies: Step 1 startup ordering and current start UI.
5. **One consolidated local verification and review stop.** Compile and run safe isolated ring/lifecycle/layout/backdrop/launch-policy fixtures, plus impacted objective/tutorial/navigation checks that do not touch real saves/services. Capture visual samples at entrance/peak/fade and several portrait sizes using local preview scenes. Verify protected hashes and both saved asset bindings. Update this existing plan with actual results, limitations and files changed, then stop. Dependencies: Steps 2–4.
- Execute as one meaningful connected UI/test-launch batch after approval, not tiny per-property steps. Approval does not authorize running Test This Level on the user's actual progress, native gameplay/spending tests, cloud actions, builds or deployment.

# Verification & Testing
- Win-only trigger after pending score/combo presentation; all four edges contribute visible inward-moving rings; correct viewport-relative bounds, stagger/fade and bounded pool reuse. Repeated ShowWin/Refresh cannot restart/reallocate; no endless loop or new blocking state.
- Peak/fade previews preserve title/NEXT/MENU readability; card remains foreground. Test 393×852, 320×568 and a tall portrait. Ring particles cannot intercept clicks. Close/reopen, fast Next/Menu, disable/destroy and scene transition leave no active rings or dangling generated resources.
- Every intended win/loss root has exactly one full-screen dim with correct RGB/alpha, first-child ordering and parent fade; no remaining dim after continue/retry/Menu/Next. ShowLoss's currently used path and dormant legacy Endless root both have valid authored backdrops. Preserve +5 same-board continue and all current button callbacks/costs/ad flags.
- Synthetic launch-intent tests cover selected-level identity, one-shot consumption/cancellation, fresh vs existing matching session, Level 1 tutorial auto-entry, reload on/off and no leakage into ordinary starts. Initial test state has startPanel visible, playPanel hidden, goals bound and no placement allowed until PLAY; tutorial has not advanced/been marked complete. PLAY begins the existing required tutorial exactly once. Verify policy locally without invoking real ResetPlayerToLevel or rewriting real progress.
- Ordinary campaign entry/Next/retry/resume/tutorial behavior unchanged except the explicit Editor test route. Preserved canonical objective targets, icons, start badge Sliced/PPU=8, move limits, saves, reward/account/ads/purchase history and progression sync restrictions.
- Compile and saved prefab/scene references valid; no missing scripts. Preserve current loaded-scene setup/dirty work. No automatic Play Mode retry of the previously stalled bootstrap; if runtime ordering cannot be proved by isolated checks, report that limitation and leave a manual user Test This Level check rather than claiming runtime success.
- No Monte Carlo/catalog sweeps, completed device-check reruns, purchases/spending, cloud requests/deployments, account switches/resets/deletion, production settings changes or builds/install/export.

## Implementation result — local batch completed / review stop
- Added `Assets/Scripts/UI/WinCelebrationController.cs`: white square-ring sweep from left/right/top/bottom with existing Square.png art, viewport-relative inward motion, 2-second stagger/fade and a reusable pool of 48 rings (8 large + 40 small). Pure decoration behind the win card; no raycasts, added headline, gameplay lock, audio, reward grant or combo subscription. Repeated ShowWin/Trigger during the same opening cannot restart it; finish hides all rings, and close/disable/Next/Menu clear immediately. Only the owned generated Sprite is released; source texture is retained.
- Updated `LevelRulesUI.cs` to reference/trigger the win controller after existing pending-score-feedback deferral and clear it for Next/Menu/modal-close requests. Existing navigation/ad/continue session guards and button actions unchanged. Authored `LevelRulesUI.prefab` and local `EndlessMode.unity` each now have one ResultBackdrop first child under LevelWinPanel, LevelLossPanel and legacy LosePanel: RGB (0.05,0.04,0.08), alpha .58, full viewport and existing parent CanvasGroup fade. WinRingSweep sits between dim and card. Milestone LevelUpPanel and all result card/button shapes remain unchanged.
- Objective-first Test This Level uses a separate exact-level Editor SessionState key, armed by `SaveDataEditorMenu.TestLevel` in `SaveDataManagerWindow.cs`. `LevelFlow.OnSceneLoaded` consumes it BEFORE `LevelSession.Initialize`, including MainMenu's automatic first-tutorial route, sets start state and exposes a transient presentation flag. Delayed test bookkeeping can erase its old key without losing the objective intent. LevelRulesUI.Bind defers automatic tutorial only for this explicit flag; PLAY clears the flag and starts the existing deferred tutorial once. Unused intent is cleared on EnteredEditMode; ordinary starts/Next/retry retain their existing semantics. SessionState survives reload settings; no new player preferences, package/settings or test infrastructure. LevelSession and LevelDefinitionEditor source needed no changes.
- Existing files changed: `Assets/Scripts/UI/LevelRulesUI.cs`, `Assets/Scripts/Gameplay/LevelFlow.cs`, `Assets/Editor/SaveDataManagerWindow.cs`, `Assets/Prefabs/UI/LevelRulesUI.prefab`, `Assets/Scenes/EndlessMode.unity`. Added WinCelebrationController and `Assets/Editor/Tests/WinCelebrationTests.cs` plus generated metadata.
- **Verification:** all C# edits compiled; 71 isolated win/backdrop/one-shot intent/source-order checks passed, plus 73 existing isolated start-objective regressions (144 total). Bounded pool, all four inward directions, repeat-trigger/no-restart, fade/clear, nonblocking rings, viewport-relative sizing at 393×852/320×568/430×932, authored layering/dim and exact-level/one-shot/first-level/cancel intent behavior checked. Tutorial/startup integration checked from source ordering, not by running a real level/reset or live SDK flow.
- **Visual:** local Editor preview snapshots at .35/.85/1.65 seconds inspected together; substantial white edge ring sweep, existing title and buttons readable, foreground card retained, effect fades. Captures remain in system temp as CityBlocks-Win-entrance/peak/fade.png. Temporary imported preview asset removed. No Play Mode entry/retry or native iPhone test.
- **Assets/preservation:** live result dim/controller/ring-art bindings verified, live scene clean/missing scripts=0. SHA-256 comparison: exactly five intended existing files changed; 3,846 baseline files unchanged including 11 actual persistent-data files, original start badge Sliced/PPU=8 source, original combo art/controller, levels, store offers, gameplay/reward/account code, MainMenu/recovery scenes, ProjectSettings and Packages. MainMenu remains loaded, clean and outside Play Mode; console errors=0. No account/cloud calls, real reset, simulations, spending, deployment/build/install.
- **Remaining manual verification:** actual Test This Level first frame/start-panel goals and PLAY→tutorial for both reload configurations; actual game-driven result opens/closes, fast Next/Menu/ad callbacks and native appearance/performance. Do not treat isolated intent/source-order checks as full scene/Play Mode tests. Local implementation complete; stop for user review.

## Objective introduction image banners — proposed replacement batch

This user-requested batch supersedes the earlier inline-icon start presentation only. Earlier implementation results remain historical evidence, not instructions to repeat those batches. No game assets have been edited for this proposal.

# Project Overview
- **Game Title:** CityBlocks.
- **High-Level Concept:** Single-player tower merge puzzle. Make the introduction explain each objective through a prominent image-backed banner with readable, explicit goal text.
- **Players:** Single player.
- **Inspiration / Reference Games:** Existing CityBlocks city art and rounded modal/button language; mobile puzzle objective introductions.
- **Tone / Art Direction:** Supplied city/block photography-style gameplay captures, existing rounded/beveled UI silhouette, high-contrast text over artwork.
- **Target Platform:** iOS; live bundle ID unchanged.
- **Screen Orientation / Resolution:** Portrait; actual gameplay canvas reference 393×852. Preserve existing CanvasScaler configurations.
- **Render Pipeline:** URP-HighFidelity, Unity 6000.4.5f1.

# Game Mechanics
## Core Gameplay Loop
Read objective banners → explicitly PLAY → existing drop/merge/clear gameplay. No objective semantics, scores, move budgets, level designs, rewards or transition policy changes. Recognizable art strengthens MDA aesthetics; explicit targets support SDT competence without adding mechanics.
## Controls and Input Methods
Legacy Input Manager and existing uGUI PLAY/RESUME/BACK actions remain unchanged. Banners are decorative and non-raycastable. Retain StartBackdrop, existing game-state input guards and UIPanelAnimator behavior. Do not force every campaign entry/tutorial route into a new start-screen policy.

# UI
**Confirmed choices:** Full-image banners with text, replacing inline icons; obstacle images vary randomly per new attempt and remain consistent during pause/resume.

```text
Existing StartPanel dim and modal
┌──────────────────────────────────┐
│ ╭──────────────────────────────╮ │
│ │ tower12.jpg + dark overlay   │ │
│ │ Reach Building Level 12      │ │
│ ╰──────────────────────────────╯ │
│ ╭──────────────────────────────╮ │
│ │ breakable variant + overlay  │ │
│ │ Destroy 4 Breakable Blocks   │ │
│ ╰──────────────────────────────╯ │
│ ╭──────────────────────────────╮ │
│ │ score.jpg + dark overlay     │ │
│ │ Score 2500 Points            │ │
│ ╰──────────────────────────────╯ │
│          [BACK] [PLAY]            │
└──────────────────────────────────┘
Endless: one score.jpg banner, “Endless Mode” / “Merge buildings and score as many points as you can.”
```

- One banner per valid authored objective, preserving order and resolved authoritative targets. Explicit text replaces numbered/symbol icons: `Reach Building Level N`, `Score N Points`, `Destroy N Breakable Blocks`, `Clear N Falling Unbreakable Blocks`. Existing target-count versus finite-remove-all calculations stay unchanged.
- ReachTower uses exactly `towerN.jpg` for levels 1–30, resolving prefab metadata/session target rather than the legacy integer when applicable. Missing/out-of-range tower artwork uses a neutral existing-style banner with explicit numeric text and a bounded diagnostic, never falsely depicts another tower or uses score art as tower art.
- Score and Endless both use `score.jpg`. Endless is a presentation-only banner, not a synthetic gameplay objective; compact HUD remains hidden for null definitions as before. A non-null campaign definition with zero valid objectives must not be mislabeled Endless.
- Obstacle art uses the corresponding pair only. Derive a stable pseudo-random variant from the already-random, persisted `LevelSession.AttemptId`, objective type and authored position using an explicit stable hash (not string.GetHashCode or UnityEngine.Random). Each new attempt gets a new random key; repeated choices on consecutive attempts are valid randomness. Rebind/pause/app relaunch reproduce the same art without modifying saves or consuming gameplay RNG. Tests without a session use a documented stable fallback key.
- Clip each image to the existing RoundedRect silhouette via standard uGUI Image + Mask, with a separate visible frame/edge treatment matching existing modal/button art. Do not modify the shared shape asset or button/modal geometry. Inspect shape alpha and bevel treatment first; if an added frame is required, author only a banner-local asset. RectMask2D alone cannot provide rounded clipping.
- Recommended hierarchy: Row → rounded mask Image/Mask → fill-cropped artwork Image and contrast overlay; readable TMP text and optional banner-local frame above. Bind explicit named/serialized references, not generic first Image lookups, because each row will now contain multiple Images. Keep child text inside padding and all decoration noninteractive.
- Preserve image aspect ratio using cover/fill crop rather than stretching or letterboxing; tune framing against the supplied images so relevant tower/block remains visible. Use dark translucent contrast treatment and existing font/material; avoid font/atlas/localization changes.
- Initial sizing: roughly 294-unit usable width at a 330-unit card, 90–104-unit banners, 10–12-unit gaps, 20–24-unit goal text with wrapping as required. Measure safe portrait height including 1.04 entrance overshoot, modal padding and buttons; reduce decorative height responsively before shrinking text to HUD size. A four-objective 320×568 layout must remain usable, not overflow. Existing controls/shapes/animations remain intact.
- Apply the requested banners to StartPanel's pause/RESUME use as well, retaining the attempt art. No win/loss/store/HUD redesign.

# Key Asset & Context
## Verified context
- `Recordings` is outside Assets and contains 35 JPGs directly, not subfolders: `tower1.jpg`–`tower30.jpg`, `breakable1.jpg`, `breakable2.jpg`, `fallingunbreakable1.jpg`, `fallingunbreakable2.jpg`, `score.jpg`; ignore `.DS_Store`. User authorizes moving these images into permanent assets.
- Permanent destination: `Assets/UI/ObjectiveBackgrounds/`, keeping filenames. Move the 35 supplied JPGs only; do not remove unrelated recordings/directories. Verify each imported image against source bytes before removing its old copy, and never overwrite a conflicting destination silently.
- `Assets/Scripts/UI/ObjectiveCardUI.cs`: shared start/HUD renderer with opt-in `_sentenceMode`, dynamic row cloning, target resolution, LayoutSentences, and HUD pulses. Start mode currently uses 56-unit icons and 76-unit rows. Scope the replacement to start mode; remove/hide old start inline symbols without deleting HUD assets.
- `Assets/Scripts/UI/LevelRulesUI.cs`: BindObjectiveCards binds both cards; InitializeEndlessMode currently binds null and hides objective content. Minimal explicit start-presentation context may be needed to distinguish Endless from an empty campaign definition. Preserve existing callers/handlers and deferred tutorial behavior.
- `Assets/Scripts/Gameplay/LevelSession.cs`: AttemptId already persists across relaunch and is newly randomized for fresh attempts. Read-only reference, not an intended edit.
- `Assets/Prefabs/UI/LevelRulesUI.prefab` and `Assets/Scenes/EndlessMode.unity` have independent authored layouts; update both explicitly and sequentially. Current start card uses RoundedRect; buttons are 130×48 with sliced sprite and PPU multiplier 8.
- `Assets/UI/FigmaImport/RoundedRect.png`: 512×512 Sprite, 16-unit borders, 100 PPU; shared by other UI. Read-only reusable silhouette reference. Do not assume its shape alone creates a visible bevel until inspected at banner size.
- Dedicated dependency tooling is unavailable; read-only AssetDatabase.GetDependencies supplied impact inspection. Recovery scene depends on shared prefab/scripts; never edit recovery or generated lighting assets. Recheck consumers of every changed asset before implementation.
## Intended files
- Move supplied images to `Assets/UI/ObjectiveBackgrounds/*.jpg` with Unity metadata; configure Sprite imports, no Read/Write, no mipmaps, suitable iOS compression and measured max texture size (typically 512–1024 for these banners).
- Modify `Assets/Scripts/UI/ObjectiveCardUI.cs` for start-only image mapping, stable attempt variants, explicit row references, crop/layout and Endless banner support.
- Modify `Assets/Scripts/UI/LevelRulesUI.cs` only if explicit Endless start context is necessary.
- Modify `Assets/Prefabs/UI/LevelRulesUI.prefab` and `Assets/Scenes/EndlessMode.unity` for image references/masks/overlay/text/frame and responsive layout.
- Modify `Assets/Editor/Tests/StartPanelObjectiveUITests.cs` to replace obsolete inline-icon expectations with stronger banner assertions while retaining authoritative-target, row/order, sizing and HUD coverage. Existing test harness uses preview scenes; do not add package/test framework dependencies.
- Prefer direct serialized sprite references on the start card with a small serializable level-to-sprite list and obstacle arrays; no new Resources folder, Addressables integration, runtime disk access or external image service. A new runtime script/asset catalog is unnecessary unless source constraints demonstrate otherwise.

# Implementation Steps
1. **Baseline and image/layout audit.** Record current loaded BannerBackgrounds scene and dirty state, inspect live scene/prefab start roots and all source image dimensions/composition, shape alpha/bevel, font, mask nesting and animation references. Capture protected file hashes and source JPG hashes; recheck dependencies/consumers. Dependencies: approval/current project.
2. **Move and import all 35 images.** Move to the named permanent folder with byte verification and collision checks; import sprites and tune resolution/compression without changing source image content. Inspect representative tower/obstacle/score crops and memory footprint. Dependencies: Step 1.
3. **Implement full start-only banner rendering.** Extend explicit row data and cloning, resolve exact tower images/score art, derive obstacle variants from stable attempt key, replace inline symbols with complete goal text, and support one Endless presentation banner without altering gameplay objectives/HUD. Update layout/crop on bind or size/target change, not every frame. If needed, minimally pass explicit mode from LevelRulesUI. Dependencies: Steps 1–2.
4. **Author both independent layouts.** Configure all image/mask/contrast/text/frame references, readable banner padding/height and compact Endless content in the prefab and live scene. Keep heading state, buttons, backdrop, event handlers, CanvasScaler and animations unchanged except necessary layout references. Save/edit files sequentially; do not save over pre-existing user changes or alter the loaded BannerBackgrounds scene. Dependencies: Step 3.
5. **Consolidated verification and review stop.** Compile, run isolated banner tests and impacted safe regressions once, inspect representative visual previews, validate saved references/source moves/protected hashes. Update this existing plan with actual results and limitations, then stop for user review. Dependencies: Steps 2–4.
- Execute this whole connected UI batch after approval, with one consolidated verification pass and review stop. No tiny field-by-field batches or parallel edits to the same file.

# Verification & Testing
- Exact artwork for all tower levels 1–30, canonical prefab target overriding old numeric field, exact score image for score/Endless, neutral out-of-range/missing-art fallback with readable target; no misleading tower substitutions.
- Both variants reachable for each obstacle type across synthetic attempt keys; same attempt/type/position keeps choice on rebind/pause/recreated UI; stable hash across relaunch by design, no gameplay RNG calls or save-schema changes. New attempts may legitimately repeat artwork.
- Text/targets for all four objective types, explicit and finite removal totals including queued pieces; mixed objectives, authored order, null/unsupported entries, one through four banners and dynamic cloned rows. No stale background, hidden old icon gaps or first-Image cloning bug.
- Endless has one score-art explanatory banner and retains PLAY/RESUME; null-definition HUD remains hidden, empty campaign is not treated as Endless. Existing gameplay state/tutorial/start/resume callbacks unchanged.
- Inspect actual rendered rounded corner clipping and frame/bevel, not merely Mask presence. Art must cover without distortion, overflow or black edge artifacts; important tower/block subject and text remain visible. Test mask nesting, parent fade and entrance overshoot.
- Local isolated visual previews at 393×852, 320×568, 393×700 and 430×932 for tower, each obstacle variant, score, four-goal and Endless layouts. No goal/button overlap, text truncation, clipping or excess empty space; all labels remain readable and buttons retain existing geometry.
- Compact HUD labels/icons/pulses unchanged; original icon/shape assets remain untouched. StartBackdrop continues shielding underlying input without blocking foreground controls; actual runtime touch/fade acceptance reported separately unless explicitly verified safely.
- All 35 destination JPGs match source hashes, import settings sensible for iOS, no missing sprites/scripts, both saved UI assets correctly wired. Verify no accidental duplicate art load infrastructure or retained source duplicates after successful move.
- Preserve loaded scene setup/user dirty work, all level content, gameplay/obstacle prefabs, account/purchase/save data, store/bundle contents, combo/win effects, recovery/lighting, Packages/ProjectSettings and live bundle ID.
- No Monte Carlo runs, Test This Level/reset on real progress, Play Mode bootstrap retry, spending/purchases, cloud calls/deployment, account reset/deletion, build/export/install or automatic device testing. Native appearance/performance remains a manual follow-up, not claimed by Editor previews.

## Objective image banner implementation result — completed local batch / review stop
- Moved all **35** supplied JPGs from Recordings to `Assets/UI/ObjectiveBackgrounds/`, preserving filenames and verifying source/destination bytes before deleting each original. All images are 3072×1024 source (3:1); imported as full-rect Sprites at max 1024, compressed, no mipmaps/read-write, clamp wrap. No image generation or source-art modifications.
- Updated start-only ObjectiveCardUI with explicit artwork references, exact tower1–tower30 mapping, score/Endless shared art, full objective wording, rounded image masks and a visible inset edge matching existing RoundedRect silhouette. Old start inline icons are hidden; original HUD icons/assets remain intact. Artwork fills with aspect-preserving cover crop; dark contrast overlay, white bold existing TMP text and responsive 20–22pt type keep goals readable.
- Obstacle variant choice uses a stable explicit hash of existing persisted randomized LevelSession.AttemptId plus objective type/authored position. New attempts vary; pause/rebind/relaunch reproduce the same variant without gameplay RNG calls, new saves/preferences or analytics. Consecutive attempts can legitimately repeat artwork. No-session previews have a stable fallback key.
- Endless uses a presentation-only score-art banner with explanation, not a gameplay objective. Empty non-null campaign definitions stay compact/hidden; null-definition HUD remains hidden. LevelRulesUI source/handlers did not need changes. Preserved start/tutorial entry policy, PLAY/RESUME/BACK, button geometry/style, backdrop, animations and CanvasScaler settings.
- Updated both independent authored layouts in `Assets/Prefabs/UI/LevelRulesUI.prefab` and `Assets/Scenes/EndlessMode.unity`; dynamic fourth-row clones map named artwork correctly rather than the first Image. Missing/out-of-range tower art shows a neutral banner and correct target with a bounded warning, never misleading replacement art.
- **Compile/tests:** final C# edits compiled. Final isolated StartPanelObjectiveUITests passed **174 checks** covering all 30 tower mappings, canonical prefab target, missing-art fallback, exact four goal phrases, removal source totals/target changes, 1–4 rows/cloning/rebind, stable variant hash/both choices, portrait bounds and crop aspect at 393×852/320×568/393×700/430×932, Endless versus empty campaign and unchanged HUD labels. First verification caught narrow four-row height overflow; widened text area and preserved 20pt minimum fixed it. Final test is completion evidence, not a cumulative check count. One expected synthetic tower100 warning; no compilation/console errors from completed implementation.
- **Visual:** captured 12 local isolated previews covering four portrait sizes, four-goal/Endless and both obstacle-art variants. Inspected full-size four-goal image and contact sheet including narrow four-goal, Endless, alternate breakable/falling backgrounds. Art is visibly clipped to rounded/beveled corners, aspect preserved, readable text and buttons clear. PNGs retained only in system temporary folder as `CityBlocks-Banner-*.png`; temporary imported review images removed.
- **Preservation:** final SHA-256 comparison found exactly **four** intended existing implementation files changed; **7,768** baseline files unchanged, none missing, including protected levels/gameplay/obstacle/store/recovery/lighting/settings/packages/player-data. This plan's completion note is additional documentation written after that comparison. All 35 destination files present, no Recordings JPG duplicates remain. Saved live scene has 3 template masks and 30 tower references, missing scripts=0, EventSystems=1, scene clean, Editor outside Play Mode.
- **Environment:** actual editor had EndlessMode loaded at implementation baseline, not the earlier BannerBackgrounds snapshot; preserved actual scene setup. Script field additions dirtied the scene; a temporary save-as-copy comparison proved the only unsaved differences were the 22 new default banner serialized fields before saving authored changes. No user work discarded.
- **Remaining manual checks:** native iPhone art sharpness/performance, actual PLAY/RESUME/BACK/touch shielding and fade transitions, and cross-app-relaunch banner consistency through real session flow. Hash/isolated layout checks are not a runtime/device pass. No Play Mode/services, real reset, simulation, purchase/spend, build/export/deployment/install or account action performed. Local batch complete; stop for user visual review.

## Design notes referenced by the steps
- **Sign-in order (Steps 15–17):**cached session token → `SignInAnonymouslyAsync()` restores it silently (works for any linked account) · otherwise Game Center: `GKLocalPlayer.Authenticate()` → `FetchItems()` → `SignInWithAppleGameCenterAsync(signature, teamPlayerId, publicKeyUrl, salt, timestamp)` · otherwise the fallback panel: `SignInWithAppleAsync(idToken)` or `SignInAnonymouslyAsync()`. On a new device, signing in with the same Game Center/Apple ID returns the same `PlayerId`, so the cloud snapshot restores everything.
- **Connectivity (Steps 24, 26, 29, 37) — option B, no heartbeat:** online = reachable + signed in + last cloud call succeeded. Checked on launch, resume, reachability change and right before store / power-up use; retried every 30 s while offline. Offline → power-ups, coins, continues and store lock instantly; levels stay playable and progress / coin awards upload when back online. Launch / resume also refreshes the wallet (`Bootstrap`) and asks Unity IAP for unfinished purchases.
- **Analytics while offline (Steps 4–11):** gameplay events are still recorded offline; the UGS SDK caches them and uploads on reconnect, with `is_online=0` so offline play can be analysed separately.
- **Server-confirmed spends (Steps 26, 43):** the button shows busy and input is locked during the call, with a 3 s timeout. Balances only change on the server, so a timeout never double-charges; idempotency keys (`useId`, `attemptId`+`continueIndex`) are stored in Protected `processed_ops` (ring buffer of the last 500).
- **Merge rules (Step 31):** `highestUnlockedLevel = max`, `completedLevels = union`, records = max; progress never goes down. Legacy wallet migration is capped server-side (for example ≤ 50 of each power-up).
- **No-ads offline (Step 39):** a PlayerPrefs flag is kept as an offline cache so ads stay off without a connection.
- **UI export rendering (Steps 49–51):** the root Canvas temporarily switches to `ScreenSpaceCamera` with an export camera → 1290x2796 `RenderTexture` → `ReadPixels`/`EncodeToPNG`. Components are cropped using `RectTransformUtility` on transparent backgrounds. SVG: a `<g id=GameObjectName>` per node; `Image` → embedded base64 `<image>` (9-slice baked at size) or `<rect>`; `TMP_Text` → `<text>`; masks → `<clipPath>`. Output layout:
  ```
  ~/Desktop/CityBlocks_UI_Export_<yyyyMMdd_HHmm>/
    Screens/PNG/<Scene>__<State>.png
    Screens/SVG/<Scene>__<State>.svg
    Components/Buttons/<Name>__normal.png, __disabled.png
    Components/Icons/<SpriteName>.png
    manifest.json      (screens, element tree, rects in px & pt, colors, font refs)
    README_Figma.md    (drag Screens/SVG into a Figma page; frames are 393x852pt @3x; fonts to install)
  ```

---

# Verification & Testing

## Automated (EditMode, `Assets/Editor/Tests/`)
- `LevelAnalyticsTests`: every public `LevelAnalytics` method emits the expected name/params through `EventRecorded` (guards analytics taxonomy).
- `LevelSessionAnalyticsTests` (rev. 2): drives `LevelSession` through start → restart → fail → continue → win and asserts the exact event order, shared `attempt_id`, `continues_used`, and that a resumed run fires `level_resume` (not a second `level_start`).
- `SessionTrackerTests` (rev. 2): first launch → `is_first_launch=1`; background < 5 min → no new session; > 5 min → `session_number` + 1.
- `ProgressMergeTests`: local vs cloud merge (max unlocked, union completed, record max, never downgrades).
- `ContinueCostTests`: escalating cost by `continueIndex`, insufficient-coins path.
- `OfflineGatingTests`: with `ConnectivityService` forced offline, `PowerUpStore.TryUse`/`BuyContinue`/`RequestPurchase` all refuse and emit `booster_blocked_offline`.
- `PendingResultsQueueTests`: results persist across reload of `LevelProgressStore` and flush exactly once (idempotent `attemptId`).
- Cloud Code `CityBlocks.Tests` (NUnit, .NET 9): idempotency of `SubmitLevelResult`/`UsePowerUp`/`BuyContinue`, reward amounts, migration caps.
- `UIExportSmokeTest`: runs exporter on 2 states into a temp folder; asserts PNG dimensions 1290x2796 and SVG parses as XML with named `<g>` nodes.

## Manual device checks (TestFlight, Sandbox Apple ID)
1. Fresh install with Game Center signed in → no sign-in UI, banner only, `sign_in(method=gamecenter,is_new_player=1)`, welcome grant visible.
2. Fresh install with Game Center signed out → fallback screen; Sign in with Apple works; Guest works; later link from Settings.
3. Second device, same Game Center/Apple ID → identical level progress, Endless record, coins, power-ups, no-ads.
4. Purchase each bundle in Sandbox → balance updates only after Economy redemption; kill app mid-purchase → relaunch → Unity IAP redelivery / `FetchPurchases` completes grant exactly once.
5. No-ads: buy, reinstall, Restore Purchases → ads stay off; offline after owning → ads still off.
6. Fail a level with enough coins → explicit server-confirmed +5 moves on same board; insufficient coins → Store. Costs remain provisional until reviewed. Purchasing an IAP only credits its rewards; never auto-spends coins or resumes the run. Legacy coin-only packs remain deferred.
7. Airplane mode: levels & Endless playable; power-up buttons locked with toast; continue/store show offline banner; win offline → coins appear after reconnect (queued result).
8. Delete Account → server acknowledges request; only the requesting owner's local progress is cleared and the user signs out; UI says Deletion requested. Developer fulfils account AND associated game-data removal manually within 3 days. Next launch must not silently create a new account or re-upload the closed owner's saves; Start fresh is explicit. Actual SDK local closure remains unverified, and no new destructive device test is authorized by this checklist.
9. UGS Analytics Event Browser shows all events from checks 1–8 with correct params. Crash reporting is out of scope; no forced crash/symbol-upload gate.
10. Retention funnel check (after Step 11, again at launch): in the Data Explorer, build `session_start → level_select → level_start → level_complete` and `level_fail → continue_offered → continue_purchased` funnels and confirm numbers are plausible for a 1-day TestFlight group; level 1–10 win rate and restart rate can be charted per level from `attempt_id`.
11. Wallet refresh: change a player's coin balance in the Dashboard → the game shows it after backgrounding and resuming; airplane mode during a purchase → grant arrives once after reconnect.
12. Run **Tools ▸ CityBlocks ▸ Export UI to Desktop** → folder appears on Desktop with all ≈30 screen PNGs/SVGs, component PNGs, manifest; drag SVGs into Figma → editable named layers.

## Edge cases
- Token expiry mid-session (`Expired` → auto refresh; `SignInFailed` → offline mode, not crash).
- `AccountAlreadyLinked` when linking Apple ID used by another player → clear choice dialog.
- Clock manipulation on daily reward (server time wins).
- Duplicate transaction redelivery (Economy + `processed_ops` dedupe).
- Continue tapped twice quickly (button busy lock + server idempotency by `continueIndex`).
- Cold-start latency of Cloud Code (~first call after 15 min idle) → spinner, 3 s timeout → treat as temporarily offline for that action, never charge twice.
- Resumed level run after relaunch must not double-count `level_start` (Step 7 `level_resume`).
- Events fired before `CloudBootstrap.Ready` (e.g. `session_start` on cold start) are buffered, not dropped.

## Build checks
- iOS build succeeds; Xcode project contains Game Center, Sign in with Apple, In-App Purchase capabilities.
- No Firebase references remain (`rg -i "firebase" Assets` → empty).
- Deployment Window: `.ccmr`, `.rc`, `.ac`, Economy files deploy with no errors to `development`.

## Risks / open items to confirm during implementation
- **StoreKit 2 receipt ↔ Economy Apple redemption compatibility** (Step 35 spike; Cloud Code JWS fallback ready).
- **UGS Analytics consent API:** Step 46 migration is implemented: Editor uses SDK Start/StopDataCollection; iOS `ENABLE_UNITY_CONSENT` uses EndUserConsent AnalyticsIntent while preserving AdsIntent. Remaining device verification is scoped separately; do not redo the migration.
- Exact Economy/Analytics package versions compatible with Unity 6000.4.5f1.
- Apple plugin build (Apple's unityplugins require building tarballs on macOS with Xcode).
- UGS Analytics consent requirements per region (GDPR/PIPL) — consent prompt behavior to be confirmed with legal.
- Fonts in SVG export: Figma substitutes missing fonts; README lists the TMP source fonts to install.

---

## Welcome Reward after Level 5 and daily Store shortcut — scoped implementation batch

# Project Overview
- **Game Title:** City Blocks
- **High-Level Concept:** Single-player campaign merge puzzles and Endless play, with a one-time milestone reward on returning to the campaign hub.
- **Players:** Single player.
- **Inspiration / Reference Games:** Match City Blocks' existing Daily Login Rewards presentation; no external visual reference required.
- **Tone / Art Direction:** Existing dark-slate and gold reward UI, coin icon, and panel motion; no redesign.
- **Target Platform:** iOS (Unity 6000.4.5f1).
- **Screen Orientation / Resolution:** Portrait; preserve existing Canvas scaling and safe-area conventions.
- **Render Pipeline:** URP-HighFidelity.

# Game Mechanics
## Core Gameplay Loop
- Complete **player-facing campaign Level 5**, then return to `MainMenu` and see **Welcome Reward — 500 coins**. Verified catalog order: position 5 = `Level005.asset`, stable ID **6**; stable ID **5** is position 4. Position 5 already returns to Main Menu after completion. Do not change levels, exit routes, ads, or the existing separate 50-coin first-win reward.
- Use the same durable eligibility rule for all accounts: an applied Level 5 first-win receipt in the signed-in account's protected server journal and no completed Welcome Reward claim. This includes existing qualifying accounts without migration, a cutoff date, or another tracking system. Eligibility can arrive after the normal level reward queue flushes or after reconnect; an unlock number, local save, or loss alone does not qualify.
- **Claim** credits 500 coins once and closes the popup. Per the user's choice, **Get More** uses the same claim and opens the existing in-game Store only after server confirmation and wallet refresh. No purchase or spend is initiated. Close/dismiss without claiming leaves the reward available on a future menu visit; no repeated popup in the same visit after manual dismissal.
- Daily Login **Get More** opens the same Store after the normal daily reward is confirmed; if the reward is pending/unavailable, retain the existing Retry flow and do not treat navigation as a grant. Preserve daily auto-claim, schedule, streak, collect/close behavior, and popup telemetry semantics.

## Controls and Input Methods
- Existing uGUI Button/EventSystem touch interactions with the Legacy Input Manager. Claim is the primary action; Get More is secondary. Retain any supported close/back behavior and add no new bindings. Use a single in-flight action for the two Welcome buttons.

# UI
```
Welcome Reward                 Daily Login (existing)
   [coin] 500 coins               [existing 7-day track]
   [ Claim ] [ Get More ]         [ Collect ] [ Get More ]
   [status if needed]             [existing status]
```
- Use existing button and coin styling, dark overlay, and `UIPanelAnimator`. Fit both action rows to the smallest supported portrait layout without clipping or shrinking the existing Daily track. Do not edit Store offers, cards, layout, or purchase behavior.
- Only one auto-popup owns the menu at a time. Let the Welcome Reward take precedence when its eligibility is ready and the menu is free; don't interrupt Daily Login, sign-in/recovery, or the Store if already open. Defer Daily Login during Welcome Reward or Store and resume the normal check when the menu is free. Keep the first-launch tutorial redirect unchanged. Use the same Store access guard as the main Store button; if the claim succeeds but opening/refreshing fails, report the real state and allow retrying navigation or refreshing without crediting again.

# Key Asset & Context
| Asset | Change |
|---|---|
| `Assets/Scenes/MainMenu.unity`, new `Assets/Prefabs/UI/WelcomeReward.prefab`, new `Assets/Scripts/UI/WelcomeRewardUI.cs` | Add an initially hidden reward panel to the existing menu Canvas, backed by the confirmed account-specific state. Wire existing Store and panel animation. |
| `Assets/Prefabs/UI/DailyLoginRewards.prefab`, `Assets/Scripts/UI/DailyLoginStreakUI.cs` | Add and wire the secondary action next to Collect/Retry. Apply start/reconnect/resume and async completion guards so Daily cannot take over the Store or Welcome popup. |
| `Assets/Scripts/UI/StoreScreen.cs`, `StoreMenuButton.cs`, `SignInPanel.cs` | Reuse the Store's idempotent open behavior (`OpenDailySpecial` already delegates to it), with explicit access/availability and a way to tell whether the Store is showing. Leave the main button toggle behavior unchanged. Touch sign-in code only if needed for mutual exclusion. |
| `Assets/Scripts/Services/CloudFunctions.cs`, `LevelWinRewardQueue.cs`, `PlayerWallet.cs` | Add typed status/claim calls and reuse the queue's report, sign-in/reconnect events, and `RefreshAfterMutationAsync`; do not replace the ordinary queue or wallet. Keep response handling bound to owner, session revision, environment, and active menu lifetime. |
| `CityBlocksCCM/CityBlocks/LevelRewardsModule.cs`, proposed `WelcomeRewardClaim.cs`, `PowerUpUse.cs` (`PowerUpJournal`) | Add status/claim operations to existing `CityBlocks` module and store a distinct one-time receipt in the existing protected journal. Do not reuse or alter the Bootstrap welcome marker, standard level receipt, daily reward, or store starter entitlement. |
| `Assets/Editor/Tests/` and `CityBlocksCCM/CityBlocks.Tests/` | Add focused tests using fakes/isolated fixtures. Do not touch real player state. |

Dependency review: `MainMenu` references `DailyLoginRewards` and `StoreOffersWindow`; the Store prefab is also used in LevelRules and Endless, so leave that prefab unchanged. Recovery scene copies are not edit targets. `LevelSession.Complete` already persists progress and enqueues by stable ID; keep that path intact.

# Implementation Steps
1. **Add server-authoritative claim and status.** In `LevelRewardsModule.cs` and `WelcomeRewardClaim.cs`, validate the signed-in caller and account lifecycle, require applied stable-ID-6 receipt, and choose the fixed 500 `COINS` grant server-side. Extend `PowerUpJournal` compatibly with a nullable, unpruned milestone receipt. Reuse the existing journal write-lock/mutation fence: reserve before incrementing, finalize only after confirmation, and never blindly re-credit when the result is uncertain. Status reads are non-mutating; replay returns already claimed without a new grant or historical wallet override. Pending ambiguity remains pending until authoritative recovery; never mark a lost response as safe to retry an increment. **Dependencies:** Existing `CityBlocks` module, protected journal, Level 5 reward receipt, Economy currency and lifecycle guard.
2. **Wire client and Main Menu.** Add typed status and claim adapters to `CloudFunctions.cs`, and build `WelcomeRewardUI`/prefab. Check on Main Menu entry and recheck on relevant receipt/session/network changes with bounded requests. Both actions share one claim; Get More then waits for same-session wallet refresh and opens the assigned existing Store using its non-toggle open route. Keep the dialog recoverable if the Store cannot open. Suppress stale callbacks and never locally increment the wallet. **Dependencies:** Step 1 contract, `PlayerWallet`, `LevelWinRewardQueue`, existing main-menu Canvas and Store access.
3. **Add Daily Login shortcut and verify as one batch.** Edit `DailyLoginRewards.prefab` and `DailyLoginStreakUI.cs` to add Get More next to Collect. Use the same Store navigation and modal handoff; preserve auto-claim and no-grant preview behavior. Keep all unrelated offers, ads, account recovery, and deletion behavior unchanged. Compile and run the consolidated local check below, then stop for review. **Dependencies:** Step 2 Store handoff and current Daily Login prefab. Implement locally only; module deployment, live checks, purchases, device installs, and iOS export/build require separate approval. Production functionality requires the matching updated module; absent endpoint must not block ordinary gameplay or Daily Login.

# Verification & Testing
- Backend fixtures: no eligibility on stable ID 5 alone, no/pending first-win receipt, existing vs new qualifying receipt, exactly +500 once, no extra grant under replay/concurrent taps or across devices, preserved other journal fields, no mutation for a closed account, and pending/lost responses without a second increment. Confirm the regular 50-coin level reward is unchanged.
- Unity EditMode/fake transport: confirm catalog position-to-ID mapping; Claim closes on success; Get More claims first, refreshes wallet, and opens Store once even on rapid taps; retry/already-claimed never double-credits; offline, refresh failure, existing Store visibility, missing Store binding, account switch, scene unload, and expired callback do not produce an incorrect grant or navigation. Verify Daily Login grant/streak/preview unchanged, only one popup visible, and Store close returns to the normal menu without auto-purchase.
- Serialized scene / portrait check: new prefab and both action rows, button binding, safe-area fit, no missing scripts, clean compile. If later approved, use an isolated development account for a real Level 5 → Main Menu → Get More pass and verify +500 once, updated Store wallet, and no recurrence after relaunch. No live credentials or purchases needed for the local pass.

---

## Revision — Award each completed campaign attempt; track first wins separately

This revises the first-win-only *payout* rule in Steps 25b–25d and the draft replay/first-clear amounts in the original economy table. For the updated client, the same rule applies in development and production: each distinct completed campaign attempt earns the configured level bundle; first win is recorded once per account and stable level ID, not used to price or gate that bundle. Resending the same completed attempt is a retry, not another win. Keep historical decisions and completed checkpoint notes above as history. No deployment is authorized by this plan.

# Project Overview
- **Game Title:** CityBlocks
- **High-Level Concept:** A city-tower merge puzzle with a linear campaign and a separate Endless mode.
- **Players:** Single player, with cloud account progress and wallet.
- **Inspiration / Reference Games:** Existing CityBlocks campaign; original plan references 2048 / Merge Towers.
- **Tone / Art Direction:** Existing stylized city and slate/gold UI; no redesign.
- **Target Platform:** iOS.
- **Screen Orientation / Resolution:** Portrait; existing 393×852 Canvas reference.
- **Render Pipeline:** URP-HighFidelity.

# Game Mechanics
## Core Gameplay Loop
- Play or resume the current campaign attempt, meet objectives, persist completion, queue the configured reward, and advance. Losses and quits grant nothing. A separately started attempt can win and receive the configured reward again without a cloud eligibility reset. Normal players do not get a replay feature. Do not change reward amounts, introduce a replay rate, or alter Endless, Daily Login, purchases, or account recovery/deletion.
- Preserve local `completedLevels` and the account's first applied level receipt by stable ID, including legacy and zero-bundle records. Later wins leave that first record unchanged; the separate 500-coin Welcome Reward still unlocks from an applied stable-ID-6 record and pays only once. Existing win analytics still report each completed attempt; do not misclassify a queue retry as another win or grant.

## Controls and Input Methods
- Existing tap-to-drop and uGUI navigation on Legacy Input. No new controls or player replay button. Keep retry-after-loss, valid active-run resume, and existing ad/menu rules.

# UI
```text
[Existing win title]
[Existing reward tiles — confirmed rewards for this attempt only]
[CONTINUE — existing next-level or menu route]
```
- No scene/prefab/layout restyling. The main menu continues to surface only the campaign entry. The current button can label a completed frontier `Done` while remaining interactable, and a last-level Continue can lack a successor. Verify real UI routes; close reachable completed-level starts (including the completed final level) without blocking valid in-progress saves or the existing Editor level-test setup. At campaign end route Continue back to the menu; keep the completed main-menu entry non-interactable when nothing remains to play. Do not add a reward-history gate to progression or a progression-history gate to payouts.

# Key Asset & Context
- Client: `Assets/Scripts/Gameplay/LevelSession.cs`, `Assets/Scripts/Services/LevelWinRewardQueue.cs`, `CloudFunctions.cs`, `LevelWinRewardResult.cs`, `Assets/Scripts/UI/LevelRulesUI.cs`, and `WelcomeRewardUI.cs` if its notification subscriber needs adapting. The existing session has a persisted `AttemptId`; the current queue and reward modal correlate by level alone. Review `LevelButton_MainMenu.cs`, `LevelFlow.cs` and catalog progress tests for the terminal UI edge; keep lower-level selection available to authorized test tooling.
- Server: `CityBlocksCCM/CityBlocks/LevelRewardsModule.cs`, `LevelRewardClaim.cs`, `LevelRewardReceipt.cs`, `PowerUpUse.cs` (shared protected journal/mutation fence), `WelcomeRewardClaim.cs`, and `RewardCatalogModule.cs`. The server chooses amounts from the deployed catalog and currently trusts the client that a win occurred; the UI does not prove a server claim is legitimate. Keep the legacy endpoint and existing catalog/serialized authoring shape for compatibility; document legacy `firstWinOnly` schema terminology and expose the new endpoint's per-attempt policy explicitly rather than relabeling old behavior or rewriting level assets.
- Editor/test: `Assets/Editor/SaveDataManagerWindow.cs`, `LevelRewardResetAdmin.cs` (legacy development-only path; no longer necessary for the new test loop), `Assets/Editor/Tests/LevelWinRewardQueueTests.cs`, `WinCelebrationTests.cs`, `LevelCatalogProgressTests.cs`, and `CityBlocksCCM/CityBlocks.Tests/LevelRewardClaimTests.cs` plus relevant welcome/fence fixtures. Inspect/reset-test compatibility; if retaining legacy reset, constrain it so it cannot erase new attempt receipts, first-win history for the new flow, or pending operations. Do not run a reset.

# Implementation Steps
1. **Add a versioned per-attempt Cloud Code claim.** Keep legacy `AwardLevelRewards(levelNumber)` for existing builds and pre-upgrade pending entries. The new endpoint accepts stable level ID and normalized persisted attempt ID, verifies catalog and signed-in/account lifecycle state, and accepts no grant amounts. Use the current shared protected journal and write lock: recognize an existing attempt receipt before starting mutations; refuse an attempt ID reused with a different level for that account; reserve and freeze the bundle; increment only after reservation; finalize once credit is confirmed. Same-attempt applied retries return `already_claimed` without fresh amounts; ambiguous partial writes remain pending for authoritative recovery, never blind re-credit. Store the new receipts compatibly without overwriting the earliest applied first-win record, and recognize existing legacy records for first-win and Welcome eligibility. Ensure all writers see pending receipts and cannot discard attempt identifiers; verify journal size under expected campaign/QA load and fail closed on capacity rather than pruning dedupe keys and paying them again. **Dependencies:** existing protected Cloud Save journal, Economy, server catalog, legacy claim and lifecycle guard.
2. **Connect completion, durable queue and win UI.** Guard duplicate session completion; persist the stable level/attempt claim for offline delivery and key new queue entries by attempt plus account/environment, preserving established first-install offline ownership behavior and session checks. Limit an old queue entry with no attempt ID to the legacy endpoint; do not synthesize a new payout ID or fall back from an already-started new claim to a legacy claim. Review the save/enqueue crash window so a saved completion does not strand an unsent reward. Correlate the result to the exact win modal attempt, refresh the authoritative wallet, and retain Queue → Welcome eligibility recheck. Keep progression/navigation usable while a reward is pending and never fabricate a success or grant indicator. Verify and close any reachable completed-level campaign entry as described above. Document that the test workflow needs only a fresh attempt, not a claim reset or service-account key. **Dependencies:** Step 1, `LevelSession.AttemptId`, progress save, existing wallet and UI routes.
3. **Verify as one local batch, then stop for review.** Compile client and module; run focused tests below without cloud/player mutations. Report the exact remaining trust boundary: a distinct client-provided ID deduplicates retries, but does not authenticate a new completed run, and removing the server's per-level cap increases the risk of unauthorized wallet credits. Before production, resolve how the server will distinguish legitimate wins from unverified requests, including how that interacts with offline wins; do not treat the UI or UUID format as verification. Roll out the compatible module before the updated client; development deployment/live verification requires separate approval. Production remains on hold until the user confirms the development build is ready to ship and approves release scope. **Dependencies:** Steps 1–2 and approval for any live step.

# Verification & Testing
- Cloud Code fixtures: first win recorded once; two distinct wins on the same stable ID each credit the unchanged bundle; same attempt after restart, concurrent requests, wallet-refresh retry, or lost response never increments twice; ID/level mismatch, invalid catalog ID, closed account, pending conflicting mutation, and ambiguous partial Economy grants fail safely. Confirm zero-bundle first completion records eligibility, old receipts and pending entries retain their meaning, and Welcome Reward remains exactly once for stable ID 6. Run `dotnet test` against the CityBlocks test project and verify the module builds locally.
- Unity EditMode/fake transport: two attempts on one level survive reload/offline flush independently; duplicate enqueue uses the existing attempt; legacy requests retain their old route; stale/account/environment-mismatched results do not refresh or paint the wrong modal. Check failed/retried levels, last-level victory, completed main-menu entry, valid resume, and test setup that deliberately starts a fresh attempt. Compile and check console. No Monte Carlo, iOS build/install, real purchases, player reset, or cloud deployment in this batch.
- After separate development approval, use an isolated test account to win the same requested test level twice through the Editor setup with no cloud reset. Verify two balance deltas, one first-win record, no extra delta on a same-attempt retry, and no replay entry in ordinary campaign UI.

---

## Player Reset Tool — first-time entry on the current development player

# Project Overview
- **Game Title:** CityBlocks.
- **High-Level Concept:** Campaign merge puzzles with a recurring win reward and a one-time Welcome Reward. The Editor reset should recreate the first-time entry state for a selected campaign level, not just jump to it.
- **Players:** Single player; use the current development account as selected by the user.
- **Inspiration / Reference Games:** Actual CityBlocks campaign progression and existing win reward tiles.
- **Tone / Art Direction:** Existing uGUI portrait UI; no redesign.
- **Target Platform:** iOS; the reset controls are Unity Editor only.
- **Screen Orientation / Resolution:** Portrait, existing Canvas scaling.
- **Render Pipeline:** URP-HighFidelity.

# Game Mechanics
## Core Gameplay Loop
- Fresh setup reconstructs a deterministic, no-spend campaign path immediately before the target. Mark actual prior catalog IDs complete; clear the target and later completion, active runs, checkpoints, saved tutorial state for target and later levels, queued mutations/caches, and old test booster/reward state. Use the correct new-player/pre-entry account baseline and mandatory campaign grants; do not carry over unrelated prior inventory, replay optional streak history, or guess how a hypothetical player spent coins. Make daily state clean and eligible under normal gating; if a first daily reward grants Delete, attribute it separately rather than suppressing it or counting it as Welcome.
- Reset to player-facing Level 5 (stable ID 6): no Welcome claim or qualifying target completion yet. Win Level 5, return to Main Menu and claim the real server's +500 Coins and +1 Level Up, then verify the boost is available entering player-facing Level 6 (stable ID 103). Reset directly to Level 6 means the campaign milestone is already passed and its Welcome bundle is included exactly once in the reconstructed entry state, not silently skipped or granted a second time. Level 6's own asset has no booster payout; do not change puzzle balance or give an unconditional extra Level Up on load.
- Local-only progress jump remains explicitly named as such for existing authoring workflows. Neither operation is an account deletion or production reset.

## Controls and Input Methods
- Existing Editor IMGUI controls and game touch/Legacy Input controls; no new game input. The fresh reset requires confirmation, stopped Play Mode and no other active test clients.

# UI
```text
Player Reset Tool
  Target campaign level [5]    Stable ID: 6
  Development player [resolved account]    [credentials, not saved]
  [Reset to Level 5 as First-Time Player…]   [Jump to Level 5 (Progress Only)]
  [Validation / reset / verification result]
```
- Confirmation identifies the verified development player, target and data categories being replaced. Keep existing Welcome win-style layout and Claim/Get More semantics. Give an actionable development version mismatch message when the backend cannot support the chosen fixture, instead of presenting misleading success.

# Key Asset & Context
- `Assets/Editor/SaveDataManagerWindow.cs`, `FullPlayerTestReset.cs`, `LevelRewardResetAdmin.cs`, `Assets/Editor/Tests/FullPlayerTestResetTests.cs`, `LevelRewardResetTests.cs`, `LevelCatalogProgressTests.cs`: current reset/jump and safety fixtures. The ordinary jump pauses cloud progress sync but does not reset Economy or the protected Welcome/daily journal; legacy reward reset is not a complete checkpoint.
- `Assets/Scripts/Services/CloudProgressSync.cs`, `PlayerWallet.cs`, `LevelWinRewardQueue.cs`, `CloudDailyRewards.cs`; `Assets/Scripts/Gameplay/LevelProgressData.cs`, `PowerUpStore.cs`; `Assets/Scripts/UI/WelcomeRewardUI.cs`, `DailyLoginStreakUI.cs`, `LevelRulesUI.cs`: trace ownership, caches, reward ordering and Level 6 HUD. Avoid routine runtime behavior edits unless a verified bug requires one. Verify local and deployed Day 1 rules; checked-in schedule includes Delete on Day 1. Current logs establish development, local jump and an applied stable-ID-6 win, not the actual source of the observed Delete.
- `CityBlocksCCM/CityBlocks/WelcomeRewardClaim.cs`, `LevelRewardsModule.cs`, `RewardCatalog.cs`, `Assets/CloudCode/CityBlocks.ccmr`: the locally implemented two-grant Welcome bundle was not deployed in the preceding work. An older module can return an empty offer; the client intentionally renders the older 500-coin-only tile. Keep the server authoritative and do not fake a booster by just changing a label.

# Implementation Steps
1. **Define the checkpoint from real rules.** Verify bootstrap balances, catalog position-to-ID mapping, required prior win bundles and tutorial/active-run persistence; reconcile local catalog vs deployed contract before mutating. Build a pure target-state planner for Levels 1, 5, 6 and later without synthesizing repeated wins, optional spend, or old ad/purchase state. Reuse source-of-truth reward amounts and fail if they cannot be verified rather than inventing seed values. **Dependencies:** catalog, deployed bundle contract, Economy IDs, protected-journal schema and local save schema.
2. **Implement one reviewable Editor-only reset batch.** Wire fresh reset as the main explicit confirmed action, with jump separate. Extend the existing admin/trusted development-only path to replace scoped progression, gameplay balances and gameplay reward history on the selected current development player. Preserve auth/provider links, Apple purchase/anti-replay evidence, account lifecycle/ownership, consent, unrelated keys and established No Ads ownership; do not run broad delete-all or add a player-callable reset endpoint. Preflight scopes, target, authoritative pending operations and unexpected state; refuse unsafe/reset-in-flight cases. Use the existing reservation/write-lock pattern, deterministic absolute writes and readback, retain a retryable reset marker on a partial failure, and don't claim transactionality. Clear scoped local test queues and stale caches only after cloud readback; prevent stale sync or owner changes from restoring previous state, verify a fresh wallet and progression on next Play, and keep the progress-only path intact. **Dependencies:** Step 1, existing development admin/trusted APIs, cloud/local owner guards and reload settings.
3. **Consolidated local verification and review stop**, then a separately approved development-only checkpoint. Build/test the existing Cloud Code module, inspect its deployment diff for unrelated changes, and deploy only the compatible gameplay module to development if approved. No actual current-account reset, deployment, device build/install, production work, or purchase is authorized by approval of the local batch. **Dependencies:** Step 2 and fresh explicit authorization for deployment/destructive testing.

# Verification & Testing
- EditMode/fake admin: positions 1/5/6 and a later reordered ID; exact baseline/repeated-reset equality; no stale target completion, tutorial advancement, run, streak, queue or prior inventory; preserved identity, purchase evidence, ownership and unrelated prefs. Verify wrong player/environment, cancel, missing permission, stale reward contract, pending operation, partial write, retry, and cloud-sync re-entry with domain reload on and off. No real account changes during fixtures.
- Cloud Code: run existing .NET tests for Welcome preview, +500/+1 applied once, retries/lost response, milestone gate and separate daily rewards. Confirm ordinary level rewards unchanged.
- With separate approval, verify in development Play Mode: reset to Level 5; win and return to menu; confirm both tiles and exact claim deltas without attributing any daily Delete to Welcome; open Level 6 and verify fresh board/tutorial plus Level Up balance. Repeat using direct Level 6 reset; compare clean pre-entry state and confirm Welcome cannot pay again. Verify Day 1 payout independently and inspect the actual wallet deltas, not just icons. Use a Play Mode approach compatible with the current reload settings without changing project settings. Production remains untouched.

---

## Revision — Welcome Pack countdown, Level 10 Endless, and second-session Daily Reward

This supersedes the earlier Welcome Claim/Get More/Close behavior, the old Endless unlock milestone, and the updated client's Daily prerequisite. The latest decisions are 24 hours, the existing Starter Pack product, an active offer at the top of the Main Menu Store, and Daily Reward on the next play session independent of Endless. Existing test and implementation notes above are historical.

# Project Overview
- **Game Title:** CityBlocks
- **High-Level Concept:** Single-player city-tower merge puzzles. The first forced Main Menu return introduces a one-time free Welcome Reward and a clearly timed store offer; Endless and Daily Reward have separate unlocks.
- **Players:** Single player.
- **Inspiration / Reference Games:** Existing CityBlocks reward modal and Store offer cards; no external reference.
- **Tone / Art Direction:** Preserve the dark-slate/gold uGUI appearance and existing card shapes; promote the limited-time message without redesigning other cards.
- **Target Platform:** iOS, Unity 6000.4.5f1; existing live bundle ID unchanged.
- **Screen Orientation / Resolution:** Portrait; retain existing Canvas scaling and safe-area behavior.
- **Render Pipeline:** URP-HighFidelity.

# Game Mechanics
## Core Gameplay Loop
- Clear the existing campaign Level 5 milestone (stable ID 6), return to Main Menu, and claim the existing free server reward. Claim does not purchase, spend, or change any grant amount. Preserve the first-launch redirect and all level/ads routes. Claim is the only action on the modal, including retries. Once confirmed and the wallet is refreshed, hand off directly to the Main Menu Store.
- Start one 24-hour offer window on the server with the qualifying free claim. Reopening the Store, backgrounding, relaunching, reconnecting, or swapping accounts must not restart it. During the window, the existing `cityblocks.bundle.starter` product appears once as **Welcome Pack**, featured at the top of the Main Menu Store, including ordinary Store-button re-entry. At expiry, an open featured view becomes the regular Store, and every later entry opens the regular Store with no Welcome Pack. Normal Store remains usable. Historical claims without an offer timestamp do not start a fresh campaign.
- Unlock Endless after clearing player-facing **campaign Level 10**, verified as stable ID **101** in the actual `LevelCatalog` (the asset's obsolete `levelNumber` is not authoritative). This replaces the current stable ID 3 / position 2 gate. Don't rewrite existing progress or change level exit or scoring rules.
- Daily Reward starts on the player's **next play session**, independent of Level 10 or the Welcome claim. Use the established cold-start or return after more than five minutes away boundary; quick app switching, menu revisits, and scene transitions within the same session don't count. Show Daily only when the normal Main Menu is free; let Welcome and Store finish first if both are eligible. Don't make Daily wait for the 24-hour offer to end. Preserve the existing server UTC day, streak, schedule, and one-grant semantics.

## Controls and Input Methods
- Existing uGUI touch/Legacy Input Manager. Welcome has only **Claim**; no Get More, close icon, backdrop dismiss, or Escape dismissal. While working, disable repeat taps. On recoverable failure, keep one Claim/retry action with accurate status; if confirmed but the promotion has expired or is unavailable, use the ordinary Store rather than blocking on the offer. Keep ordinary Store Close and menu controls intact.

# UI
```
 WELCOME REWARD                       MAIN MENU STORE (promotion active)
 [existing reward tiles]              [Welcome Pack card]  LIMITED TIME OFFER
          [ CLAIM ]                                        23:59:59
 [status only when needed]            [ordinary Store rows, existing order]
```
- The large **LIMITED TIME OFFER** label and legible countdown sit next to the card at the top; use the existing product card and price/availability presentation, not a second Buy action. Use a ceil-to-seconds display and remove the feature at the deadline, not after an extra displayed second. Start the promotional open at the top of the scroll view. When inactive, collapse the promo row (including layout space), leaving the standard catalog. Verify the narrow portrait layout and overlay focus/tap blocking; don't alter the shared art or normal card geometry.

# Key Asset & Context
- `Assets/Prefabs/UI/WelcomeReward.prefab`, `Assets/Scripts/UI/WelcomeRewardUI.cs`, `Assets/Scenes/MainMenu.unity`: remove extra actions and wire guarded claim-to-Store handoff; inspect instance overrides.
- `Assets/Scripts/UI/StoreScreen.cs`, `StoreOfferCard.cs`, `StoreMenuButton.cs`, `Assets/Prefabs/UI/StoreOffersWindow.prefab`, `Assets/Resources/StoreOffers/StarterOffer.asset`: reuse existing Starter identity, content and guarded IAP route; use a Main Menu-specific opt-in and presentation override (do not rename/reprice the SKU or duplicate the product). Dependency review: `MainMenu`, `EndlessMode` and `LevelRulesUI.prefab` share the Store prefab. Don't change the behavior of ordinary Continue or Endless Store. BannerBackgrounds and recovery copies are not edit targets. Unity IAP 5.4.3 is already installed; current Starter proof/checkout gates remain closed, so this batch delivers the timed presentation, not a live sale. Verify the public-facing copy does not imply checkout is enabled while it is unavailable.
- `Assets/Scripts/UI/PlayButton_MainMenu.cs`, `Assets/Resources/LevelCatalog.asset`: use the main-menu unlock setting/same predicate for label, interactability and click guard. No edits to level assets required.
- `Assets/Scripts/UI/DailyLoginStreakUI.cs`, `Assets/Scripts/Services/SessionTracker.cs`, `CloudDailyRewards.cs`, `CloudFunctions.cs`, `LevelWinRewardResult.cs`: reuse lifecycle boundary, claim transport, and owner/session/environment fences.
- `CityBlocksCCM/CityBlocks/{WelcomeRewardClaim,LevelRewardReceipt,LevelRewardsModule,DailyRewardsModule,DailyRewardClaim,DailyRewardMigration}.cs`: existing protected journal, server time and write lock. Extend the Welcome receipt/response additively. Keep legacy Daily callers compatible and use the same authoritative daily journal for both paths.

# Implementation Steps
1. **Add the offer window to the existing Welcome claim.** Persist a nullable, fixed expiry alongside the existing claim reservation using server UTC; expose expiry read-only only for an applied receipt on successful claim, already-claimed replay, or status. Keep old receipts valid and dormant for the promotion, and keep claims/grants and pending recovery unchanged. Update `CloudFunctions`/result DTO as needed; derive displayed time from the server sample plus elapsed time, not editable device wall time. Refresh status at relevant session/reconnect/resume and re-entry boundaries; missing/stale status fails closed for the promotion, not for ordinary Store or free reward. **Dependencies:** existing protected journal, account boundary and clear-Level-5 evidence.
2. **Build the Claim-only flow and time-gated Store presentation.** Remove the two serialized buttons and their listeners from the Welcome prefab/script and make the remaining action confirm the reward, refresh its wallet, then navigate once. Rechecks and retries must not duplicate grants or open for a stale owner; support a lost response and a failed wallet/Store handoff. Wire a Main Menu-only promotion slot and Store entry. Check eligibility at render, re-entry and click; when time expires, hide the promotional row, clear its entry state, and retain the regular Store. Do not change native purchase handling or discard existing transactions. Separate approval is required to make this SKU purchasable and enforce expiry in any future authorized checkout/fulfillment path. **Dependencies:** Step 1, existing Store bindings, panel animation, modal priority, and checkout safeguards.
3. **Move Endless and gate Daily.** Set the Main Menu Endless requirement to stable ID 101 and align the default and click/label checks. Expose/reuse the `SessionTracker` lifecycle boundary independently of analytics delivery/consent. Track session eligibility per local player owner and environment, not a shared install counter alone; don't infer a second session from an account switch, repeated lifecycle callbacks or scene loads. Keep first-session checks from starting or auto-claiming Daily before eligibility, including start delay, reconnect, resume, session change, cached response and post-await guards. Retain non-granting Editor preview. Provide a versioned Daily status/migrate/claim client path that doesn't require Level 5 or Endless; leave legacy endpoints' original milestone filter intact. The session gate is client onboarding pacing, not server proof of app lifecycle; the server continues to validate owner/lifecycle, UTC availability, journal migrations and idempotent grants in the shared journal. **Dependencies:** level catalog mapping, existing account/session lifecycle, daily state and server mutation fence. No new tracking service, daily schedule, or notification permission flow.
4. **Complete one local batch and stop for review.** Compile the Unity client and existing .NET Cloud Code solution, run focused local fixtures, and validate serialized bindings and UI with isolated/fake data. Do not deploy to development or production, enable checkout, make purchases, reset player state, change accounts, or build/install iOS without separate approval. End-to-end testing with the compatible development module is a subsequent checkpoint. **Dependencies:** Steps 1–3.

# Verification & Testing
- Backend tests: one unchanged free grant; concurrent claim, replay, pending/lost result; one fixed expiry, including exact 24-hour boundary and old receipts with no expiry; server response contains timing only after confirmed claim. Verify ordinary level grants unchanged.
- EditMode/fake Store: Claim only, no alternate dismiss, no duplicate submission, open once after confirmation/refresh, ordinary fallback without promo proof; active re-entry scrolls to top; expired in-view and re-entry show regular Store; offline, resume, device clock change and owner/environment change do not revive or leak an offer. Check no Starter shortcut outside the active window and preserve standard catalog cards and Continue/Endless routes.
- Endless tests: Level 9 win insufficient, Level 10 available/loss insufficient, applied local Clear Level 10 enables label/button and click route, later saves with cleared ID remain unlocked. Use catalog ID 101, not label 10, raw `levelNumber`, or a highest-unlocked counter.
- Daily tests: nothing in session one even after Level 5 or 10, next session eligible even before Level 5/10 when the Main Menu is otherwise available, quick background/resume and scene switches don't count, same-day second session can get Day 1, repeated same UTC day doesn't grant again. Test stale async completion, cached data, shared device/account/environment, modal deferral and analytics-off behavior. Confirm both endpoint paths share claims/streak and preserve history.
- Verify scene/prefab missing scripts and effective portrait layout, then report any runtime/device checks not performed. No project settings, packages, App Store catalog, cloud deployment, or real player data changes in this batch.

---

## Revision — Make authored campaign rewards match account credits across all levels

# Project Overview
- **Game Title:** CityBlocks.
- **High-Level Concept:** A city-tower merge puzzle. Each completed campaign attempt earns the completion bundle authored for that level and credited to the signed-in player's cloud account.
- **Players:** Single player, with a cloud wallet.
- **Inspiration / Reference Games:** Existing CityBlocks campaign; 2048 / Merge Towers.
- **Tone / Art Direction:** Keep current stylized city and win card; no redesign.
- **Target Platform:** iOS; Unity Editor for authoring and development verification.
- **Screen Orientation / Resolution:** Portrait; retain existing Canvas reference and safe area.
- **Render Pipeline:** URP-HighFidelity.

# Game Mechanics
## Core Gameplay Loop
- **Every win pays the full authored reward, including repeat wins on a level the player has already completed.** If the same level is started and won three separate times, the account gets the full bundle three times. There is no first-win gate, replay discount, daily cap, or requirement to reset reward history for the current campaign client. A network retry of the same win is not another completion and must not pay again. Losses and quits do not pay. This is a payout rule, not a new level-select or replay feature.
- Use `AwardLevelAttemptRewards` for every current-client completion with its persisted attempt ID. Keep first-win history only for progression and separate milestone eligibility, never as a gate on this payout. Keep the old first-win endpoint only for legacy builds and old queued records with no attempt ID. Welcome and Daily remain separate; account credit still comes from Cloud Code.
- Use the active `LevelCatalog` and `ExportFirstWinRewards()` as the authoring source: difficulty-derived coins (20/50/100) and the four authored booster counts, keyed by stable ID. No changes to reward amounts, level order, or board assets. Updating a bundle applies to new claims using the updated module; do not rewrite or automatically top up finalized historical receipts. If existing affected accounts need remediation, scope that separately using verified receipts and balances.
- **Approach:** Generate and verify the existing embedded server catalog rather than introduce live Remote Config or trust client grant amounts. This keeps a versioned release artifact and existing receipt semantics. The tradeoff is that authored changes need a module deployment; build and deployment checks should catch a missed sync instead of relying on someone remembering a separate export.

## Controls and Input Methods
- Existing Legacy Input tap controls, win Continue, and power-up targeting. No new player controls and no blocking progression while an offline reward is queued.

# UI
```text
[Existing win title]
[Existing reward tiles — actual applied grant for this attempt, if confirmed]
[CONTINUE — existing route]
```
- Remove the gameplay-only Editor fallback that displays level-asset amounts in place of the server response. Keep layout, sprites and animator; no new win-card status row. Late confirmation may populate tiles only for the matching attempt while the card is still active. Canonical account inventory remains the wallet read by the next level; do not enable boosters against unconfirmed local expectations.

# Key Asset & Context
- `Assets/Resources/LevelCatalog.asset`, `Assets/Resources/Levels/`, and `LevelDefinition.Prefabs.cs`: authored source; `firstWinRewards` is a legacy serialized name, not a change to current per-attempt policy. Campaign position 5 is stable ID 6; position 6 is stable ID 103. The read-only comparison found multiple different bundles and missing active IDs, not just the original Level 5 issue.
- `Assets/Editor/RewardConfigurationExport.cs`, `LevelPrefabBuildValidation.cs`, and `Tests/LevelCatalogFinalTests.cs`: existing deterministic exporter, build validation, and history fixtures. Preserve retired exported IDs and their original bundles; preserve the existing daily schedule and schema. The exporter records exported IDs on the catalog's identity registry; review its generated metadata diff too.
- `CityBlocksCCM/CityBlocks/RewardConfiguration.json` and `CityBlocks.csproj`: generated config embedded into the deployed module. `Assets/CloudCode/CityBlocks.ccmr` points to `CityBlocksCCM/CityBlocks.sln`. `RewardCatalogModule.GetFirstTimeLevelRewardContract` is an existing read-only endpoint returning exact grant maps by ID; row counts alone cannot verify payout parity.
- `LevelSession.cs`, `LevelWinRewardQueue.cs`, `PlayerWallet.cs`, `LevelRulesUI.cs`, `LevelRewardClaim.cs`, and the Cloud Code `RewardCatalogTests` / `LevelRewardClaimTests`: reuse the existing attempt queue, server receipt and same-session wallet refresh. `LevelRulesUI` is shared with the Endless scene; no prefab edits expected. No IAP, ads, account/reset, or package changes.

# Implementation Steps
1. **Regenerate the whole campaign payout artifact.** Run the existing export from the current saved catalog. Inspect every changed/new active row and generated registry metadata, not only Level 5; compare all five fields to `ExportFirstWinRewards()` and confirm that retired rows and the Daily schedule have not changed. Stop on missing history rather than reconstructing it. Do not hand-maintain individual JSON rows. **Dependencies:** Valid stable-ID registry, saved active level definitions and daily authoring asset.
2. **Add a release check that detects future drift.** Extract a shared read-only validator beside `RewardConfigurationExport` that compares the checked-in artifact to the current saved catalog and reports missing IDs or exact field differences. Invoke it from the existing player pre-build validation and expose it to the supported module release workflow as a mandatory preflight, with a noninteractive entry point for release automation. Use the existing export as the remediation; do not silently regenerate as a side effect of validation or automatically deploy from authoring. Document the guarded release sequence and verify exact authored grant maps from the target environment after deployment via the existing read-only endpoint (batch the IDs if needed, no grant call). A raw Deployment Window/CLI upload can bypass the project preflight; do not claim an installed callback can veto all raw uploads, and do not use that shortcut as the supported release path. Block release sign-off until the target's grant maps match, even if the local build passed. **Dependencies:** Step 1, installed Cloud Code/Deployment packages, module reference and read-only contract. No package modifications.
3. **Tie display and spendability to the credited bundle.** Remove the win UI Editor preview override and adjust its regression fixtures: display only this attempt's applied result; do not show tiles for pending/error/replay or a stale attempt. Verify the persistent queue retries the same attempt on reconnect or failed wallet refresh, and that a fresh same-session wallet refresh makes the grant usable in the next level without a relaunch. If a reproducible ordering defect remains, make the smallest scoped repair using the existing queue and wallet checks; do not bypass server debit, inject a booster, or replay a completed credit to make UI pass. **Dependencies:** Step 1 catalog, persisted attempt ID, existing server journal and authenticated wallet refresh.
4. **Run one local verification batch and stop for review.** Compile the Unity client and .NET module; run focused fixtures and report anything unavailable. A later approved development-only rollout deploys just the compatible CityBlocks module, checks every active ID against the authored bundle, then performs one real Level 5 → Level 6 smoke test on an isolated account. Production remains on hold pending explicit release approval and the existing per-attempt trust-boundary review. **Dependencies:** Steps 1–3. No cloud deployment or player-data mutation in the local batch.

# Verification & Testing
- Parity/preflight: every active stable ID has exactly its authored five amounts, including explicit zeroes; detect one changed amount, a new/missing ID, malformed config or missing retired history; allow campaign reorder without changing IDs/grants. Verify deterministic export, unchanged retired rows and daily configuration, and that a stale artifact fails the supported build/release preflight.
- Cloud Code fake store: for each active catalog ID, claim two separate wins on the same account and same level with different attempt IDs, check the full authored delta on both wins, then resend both IDs and assert no extra credit. Include an account with legacy first-win history and two wins on the same server day; neither blocks payout. Cover concurrent/lost responses and ambiguous partial credits without blind replays. Verify Level 5's earned booster can be debited once without claiming Welcome; the separate Welcome payout is unchanged.
- Unity tests: verify completion with pre-existing level history still enqueues a fresh attempt; resume retains the same ID; losses and quits do not enqueue. Real win UI in Editor and player uses confirmed matching receipts only. Follow offline/retry/reconnect, scene transition before wallet refresh, and account/session change without balance leakage. At the separately approved development checkpoint, win Level 5 twice on the same test account using existing test-level entry (no reset between wins), verify the exact full reward delta after each win, and verify a confirmed Level Up is usable on an eligible Level 6 tower after exactly one server debit. No automated Monte Carlo or gameplay sweep. No historical compensation or account reset in this plan.

---

## Revision — Make campaign win rewards spendable offline and as a guest

# Project Overview
- **Game Title:** CityBlocks.
- **High-Level Concept:** A city-tower merge puzzle that gives the full authored bundle after every campaign win, including guest and offline wins.
- **Players:** Single player; local play with optional cloud sync under the existing guest or linked identity.
- **Inspiration / Reference Games:** Existing CityBlocks campaign and 2048-style merge puzzles.
- **Tone / Art Direction:** Preserve existing win tiles, HUD and stylized city.
- **Target Platform:** iOS and Unity Editor development checks.
- **Screen Orientation / Resolution:** Portrait, existing 393×852 reference and safe area.
- **Render Pipeline:** URP-HighFidelity.

# Game Mechanics
## Core Gameplay Loop
- **Selected behavior: spend offline immediately.** Every distinct win earns the full authored coin/booster bundle; replays earn the same bundle, retries of the same attempt do not. Persist the award before showing it or advancing progression. Online guests use the same authoritative settlement as linked accounts; no Apple or Game Center linking required. Fresh offline installs can earn and use rewards before having a cloud account.
- Only the unspent portion of locally earned, unsettled campaign rewards is spendable offline, using existing campaign power-up and coin-continue actions. Keep purchased/cloud balances, Store checkout, Daily and Welcome on their existing online rules. Persist any authored booster without an existing player-facing control; do not invent an Extra Turns button or convert items into coins. No new replay entry points or historical compensation.
- On reconnect, Cloud Code credits the remainder, not the original bundle again. Example: win 50 coins and one Level Up offline, use the Level Up, then reconnect → 50 coins and no additional Level Up reach the cloud wallet. Never debit pre-existing cloud balances to reconcile offline use. Cloud authority and access control remain intact; offline outcomes are client-reported, not server-verified. This supersedes earlier offline spending and confirmed-only modal rules **only** for these campaign earnings.

## Controls and Input Methods
- Keep existing tap controls, power-up targeting/cancellation, Continue and win navigation. No input project settings changes.

# UI
```text
[LEVEL COMPLETE]
[existing reward tiles: full earned bundle]
[Available offline · syncs when online]  (only for unsettled offline earnings)
[CONTINUE]
```
- Show only persisted wins; distinguish local availability, settling, and cloud-confirmed amounts. HUD counts show what can be spent in the current mode, with offline-earned availability distinct from unavailable cloud stock. Keep Look Ahead inventory separate from effect duration. In the existing loss screen show a coin continue offline only when the local earned balance can cover the full current cost; no partial cloud/offline payment or Store shortcut while offline. Do not display the local amount and its settled cloud credit together.

# Key Asset & Context
- `Assets/Scripts/Gameplay/LevelSession.cs` currently enqueues before saving progression; `Assets/Scripts/Services/LevelWinRewardQueue.cs` persists and retries, but only sends when signed in and online. `LevelRulesUI.cs` shows only matching applied server receipts today. `AccountService.cs`, `CloudBootstrap.cs`, `ConnectivityService.cs`, `PlayerWallet.cs` and the local account-closure path establish identity, reconnect, confirmed balances and cleanup boundaries.
- `PowerUpStore.cs`, `GameController.cs`, and `LevelSession.CoinContinue.cs` currently require server-backed spending. Plan a narrowly scoped offline-earned ledger beside the existing queue; do not mix it with `PlayerWallet`, legacy migration inventory, or other economy sources.
- `LevelCatalog`, `RewardConfigurationExport.cs`, embedded `CityBlocksCCM/CityBlocks/RewardConfiguration.json`, `LevelRewardsModule.cs`, `LevelRewardClaim.cs`, protected operation journal and `Assets/CloudCode/CityBlocks.ccmr`: keep a versioned authoring contract and shared attempt dedupe. Previously queued records use their existing routes and never become new local awards retroactively.

# Implementation Steps
1. **Design and test the settlement contract.** Add a versioned Cloud Code settlement path sharing the existing protected attempt identity/receipt namespace with normal online and legacy routes. Accept stable level ID, attempt ID, recognized reward contract and bounded per-currency already-spent quantities; derive gross internally, validate types/ranges, and only grant nonnegative remainder. Persist an immutable settlement intent before credit; safely recognize identical retries, reject conflicting requests without credit, and retain the existing hold for ambiguous partial mutations rather than blindly replaying. Preserve win progression and reward milestone semantics even when the net bundle is empty. Define bounded storage/capacity and recovery for catalog revisions and journal limits before release: retain supported historical reward contracts for queued wins, keep unknown versions queued, and never erase earned remainder or dip into cloud funds. **Dependencies:** authored catalog preflight, current server journal/dedupe, account lifecycle checks. Do not claim this authenticates offline gameplay; release requires explicit review of the existing client-reported win trust boundary and the new local spend path.
2. **Build the durable local award, spend and reconnect state machine.** Atomically record each eligible win once, consume only positive unsettled reward portions, and bind debits to unique gameplay operation IDs (targeted effects and continue index), coordinating crash recovery with saved run state so a debit and effect are not applied twice or lost. Persist a single route and frozen settlement payload per submitted attempt before sending; never switch an ambiguous online win to an offline-spendable award. Select an unsubmitted offline balance for spend only before it is reserved for sync; distinguish temporarily settling amounts from actually spendable amounts. Tie records to player and environment plus the existing trusted offline profile; bind a never-signed-in install's pending wins once through the initial account flow, preserve same-ID guest linking, and never reassign a known owner's records to another account. Honor sign-out, stale async responses and account closure without retaining access to a closed wallet. Resume through connectivity/auth recovery using the existing guarded sign-in flow and same-session wallet refresh; keep receipt/frozen state until the confirmed balance handoff is safe. **Dependencies:** Step 1 contract and existing queue, progress persistence, account/closure and wallet boundaries.
3. **Wire gameplay and presentation as one batch.** Update completion, power-up and coin-continue branches and `LevelRulesUI`. Preserve existing action validity, normal authenticated server spend, button layouts and reward analytics deduplication. Differentiate gross earned, used locally and net synced; never record a second reward on refresh/retry. Keep unrelated features unchanged. **Dependencies:** Steps 1–2.
4. **Verify locally and stop for review.** Compile Unity and .NET, run focused fake-transport and gameplay persistence checks, and inspect portrait HUD/win/loss states. A separately approved development rollout uses the guarded module preflight, smoke-tests a disposable guest and linked account, and tests an iPhone offline/restart/reconnect cycle. No production deployment, real purchases, account resets or package changes in this batch. **Dependencies:** Steps 1–3.

# Verification & Testing
- Fresh install offline and returning guest/linked profile offline: win two distinct attempts, see the exact authored bundles, spend an earned booster or eligible coin continue immediately, restart, and retain the correct unspent amounts and applied effects. Check insufficient balance, canceled targeting, loss/quit, double tap, duplicate completion and unavailable cloud inventory.
- Reconnect during a spend, after a lost response, and with a failed wallet refresh. Confirm partial/fully spent bundles sync only the remainder exactly once, including competing settlement/ordinary claims with the same attempt ID. Test a repeated callback, crash at durable boundaries, stale session, A→B→A owner change, environment mismatch, guest linking vs switching, and locally closed account isolation.
- Fake server tests: invalid spent amounts or currencies, unsupported catalog version and supported historical bundle, fully spent completion, concurrent claims, partial/ambiguous Economy writes, journal capacity, legacy endpoint/client compatibility and unchanged Daily/Welcome/Store behavior. Verify the supported deployment checks still compare all authored payout fields; no live writes during the local batch.

