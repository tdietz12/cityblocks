using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    // Wire names deliberately match the existing Unity/Cloud Save progress payload.
    public sealed class ServerProgressData
    {
        public int highestUnlockedLevel { get; set; } = 1;
        public List<int>? completedLevels { get; set; } = new List<int>();
        public int endlessRecordScore { get; set; }
        public int endlessRecordLevel { get; set; }
        public bool levelTutorialComplete { get; set; }
    }
    public sealed class ServerProgressRead
    {
        public ServerProgressData? Data { get; set; }
        public string? WriteLock { get; set; }
    }
    public interface IServerProgressStore
    {
        Task<ServerProgressRead> ReadAsync();
        Task<bool> TrySaveAsync(ServerProgressData data, string? writeLock);
    }
    public static class ProgressMutation
    {
        public static bool LiveEnabled => false;
        public static ServerProgressData Merge(ServerProgressData? local, ServerProgressData? cloud)
        {
            var levels = new SortedSet<int>();
            foreach (int level in local?.completedLevels ?? new List<int>()) if (level > 0) levels.Add(level);
            foreach (int level in cloud?.completedLevels ?? new List<int>()) if (level > 0) levels.Add(level);
            return new ServerProgressData
            {
                highestUnlockedLevel = Math.Max(1, Math.Max(local?.highestUnlockedLevel ?? 1, cloud?.highestUnlockedLevel ?? 1)),
                completedLevels = levels.ToList(),
                endlessRecordScore = Math.Max(0, Math.Max(local?.endlessRecordScore ?? 0, cloud?.endlessRecordScore ?? 0)),
                endlessRecordLevel = Math.Max(0, Math.Max(local?.endlessRecordLevel ?? 0, cloud?.endlessRecordLevel ?? 0)),
                levelTutorialComplete = local?.levelTutorialComplete == true || cloud?.levelTutorialComplete == true
            };
        }
        public static Task<ServerMutationResult<ServerProgressData>> SynchronizeAsync(IPowerUpUseStore journal,
            IServerProgressStore progress, string operationId, ServerProgressData local)
        {
            // Freeze and hash the normalized payload before any await; mutation identity cannot drift.
            var snapshot = Merge(local, null);
            return AccountMutationFence.ExecuteAsync(journal, operationId, "progress",
                AccountMutationFence.Hash(JsonSerializer.Serialize(snapshot)), async () =>
                {
                    var pending = snapshot;
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        var remote = await progress.ReadAsync();
                        if (remote.Data != null && string.IsNullOrEmpty(remote.WriteLock))
                            throw new InvalidOperationException("Corrupt existing progress lock.");
                        pending = Merge(pending, remote.Data);
                        if (remote.Data != null && JsonSerializer.Serialize(pending) == JsonSerializer.Serialize(remote.Data)) return pending;
                        if (await progress.TrySaveAsync(pending, remote.WriteLock)) return pending;
                    }
                    throw new InvalidOperationException("Progress CAS exhausted; keep durable pending intent.");
                });
        }
    }

    public sealed class ProgressMutationModule
    {
        private readonly Unity.Services.CloudCode.Apis.IGameApiClient api;
        public ProgressMutationModule(Unity.Services.CloudCode.Apis.IGameApiClient api) { this.api = api; }
        [Unity.Services.CloudCode.Core.CloudCodeFunction("SynchronizeProgress")]
        public Task<ServerMutationResult<ServerProgressData>> SynchronizeProgress(
            Unity.Services.CloudCode.Core.IExecutionContext context, string operationId, ServerProgressData progress)
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            if (!ProgressMutation.LiveEnabled) return Task.FromResult(new ServerMutationResult<ServerProgressData> { Status = "unavailable" });
            return ProgressMutation.SynchronizeAsync(new PowerUpModule.Store(api, context), new Store(api, context), operationId, progress);
        }
        [Unity.Services.CloudCode.Core.CloudCodeFunction("GetFencedProgressStatus")]
        public Task<ServerMutationResult<ServerProgressData>> GetFencedProgressStatus(
            Unity.Services.CloudCode.Core.IExecutionContext context, string operationId, ServerProgressData progress)
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            if (!ProgressMutation.LiveEnabled) return Task.FromResult(new ServerMutationResult<ServerProgressData> { Status = "unavailable" });
            string hash = AccountMutationFence.Hash(JsonSerializer.Serialize(ProgressMutation.Merge(progress, null)));
            return AccountMutationFence.StatusAsync<ServerProgressData>(new PowerUpModule.Store(api, context, readOnly: true), operationId, "progress", hash);
        }
        private sealed class Store : IServerProgressStore
        {
            private readonly Unity.Services.CloudCode.Apis.IGameApiClient api;
            private readonly Unity.Services.CloudCode.Core.IExecutionContext context;
            public Store(Unity.Services.CloudCode.Apis.IGameApiClient api, Unity.Services.CloudCode.Core.IExecutionContext context)
            { this.api = api; this.context = context; }
            public async Task<ServerProgressRead> ReadAsync()
            {
                var response = await api.CloudSaveData.GetItemsAsync(context, context.ServiceToken, context.ProjectId,
                    context.PlayerId!, new List<string> { "progress" });
                var item = response.Data.Results.SingleOrDefault(i => i.Key == "progress");
                if (item == null) return new ServerProgressRead();
                return new ServerProgressRead
                {
                    Data = JsonSerializer.Deserialize<ServerProgressData>(item.Value.ToString()!) ??
                        throw new InvalidOperationException("Invalid progress payload."), WriteLock = item.WriteLock
                };
            }
            public async Task<bool> TrySaveAsync(ServerProgressData data, string? writeLock)
            {
                try
                {
                    await api.CloudSaveData.SetItemAsync(context, context.ServiceToken, context.ProjectId, context.PlayerId!,
                        new Unity.Services.CloudSave.Model.SetItemBody("progress", data, writeLock!));
                    return true;
                }
                catch (Unity.Services.CloudCode.Shared.ApiException exception) when ((int)exception.Response.StatusCode == 409)
                { return false; }
            }
        }
    }
}
