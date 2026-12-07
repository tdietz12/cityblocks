using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    public sealed class ServerMutationResult<T>
    {
        public string Status { get; set; } = "pending";
        public T? Value { get; set; }
        public bool Replay { get; set; }
    }

    public static class AccountMutationFence
    {
        // No endpoint enables acquisition. Old clients still bypass this journal for progress/purchases.
        public static bool LiveAcquisitionEnabled => false;
        public static string Hash(string payload)
        {
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
        }
        private static bool Valid(JournalRead? read) => read != null && read.Journal != null &&
            !string.IsNullOrEmpty(read.WriteLock) && read.Journal.ServerMutations != null &&
            read.Journal.ServerMutations.All(r => r != null && Guid.TryParseExact(r.Id, "N", out _) &&
                !string.IsNullOrEmpty(r.Kind) && r.PayloadHash.Length == 64 &&
                (r.Status == "pending" || r.Status == "applied")) &&
            read.Journal.ServerMutations.GroupBy(r => r.Id).All(g => g.Count() == 1);

        // Fixture/injected-store preparation. The concrete store must be bound to trusted context.
        // Covers CAS journal participants only; does not claim old direct-client writes are fenced.
        public static async Task<string> AcquireAsync(IPowerUpUseStore store, string operationId,
            bool legacyWritersClosed, bool purchaseOutcomesResolved)
        {
            if (!Guid.TryParseExact(operationId, "N", out _)) return "invalid";
            if (!legacyWritersClosed || !purchaseOutcomesResolved) return "unavailable";
            try
            {
                var read = await store.ReadAsync();
                if (!Valid(read)) return "not_initialized";
                if (!string.IsNullOrEmpty(read!.Journal.DeletionOperationId))
                    return read.Journal.DeletionOperationId == operationId ? "fenced" : "different_operation";
                // Starter pending is excluded from the old gameplay guard but MUST block deletion.
                if (read.Journal.HasPendingOperation || read.Journal.Starter != null && read.Journal.Starter.Status != "applied")
                    return "unresolved_operations";
                read.Journal.DeletionOperationId = operationId;
                return string.IsNullOrEmpty(await store.WriteAsync(read.Journal, read.WriteLock)) ? "conflict" : "fenced";
            }
            catch (Exception) { return "unknown"; }
        }

        // Read-only status never creates a receipt, clears a fence, or calls the mutation transport.
        public static async Task<ServerMutationResult<T>> StatusAsync<T>(IPowerUpUseStore store,
            string id, string kind, string payloadHash)
        {
            try
            {
                var read = await store.ReadAsync();
                if (!Valid(read)) return Result<T>("not_initialized");
                var receipt = read!.Journal.ServerMutations.SingleOrDefault(r => r.Id == id);
                return receipt == null ? Result<T>("not_found") : From<T>(receipt, kind, payloadHash);
            }
            catch (Exception) { return Result<T>("unknown"); }
        }

        public static async Task<ServerMutationResult<T>> ExecuteAsync<T>(IPowerUpUseStore store,
            string id, string kind, string payloadHash, Func<Task<T>> mutate)
        {
            if (!Guid.TryParseExact(id, "N", out _) || string.IsNullOrEmpty(kind) ||
                payloadHash == null || payloadHash.Length != 64) return Result<T>("invalid");
            try
            {
                var read = await store.ReadAsync();
                if (!Valid(read)) return Result<T>("not_initialized");
                var journal = read!.Journal;
                var existing = journal.ServerMutations.SingleOrDefault(r => r.Id == id);
                if (existing != null) return From<T>(existing, kind, payloadHash);
                if (!string.IsNullOrEmpty(journal.DeletionOperationId)) return Result<T>("deletion_pending");
                if (journal.HasPendingOperation || journal.ServerMutations.Count >= 4096) return Result<T>("pending");
                var receipt = new ServerMutationReceipt { Id = id, Kind = kind, PayloadHash = payloadHash };
                journal.ServerMutations.Add(receipt);
                string reserved = await store.WriteAsync(journal, read.WriteLock);
                if (string.IsNullOrEmpty(reserved)) return Result<T>("conflict");
                // If mutation or final commit is uncertain, retain pending; never call mutate again.
                T value = await mutate();
                receipt.ResultJson = JsonSerializer.Serialize(value);
                receipt.Status = "applied";
                if (string.IsNullOrEmpty(await store.WriteAsync(journal, reserved))) return Result<T>("pending");
                return new ServerMutationResult<T> { Status = "applied", Value = value };
            }
            catch (Exception) { return Result<T>("pending"); }
        }
        private static ServerMutationResult<T> Result<T>(string status) => new ServerMutationResult<T> { Status = status };
        private static ServerMutationResult<T> From<T>(ServerMutationReceipt receipt, string kind, string hash)
        {
            if (receipt.Kind != kind || receipt.PayloadHash != hash) return Result<T>("identity_mismatch");
            if (receipt.Status != "applied") return Result<T>("pending");
            return new ServerMutationResult<T> { Status = "applied", Value = JsonSerializer.Deserialize<T>(receipt.ResultJson), Replay = true };
        }
    }
}
