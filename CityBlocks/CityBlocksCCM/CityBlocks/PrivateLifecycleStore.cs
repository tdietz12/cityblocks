using System;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    // Shared owner contract for the gameplay module's manual deletion-request code.
    // CityBlocksAccounts supplies its own equivalent type; its linked source remains unchanged.
    public sealed class AccountOwner
    {
        public string ProjectId { get; set; } = "";
        public string EnvironmentId { get; set; } = "";
        public string PlayerId { get; set; } = "";
        public bool Valid => !string.IsNullOrWhiteSpace(ProjectId) && !string.IsNullOrWhiteSpace(EnvironmentId) && !string.IsNullOrWhiteSpace(PlayerId);
        public bool Matches(AccountOwner? other) => Valid && other != null && other.Valid &&
            ProjectId == other.ProjectId && EnvironmentId == other.EnvironmentId && PlayerId == other.PlayerId;
    }

    internal static class AccountLifecycleGuard
    {
        internal static Task EnsureMutationAllowedAsync(Unity.Services.CloudCode.Apis.IGameApiClient api,
            Unity.Services.CloudCode.Core.IExecutionContext context, string bootstrapOperationId = "")
        {
            // Preserve the existing call surface and fail-closed manual-request check.
            // The separate automated lifecycle migration was never enabled.
            return ManualDeletionRequests.EnsureNoRequestAsync(api, context);
        }
    }
}
