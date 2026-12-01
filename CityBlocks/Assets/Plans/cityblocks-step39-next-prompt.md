# CityBlocks — compact continuation / Step 39 candidate

Continue CityBlocks using this prompt. Read ONLY the Step 37 status, Step 38 merge note and Step 39 section of `Assets/Plans/cloud-accounts-economy-monetization-ui-export-rev2.md`, then relevant current source/dependencies. This prompt supersedes the older handoff for current execution/test status; older verification remains historical. Confirm scope and obtain SEPARATE approval before implementing ONE small reviewable step, then STOP. No next implementation is approved. Do not create further plan files unless asked.

## Next numbered candidate
**Step 39 — No Ads from the cloud entitlement** (Step 38 was merged into 37). Intended files: `PowerUpStore.cs` / `PlayerWallet.cs` (`AdsRemoved`), `UnityAdsProvider.cs`, No Ads menu button. First inspect actual entitlement cache, account ownership/session transitions, ad call sites and all affected object components. Agree a small scope that preserves existing live entitlement/migration data and keeps checkout CLOSED. Native Step 37/reinstall/restore evidence is still missing: do not pretend Step 39's Sandbox checkpoint can pass. If that dependency prevents safe switch-over, explain the blocker and propose ONE scoped preparatory step for approval; do not silently broaden into IAP/backend/catalog work.

## Fixed project identity / environment
Unity 6000.4.5f1, iOS, URP-HighFidelity, legacy Input Manager, uGUI/TMP; MainMenu loaded. Root `/Users/trevor/Documents/GitHub/cityblocks/CityBlocks`. IAP 5.4.3, Economy 3.5.4, Analytics 6.3.0, Authentication 3.7.4. LIVE bundle ID MUST stay `com.Unity-Technologies.com.unity.template.CityBlocks`. UGS project `59df1639-a463-491f-8463-f5c8050ff1a0`; development environment `d2bd855b-8d2a-415c-85cc-ce00b5220dd9`. CloudBootstrap uses development for Editor/Development Builds and production for release, separate auth profiles. Step 37 native redemption guard is DEVELOPMENT-ONLY. No settings/package/source/compatibility-guard workarounds or invented Apple credentials.

## Catalog: preserve all TEN display offers
Six new Apple drafts were user-confirmed saved with US prices/localizations; agreements/banking/tax complete, Sandbox tester ready. Review screenshots/submission still pending, NOT Ready to Submit or native-tested. Six RMPs deployed/published/read back in DEVELOPMENT only (Step 34: 78 checks); do NOT redeploy after reconnect. Production unchanged.

| Offer | Apple ID | Economy ID | US display price | Server reward |
|---|---|---|---|---|
| No Ads | cityblocks.noads | RMP_NOADS | $4.99 | NO_ADS inventory x1, non-consumable |
| Starter | cityblocks.bundle.starter | RMP_STARTER | $4.99 | COINS 1000 + 2 each PU_* |
| Small | cityblocks.bundle.small | RMP_SMALL | $9.99 | COINS 2500 + 3 each PU_* |
| Medium | cityblocks.bundle.medium | RMP_MEDIUM | $19.99 | COINS 6000 + 5 each PU_* |
| Large | cityblocks.bundle.large | RMP_LARGE | $49.99 | COINS 16000 + 12 each PU_* |
| Mega | cityblocks.bundle.mega | RMP_MEGA | $99.99 | COINS 35000 + 25 each PU_* |

PU_* = PU_DELETE, PU_LOOKAHEAD, PU_LEVELUP, PU_EXTRATURNS currencies; bundles consumable. Starter once-per-account eligibility/race/replay protection MUST be server-enforced before enabling it; RMP metadata does not enforce it. No Ads removes interstitials, not rewarded features by implication.

Four APPROVED/LIVE legacy coin products remain DISPLAY-ONLY, no Economy mappings or grant authority:
- `CityBlocks400Gems`: 400 Coin Pack, $4.99, `Coins400Offer.asset`.
- `CityBlocks1000Gems`: 1,000 Coin Pack, $9.99, `Coins1000Offer.asset`.
- `CityBlocks3000Gems`: 3,000 Coin Pack, $19.99, `Coins3000Offer.asset`.
- `CityBlocks10000Gems`: 10,000 Coin Pack, $49.99, `Coins10000Offer.asset`.
Preserve IDs/prices/metadata/availability/purchase records/old-client compatibility. Native metadata/fulfillment quantities and compatibility still unverified. UI approval is NOT legacy backend/enablement approval. coinOnlyOffer=true, coinReward is display quantity, boosters/moves zero, Economy ID empty.

## Latest store UI / source
`Assets/Resources/StoreOffers/` has 10 assets. `Assets/Scripts/Gameplay/StoreOfferDefinition.cs`: CheckoutEnabled => false for ALL. `Assets/Scripts/UI/StoreOfferWindow.cs` retains menu entry methods/close animation and 10 offer/button/title/price bindings. `Assets/Prefabs/UI/StoreOffersWindow.prefab`: six full-width pack cards then bottom 2x2 coin tiles, vertical masked ScrollRect. Quantity-based coin titles have extra vertical room; punch-yellow top-right price badges/dark text, separate title/body/price. Removed preview/unavailable/US-reference captions do NOT mean checkout enabled or native prices fetched; prices remain authored US values. No UI redesign approval. Retired DailySpecial/ExtraMoves assets/GUIDs preserved in `Assets/StoreOffers/Retired`; obsolete bindings cleared and retired move grant zeroed.

