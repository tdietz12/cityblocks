using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    public sealed class ManualDeletionRequest
    {
        public string ProjectId { get; set; } = "";
        public string EnvironmentId { get; set; } = "";
        public string PlayerId { get; set; } = "";
        public string OperationId { get; set; } = "";
        public string RequestedAtUtc { get; set; } = "";
        public string DueAtUtc { get; set; } = "";
        // Client-reported metadata only; operator must verify scope before Analytics erasure.
        public string AnalyticsUserId { get; set; } = "";
        public bool Valid => !string.IsNullOrWhiteSpace(ProjectId) && !string.IsNullOrWhiteSpace(EnvironmentId) &&
            !string.IsNullOrWhiteSpace(PlayerId) && Guid.TryParseExact(OperationId, "N", out _) &&
            DateTimeOffset.TryParse(RequestedAtUtc, out var requested) && DateTimeOffset.TryParse(DueAtUtc, out var due) &&
            requested.Offset == TimeSpan.Zero && due.Offset == TimeSpan.Zero && due == requested.AddDays(3) &&
            AnalyticsUserId != null && AnalyticsUserId.Length <= 256;
        public bool Matches(AccountOwner owner) => owner != null && owner.Valid && ProjectId == owner.ProjectId &&
            EnvironmentId == owner.EnvironmentId && PlayerId == owner.PlayerId;
    }
    public sealed class ManualDeletionQueue
    {
        public int Version { get; set; } = 1;
        public List<ManualDeletionRequest> Requests { get; set; } = new List<ManualDeletionRequest>();
        public bool Valid => Version == 1 && Requests != null && Requests.Count <= 256 &&
            Requests.All(r => r != null && r.Valid) &&
            Requests.GroupBy(r => r.ProjectId + ":" + r.EnvironmentId + ":" + r.PlayerId).All(g => g.Count() == 1) &&
            Requests.GroupBy(r => r.OperationId).All(g => g.Count() == 1);
    }
    public sealed class ManualDeletionQueueRead
    {
        public ManualDeletionQueue Queue { get; set; } = new ManualDeletionQueue();
        public string WriteLock { get; set; } = "";
    }
    public sealed class ManualDeletionResponse
    {
        public string Status { get; set; } = "unavailable";
        public ManualDeletionRequest? Request { get; set; }
    }
    public interface IManualDeletionQueueStore
    {
        Task<ManualDeletionQueueRead?> ReadAsync();
        Task<string> WriteAsync(ManualDeletionQueue queue, string expectedWriteLock);
    }
    public static class ManualDeletionRequests
    {
        public static bool LiveEnabled => true;
        public static bool IsEnabledFor(string projectId, string environmentId) => LiveEnabled &&
            projectId == "59df1639-a463-491f-8463-f5c8050ff1a0" && environmentId == "1d180f4b-47aa-4b56-b5ce-92ac83466f57";
        public const string CustomId = "cityblocks_deletion_requests";
        public const string QueueKey = "requests";
        private static bool Valid(ManualDeletionQueueRead? read) => read != null && read.Queue != null &&
            read.Queue.Valid && !string.IsNullOrEmpty(read.WriteLock);
        private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
        public static async Task<ManualDeletionResponse> SubmitAsync(IManualDeletionQueueStore store, AccountOwner owner,
            string operationId, string analyticsUserId, DateTimeOffset now)
        {
            if (owner == null || !owner.Valid || !Guid.TryParseExact(operationId, "N", out _) ||
                analyticsUserId == null || analyticsUserId.Length > 256) return new ManualDeletionResponse { Status = "invalid" };
            var bound = Copy(owner);
            try
            {
                var read = await store.ReadAsync();
                if (!Valid(read)) return new ManualDeletionResponse();
                var existing = read!.Queue.Requests.SingleOrDefault(r => r.Matches(bound));
                // One outstanding case per account. Explicit repeat submission never overwrites or duplicates it.
                if (existing != null) return new ManualDeletionResponse { Status = "received", Request = Copy(existing) };
                if (read.Queue.Requests.Any(r => r.OperationId == operationId)) return new ManualDeletionResponse { Status = "identity_mismatch" };
                if (read.Queue.Requests.Count >= 256) return new ManualDeletionResponse { Status = "queue_full" };
                now = now.ToUniversalTime();
                var request = new ManualDeletionRequest { ProjectId = bound.ProjectId, EnvironmentId = bound.EnvironmentId,
                    PlayerId = bound.PlayerId, OperationId = operationId, RequestedAtUtc = now.ToString("o"),
                    DueAtUtc = now.AddDays(3).ToString("o"), AnalyticsUserId = analyticsUserId };
                read.Queue.Requests.Add(request);
                if (string.IsNullOrEmpty(await store.WriteAsync(read.Queue, read.WriteLock)))
                    return new ManualDeletionResponse { Status = "check_status" };
                return new ManualDeletionResponse { Status = "received", Request = Copy(request) };
            }
            catch (Exception) { return new ManualDeletionResponse { Status = "check_status" }; }
        }
        // No mutation, completion inference, guest account creation or retry here.
        public static async Task<ManualDeletionResponse> StatusAsync(IManualDeletionQueueStore store, AccountOwner owner, string operationId)
        {
            if (owner == null || !owner.Valid || !Guid.TryParseExact(operationId, "N", out _))
                return new ManualDeletionResponse { Status = "invalid" };
            var bound = Copy(owner);
            try
            {
                var read = await store.ReadAsync();
                if (!Valid(read)) return new ManualDeletionResponse();
                var request = read!.Queue.Requests.SingleOrDefault(r => r.Matches(bound) && r.OperationId == operationId);
                return request == null ? new ManualDeletionResponse { Status = "not_found" } :
                    new ManualDeletionResponse { Status = "received", Request = Copy(request) };
            }
            catch (Exception) { return new ManualDeletionResponse(); }
        }
        internal static async Task EnsureNoRequestAsync(Unity.Services.CloudCode.Apis.IGameApiClient api,
            Unity.Services.CloudCode.Core.IExecutionContext context)
        {
            if (!IsEnabledFor(context.ProjectId, context.EnvironmentId)) return;
            var read = await new Store(api, context).ReadAsync();
            if (!Valid(read)) throw new InvalidOperationException("Deletion-request queue is unavailable; mutation refused.");
            var owner = new AccountOwner { ProjectId = context.ProjectId, EnvironmentId = context.EnvironmentId,
                PlayerId = context.PlayerId ?? "" };
            if (read!.Queue.Requests.Any(r => r.Matches(owner)))
                throw new InvalidOperationException("Account deletion has been requested; new mutations are refused.");
        }
        internal sealed class Store : IManualDeletionQueueStore
        {
            private readonly Unity.Services.CloudCode.Apis.IGameApiClient api;
            private readonly Unity.Services.CloudCode.Core.IExecutionContext context;
            public Store(Unity.Services.CloudCode.Apis.IGameApiClient api, Unity.Services.CloudCode.Core.IExecutionContext context)
            { this.api = api; this.context = context; }
            public async Task<ManualDeletionQueueRead?> ReadAsync()
            {
                var response = await api.CloudSaveData.GetPrivateCustomItemsAsync(context, context.ServiceToken,
                    context.ProjectId, CustomId, new List<string> { QueueKey });
                var item = response.Data.Results.SingleOrDefault(i => i.Key == QueueKey);
                if (item == null) return null; // One queue is manually provisioned per environment, not one record per new player.
                string json = item.Value?.ToString() ?? "";
                using var document = JsonDocument.Parse(json);
                if (!document.RootElement.TryGetProperty("Version", out _) || !document.RootElement.TryGetProperty("Requests", out _))
                    throw new InvalidOperationException("Invalid deletion-request queue schema.");
                var queue = JsonSerializer.Deserialize<ManualDeletionQueue>(json);
                if (queue == null || !queue.Valid || string.IsNullOrEmpty(item.WriteLock))
                    throw new InvalidOperationException("Invalid deletion-request queue or CAS anchor.");
                return new ManualDeletionQueueRead { Queue = queue, WriteLock = item.WriteLock };
            }
            public async Task<string> WriteAsync(ManualDeletionQueue queue, string expectedWriteLock)
            {
                if (queue == null || !queue.Valid || string.IsNullOrEmpty(expectedWriteLock))
                    throw new InvalidOperationException("An existing queue CAS anchor is required.");
                var response = await api.CloudSaveData.SetPrivateCustomItemAsync(context, context.ServiceToken,
                    context.ProjectId, CustomId, new Unity.Services.CloudSave.Model.SetItemBody(QueueKey,
                        JsonSerializer.Serialize(queue), expectedWriteLock));
                return response.Data.WriteLock;
            }
        }
    }
    public sealed class ManualDeletionRequestModule
    {
        private readonly Unity.Services.CloudCode.Apis.IGameApiClient api;
        public ManualDeletionRequestModule(Unity.Services.CloudCode.Apis.IGameApiClient api) { this.api = api; }
        [Unity.Services.CloudCode.Core.CloudCodeFunction("RequestAccountDeletion")]
        public Task<ManualDeletionResponse> RequestAccountDeletion(Unity.Services.CloudCode.Core.IExecutionContext context,
            string operationId, string analyticsUserId = "")
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            if (!ManualDeletionRequests.IsEnabledFor(context.ProjectId, context.EnvironmentId)) return Task.FromResult(new ManualDeletionResponse());
            return ManualDeletionRequests.SubmitAsync(new ManualDeletionRequests.Store(api, context), Owner(context), operationId,
                analyticsUserId, DateTimeOffset.UtcNow);
        }
        [Unity.Services.CloudCode.Core.CloudCodeFunction("GetAccountDeletionRequest")]
        public Task<ManualDeletionResponse> GetAccountDeletionRequest(Unity.Services.CloudCode.Core.IExecutionContext context, string operationId)
        {
            if (string.IsNullOrEmpty(context.PlayerId)) throw new InvalidOperationException("A signed-in player is required.");
            if (!ManualDeletionRequests.IsEnabledFor(context.ProjectId, context.EnvironmentId)) return Task.FromResult(new ManualDeletionResponse());
            return ManualDeletionRequests.StatusAsync(new ManualDeletionRequests.Store(api, context), Owner(context), operationId);
        }
        private static AccountOwner Owner(Unity.Services.CloudCode.Core.IExecutionContext context) => new AccountOwner
        { ProjectId = context.ProjectId, EnvironmentId = context.EnvironmentId, PlayerId = context.PlayerId! };
    }
}
