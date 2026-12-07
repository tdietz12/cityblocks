using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace CloudServices
{
    internal static class ServerMutationPreparation
    {
        // Separate deployment/native verification and legacy-writer closure are required before changing these.
        internal static bool ProgressWritesEnabled => false;
        internal static bool PurchaseWritesEnabled => false; // Preserve the existing development/direct-Economy lanes.
        internal static bool ProductionWritesEnabled => true; // Native production scope + deployed-server readiness still required.
private const string ProgressPrefix = "cityblocks_fenced_progress_v1_";
        [Serializable] private sealed class ProgressIntent
        {
            public int version = 1;
            public string owner;
            public string environment;
            public string operationId;
            public CloudProgressData snapshot;
        }
        [Serializable] private sealed class ProgressResponse
        {
            public string Status;
            public CloudProgressData Value;
        }
        [Serializable] internal sealed class PurchaseProof
        {
            public string TransactionId;
            public string ProductId;
            public string Owner;
            public string Environment;
            public string AccountToken;
            public string OperationId;
            public string SignedTransactionHash;
            public bool Verified;
public List<ApplePurchaseRecovery.Reward> Rewards;
        }
        [Serializable] internal sealed class PurchaseResponse
        {
            public string Status;
            public PurchaseProof Value;
        }

        internal static async Task<CloudProgressData> SynchronizeProgressAsync(string owner, CloudProgressData snapshot,
            string environment, Func<bool> isCurrent)
        {
            if (!ProgressWritesEnabled) throw new InvalidOperationException("Server progress migration is not enabled.");
            string key = ProgressPrefix + environment + "_" + owner;
            string saved = PlayerPrefs.GetString(key, "");
            bool recovery = !string.IsNullOrEmpty(saved);
            var intent = recovery ? JsonUtility.FromJson<ProgressIntent>(saved) : new ProgressIntent
            {
                owner = owner, environment = environment, operationId = Guid.NewGuid().ToString("N"),
                snapshot = ProgressMerge.Merge(snapshot, null)
            };
            if (intent == null || intent.version != 1 || intent.owner != owner || intent.environment != environment ||
                intent.snapshot == null || !Guid.TryParseExact(intent.operationId, "N", out _) || !isCurrent())
                throw new InvalidOperationException("Progress intent ownership is invalid; retain it.");
            if (!recovery)
            {
                // A crash before submission is still uncertain: next invocation reads status, never resubmits.
                PlayerPrefs.SetString(key, JsonUtility.ToJson(intent));
                PlayerPrefs.Save();
            }
            var response = await Unity.Services.CloudCode.CloudCodeService.Instance.CallModuleEndpointAsync<ProgressResponse>(
                CloudFunctions.ModuleName, recovery ? "GetFencedProgressStatus" : "SynchronizeProgress",
                new Dictionary<string, object> { { "operationId", intent.operationId }, { "progress", intent.snapshot } });
            if (!isCurrent() || response == null || response.Status != "applied" || response.Value == null)
                throw new InvalidOperationException("Progress outcome is pending; retained for read-only recovery.");
            PlayerPrefs.DeleteKey(key);
            PlayerPrefs.Save();
            // Return only acknowledged server progress. CloudProgressSync retains newer local work as dirty.
            return ProgressMerge.Merge(response.Value, null);
        }

        internal static Task<PurchaseResponse> SubmitPurchaseAsync(ApplePurchaseRecovery.Entry entry, string appReceipt)
        {
            if (!PurchaseWritesEnabled) throw new InvalidOperationException("Server purchase migration is not enabled.");
            return Unity.Services.CloudCode.CloudCodeService.Instance.CallModuleEndpointAsync<PurchaseResponse>(
                CloudFunctions.ModuleName, "RedeemFencedApplePurchase", new Dictionary<string, object>
                {
                    { "request", new Dictionary<string, object>
                        {
                            { "OperationId", entry.serverOperationId }, { "TransactionId", entry.transaction },
                            { "ProductId", entry.product }, { "EconomyId", entry.economyId }, { "AccountToken", entry.accountToken },
                            { "AppReceipt", appReceipt }, { "LocalCost", entry.localCost }, { "Currency", entry.currency }
                        }
                    }
                });
        }
        [Serializable] private sealed class PurchaseAccountResponse
        {
            public string Status;
            public string Owner;
            public string Environment;
            public string AccountToken;
            public bool CanStartPurchase;
        }

        internal static async Task<bool> ProductionServerAvailableAsync(string owner, long session)
        {
            if (!ProductionWritesEnabled || !ApplePurchaseRecovery.ProductionNativeSessionMatches(owner, session, "production")) return false;
            // The former closed endpoint returns unavailable. The implemented endpoint reads this impossible transaction
            // as not_found. This is a read-only version/readiness probe, not a grant, token registration or purchase.
            var response = await Unity.Services.CloudCode.CloudCodeService.Instance.CallModuleEndpointAsync<PurchaseResponse>(
                CloudFunctions.ModuleName, "GetFencedApplePurchaseStatus", new Dictionary<string, object>
                {
                    { "operationId", Guid.NewGuid().ToString("N") }, { "transactionId", "0" }, { "productId", "cityblocks.noads" }
                });
            return response?.Status == "not_found" && ApplePurchaseRecovery.ProductionNativeSessionMatches(owner, session, "production");
        }

        internal static async Task<string> PrepareProductionAccountAsync(string owner, long session, bool forPurchase = false)
        {
            if (!ProductionWritesEnabled || !ApplePurchaseRecovery.ProductionNativeSessionMatches(owner, session, "production")) return null;
            var response = await Unity.Services.CloudCode.CloudCodeService.Instance.CallModuleEndpointAsync<PurchaseAccountResponse>(
                CloudFunctions.ModuleName, "GetApplePurchaseAccountToken", new Dictionary<string, object>());
            if (response?.Status != "ready" || (forPurchase && !response.CanStartPurchase) || response.Owner != owner || response.Environment != "1d180f4b-47aa-4b56-b5ce-92ac83466f57" ||
!Guid.TryParse(response.AccountToken, out var token) || !ApplePurchaseRecovery.ProductionNativeSessionMatches(owner, session, "production")) return null;
            return token.ToString();
        }

        internal static Task<PurchaseResponse> SubmitSignedPurchaseAsync(ApplePurchaseRecovery.Entry entry)
        {
            if (!ProductionWritesEnabled || entry == null ||
                !ApplePurchaseRecovery.ProductionNativeSessionMatches(entry.owner, AccountService.SessionRevision, entry.environment) ||
                !Guid.TryParseExact(entry.serverOperationId, "N", out _) || string.IsNullOrEmpty(entry.signedTransaction))
                throw new InvalidOperationException("No scoped signed purchase intent exists.");
            return Unity.Services.CloudCode.CloudCodeService.Instance.CallModuleEndpointAsync<PurchaseResponse>(
                CloudFunctions.ModuleName, "RedeemFencedApplePurchase", new Dictionary<string, object>
                {
                    { "request", new Dictionary<string, object>
                        {
                            { "OperationId", entry.serverOperationId }, { "TransactionId", entry.transaction },
                            { "ProductId", entry.product }, { "EconomyId", entry.economyId }, { "AccountToken", entry.accountToken },
                            { "SignedTransaction", entry.signedTransaction }, { "LocalCost", entry.localCost }, { "Currency", entry.currency }
                        }
                    }
                });
        }

        // No callback, local grant, confirmation or automatic retry. Caller must validate session and proof.
        internal static async Task<PurchaseResponse> CheckPurchaseStatusAsync(ApplePurchaseRecovery.Entry entry)
{
            if (entry == null || !Guid.TryParseExact(entry.serverOperationId, "N", out _))
                throw new InvalidOperationException("No owner-bound server purchase operation exists.");
            string owner = entry.owner;
            string environment = entry.environment;
            long session = AccountService.SessionRevision;
            if (!ApplePurchaseRecovery.SessionMatches(owner, session, environment)) return null;
            var response = await Unity.Services.CloudCode.CloudCodeService.Instance.CallModuleEndpointAsync<PurchaseResponse>(
                CloudFunctions.ModuleName, "GetFencedApplePurchaseStatus", new Dictionary<string, object>
                {
                    { "operationId", entry.serverOperationId }, { "transactionId", entry.transaction }, { "productId", entry.product }
                });
            return ApplePurchaseRecovery.SessionMatches(owner, session, environment) ? response : null;
        }
    }
}
