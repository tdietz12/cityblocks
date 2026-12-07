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
        internal static bool PurchaseWritesEnabled => false;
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
