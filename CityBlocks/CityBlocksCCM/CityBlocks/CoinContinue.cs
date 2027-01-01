using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CityBlocks.CloudCode
{
    public class CoinContinueReceipt
    {
        public string AttemptId { get; set; } = "";
        public int ContinueIndex { get; set; }
        public string Status { get; set; } = "pending";
        public long Cost { get; set; }
        public long BalanceAfter { get; set; }
    }

    public class CoinContinueResult
    {
        public string Status { get; set; } = "pending";
        public string AttemptId { get; set; } = "";
        public int ContinueIndex { get; set; }
        public long Cost { get; set; }
        public int MovesGranted { get; set; }
        public long BalanceAfter { get; set; }
        public bool Replay { get; set; }
    }

    public interface ICoinContinueStore : IPowerUpUseStore
    {
        Task<long> DecrementCoinsAsync(long amount);
    }

    public static class CoinContinue
    {
        public const int Moves = 10;
        internal const int LegacyMoves = 5;
        public static int Cost(int index) => index <= 0 ? 0 : index == 1 ? 500 : index == 2 ? 1000 : 1500;
private static bool Valid(string attempt, int index) => Guid.TryParseExact(attempt, "N", out _) && index > 0;
        private static CoinContinueResult Result(string attempt, int index, string status = "pending") =>
            new CoinContinueResult { AttemptId = attempt, ContinueIndex = index, Cost = Cost(index), Status = status };
        private static CoinContinueResult From(CoinContinueReceipt receipt) => new CoinContinueResult
        {
            AttemptId = receipt.AttemptId, ContinueIndex = receipt.ContinueIndex, Status = receipt.Status,
            Cost = receipt.Cost, BalanceAfter = receipt.BalanceAfter, Replay = true,
            MovesGranted = receipt.Status == "applied" ? Moves : 0
        };

        // Reads only: a pending intent is never retried or guessed as successful.
        public static async Task<CoinContinueResult> StatusAsync(ICoinContinueStore store, string attempt, int index)
        {
            if (!Valid(attempt, index)) return Result(attempt, index, "invalid");
            var read = await store.ReadAsync();
            if (read == null || string.IsNullOrEmpty(read.WriteLock)) return Result(attempt, index, "not_initialized");
            var receipt = read.Journal.ContinueClaims.FirstOrDefault(r => r.AttemptId == attempt && r.ContinueIndex == index);
            return receipt == null ? Result(attempt, index, "not_found") : From(receipt);
        }

        public static async Task<CoinContinueResult> BuyAsync(ICoinContinueStore store, string attempt, int index)
        {
            if (!Valid(attempt, index)) return Result(attempt, index, "invalid");
            var result = Result(attempt, index);
            var read = await store.ReadAsync();
            if (read == null || string.IsNullOrEmpty(read.WriteLock)) { result.Status = "not_initialized"; return result; }
            var existing = read.Journal.ContinueClaims.FirstOrDefault(r => r.AttemptId == attempt && r.ContinueIndex == index);
            if (existing != null) return From(existing);
            int next = read.Journal.ContinueClaims.Where(r => r.AttemptId == attempt && r.Status == "applied")
                .Select(r => r.ContinueIndex).DefaultIfEmpty(0).Max() + 1;
            if (index != next) { result.Status = "invalid"; return result; }
            if (read.Journal.HasPendingOperation || read.Journal.ContinueClaims.Count >= 4096) return result;
            long balance = await store.ReadBalanceAsync("COINS");
            if (balance < result.Cost) { result.Status = "insufficient"; result.BalanceAfter = balance; return result; }
            var receipt = new CoinContinueReceipt { AttemptId = attempt, ContinueIndex = index, Cost = result.Cost, BalanceAfter = balance };
            read.Journal.ContinueClaims.Add(receipt);
            string reserved;
            try { reserved = await store.WriteAsync(read.Journal, read.WriteLock); }
            catch (Exception) { return result; }
            if (string.IsNullOrEmpty(reserved)) return result;
            try
            {
                receipt.BalanceAfter = await store.DecrementCoinsAsync(receipt.Cost);
                receipt.Status = "applied";
                if (string.IsNullOrEmpty(await store.WriteAsync(read.Journal, reserved))) return result;
                result.Status = "applied"; result.MovesGranted = Moves; result.BalanceAfter = receipt.BalanceAfter;
            }
            catch (Exception) { /* Preserve durable pending intent; no blind debit retry. */ }
            return result;
        }
    }
}
