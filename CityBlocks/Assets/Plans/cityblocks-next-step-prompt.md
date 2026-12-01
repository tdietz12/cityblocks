# CityBlocks — next-step continuation prompt

Continue CityBlocks from this handoff. Read only the relevant sections of `Assets/Plans/cloud-accounts-economy-monetization-ui-export-rev2.md` and current source/dependencies. Execute ONE small separately approved step, then stop for review. This handoff supersedes older continuation text where the latest UI/catalog scope differs. Step 37 is the next candidate, NOT yet approved by the user; obtain separate approval before implementing it. Do not create more plan files unless asked.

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
- `Assets/Scripts/Gameplay/UnityIapProvider.cs`: LoadCatalog skips CheckoutEnabled=false, so authoring IDs does NOT connect the old fulfillment path. Still retains FulfillPurchase/ConfirmPurchase logic; inspect before Step 37.
- `PowerUpStore.cs`: cloud wallet façade; local consumable fulfillment disabled/leaves transactions pending; local No Ads fulfillment/restoration STILL EXISTS and must not accidentally be enabled. Coin tiles do not grant/spend anything.
- `PlayerWallet.cs`, `AccountService.cs`, `CloudBootstrap.cs`, `ConnectivityService.cs`, `Assets/CloudServices/CityBlocks.ac`: inspect actual wiring/session/revision/access policy before purchase changes.

## Verification / limits
Original Step 36: compilation; 121 deterministic assertions accounted for (No Ads test assertion corrected for legal defaultInstanceData:null); 34 Play Mode checks passed, including six inherited bindings, disabled buttons/programmatic clicks dispatching zero purchases, provider unconnected, probe absent, scroll to Mega, close/reopen without duplication. Original top/bottom portrait screenshots checked.
Later yellow-price UI pass: compilation + six saved price/anchor/gate checks passed; its visual bootstrap remained WaitingForCompile despite reload retry, so the changed UI is NOT runtime-verified. Runner cleaned up; no screenshots claimed.
Initial four coin tiles: compilation, 27 serialized binding/ID/quantity/no-grant/no-mapping/unknown-price/bottom-order checks passed. Follow-up: user confirmed four US prices; quantity-based names and matching visible yellow badges saved; 20 serialized title/price/badge/spacing/ID/gate checks passed. No Play Mode, visual or native testing of these coin tiles. Scene saved; no test runner left; Editor out of Play Mode. No production/deployment/settings/package/bundle changes.

## Existing backend and release gates
Step 32 daily client close-out implemented; 22 deterministic checks passed. Existing 25c/25d server-UTC daily backend/catalog/migration retained, not rebuilt; session guards include A→B→A, popup stale state cleared, deployed schedule cached offline, Retry and 00:00 UTC copy, local Claim disabled without deleting migration data. Live/device gates for 25d/26/27/31/32 remain OPEN: daily/replay/offline/reconnect/migration, native accounts, owner queues, debit/wallet recovery and second-device behavior. Backend tests were not successfully rerun at Step 32/34. Preserve existing server reward journal/CAS and owner-bound queues; uncertain server operations fail closed, never erase receipts or blindly retry grants/debits.
NO Rescue Pack/RMP_RESCUE/Rescue CTA/direct real-money extra-move grant. Any existing cityblocks.bundle.rescue draft remains unsubmitted; do not delete automatically. IAP credits wallet only, never auto-spends coins/resumes a board. Continues later use IN-GAME COINS; old +5 moves and 900/1500/2500 costs are provisional, confirm before implementation.
Step 45 account deletion is MANDATORY before any App Store submission with account features. Crash reporting is OUT OF SCOPE; historical Step 5b is not active work.

## Next candidate (separate approval required)
Step 37: server-validated IAP fulfillment + interrupted purchase recovery. Do not remove checkout gates until safe server validation is integrated. Plan calls for Apple Economy redemption before confirm, wallet refresh, offline blocking, restore/redelivery and resume/back-online handling, correct analytics. Keep native identity/grant/duplicate/relaunch/restore tests as explicit deferred gates; preparation does not prove purchases work. Starter eligibility must be server-enforced before enabling it. Do not include Step 39 cloud No Ads switch-over, legacy backend rework, coin continues or other steps without separate approval. Work one reviewable step, report verified/failed/unverified, then STOP.

Same-file writes must be sequential. After reconnect/sharing errors verify plans are nonempty/no null bytes before continuing. Save scene/prefab changes before domain reload. Preserve existing gameplay controllers, authentication sessions, player progress and migration data.
