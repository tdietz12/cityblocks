# CityBlocks — next-step continuation prompt

**Current compact continuation:** `Assets/Plans/cityblocks-step39-next-prompt.md` — use it first to reduce context reads. It contains the latest requested test rerun and Step 39 candidate scope; no next implementation is approved.

Continue CityBlocks from this handoff. Read only the relevant sections of `Assets/Plans/cloud-accounts-economy-monetization-ui-export-rev2.md` and current source/dependencies. Execute ONE small separately approved step, then stop for review. This handoff supersedes older continuation text where the latest UI/catalog scope differs. Step 37 guarded client preparation was separately approved and implemented with checkout CLOSED; STOP for user review. Native/reconciliation/Starter enablement gates remain OPEN. No next step is approved; obtain separate scoped approval before further implementation. Do not create more plan files unless asked.

## Project / immutable live identity
Unity 6000.4.5f1; iOS; URP-HighFidelity; legacy Input Manager; uGUI/TMP; MainMenu loaded. Project root `/Users/trevor/Documents/GitHub/cityblocks/CityBlocks`. Unity IAP 5.4.3, Economy 3.5.4. Live App Store bundle ID MUST remain `com.Unity-Technologies.com.unity.template.CityBlocks`. UGS CityBlocks project `59df1639-a463-491f-8463-f5c8050ff1a0`; development environment `d2bd855b-8d2a-415c-85cc-ce00b5220dd9`. CloudBootstrap chooses development for Editor/Development Builds, production for release, with separate auth profiles. Do not change settings/packages/platform guards or package source as a workaround.

## Completed catalog / configuration
Step 33: user confirmed six Apple drafts/localizations/US prices saved, Paid Apps Agreement/banking/tax active, Sandbox tester ready. Do not demand screenshots for these confirmations. Review screenshots/submission remain pending; NOT claimed Ready to Submit, fetched or purchase-tested.
Step 34: six .ecr resources authored, deployed/published to DEVELOPMENT only; all six returned Deployed/Created. Read-only remote admin read-back showed six existing basic resources plus exactly six RMPs with correct mappings/rewards. 78 deterministic checks passed. Do not redeploy completed resources after a reconnect; production unchanged.

| Offer | Economy ID | Apple ID | Authored US price | Server rewards |
|---|---|---|---|---|
| No Ads | RMP_NOADS | cityblocks.noads | $4.99 | NO_ADS inventory x1, non-consumable |
| Starter | RMP_STARTER | cityblocks.bundle.starter | $4.99 | COINS 1000 + 2 each PU_* |
| Small | RMP_SMALL | cityblocks.bundle.small | $9.99 | COINS 2500 + 3 each PU_* |
| Medium | RMP_MEDIUM | cityblocks.bundle.medium | $19.99 | COINS 6000 + 5 each PU_* |
| Large | RMP_LARGE | cityblocks.bundle.large | $49.99 | COINS 16000 + 12 each PU_* |
| Mega | RMP_MEGA | cityblocks.bundle.mega | $99.99 | COINS 35000 + 25 each PU_* |

PU_* = PU_DELETE, PU_LOOKAHEAD, PU_LEVELUP, PU_EXTRATURNS (currencies). All bundles consumable. Starter once-per-account server eligibility/race/replay protection is mandatory before enabling Starter; RMP/metadata does NOT enforce it. No Ads removes interstitials, not rewarded-ad features by implication.

## Step 35 explicitly deferred
User approved a receipt spike, then explicitly deferred device/Sandbox checks until later in-app testing, preferably through the integrated store. `Assets/Scripts/Debug/StarterReceiptSpike.cs` is retained but automatic startup is DISABLED; never clear any owner-bound journal/receipt to bypass a blocker. Its original 24 Editor checks passed, NOT native evidence. No iOS build, native product fetch, app-receipt availability/refresh/redemption, actual grants, duplicate/redelivery, restore or confirmation has been verified.
Economy requires BASE64 APP RECEIPT: `order.Info.Apple.AppReceipt`, or the raw Apple Payload extracted from Unity receipt JSON. `Info.Receipt` is the Unity wrapper, and `Apple.jwsRepresentation` is JWS; neither entire value is a base64 app receipt. Check actual receipt freshness, mapping, environment/publish and access-policy failures before declaring incompatibility. StoreKit 2 alone proves nothing. JWS fallback requires separately agreed server verification with identity/replay/grant protection. No forced legacy StoreKit, credential invention, compatibility-guard bypass or package modifications. Dashboard Integrations were notifications, not verified Apple receipt configuration; no API-key/shared-secret setup requirement was established.

