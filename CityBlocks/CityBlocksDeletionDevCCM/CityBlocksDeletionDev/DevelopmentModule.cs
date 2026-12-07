using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace CityBlocks.CloudCode
{
    // Standalone test assembly supplies only the owner DTO required by the linked queue source.
    public sealed class AccountOwner
    {
        public string ProjectId { get; set; } = "";
        public string EnvironmentId { get; set; } = "";
        public string PlayerId { get; set; } = "";
        public bool Valid => !string.IsNullOrWhiteSpace(ProjectId) && !string.IsNullOrWhiteSpace(EnvironmentId) && !string.IsNullOrWhiteSpace(PlayerId);
    }
    public sealed class DevelopmentModuleSetup : Unity.Services.CloudCode.Core.ICloudCodeSetup
    {
        public void Setup(Unity.Services.CloudCode.Core.ICloudCodeConfig config)
        { config.Dependencies.AddSingleton(Unity.Services.CloudCode.Apis.GameApiClient.Create()); }
    }
    public sealed class DevelopmentDeletionModule
    {
        private const string ApprovedProject = "59df1639-a463-491f-8463-f5c8050ff1a0";
        private const string ApprovedEnvironment = "d2bd855b-8d2a-415c-85cc-ce00b5220dd9";
        private const string DisposablePlayer = "mdMqaw0En6Sq0G7LdqhHNSBbJUS1";
        private readonly Unity.Services.CloudCode.Apis.IGameApiClient api;
        public DevelopmentDeletionModule(Unity.Services.CloudCode.Apis.IGameApiClient api) { this.api = api; }
        private static bool Allowed(Unity.Services.CloudCode.Core.IExecutionContext c) =>
            c.ProjectId == ApprovedProject && c.EnvironmentId == ApprovedEnvironment && c.PlayerId == DisposablePlayer;
        [Unity.Services.CloudCode.Core.CloudCodeFunction("RequestDeletionTest")]
        public Task<ManualDeletionResponse> RequestDeletionTest(Unity.Services.CloudCode.Core.IExecutionContext context,
            string operationId, string analyticsUserId = "")
        {
            if (!Allowed(context)) return Task.FromResult(new ManualDeletionResponse());
            return ManualDeletionRequests.SubmitAsync(new ManualDeletionRequests.Store(api, context), Owner(context), operationId, analyticsUserId, DateTimeOffset.UtcNow);
        }
        [Unity.Services.CloudCode.Core.CloudCodeFunction("ReadDeletionTest")]
        public Task<ManualDeletionResponse> ReadDeletionTest(Unity.Services.CloudCode.Core.IExecutionContext context, string operationId)
        {
            if (!Allowed(context)) return Task.FromResult(new ManualDeletionResponse());
            return ManualDeletionRequests.StatusAsync(new ManualDeletionRequests.Store(api, context), Owner(context), operationId);
        }
        private static AccountOwner Owner(Unity.Services.CloudCode.Core.IExecutionContext c) => new AccountOwner
        { ProjectId = c.ProjectId, EnvironmentId = c.EnvironmentId, PlayerId = c.PlayerId! };
    }
}
