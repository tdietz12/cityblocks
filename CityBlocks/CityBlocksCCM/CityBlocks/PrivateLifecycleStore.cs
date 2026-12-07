using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    internal sealed class PrivateLifecycleStore : IAccountLifecycleStore
    {
        private const string StateKey = "state";
        private readonly Unity.Services.CloudCode.Apis.IGameApiClient api;
        private readonly Unity.Services.CloudCode.Core.IExecutionContext context;
        private readonly AccountOwner owner;
        public AccountOwner Owner => RetainedAccountLifecycle.Copy(owner);
        private readonly string customId;
        public PrivateLifecycleStore(Unity.Services.CloudCode.Apis.IGameApiClient api,
            Unity.Services.CloudCode.Core.IExecutionContext context)
        {
            this.api = api; this.context = context;
            owner = new AccountOwner { ProjectId = context.ProjectId, EnvironmentId = context.EnvironmentId,
                PlayerId = context.PlayerId ?? "" };
            if (!owner.Valid) throw new InvalidOperationException("A trusted account context is required.");
            customId = NamespaceFor(owner);
        }
        // Private Custom data is not the player's Default/Public/Protected buckets.
        // Exact owner comparison still guards hash collisions and environment/owner mix-ups.
        internal static string NamespaceFor(AccountOwner owner) => "cb_lifecycle_" +
            AccountMutationFence.Hash(JsonSerializer.Serialize(owner)).Substring(0, 32);
        public async Task<AccountLifecycleRead?> ReadAsync()
        {
            var response = await api.CloudSaveData.GetPrivateCustomItemsAsync(context, context.ServiceToken,
                context.ProjectId, customId, new List<string> { StateKey });
            var item = response.Data.Results.SingleOrDefault(i => i.Key == StateKey);
            if (item == null) return null; // No unsafe first-record creation or inferred Active state.
            string json = item.Value?.ToString() ?? "";
            using var document = JsonDocument.Parse(json);
            foreach (string name in new[] { "Version", "Owner", "State", "BootstrapInitialized",
                "BootstrapPendingOperationId", "LastBootstrapOperationId", "Deletion" })
                if (!document.RootElement.TryGetProperty(name, out _))
                    throw new InvalidOperationException("Incomplete retained lifecycle schema.");
            var record = JsonSerializer.Deserialize<AccountLifecycleRecord>(json);
            if (record == null || !record.Valid || !record.Owner.Matches(Owner) || string.IsNullOrEmpty(item.WriteLock))
                throw new InvalidOperationException("Retained lifecycle ownership/schema is invalid.");
            return new AccountLifecycleRead { Record = record, WriteLock = item.WriteLock };
        }
        public async Task<string> WriteAsync(AccountLifecycleRecord record, string expectedWriteLock)
        {
            if (record == null || !record.Valid || !record.Owner.Matches(Owner) || string.IsNullOrEmpty(expectedWriteLock))
                throw new InvalidOperationException("A valid owner-bound existing lifecycle CAS anchor is required.");
            var response = await api.CloudSaveData.SetPrivateCustomItemAsync(context, context.ServiceToken,
                context.ProjectId, customId, new Unity.Services.CloudSave.Model.SetItemBody(StateKey,
                    JsonSerializer.Serialize(record), expectedWriteLock));
            return response.Data.WriteLock;
        }
    }
    internal static class AccountLifecycleGuard
    {
        internal static async Task EnsureMutationAllowedAsync(Unity.Services.CloudCode.Apis.IGameApiClient api,
            Unity.Services.CloudCode.Core.IExecutionContext context, string bootstrapOperationId = "")
        {
            await ManualDeletionRequests.EnsureNoRequestAsync(api, context);
            if (!RetainedAccountLifecycle.LiveEnabled) return;
            var store = new PrivateLifecycleStore(api, context);
            var read = await store.ReadAsync();
            if (!RetainedAccountLifecycle.Matches(read, store.Owner) || read!.Record.State != AccountLifecycleState.Active ||
                (!string.IsNullOrEmpty(read.Record.BootstrapPendingOperationId) &&
                    read.Record.BootstrapPendingOperationId != bootstrapOperationId))
                throw new InvalidOperationException("Account lifecycle is unavailable, deleting, or has an unresolved Bootstrap.");
        }
    }
}
