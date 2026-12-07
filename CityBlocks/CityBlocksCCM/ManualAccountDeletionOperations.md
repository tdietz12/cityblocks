# Manual account deletion operations

## Chosen policy

Players initiate deletion in Main Menu → Settings → Delete Account. The confirmation says **Deletion requested**, not Account deleted. The developer manually fulfils the request in Unity Cloud.

The target is **3 days (72 hours from server receipt)** for the CityBlocks account and game data. Analytics deletion may take up to seven days after its deletion request is submitted; Unity Economy documents service-retained purchase records for anti-replay. These are disclosed exceptions, not permission to retain all original player data indefinitely.

Once the server acknowledges the request, the app clears this account's owned local progress and signs out of the current auth profile. It retains the request reference and required purchase/recovery evidence, not an active copy of the old game progress. It does not automatically delete Authentication, cloud data, inventory, coins, provider tokens or purchase history. Existing automatic-deletion/lifecycle preparation remains disabled and is not required to create a case.

A fresh guest is created only when the player explicitly selects **Start fresh** after verified local closure. Closing the device account, viewing its receipt, and recovering a partial local reset do not create another account. Cached/provider restoration of the closed owner is refused. Other owners/environments and legacy/pending purchase evidence are not swept.

## Current release state

- Production request endpoints are deployed as `CityBlocksAccounts` (request/status only). The existing gameplay/purchase `CityBlocks` module was not redeployed.
- Production environment: `1d180f4b-47aa-4b56-b5ce-92ac83466f57`, project `59df1639-a463-491f-8463-f5c8050ff1a0`.
- The production Private Custom request queue is provisioned and read-back verified, with zero requests at activation.
- `AccountDeletionService.LiveEnabled` enables release/production builds only; Editor and development remain disabled. The app must be rebuilt/shipped for the new client route to take effect.
- Backend `ManualDeletionRequests.IsEnabledFor` restricts submission/status to that exact production project/environment.
- Activation submitted no deletion request, deleted no account/data, and performed no purchase/coin/provider operation. Manual fulfilment remains your responsibility within three days, including associated Cloud Save/Economy data rather than Authentication alone.
- Current local owner closure and receipt handling do not establish a global hold on older devices. Prevent new writes/access before manual final cleanup and verify the result; no broader backend automation is being deployed.

## One-time queue setup — do not execute without approval

Use the intended Unity project and environment. Private Custom Cloud Save:

- Custom ID: `cityblocks_deletion_requests`
- Key: `requests`
- Initial JSON value: `{"Version":1,"Requests":[]}`

This is ONE pre-provisioned queue per environment, not an unsafe new lifecycle record per player. Provision only while the request endpoint is disabled and only if the key does not exist. Never overwrite an existing queue with an empty one. The backend requires its existing write lock and never creates or force-overwrites it automatically.

Requests contain trusted project/environment/player IDs, a request reference, server receipt/due timestamps and optional client-reported Analytics user ID. No password, Apple token, receipt, private key, name or email is included. Analytics user ID is metadata for manual verification, not authority to erase another person's data. Requests are limited to 256 outstanding cases; a full/unavailable queue refuses a new request rather than dropping a case.

## When a player submits

1. The app saves owner/environment-bound intent before calling `RequestAccountDeletion`.
2. The server obtains the owner from authenticated Cloud Code context and adds a case using CAS.
3. An exact authenticated receipt is saved on the device. A repeated request for the same account returns the original reference and deadline; it does not extend the three-day target.
4. An uncertain submission retains its reference. An explicit resend uses the same idempotent metadata-only request; it is not a destructive retry. After restart, request recovery can restore only the same owner's existing cached session in the same auth profile. Missing/foreign credentials are refused, not replaced with an anonymous account. If manual backend deletion has already made the original login unavailable, the app retains the reference and does not guess completion; the chosen manual support/notification process must handle that case.
5. `GetAccountDeletionRequest` reads status only. A missing case is NOT interpreted as completed deletion. The app never silently creates or switches accounts for a status lookup.

