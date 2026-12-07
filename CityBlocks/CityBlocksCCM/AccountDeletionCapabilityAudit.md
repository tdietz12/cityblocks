# Account deletion — verified capability audit

Read-only documentation and installed-source audit following the retained lifecycle batch. This is a findings record, not approval to enable, deploy, delete an account, revoke a provider, reset balances, or change production. Existing gates remain closed. No completed test suite or automatic Play Mode bootstrap was repeated.

## Current inspected versions

Unity 6000.4.5f1; Authentication 3.7.4; Analytics 6.3.0; Cloud Save 3.4.2; Services APIs 1.1.1; backend CloudCode.Apis 0.0.21 / .NET 9. Current lifecycle, progress and purchase preparation remains un-deployed and disabled. The last implemented batch's local suite was 195/195; that is historical verification, not a new live-service result.

## Important corrections to earlier assumptions

### Economy: use the supported deletion procedure, not a nonexistent currency-delete API

Unity's current Economy privacy documentation explicitly says balances cannot be deleted: inventory items must be deleted and currency balances set to zero using the Economy API with a service account. This is the service-prescribed response to a deletion request, not proof that the underlying currency row no longer exists. Earlier statements that zeroing could never satisfy Economy's prescribed procedure were too strong.

The same documentation says Economy retains real-money purchase store receipts, order IDs and Player IDs indefinitely to prevent duplicate redemption. Do not erase unknown redemption/debit outcomes, promise all purchase records are erased, or infer that deleting Authentication removes Economy's retained history. The app's privacy/deletion disclosure must accurately distinguish removed gameplay data, reset balances, and service-retained purchase records. Local custom receipt/journal retention is not automatically authorized by Unity's retention policy.

Installed `IEconomyAdminApi` manages game configuration only: its `DeleteConfigResource` deletes a resource definition, NOT player data. Do not use it as an account-deletion shortcut.

Sources:
- https://docs.unity.com/en-us/economy/privacy-and-consent/overview.md
- https://docs.unity.com/en-us/oas-economy-admin/2.0.0.md

### Apple: legacy missing-token accounts must not be blocked indefinitely

Apple TN3194 says that when refresh/access tokens and an authorization code are unavailable, account-data deletion must still be fulfilled, with instructions directing the user to Apple's manual revocation guidance and handling the credential-revoked notification. Thus automatic revocation is the preferred path when tokens are available, not an unconditional prerequisite for deleting every legacy account.

Token exchange uses `POST /auth/token`; authorization codes are single-use and expire after five minutes. Revocation uses `POST /auth/revoke` with a refresh/access token and a developer-signed client-secret JWT. HTTP 200 means the token was revoked or was already invalid; invalid tokens are not an excuse to blindly re-exchange a used authorization code. App ID / Services ID must match the authorization request, without a Team ID prefix.

Current `AccountService.RequestAppleIdTokenAsync` returns only the identity token. It does not retain/exchange `AuthorizationCode`, store refresh/access tokens, or implement revocation notifications. No such tokens or credentials were requested, read from secret stores, created, or revoked in this audit. Automatic revocation requires server-side private-key/JWT configuration in a secure secret store, never a client asset or chat message. The live bundle ID must remain `com.Unity-Technologies.com.unity.template.CityBlocks`.

Sources:
- https://developer.apple.com/documentation/technotes/tn3194-handling-account-deletions-and-revoking-tokens-for-sign-in-with-apple
- https://developer.apple.com/documentation/signinwithapplerestapi/generate-and-validate-tokens
- https://developer.apple.com/documentation/signinwithapplerestapi/revoke-tokens

The Apple DocC JSON equivalents were fetched to read the JavaScript-rendered pages.

## Cloud Save cleanup and first-record provisioning

Cloud Save's current REST documentation lists Default, Public, Protected and server-only Private player access classes, plus Private Custom data. Server includes Cloud Code using service credentials. Cleanup must inventory applicable player buckets and any player files, not just the current Default progress key. Private Custom lifecycle data is a separate namespace and is not swept by player-bucket deletes; its temporary evidence/retention and eventual erasure must be explicitly handled.

Service-token access is documented and the local Private Custom adapter compiled against 0.0.21. Actual development-environment authorization and final cleanup are NOT runtime-verified. A player token or an Editor service-account test is not proof of the deployed module's service-token permissions.

The documented write-lock contract and installed `SaveItem` / `SetItemBody` source agree: omit the lock for item creation; omission on an existing item ignores conflict checks. No inspected contract establishes atomic create-if-absent or a safe empty-string sentinel. A read of absence followed by an unlocked write is NOT safe distributed provisioning. A static process semaphore is not a cross-worker guarantee.