## Step 36 + latest user UI requests
Step 36 implemented six approved offer assets, Economy ID/coin reward/Starter metadata, guarded provider loading, and six bound store cards. NoAds asset GUID reused. Old DailySpecial/ExtraMoves assets preserved outside Resources at `Assets/StoreOffers/Retired`; obsolete extraMovesOffer bindings cleared in LevelRulesUI prefab and EndlessMode scene; retired direct-move grant zeroed. No real-money continue/Rescue exists.
StoreOfferWindow retains existing menu entry methods and panel close animation. User UI pass: punch-yellow top-right price badges with dark text; separate offer title/body/price bindings; removed US-reference/checkout-unavailable captions and preview header note. Prices are still authored US values, not native localized prices. Checkout remains HARD-DISABLED despite removed captions.
Latest request separately approved display tiles for existing coin purchases at the BOTTOM of the store. Added a 2x2 block after the six pack cards, using these exact live Apple IDs:

| Coin pack title | Apple ID | User-confirmed US price | Asset |
|---|---|---|---|
| 400 Coin Pack | CityBlocks400Gems | $4.99 | Coins400Offer.asset |
| 1,000 Coin Pack | CityBlocks1000Gems | $9.99 | Coins1000Offer.asset |
| 3,000 Coin Pack | CityBlocks3000Gems | $19.99 | Coins3000Offer.asset |
| 10,000 Coin Pack | CityBlocks10000Gems | $49.99 | Coins10000Offer.asset |

These are DISPLAY-ONLY additions. User requested quantity-based titles and confirmed the four US prices above; matching punch-yellow top-right price badges are now shown. Coin tiles remain in a 2x2 block, with more vertical room so the longer titles do not collide with prices. Native store metadata/fulfillment quantities/old-client compatibility have not been read back or tested. Do not infer absence of live IAP from older empty offer IDs. Existing products are Approved/live: preserve IDs, prices, metadata, availability, purchase records and old-client compatibility. No Apple edits, Economy mappings, migrations or local grants were made. `coinOnlyOffer=true`, coinReward is display quantity, power-ups/moves zero, Economy ID empty; priceValue stores the user-confirmed display price. Verify native metadata and old-client compatibility before separate backend/enablement work. This UI approval is NOT approval to rework the live catalog or silently include legacy redemption in Step 37.

### Relevant current files
- `Assets/Scripts/Gameplay/StoreOfferDefinition.cs`: `CheckoutEnabled => false`; product/apple/Economy IDs, coinReward, starterOffer, coinOnlyOffer; display data is NOT local grant authority.
- `Assets/Scripts/UI/StoreOfferWindow.cs`: offers/offerButtons/offerTitles/offerPrices arrays now 10 entries. Coin-only body omits boosters; unknown prices render empty. UI callbacks guard checkout.
- `Assets/Prefabs/UI/StoreOffersWindow.prefab`: six full-width pack cards + two final horizontal rows containing four coin tiles; vertical masked ScrollRect; 10 bindings.
- `Assets/Resources/StoreOffers/`: TEN active assets (six approved new products plus four existing-ID coin display tiles), not the older six-only catalog.
- `Assets/Scripts/Gameplay/UnityIapProvider.cs`: gated LoadCatalog still connects NO store. New Economy-before-confirm path, native restore/explicit receipt refresh, pending fetch and session/store-revision guards; no local FulfillPurchase/No Ads restoration calls. Methods are not newly UI-wired.
- `Assets/Scripts/Services/ApplePurchaseRecovery.cs`: development-only native guard; strict base64 Apple receipt/envelope parsing; published mapping/rewards; owner-token/transaction ledger `cityblocks_iap_recovery_v1`; unambiguous service identity required. Uncertain attempted redemptions are retained, NEVER blindly retried. Local journal is not server grant authority; reinstall/second-device ownership and server reconciliation remain open.
- `PowerUpStore.cs`: all local purchase fulfillment/No Ads restoration now fail closed. Existing cached `AdsRemoved`, progress, processed IDs and migration data preserved; cloud No Ads switch-over is still Step 39. Coin tiles do not grant/spend anything.
- `PlayerWallet.cs`: fresh post-purchase refresh invalidates older Bootstrap work and checks SessionRevision including A→B→A. `ConnectivityService.cs` requests recovery on successful resume/back-online transitions; no heartbeat. `LevelAnalytics.cs` adds failure reason/recovery event; Unity IAP owns built-in transaction to avoid duplicate manual revenue.
- `Assets/Editor/Tests/ApplePurchaseRecoveryTests.cs`: Tools > City Blocks > Tests > Apple Purchase Recovery Checks; 81 final deterministic checks passed. Inspect `AccountService.cs`, `CloudBootstrap.cs`, `Assets/CloudServices/CityBlocks.ac` actual session/routing/policy for further purchase work; no policy changes/deployments made.

