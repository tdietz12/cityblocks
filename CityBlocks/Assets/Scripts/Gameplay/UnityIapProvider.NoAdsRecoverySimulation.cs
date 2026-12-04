#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Text;
using System.Threading.Tasks;

namespace Gameplay
{
    public sealed partial class UnityIapProvider
    {
        // All inputs, wallet reads and confirmations below are detached local fixtures.
        // No production provider instance, native orders, journal or cloud state is accessed.
        internal static async Task<string> RunNoAdsRecoverySimulationAsync()
        {
            var output = new StringBuilder("SIMULATION — NOT REINSTALL VERIFICATION\nDetached native-order facts and cloud replies.\n");
            string[] names = { "Confirmed + cloud owned", "Cloud ownership missing", "Fresh cloud read failed",
                "Pending native order", "Retained history conflict", "Local proof present", "Account/session changed",
                "Scope changed during read", "Order changed during read" };
            ValidatedRestoreResult[] expected = { ValidatedRestoreResult.AlreadyConfirmed, ValidatedRestoreResult.CloudEntitlementMissing,
                ValidatedRestoreResult.WalletUnavailable, ValidatedRestoreResult.ScopeOrOrderChanged,
                ValidatedRestoreResult.ScopeOrOrderChanged, ValidatedRestoreResult.ScopeOrOrderChanged,
                ValidatedRestoreResult.ScopeOrOrderChanged, ValidatedRestoreResult.ScopeOrOrderChanged,
                ValidatedRestoreResult.ScopeOrOrderChanged };
            int passed = 0;
            for (int i = 0; i < names.Length; i++)
            {
                bool scope = i != 6;
                bool orderCurrent = true;
                bool nativeConfirmed = i != 3;
                bool hasHistory = i == 4;
                bool hasProof = i == 5;
                int walletReads = 0;
                int confirmations = 0;
                int scenario = i;
                var result = await VerifyValidatedRestoreAsync(nativeConfirmed, false,
                    () => scope,
                    () => orderCurrent && CloudOwnedRecoveryEligible(hasProof, hasHistory, nativeConfirmed),
                    () =>
                    {
                        walletReads++;
                        if (scenario == 7) scope = false;
                        if (scenario == 8) orderCurrent = false;
                        return Task.FromResult(scenario != 2);
                    },
                    () => scenario != 1,
                    () => confirmations++);
                int expectedReads = i == 3 || i == 4 || i == 5 || i == 6 ? 0 : 1;
                bool ok = result == expected[i] && walletReads == expectedReads && confirmations == 0;
                if (ok) passed++;
                output.Append(ok ? "PASS: " : "FAIL: ").Append(names[i]).Append('\n');
            }
            output.Append("Saved-proof pending — SYNTHETIC:\n");
            passed += await AppendPendingRecoverySimulationAsync(output);
            int total = names.Length + 6;
            output.Append("RESULT: ").Append(passed).Append('/').Append(total).Append(passed == total ? " PASSED" : " FAILED");
            output.Append("\nNo native Restore, purchase, grant, network request, or persistent writes.\nReal account/proof untouched. Not real Apple interruption evidence.");
            return output.ToString();
        }

        private static async Task<int> AppendPendingRecoverySimulationAsync(StringBuilder output)
        {
            const string owner = "SYNTHETIC_OWNER";
            const string token = "11111111-1111-1111-1111-111111111111";
            string[] names = { "Pending once; duplicates blocked", "Pending proof missing",
                "Pending cloud read failed", "Pending cloud ownership missing", "Pending session changed",
                "Already-confirmed original blocked" };
            ValidatedRestoreResult[] expected = { ValidatedRestoreResult.AwaitingConfirmation, ValidatedRestoreResult.ScopeOrOrderChanged,
                ValidatedRestoreResult.WalletUnavailable, ValidatedRestoreResult.CloudEntitlementMissing,
                ValidatedRestoreResult.ScopeOrOrderChanged, ValidatedRestoreResult.PendingInconsistent };
            int passed = 0;
            for (int i = 0; i < names.Length; i++)
            {
                // Construct detached proof; NEVER read, replace, bind or save the real recovery journal.
                var proof = new CloudServices.ApplePurchaseRecovery.Entry
                {
                    owner = owner, environment = "development", accountToken = token, transaction = "SYNTHETIC_TRANSACTION",
                    product = "cityblocks.noads", economyId = "RMP_NOADS", localCost = 499, currency = "USD",
                    redemptionStarted = true, validated = i != 1, confirmed = i == 5,
                    rewards = new System.Collections.Generic.List<CloudServices.ApplePurchaseRecovery.Reward>
                    { new CloudServices.ApplePurchaseRecovery.Reward { id = "NO_ADS", amount = 1, inventory = true } }
                };
                bool scope = true;
                bool confirmationStarted = false;
                int confirmations = 0;
                int reads = 0;
                int scenario = i;
                bool proofMatches = CloudServices.ApplePurchaseRecovery.ValidatedNoAdsProofMatches(proof, owner, "development", token);
                Action callback = () =>
                {
                    if (TryBeginRestoreConfirmation(false, proofMatches, true, ref confirmationStarted)) confirmations++;
                };
                var result = await VerifyValidatedRestoreAsync(false,
                    proofMatches && MayFinishRestoredPending(proof.confirmed, proof.transaction, proof.transaction),
                    () => scope,
                    () => proofMatches && RestoreTransactionMatches(proof.transaction, proof.transaction, token, proof),
                    () =>
                    {
                        reads++;
                        if (scenario == 4) scope = false;
                        return Task.FromResult(scenario != 2);
                    },
                    () => scenario != 3,
                    callback);
                bool duplicateBlocked = true;
                if (i == 0)
                {
                    callback(); callback(); // Repeated synthetic callbacks exercise the real confirmation latch.
                    duplicateBlocked = confirmations == 1 && confirmationStarted;
                }
                bool ok = result == expected[i] && reads == (i == 1 ? 0 : 1) &&
                    confirmations == (i == 0 ? 1 : 0) && confirmationStarted == (i == 0) && duplicateBlocked &&
                    proof.confirmed == (i == 5) && proof.redemptionStarted && proof.validated == (i != 1);
                if (ok) passed++;
                output.Append(ok ? "PASS: " : "FAIL: ").Append(names[i]).Append('\n');
            }
            return passed;
        }
    }
}
#endif