The request ID is shown to the player. Inspect the queue regularly enough to meet the 72-hour target; there is no new polling service, job platform, push notification or email delivery system.

## Manual fulfilment checklist

Perform each action only for the exact queued project, environment and player after verifying the case. This document is not authority for the assistant to execute those actions.

1. **Review pending purchases/rewards/debits.** Preserve and reconcile unknown outcomes; do not discard evidence just to clear the account. Verify the scope of any Analytics user ID supplied by the device.
2. **Prevent further writes while processing.** The prepared updated module refuses new journal mutations for queued owners, and the requesting device holds new writes. Old direct Cloud Save clients and already-in-flight writes are NOT magically fenced. Use the supported account-access/admin controls and account for cached-token/in-flight lifetimes before the final purge/read-back. Do not remove the queue hold prematurely.
3. **Cloud Save:** Remove applicable Default/Public/Protected/Private player data and any player files. Do not delete other players' data or game-wide configuration. Do not erase unrelated Private Custom records.
4. **Economy:** Delete that player's inventory items and set currency balances to zero using the service-prescribed procedure. Deleting a resource definition is not player cleanup. Zeroing is not literal row erasure; service-owned real-money purchase history is retained under Unity's anti-replay policy.
5. **Analytics:** Submit the appropriate scoped deletion request before losing the relevant identity evidence, and record acceptance/processing deadline. An SDK "SuccessfullyDeleted" flag or HTTP 2xx only proves successful upload. Follow the documented consent flow and preserve SDK deletion persistence; never call `PlayerPrefs.DeleteAll()`. Do not invent cross-device deletion scope.
6. **Sign in with Apple:** Revoke valid retained tokens when available using secure server credentials. For legacy accounts without tokens/code, follow Apple TN3194's manual-revocation guidance instead of indefinitely refusing account-data deletion. No Apple secrets belong in the queue or client assets.
7. **Authentication:** Delete the Unity player account using the supported Dashboard/API operation. This deletes Authentication only; it is NOT a substitute for the preceding associated-data cleanup.
8. **Verify and notify:** Check applicable data cleanup, absence/zero balances and any late writes; accurately distinguish asynchronous Analytics processing and retained purchase records. Notify the requester through the chosen completion process. Retain only minimal case/anti-replay bookkeeping for a justified period, then remove the processed queue row with concurrency-safe tooling. Never reset the entire queue or treat an absent row as proof of deletion.

## Manual fulfilment / release notes

- Development request integration was verified, and the approved production queue/module were deployed and read back without submitting a production request.
- Monitor and fulfil requests within three days, including associated game data and the required provider/privacy actions. Inform the requester when fulfilment is complete; do not claim that a queued request or missing row proves deletion.
- Local closure happens after request receipt. It clears only owned progress and the current auth profile, preserving required purchase/recovery evidence and other owners/environments. A fresh guest remains an explicit user action, not backend-deletion confirmation.
- No additional simulator/device-test platform is part of this minimal activation. Real SDK device deletion was not exercised during activation.
- Keep existing purchases/restoration intact, apply limited-purpose retention, and keep disclosures accurate about Analytics latency and service-retained purchase records.

## References

- Economy deletion/retention: https://docs.unity.com/en-us/economy/privacy-and-consent/overview.md
- Authentication deletion scope: https://docs.unity.com/en-us/authentication/delete-accounts.md
- Analytics processing: https://docs.unity.com/en-us/analytics/rest-api/request-data-deletion-rest-api.md
- Apple deletion/revocation: https://developer.apple.com/documentation/technotes/tn3194-handling-account-deletions-and-revoking-tokens-for-sign-in-with-apple

No deployment, provisioning, real request submission, account deletion, data reset, provider revocation, spending or device build was performed by writing this procedure.