Current `PrivateLifecycleStore` correctly refuses a missing CAS anchor. Safe serialized administrative provisioning can support a separately approved disposable development account, but is not a solution for automatic production account creation. Existing accounts also need trustworthy initialization evidence before marking an owner Active; do not infer that a missing welcome marker means a new account.

Exact Unity clarification needed before automatic production provisioning:
1. Does Cloud Save Private Custom support an atomic create-only operation or precondition available to Cloud Code 0.0.21? Request its documented request/response semantics, including concurrent duplicate creation and late creation after deletion.
2. If not, what supported durable single-writer/provisioning mechanism fits the current module stack without relying on per-process locks or overwriting a deletion tombstone?

Sources:
- https://docs.unity.com/en-us/cloud-save/concepts/write-locks.md
- https://docs.unity.com/en-us/cloud-save/privacy-and-consent/overview.md
- https://docs.unity.com/en-us/oas-cloud-save-data-client/1.0.0.md

## Analytics: accepted request is not completed erasure

The documented REST deletion event is `ddnaForgetMe`; Unity documents deletion within seven days of receiving it. The 6.3.0 SDK must have Analytics consent denied before `RequestDataDeletion()` when using the Developer Data framework. Current `AnalyticsSink` already uses the compatible `EndUserConsent.AnalyticsIntent` lane. No defines, packages, consent values or data-collection settings were changed.

Installed `AnalyticsForgetter` marks its `SuccessfullyDeleted` enum when the request upload receives HTTP 2xx. Its callback is explicitly a successful-upload callback. Despite the name, this does NOT establish that backend erasure has completed. Preserve `unity.services.analytics.data_deletion_status` and related SDK persistence until the obligation is handled; never call `PlayerPrefs.DeleteAll()`.

The SDK sends `userID`, `unityInstallationID`, and (when present) `unityPlayerID`. Installed `IdentityManager` defaults Analytics user ID to the installation ID, not the Authentication Player ID, unless an external Analytics user ID is configured. Do not substitute the Authentication ID for the Analytics user ID or claim cross-device/account-only scope without proof. The current account link/status source does not establish that substitution.

Exact Unity clarification needed:
1. Does a `ddnaForgetMe` event containing `unityPlayerID` erase all linked installation user IDs for that player, or only the supplied `userID`? How should legacy multi-device/account-switch histories be handled?
2. Is an account-scoped acceptance/completion query available? If not, which documented acceptance evidence and processing deadline should be disclosed and retained? Do not label an HTTP 2xx upload as completed erasure.

Sources:
- https://docs.unity.com/en-us/analytics/rest-api/request-data-deletion-rest-api.md
- https://docs.unity.com/en-us/analytics/privacy-and-consent/manage-data-privacy.md
- https://docs.unity.com/en-us/analytics/privacy-and-consent/privacy-overview.md

## Authentication and post-deletion recovery

Authentication `DeleteAccountAsync` only deletes Authentication. Installed 3.7.4 source calls `SignOut(true)` after a successful network deletion and clears the access token, session token, player ID and player info. The current client coordinator's normal signed-in/session-match predicate must not be assumed to survive that expected transition. A lost deletion response is a separate uncertain-outcome case.

The retained Private Custom record makes evidence survive player cleanup, but does NOT by itself authenticate the deleted player's subsequent Cloud Code lookup. Current context-bound status endpoints still require a signed-in player. Do not silently create/switch to another account, expose service credentials to the client, or trust a caller-supplied old player ID to solve this.

A production recovery design must identify an authorized status-only route and durable owner/operation proof that remain usable after Authentication erasure. A possible bounded route is an explicit recovery-only authenticated session plus a server-verified opaque recovery capability issued/persisted before deletion; this has NOT been approved as an account-switch operation or implemented. A plain stored operation GUID is not sufficient authorization. No new HTTP host, job platform or compatibility-guard bypass is justified by this audit.

Source:
- https://docs.unity.com/en-us/authentication/delete-accounts.md

## Retention boundary

Economy's documented anti-replay retention is service-owned. The app's Private Custom owner/operation records and local recovery journals require their own minimal-purpose retention, access controls, expiry/cleanup and truthful disclosure. Do not store Apple private keys, raw authorization codes or refresh tokens in ordinary player preferences or generic lifecycle records. Do not infer statutory retention periods, delete unresolved journals, or claim Unity automatically recognizes developer-defined lifecycle fields as personal data.

## Outcome

Read-only audit resolved the supported Economy cleanup procedure and Apple legacy-token fallback, and proved why Analytics upload and ordinary Authentication state cannot serve as final deletion/recovery proof. Remaining first-record provisioning and Analytics scope/completion guarantees require an authoritative answer, while post-Authentication recovery and app-owned retention require a concrete bounded decision. No extra preparation code, deployment, balance reset, account deletion, token exchange/revocation, device build, or Play Mode attempt was performed.
