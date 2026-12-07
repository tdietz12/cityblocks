# Development deletion-request deployment checkpoint

## Authorized scope and completed work

- Project: `59df1639-a463-491f-8463-f5c8050ff1a0`.
- Environment: **development**, `d2bd855b-8d2a-415c-85cc-ce00b5220dd9`.
- Private Custom queue: `cityblocks_deletion_requests`, key `requests`; provisioned once with an empty Version 1 queue and confirmed by admin read-back. Existing requests were not overwritten.
- Isolated deployed module: **CityBlocksDeletionDev**, referenced by `Assets/CloudCode/CityBlocksDeletionDev.ccmr` and built from `CityBlocksDeletionDevCCM/CityBlocksDeletionDev.sln`.
- Existing `CityBlocks` module was not selected or redeployed. No module or data write targeted production.
- The isolated assembly links the existing manual queue implementation but does not include gameplay/reward/purchase/deletion orchestration. Its test request/status functions require the exact approved project/environment and the allowed disposable player ID.
- Native Deployment API project/environment providers were temporarily frozen through their supported public interfaces for the entire upload, then restored. No package source, compatibility guards, or Unity-generated defines were altered.
- Standalone .NET 9 build passed with zero warnings/errors; remote deployment and module metadata read-back succeeded.

## Disposable identities — development only

- Allowed test identity: `mdMqaw0En6Sq0G7LdqhHNSBbJUS1`.
- Unlisted/denied test identity: `A529dp66isAeKar8gzKUkPdTVimz`.
- Actual queued test request: `94b7c59a1f5f4fb2b300b0dcd8d379a5`.

These anonymous identities were created using separate Services APIs game-client instances, not the game's current Authentication SDK profile. Their tokens were held only in Editor session memory and erased after the successful backend checks. No credentials are included in this report or client assets. The identities and the one queued request still exist in development; do not fulfil the test case as a customer request or delete it without separately approved cleanup.

## Live backend checks passed

1. Allowed identity receives an exact owner/project/environment/request-reference receipt.
2. The server deadline is exactly 72 hours after receipt.
3. Explicit duplicate submission returns the same reference and deadline.
4. Status reads return the original receipt.
5. Unlisted identity cannot submit a case or read the allowed player's case.
6. The original globally disabled `RequestAccountDeletion` entry point remains unavailable even in the isolated module.
7. Admin queue read-back contains exactly one new test case after replay and denial checks.
8. Before/after runtime SDK state, profile/player/session-presence metadata and checksums of the current game save files match. No current game profile or save files were changed.

No purchase, coin debit, provider revocation, backend account deletion, Unity Play Mode setup or device build occurred. The main application's `AccountDeletionService.LiveEnabled` and the shared backend `ManualDeletionRequests.LiveEnabled` remain false.

## Remaining test gate

Actual Unity SDK local file clearing/sign-out and explicit fresh guest creation have NOT been live-tested on a disposable device/profile. Prior temporary-file and client/UI fixture tests are not claimed as that device verification and were not rerun here.

The main game uses the `development` auth profile and shared on-device save paths. Switching its current Editor/game account to a test identity would risk adopting/clearing current progress. Do not do that as a shortcut. Complete this stage in a new isolated iOS simulator or an explicitly disposable device/app sandbox, with any required development-test build approved separately. Production/default player-facing enablement remains closed.
