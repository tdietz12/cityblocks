using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Gameplay;

namespace CloudServices
{
    internal static partial class ApplePurchaseRecovery
    {
        internal static List<Reward> ProductionRewards(StoreOfferDefinition offer)
        {
            if (!SupportedOffer(offer) || offer.includedUses == null) return null;
            if (offer.noAdsOffer)
                return offer.coinReward == 0 && offer.includedUses.deleteUses == 0 && offer.includedUses.deleteRowUses == 0 &&
                    offer.includedUses.levelUpUses == 0 && offer.includedUses.extraTurnsUses == 0
                    ? new List<Reward> { new Reward { id = "NO_ADS", amount = 1, inventory = true } } : null;
            int coins, uses;
            switch (offer.productId)
            {
                case "cityblocks.bundle.small": coins = 2500; uses = 3; break;
                case "cityblocks.bundle.medium": coins = 6000; uses = 5; break;
                case "cityblocks.bundle.large": coins = 16000; uses = 12; break;
                case "cityblocks.bundle.mega": coins = 35000; uses = 25; break;
                default: return null;
            }
            if (offer.coinReward != coins || offer.includedUses.deleteUses != uses || offer.includedUses.deleteRowUses != uses ||
                offer.includedUses.levelUpUses != uses || offer.includedUses.extraTurnsUses != uses) return null;
            return new List<Reward> {
                new Reward { id = "COINS", amount = coins }, new Reward { id = "PU_DELETE", amount = uses },
                new Reward { id = "PU_LOOKAHEAD", amount = uses }, new Reward { id = "PU_LEVELUP", amount = uses },
                new Reward { id = "PU_EXTRATURNS", amount = uses } };
        }

        private static bool ProductionProofMatches(Entry entry, List<Reward> expected, ServerMutationPreparation.PurchaseResponse response)
        {
            var proof = response?.Value;
            return response?.Status == "applied" && proof != null && proof.Verified && entry != null &&
                proof.Owner == entry.owner && entry.environment == "production" && proof.Environment == "1d180f4b-47aa-4b56-b5ce-92ac83466f57" &&
                proof.TransactionId == entry.transaction && proof.ProductId == entry.product &&
                Guid.TryParse(proof.AccountToken, out var serverToken) && Guid.TryParse(entry.accountToken, out var nativeToken) && serverToken == nativeToken &&
                Guid.TryParseExact(proof.OperationId, "N", out _) && proof.SignedTransactionHash != null && proof.SignedTransactionHash.Length == 64 &&
                RewardsMatch(expected, proof.Rewards);
        }

        internal static async Task<bool> RedeemSignedProductionAsync(Entry entry, string signedTransaction, List<Reward> expected,
            long session, Func<bool> storeSessionMatches, bool maySubmit)
        {
            if (!ServerMutationPreparation.ProductionWritesEnabled || entry == null || expected == null ||
                !ProductionNativeSessionMatches(entry.owner, session, entry.environment) || !storeSessionMatches()) return false;
            string key = entry.environment + ":" + entry.transaction;
            if (!InFlight.Add(key)) return false;
            try
            {
                // Never migrate an uncertain legacy direct-Economy redemption into this server grant lane.
                if (entry.redemptionStarted && !Guid.TryParseExact(entry.serverOperationId, "N", out _)) return false;
                if (!entry.redemptionStarted)
                {
                    entry.serverOperationId = Guid.NewGuid().ToString("N");
                    entry.signedTransaction = signedTransaction;
                    entry.redemptionStarted = true;
                    RecordDiagnostic(entry, "server_redemption_submitted"); // Durable before any server request.
                }
                if (string.IsNullOrEmpty(entry.signedTransaction) && !string.IsNullOrEmpty(signedTransaction))
                {
                    entry.signedTransaction = signedTransaction;
                    Save();
                }
                var response = await ServerMutationPreparation.CheckPurchaseStatusAsync(entry);
                if (!ProductionNativeSessionMatches(entry.owner, session, entry.environment) || !storeSessionMatches()) return false;
                if (!ProductionProofMatches(entry, expected, response))
                {
                    // Confirmed Apple history is read-only. Cached proof whose server record vanished is never re-granted.
                    if (!maySubmit || entry.validated || string.IsNullOrEmpty(entry.signedTransaction) || response == null ||
                        (response.Status != "not_found" && response.Status != "pending" && response.Status != "conflict")) return false;
                    // Same transaction + same operation only. Backend CAS progress resumes known-completed steps;
                    // it never repeats an uncertain grant_started Economy operation. No direct SDK redemption fallback.
                    response = await ServerMutationPreparation.SubmitSignedPurchaseAsync(entry);
                }
                if (!ProductionProofMatches(entry, expected, response))
                {
                    RecordDiagnostic(entry, "server_outcome_pending");
                    return false;
                }
                entry.rewards = response.Value.Rewards;
                entry.validated = true;
                RecordDiagnostic(entry, "server_validated"); // Proof stays with its original owner even if session changed.
                return ProductionNativeSessionMatches(entry.owner, session, entry.environment) && storeSessionMatches();
            }
            catch (Exception exception)
            {
                RecordDiagnostic(entry, "client_error", failureType: exception.GetType().Name);
                UnityEngine.Debug.LogWarning("[IAP] Signed purchase outcome retained for server status recovery; no local grant or direct receipt retry.");
            }
            finally { InFlight.Remove(key); }
            return false;
        }
    }
}