## Verification / limits
Original Step 36: compilation; 121 deterministic assertions accounted for (No Ads test assertion corrected for legal defaultInstanceData:null); 34 Play Mode checks passed, including six inherited bindings, disabled buttons/programmatic clicks dispatching zero purchases, provider unconnected, probe absent, scroll to Mega, close/reopen without duplication. Original top/bottom portrait screenshots checked.
Later yellow-price UI pass: compilation + six saved price/anchor/gate checks passed; its visual bootstrap remained WaitingForCompile despite reload retry, so the changed UI is NOT runtime-verified. Runner cleaned up; no screenshots claimed.
Initial four coin tiles: compilation, 27 serialized binding/ID/quantity/no-grant/no-mapping/unknown-price/bottom-order checks passed. Follow-up: user confirmed four US prices; quantity-based names and matching visible yellow badges saved; 20 serialized title/price/badge/spacing/ID/gate checks passed. No Play Mode, visual or native testing of these coin tiles. Scene saved; no test runner left; Editor out of Play Mode. No production/deployment/settings/package/bundle changes.

## Existing backend and release gates
Step 32 daily client close-out implemented; 22 deterministic checks passed. Existing 25c/25d server-UTC daily backend/catalog/migration retained, not rebuilt; session guards include A→B→A, popup stale state cleared, deployed schedule cached offline, Retry and 00:00 UTC copy, local Claim disabled without deleting migration data. Live/device gates for 25d/26/27/31/32 remain OPEN: daily/replay/offline/reconnect/migration, native accounts, owner queues, debit/wallet recovery and second-device behavior. Backend tests were not successfully rerun at Step 32/34. Preserve existing server reward journal/CAS and owner-bound queues; uncertain server operations fail closed, never erase receipts or blindly retry grants/debits.
NO Rescue Pack/RMP_RESCUE/Rescue CTA/direct real-money extra-move grant. Any existing cityblocks.bundle.rescue draft remains unsubmitted; do not delete automatically. IAP credits wallet only, never auto-spends coins/resumes a board. Continues later use IN-GAME COINS; old +5 moves and 900/1500/2500 costs are provisional, confirm before implementation.
Step 45 account deletion is MANDATORY before any App Store submission with account features. Crash reporting is OUT OF SCOPE; historical Step 5b is not active work.

## Step 37 review checkpoint — no next implementation approved
Step 37 guarded client preparation is implemented; all TEN CheckoutEnabled gates remain false, native provider stays unconnected, Starter and legacy coin products are separately excluded. Editor compilation and 81 deterministic checks passed. One-shot Play Mode bootstrap stayed WaitingForCompile despite one forced import/reload retry; no runtime checks or screenshots claimed. Runner/state removed; Editor out of Play Mode.

Owned unattempted purchases have an Economy redemption path; durable validated proof permits fresh wallet/confirmation recovery. Missing/stale/ambiguous service receipt identity, multiple same-product transactions without transaction-specific server evidence, lost/uncertain server responses and duplicate rejection without prior owner/grant proof remain pending. Do not retry uncertain redemption, treat receipt inclusion as grant-target proof, clear journals or imply automatic exactly-once recovery is complete. Native compatibility, actual grants/replay/relaunch/restore, reinstall/second-device owner binding and server reconciliation remain OPEN gates. Starter once-per-account server eligibility remains mandatory before enablement. Native guard is DEVELOPMENT-ONLY; production unchanged.

STOP for user review. Any follow-up implementation, enablement/native test preparation, Step 39 cloud No Ads switch-over, legacy backend rework, coin continues or other step requires separate scoped approval. Deferred Step 35 device tests remain deferred, not passed. No new iOS build, backend test, production/deployment/settings/package/bundle change was made.

Same-file writes must be sequential. After reconnect/sharing errors verify plans are nonempty/no null bytes before continuing. Save scene/prefab changes before domain reload. Preserve existing gameplay controllers, authentication sessions, player progress and migration data.
