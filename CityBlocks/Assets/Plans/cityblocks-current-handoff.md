# CityBlocks — compact current handoff

Read this first. Supersedes older Step-45/continuation prompts. Master plan: Assets/Plans/cloud-accounts-economy-monetization-ui-export-rev2.md. Read ONLY relevant sections/current source; old Step-45 automation/capability gates are superseded by the manual policy below. Do not reread the entire master plan or repeat completed tests.

## Priorities / amendments
- Small indie scope. User explicitly: implement only account deletion necessary for Apple's release requirements, NOTHING MORE. No more deletion platforms, extra modules/test-platform expansion, simulator setup or broad backend/security work.
- Finish restoration, account recovery and Delete Account before UI/UX and first-50-level design. Keep purchases/ads/analytics usable. Levels provisional; crash reporting out of scope.
- Keep Steps 42/43 coin continues and 46 analytics consent (consent UI/code already exists; inspect before adding). UI export Steps 47–51 held until redefined. Step 44 Rescue IAP cancelled; no RMP_RESCUE/direct paid moves.
- Continues: +5 moves; 500 / 1000 / 1500 coins (third onward). IAP credits wallet only, never auto-spends/resumes.
- Preserve all ten store offers and existing shapes/styles. Six mapped products: cityblocks.noads and cityblocks.bundle.{starter,small,medium,large,mega}; four legacy IDs CityBlocks400Gems/1000Gems/3000Gems/10000Gems have deferred backend rework. General CheckoutEnabled remains false; separate explicit native development/Sandbox purchase/restore lanes exist. Do not disable/replace them. Starter eligibility still requires server proof.

## Step 45 — minimum manual deletion version ACTIVATED / BUILT
User chose in-app request + developer manual Unity Cloud fulfilment within 3 days. After SERVER RECEIPT, clear only the requesting owner's local progress and sign out. UI says Deletion requested, not falsely Account deleted. Fresh guest is an explicit Start fresh action, never a side effect of reset/status. Preserve request reference, required purchase/recovery evidence, other owners/environments and consent preferences.

Production project 59df1639-a463-491f-8463-f5c8050ff1a0; environment 1d180f4b-47aa-4b56-b5ce-92ac83466f57. Private Custom ID cityblocks_deletion_requests, key requests: provisioned/read back, 0 requests at activation.
Production module CityBlocksAccounts exposes RequestAccountDeletion/GetAccountDeletionRequest only. Assets/CloudCode/CityBlocksAccounts.ccmr -> CityBlocksAccountsCCM/CityBlocksAccounts.sln; links existing CityBlocksCCM/CityBlocks/ManualDeletionRequests.cs. Existing gameplay/purchase CityBlocks module NOT redeployed.
Client AccountDeletionService.LiveEnabled is production/release-only; Editor/development disabled. ManualAccountDeletion transport calls CityBlocksAccounts. Relevant client source: AccountDeletionService.cs, ManualAccountDeletion.cs, ManualLocalAccountClosure*.cs, AccountSettingsPanel.cs; scoped sync/wallet/auth hooks already wired.

Operator procedure: CityBlocksCCM/ManualAccountDeletionOperations.md. Deleting Authentication alone does NOT delete associated Cloud Save/Economy data. Inventory deletion + zero currency balances is Unity's prescribed Economy cleanup; service-owned IAP history retained for anti-replay. Analytics erasure asynchronous (up to 7 days after submission), upload acceptance != completion. Apple missing-token legacy fallback must not indefinitely block data deletion. No automated backend erasure/revocation job is being enabled. Operator must fulfil/notify within the truthful policy and control late writes before final cleanup.

## Verification / release output
- Earlier backend suite 211/211; new local closure/client/UI fixtures 77 passed with TEMPORARY files. One test-only long/int cast corrected. No actual SDK destructive device test claimed.
- Development queue/live RPC checks passed on isolated anonymous IDs: receipt, exact 72h deadline, replay/status, unlisted-owner denial; current game login/save checksums unchanged. Isolated CityBlocksDeletionDev module exists; no further test work wanted. Details: CityBlocksDeletionDevCCM/DevelopmentDeploymentReport.md. Test IDs mdMqaw0En6Sq0G7LdqhHNSBbJUS1 / A529dp66isAeKar8gzKUkPdTVimz; test request 94b7c59a1f5f4fb2b300b0dcd8d379a5. Credentials erased; no test-account deletion authorized.
- Production account-only .NET build: 0 warnings/errors. Production queue/module activation read-back passed WITHOUT submitting requests or deleting accounts/data, spending coins or revoking providers.
- Ordinary iOS RELEASE Xcode export SUCCEEDED, 0 errors / 21 existing warnings:
  Builds/CityBlocks-Minimal-Account-Deletion-20261207-012356
  DeviceSDK; live bundle unchanged. NOT signed/archived/submitted to App Store. Do not fix unrelated IAP-obsolete/UI warnings as scope creep.

## Boundaries / next work
Activation/build approval was consumed, not standing approval for further production changes, real deletion/revocation, purchases/spending, account switching, reinstall or new builds. Do not resume cancelled SDK/simulator/testing-platform work. Actual SDK local sign-out/fresh-start remains unverified; user declined additional test setup and explicitly narrowed scope. Operator monitoring/fulfilment remains necessary; Apple acceptance is not guaranteed.
Next only as requested: normal release signing/archive/submission or the next approved original-plan batch. No automatic new feature expansion. Meaningful batch -> one verification -> review stop.
Automatic Play Mode bootstrap previously stalled WaitingForCompile/NOT_READY: DO NOT retry it unchanged. User manually invoked live continue test successfully: 1110 -> 610 from one 500 debit, +5 fixture moves; replay/lost-return status and insufficient 1000 case passed. Additional spends/offline/relaunch/fail-screen tests unverified; need scoped approval.

Unity 6000.4.5f1; iOS; URP-HighFidelity; Legacy input; uGUI/TMP portrait. Root /Users/trevor/Documents/GitHub/cityblocks/CityBlocks. Bundle MUST remain com.Unity-Technologies.com.unity.template.CityBlocks. Development d2bd855b-8d2a-415c-85cc-ce00b5220dd9; release -> production, separate auth profiles. Backend .NET9/CloudCode.Apis0.0.21; dotnet /usr/local/share/dotnet/dotnet. Same-file edits strictly sequential. Preserve owner queues/migration/purchase history; no PlayerPrefs.DeleteAll or package guard bypass. Save scene/prefab edits before reload. No new plan files unless requested.
Last checked: MainMenu saved/clean, outside Play Mode, compilation clean.
