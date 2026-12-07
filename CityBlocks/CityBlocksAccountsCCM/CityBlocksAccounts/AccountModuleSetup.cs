using System;
using Microsoft.Extensions.DependencyInjection;

namespace CityBlocks.CloudCode
{
    public sealed class AccountOwner
    {
        public string ProjectId { get; set; } = "";
        public string EnvironmentId { get; set; } = "";
        public string PlayerId { get; set; } = "";
        public bool Valid => !string.IsNullOrWhiteSpace(ProjectId) && !string.IsNullOrWhiteSpace(EnvironmentId) && !string.IsNullOrWhiteSpace(PlayerId);
    }
    public sealed class AccountModuleSetup : Unity.Services.CloudCode.Core.ICloudCodeSetup
    {
        public void Setup(Unity.Services.CloudCode.Core.ICloudCodeConfig config)
        { config.Dependencies.AddSingleton(Unity.Services.CloudCode.Apis.GameApiClient.Create()); }
    }
}