## Step 37: guarded preparation implemented, NOT purchase-ready
Relevant files:
- `Assets/Scripts/Services/ApplePurchaseRecovery.cs`: owner/token/transaction ledger `cityblocks_iap_recovery_v1`, published mapping/reward checks, strict raw app receipt parsing, development native/routing guard. Local journal is NOT server grant authority.
- `Assets/Scripts/Gameplay/UnityIapProvider.cs`: gated catalog connects NO native store; Economy-before-confirm, exact session/store revision checks, native-price minor-unit conversion/no authored fallback, RestorePurchases and explicit RefreshAppleReceipt methods, pending redelivery/fetch. Methods not newly UI-wired.
- `PowerUpStore.cs`: local fulfillment/No Ads restoration/direct real-money extra moves now fail closed. Existing local AdsRemoved/cache/progress/processed IDs/migration data preserved; Step 39 cloud switch-over NOT implemented.
- `Assets/Scripts/Services/PlayerWallet.cs`: fresh post-purchase Bootstrap invalidates older requests and checks SessionRevision (A→B→A). `ConnectivityService.cs`: successful resume/back-online recovery notifications, no heartbeat.
- `LevelAnalytics.cs`: failure reason and purchase_restored trigger=resume/back_online/restore_button. Server-returned currency rewards produce source=purchase only after wallet refresh, once per journal entry. Compiled Unity IAP CoreAnalyticsAdapter owns built-in transaction on native confirmation; no duplicate manual purchase/transaction. Telemetry delivery/revenue counts unverified.
- Read actual `AccountService.cs`, `CloudBootstrap.cs`, `Assets/CloudServices/CityBlocks.ac` before further purchase changes; no policy changes/deployments made. AdsRemoved currently still reads existing LOCAL entitlements, not PlayerWallet's cloud No Ads flag.

Recovery: owned UNATTEMPTED transactions can redeem; durable VALIDATED proof permits fresh wallet/confirmation without re-redemption. Unknown/lost server response, duplicate rejection without prior owner/grant proof, missing/unowned token, or ambiguous/missing service identity stays pending for reconciliation. Same-product multi-transaction receipt history fails closed: mere inclusion does not prove Economy's grant target. Reinstall/second-device ownership and uncertain-outcome SERVER reconciliation are NOT solved by this journal. Never blindly retry grants/debits or erase any owner-bound journal/receipt to bypass blockers. Starter/legacy products independently excluded. No checkout gates removed.

Economy expects BASE64 Apple app receipt (`order.Info.Apple.AppReceipt`, or raw Apple Payload from Unity JSON). Whole Info.Receipt JSON and Apple.jwsRepresentation JWS are NOT that format. Diagnose receipt freshness, mapping/publish/environment/access-policy errors before claiming incompatibility. JWS fallback requires separately agreed server identity/replay/grant verification; no forced legacy StoreKit or credential invention. Dashboard Integrations seen earlier were notifications, not verified receipt credentials.

## Verification including latest requested rerun
- Step 37 compile succeeded; **81 deterministic checks PASSED again** via Tools > City Blocks > Tests > Apple Purchase Recovery Checks (`Assets/Editor/Tests/ApplePurchaseRecoveryTests.cs`). Receipt/envelope/identity/reward rejection, ten catalog gates, no legacy/move/local-grant route, serialization and real journal/plan preservation. No native checkout or Economy redemption performed by those tests.
- Play Mode rerun: new compiled one-shot bootstrap, explicit entry scheduling plus reload STILL remained WaitingForCompile / NOT_READY, compiling=false, playing=false. Prior run also stalled including an import/reload retry. **NO runtime assertions passed; do not repeat unchanged bootstrap attempts without fixing the Editor/test environment.** Not evidence of a purchase bug. Temporary runner and SessionState removed; no screenshot claimed. Console errors absent; MainMenu clean, Editor out of Play Mode.
- Historical Step 36: 121 deterministic assertions accounted for and 34 Play Mode checks passed before later UI tweaks. Yellow badge pass: six serialized checks; four coin tiles: 27 initial + 20 follow-up serialized checks. Later visual/coin-tile runtime verification remains OPEN.
- Step 35 native receipt spike explicitly DEFERRED by user until later in-app testing, preferably integrated store. `Assets/Scripts/Debug/StarterReceiptSpike.cs` retained, automatic startup disabled; `cityblocks_step35_starter_probe_v1` journal preserved. Original 24 Editor checks are NOT native evidence.
- Still OPEN: iOS build/native product/localized metadata, app receipt availability/refresh/redemption and exact service identity/grants, duplicate/redelivery, relaunch/offline/reconnect/restore, native account/owner queues, reinstall/second device, analytics delivery. No backend tests/deployments/iOS build run in Step 37 or rerun.

## Other boundaries
Existing daily server-UTC/journal/CAS/backend/catalog/migration from 25c/25d retained; Step 32 close-out 22 checks. Device gates for 25d/26/27/31/32 remain OPEN (daily/replay/offline/reconnect/migration, account/owner queues, debit/wallet recovery, second device). Backend tests not successfully rerun at 32/34. Preserve deployed daily cache, stale-session guards and migration state.
NO Rescue/RMP_RESCUE/real-money continue; any old rescue Apple draft stays unsubmitted, do not delete automatically. IAP credits wallet only, never spends coins/resumes a board. Future coin continues/+5 moves and 900/1500/2500 defaults are provisional; confirm costs first. Account deletion Step 45 mandatory before account-enabled App Store submission. Crash reporting out of scope.

Same-file writes strictly sequential; after reconnect/sharing errors check plans nonempty/no null bytes. Save scene/prefab modifications before domain reload. Preserve existing controllers/auth sessions/player progress. Report changed files and verified/failed/unverified results, then STOP for review.
